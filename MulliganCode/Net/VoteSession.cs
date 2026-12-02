using System;
using System.Collections.Generic;
using System.Linq;

namespace Mulligan.Net;

internal enum VoteState
{
    Idle,
    /// <summary>We asked the host and are waiting to hear that a vote opened.</summary>
    Proposed,
    /// <summary>A vote is open and awaiting ballots.</summary>
    Open,
    /// <summary>Unanimous; the retry is being carried out.</summary>
    Committed,
}

/// <summary>
/// The consensus state machine.
///
/// DESIGN
/// The host is the only authority. It alone assigns vote ids, decides the
/// outcome, and mints the re-roll salt. Clients only propose and answer. This
/// is not politeness -- it is what keeps the run deterministic. If two peers
/// each generated their own salt, their RNG streams would diverge the instant
/// the retry happened and the run would desync.
///
/// The network topology helps enforce it: RitsuLib's Sidecar lets a client send
/// only to the host, and only the host can broadcast. So a message that arrives
/// at a client necessarily came from the host, and a client cannot forge a
/// commit to its peers. The role checks below are belt and braces on top of that.
///
/// UNANIMITY
/// Approval requires every player in the roster to accept. A single decline
/// ends the vote immediately; so does the timeout. The proposer counts as an
/// acceptance, since pressing the button is consent.
/// </summary>
internal sealed class VoteSession
{
    public VoteState State { get; private set; } = VoteState.Idle;

    public RetryKind Kind { get; private set; }
    public ulong ProposerNetId { get; private set; }
    public uint VoteId { get; private set; }

    /// <summary>Seconds left on the current vote, for the UI countdown.</summary>
    public double SecondsRemaining { get; private set; }

    private readonly HashSet<ulong> _participants = new();
    private readonly HashSet<ulong> _accepted = new();

    /// <summary>Used only when the roster's net ids could not be read.</summary>
    private int _expectedBallots;
    private int _countedBallots;

    private ulong _salt;
    private long _deadlineMs;
    private double _cooldown;
    private bool _localBallotCast;

    // Host-only.
    private uint _nextVoteId = 1;
    private readonly Random _saltSource = new();

    // ------------------------------------------------------------------- events

    /// <summary>Raised on every peer when a vote opens and a prompt should appear.</summary>
    public event Action<RetryKind, ulong>? VoteOpenedLocally;

    /// <summary>Raised when the tally changes, as (accepted, total).</summary>
    public event Action<int, int>? TallyChanged;

    /// <summary>Raised when a vote ends without approval.</summary>
    public event Action<VoteOutcome, ulong>? VoteFailed;

    /// <summary>
    /// Raised on every peer when the retry is approved and should be carried out,
    /// as (kind, salt, hostNetId). The host id is needed so clients know who to
    /// rejoin after the lobby round trip.
    /// </summary>
    public event Action<RetryKind, ulong, ulong>? RetryApproved;

    // ------------------------------------------------------------- entry points

    /// <summary>
    /// A pause-menu button was pressed. Solo play retries at once; co-op opens
    /// a vote.
    /// </summary>
    public void RequestRetry(RetryKind kind)
    {
        if (_cooldown > 0)
        {
            Log.Debug("retry request ignored: cooldown");
            return;
        }

        if (!GameBridge.IsMultiplayer())
        {
            // Solo: no one to ask.
            var salt = kind == RetryKind.Mulligan ? FreshSalt() : 0UL;
            Log.Info($"Solo {kind} requested (salt {salt:X16}).");
            RetryApproved?.Invoke(kind, salt, 0);
            return;
        }

        if (State != VoteState.Idle)
        {
            Log.Debug($"retry request ignored: a vote is already {State}");
            return;
        }

        var proposal = new RetryProposal(Wire.ProtocolVersion, kind, GameBridge.CurrentRoomKey());

        if (GameBridge.IsHost())
        {
            // We are the authority; handle our own proposal directly.
            OnProposalReceived(proposal, GameBridge.LocalNetId());
        }
        else
        {
            State = VoteState.Proposed;
            VoteTransport.SendProposalToHost(proposal);
            Log.Info($"Proposed a {kind} to the host.");
        }
    }

    /// <summary>The local player answered the prompt.</summary>
    public void SubmitLocalBallot(bool accept)
    {
        if (State != VoteState.Open || _localBallotCast) return;
        _localBallotCast = true;

        var ballot = new Ballot(Wire.ProtocolVersion, VoteId, accept);

        if (GameBridge.IsHost())
            OnBallotReceived(ballot, GameBridge.LocalNetId());
        else
            VoteTransport.SendBallotToHost(ballot);
    }

    // ----------------------------------------------------------- host handlers

    public void OnProposalReceived(RetryProposal m, ulong sender)
    {
        if (!GameBridge.IsHost()) return;

        if (m.Protocol != Wire.ProtocolVersion)
        {
            Log.Warn($"Ignoring a proposal from {sender}: protocol v{m.Protocol}, we speak v{Wire.ProtocolVersion}.");
            return;
        }

        if (State != VoteState.Idle || _cooldown > 0) return;

        if (!RetryPolicy.CanRetryNow(out var why))
        {
            Log.Info($"Declining a proposal from {sender}: {why}");
            VoteTransport.BroadcastClosed(new VoteClosed(Wire.ProtocolVersion, 0, VoteOutcome.Aborted, 0));
            return;
        }

        // The proposer must be voting on the encounter we are actually in.
        var roomNow = GameBridge.CurrentRoomKey();
        if (!string.IsNullOrEmpty(m.RoomKey) && m.RoomKey != roomNow)
        {
            Log.Warn($"Ignoring a stale proposal for room {m.RoomKey}; we are in {roomNow}.");
            return;
        }

        // Establish the roster.
        _participants.Clear();
        foreach (var id in GameBridge.PlayerNetIds()) _participants.Add(id);
        _expectedBallots = _participants.Count > 0 ? _participants.Count : GameBridge.PlayerCount();

        if (_expectedBallots < 2)
        {
            Log.Warn("Could not establish the co-op roster; refusing to open a vote. " +
                     "A retry will not be forced on players who were never asked.");
            return;
        }

        VoteId        = _nextVoteId++;
        Kind          = m.Kind;
        ProposerNetId = sender;
        _salt         = m.Kind == RetryKind.Mulligan ? FreshSalt() : 0UL;
        _deadlineMs   = NowMs() + (long)(MulliganConfig.VoteTimeoutSeconds * 1000);
        _accepted.Clear();
        _countedBallots = 0;
        _localBallotCast = false;
        State = VoteState.Open;

        var opened = new VoteOpened(
            Wire.ProtocolVersion, VoteId, Kind, ProposerNetId,
            _participants.ToArray(), _deadlineMs);

        VoteTransport.BroadcastOpened(opened);
        // Apply to ourselves too; a broadcast does not loop back to its sender.
        ApplyOpened(opened);

        Log.Info($"Vote {VoteId} open: {Kind} proposed by {ProposerNetId}, " +
                 $"{_expectedBallots} players must agree.");
    }

    public void OnBallotReceived(Ballot m, ulong sender)
    {
        if (!GameBridge.IsHost()) return;
        if (State != VoteState.Open || m.VoteId != VoteId) return;

        // Only players we asked may answer, and only once.
        if (_participants.Count > 0 && !_participants.Contains(sender))
        {
            Log.Warn($"Discarding a ballot from {sender}, who is not in the roster.");
            return;
        }
        if (_accepted.Contains(sender)) return;

        if (!m.Accept)
        {
            Log.Info($"Vote {VoteId} declined by {sender}.");
            CloseAsHost(VoteOutcome.Declined, sender);
            return;
        }

        _accepted.Add(sender);
        _countedBallots++;

        var total = _participants.Count > 0 ? _participants.Count : _expectedBallots;
        var have  = _participants.Count > 0 ? _accepted.Count : _countedBallots;

        VoteTransport.BroadcastTally(new VoteTally(
            Wire.ProtocolVersion, VoteId, _accepted.ToArray(), Math.Max(0, total - have)));
        TallyChanged?.Invoke(have, total);

        if (have >= total) CommitAsHost();
    }

    private void CommitAsHost()
    {
        State = VoteState.Committed;
        var commit = new VoteCommit(Wire.ProtocolVersion, VoteId, Kind, _salt, GameBridge.LocalNetId());
        VoteTransport.BroadcastCommit(commit);
        // Before applying: that resets VoteId.
        Log.Info($"Vote {VoteId} approved unanimously.");
        ApplyCommit(commit);
    }

    private void CloseAsHost(VoteOutcome outcome, ulong by)
    {
        var closed = new VoteClosed(Wire.ProtocolVersion, VoteId, outcome, by);
        VoteTransport.BroadcastClosed(closed);
        ApplyClosed(closed);
    }

    // --------------------------------------------------------- client handlers

    public void OnVoteOpened(VoteOpened m, ulong sender)
    {
        if (GameBridge.IsHost()) return;            // we opened it ourselves
        if (m.Protocol != Wire.ProtocolVersion) return;
        ApplyOpened(m);
    }

    public void OnTally(VoteTally m, ulong sender)
    {
        if (m.VoteId != VoteId) return;
        var total = _participants.Count > 0 ? _participants.Count : _expectedBallots;
        TallyChanged?.Invoke(m.Accepted?.Length ?? 0, total);
    }

    public void OnCommit(VoteCommit m, ulong sender)
    {
        if (GameBridge.IsHost()) return;            // already applied locally
        if (m.Protocol != Wire.ProtocolVersion) return;
        if (State is not (VoteState.Open or VoteState.Proposed)) return;
        if (m.VoteId != VoteId && State == VoteState.Open) return;
        ApplyCommit(m);
    }

    public void OnClosed(VoteClosed m, ulong sender)
    {
        if (GameBridge.IsHost()) return;
        ApplyClosed(m);
    }

    // ------------------------------------------------------------ shared apply

    private void ApplyOpened(VoteOpened m)
    {
        VoteId        = m.VoteId;
        Kind          = m.Kind;
        ProposerNetId = m.ProposerNetId;
        _deadlineMs   = m.DeadlineUnixMs;
        State         = VoteState.Open;

        _participants.Clear();
        foreach (var id in m.Participants ?? Array.Empty<ulong>()) _participants.Add(id);
        _expectedBallots = _participants.Count;

        _accepted.Clear();
        _countedBallots = 0;
        _localBallotCast = false;

        VoteOpenedLocally?.Invoke(Kind, ProposerNetId);

        // Pressing the button is consent, so the proposer never sees a prompt
        // asking whether they meant it.
        if (ProposerNetId == GameBridge.LocalNetId())
            SubmitLocalBallot(true);
    }

    private void ApplyCommit(VoteCommit m)
    {
        State = VoteState.Committed;
        _salt = m.Salt;
        RetryApproved?.Invoke(m.Kind, m.Salt, m.HostNetId);
        Reset(cooldownSeconds: 5);
    }

    private void ApplyClosed(VoteClosed m)
    {
        if (State == VoteState.Idle) return;
        VoteFailed?.Invoke(m.Outcome, m.DeclinedBy);
        Log.Info($"Vote {m.VoteId} ended: {m.Outcome}.");
        Reset(cooldownSeconds: 3);
    }

    private void Reset(double cooldownSeconds)
    {
        State = VoteState.Idle;
        _participants.Clear();
        _accepted.Clear();
        _countedBallots = 0;
        _expectedBallots = 0;
        _localBallotCast = false;
        VoteId = 0;
        _cooldown = cooldownSeconds;
    }

    // -------------------------------------------------------------------- tick

    /// <summary>Drive timeouts. Call once per frame.</summary>
    public void Tick(double delta)
    {
        if (_cooldown > 0) _cooldown = Math.Max(0, _cooldown - delta);

        if (State != VoteState.Open) { SecondsRemaining = 0; return; }

        SecondsRemaining = Math.Max(0, (_deadlineMs - NowMs()) / 1000.0);

        if (SecondsRemaining > 0) return;

        if (GameBridge.IsHost())
        {
            Log.Info($"Vote {VoteId} timed out.");
            CloseAsHost(VoteOutcome.TimedOut, 0);
        }
        else
        {
            // Clients stop waiting too, in case the host went away mid-vote.
            VoteFailed?.Invoke(VoteOutcome.TimedOut, 0);
            Reset(cooldownSeconds: 3);
        }
    }

    /// <summary>Abandon any vote in flight, e.g. on disconnect or run end.</summary>
    public void Abort()
    {
        if (State == VoteState.Idle) return;
        if (GameBridge.IsHost()) CloseAsHost(VoteOutcome.Aborted, 0);
        else Reset(cooldownSeconds: 0);
    }

    // ------------------------------------------------------------------ helpers

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// A non-zero 64-bit salt. Zero is reserved to mean "no re-roll", so a
    /// Save Scum and a Mulligan can never be confused downstream.
    /// </summary>
    private ulong FreshSalt()
    {
        Span<byte> b = stackalloc byte[8];
        ulong v = 0;
        do
        {
            _saltSource.NextBytes(b);
            v = BitConverter.ToUInt64(b);
        } while (v == 0);
        return v;
    }
}
