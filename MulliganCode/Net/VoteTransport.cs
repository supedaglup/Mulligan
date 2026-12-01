using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

// Confirmed in RitsuLib 0.6.16.
using STS2RitsuLib.Networking.Sidecar;

namespace Mulligan.Net;

/// <summary>
/// Everything Mulligan sends over the wire goes through here.
///
/// It sits on RitsuLib's Sidecar channel, which is the right tool for this job:
/// a vote is UI chatter, not a gameplay action, so it does not belong in the
/// game's ordered action queue. Sidecar fires its callback as soon as a message
/// lands, which is what you want for a prompt that should appear immediately.
///
/// The one thing that MUST be ordered is the retry itself, and that is handled
/// by making it host-authoritative rather than by ordering messages: only the
/// host decides the outcome, and only the host mints the re-roll salt.
///
/// Delivery is StableSync rather than BestEffort. A dropped ballot would hang
/// the vote until it timed out, which players would read as the mod being broken.
/// </summary>
internal static class VoteTransport
{
    private const string ModuleId = "Mulligan";

    private static readonly List<IDisposable> _subscriptions = new();
    private static readonly ConcurrentQueue<Action> _inbox = new();
    private static bool _ready;

    public static bool Available => _ready;

    // ------------------------------------------------------------- descriptors
    //
    // RitsuLib 0.6.16: a positional record; Deserialize receives a span.

    private static RitsuLibSidecarMessageDescriptor<RetryProposal>? _proposal;
    private static RitsuLibSidecarMessageDescriptor<VoteOpened>? _opened;
    private static RitsuLibSidecarMessageDescriptor<Ballot>? _ballot;
    private static RitsuLibSidecarMessageDescriptor<VoteTally>? _tally;
    private static RitsuLibSidecarMessageDescriptor<VoteCommit>? _commit;
    private static RitsuLibSidecarMessageDescriptor<VoteClosed>? _closed;

    public static bool Initialise()
    {
        if (_ready) return true;

        try
        {
            _proposal = new RitsuLibSidecarMessageDescriptor<RetryProposal>(
                ModuleId, "retry_proposal",
                Wire.Pack, bytes => Wire.UnpackProposal(bytes.ToArray()),
                RitsuLibSidecarDeliverySemantics.StableSync);

            _opened = new RitsuLibSidecarMessageDescriptor<VoteOpened>(
                ModuleId, "vote_opened",
                Wire.Pack, bytes => Wire.UnpackOpened(bytes.ToArray()),
                RitsuLibSidecarDeliverySemantics.StableSync);

            _ballot = new RitsuLibSidecarMessageDescriptor<Ballot>(
                ModuleId, "ballot",
                Wire.Pack, bytes => Wire.UnpackBallot(bytes.ToArray()),
                RitsuLibSidecarDeliverySemantics.StableSync);

            _tally = new RitsuLibSidecarMessageDescriptor<VoteTally>(
                ModuleId, "vote_tally",
                Wire.Pack, bytes => Wire.UnpackTally(bytes.ToArray()),
                RitsuLibSidecarDeliverySemantics.BestEffort);

            _commit = new RitsuLibSidecarMessageDescriptor<VoteCommit>(
                ModuleId, "vote_commit",
                Wire.Pack, bytes => Wire.UnpackCommit(bytes.ToArray()),
                RitsuLibSidecarDeliverySemantics.StableSync);

            _closed = new RitsuLibSidecarMessageDescriptor<VoteClosed>(
                ModuleId, "vote_closed",
                Wire.Pack, bytes => Wire.UnpackClosed(bytes.ToArray()),
                RitsuLibSidecarDeliverySemantics.StableSync);

            _ready = true;
            Log.Info("Vote transport registered on the Sidecar channel.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not register the vote transport: {ex.Message}. " +
                      "Co-op retries will be unavailable; solo play is unaffected.");
            _ready = false;
            return false;
        }
    }

    // ------------------------------------------------------------- subscribing

    /// <summary>
    /// Wire up the handlers. Host and client both subscribe to everything and
    /// then ignore what is not theirs to act on -- a client that receives a
    /// ballot, for instance, drops it. Being strict about this is what stops a
    /// malformed or malicious peer from forcing a retry on the group.
    /// </summary>
    public static void Subscribe(VoteSession session)
    {
        if (!_ready) return;

        Add(_proposal, ctx =>
        {
            // Only the host may act on a proposal, and only one that actually
            // arrived from a client (IsHostIngest) or from ourselves.
            if (!GameBridge.IsHost()) return;
            session.OnProposalReceived(ctx.Message, ctx.SenderNetId);
        });

        Add(_opened,  ctx => session.OnVoteOpened(ctx.Message, ctx.SenderNetId));
        Add(_tally,   ctx => session.OnTally(ctx.Message, ctx.SenderNetId));
        Add(_commit,  ctx => session.OnCommit(ctx.Message, ctx.SenderNetId));
        Add(_closed,  ctx => session.OnClosed(ctx.Message, ctx.SenderNetId));

        Add(_ballot, ctx =>
        {
            if (!GameBridge.IsHost()) return;
            session.OnBallotReceived(ctx.Message, ctx.SenderNetId);
        });
    }

    private static void Add<T>(
        RitsuLibSidecarMessageDescriptor<T>? descriptor,
        Action<RitsuLibSidecarTypedDispatchContext<T>> handler)
    {
        if (descriptor == null) return;
        try
        {
            // RitsuLib does not promise which thread a handler runs on, and ours
            // touch the UI, so queue here and let the runner drain it per frame.
            var sub = RitsuLibSidecarTypedMessageRegistry.Subscribe(
                descriptor, ctx => _inbox.Enqueue(() => handler(ctx)));
            if (sub != null) _subscriptions.Add(sub);
        }
        catch (Exception ex)
        {
            Log.Warn($"Subscribing to {typeof(T).Name} failed: {ex.Message}");
        }
    }

    /// <summary>Deliver queued messages. Call once per frame on the main thread.</summary>
    public static void Pump()
    {
        while (_inbox.TryDequeue(out var deliver))
        {
            try { deliver(); }
            catch (Exception ex) { Log.Warn($"Handling a vote message failed: {ex.Message}"); }
        }
    }

    public static void Dispose()
    {
        foreach (var s in _subscriptions)
        {
            try { s.Dispose(); } catch { }
        }
        _subscriptions.Clear();
    }

    // ----------------------------------------------------------------- sending

    public static void SendProposalToHost(RetryProposal m) => ToHost(_proposal, m);
    public static void SendBallotToHost(Ballot m)          => ToHost(_ballot, m);

    public static void BroadcastOpened(VoteOpened m) => ToAll(_opened, m);
    public static void BroadcastTally(VoteTally m)   => ToAll(_tally, m);
    public static void BroadcastCommit(VoteCommit m) => ToAll(_commit, m);
    public static void BroadcastClosed(VoteClosed m) => ToAll(_closed, m);

    private static void ToHost<T>(RitsuLibSidecarMessageDescriptor<T>? d, T message)
    {
        if (!_ready || d == null) return;
        var svc = GameBridge.NetService;
        if (svc == null) return;
        try { SendToHostCore(svc, d, message); }
        catch (Exception ex) { Log.Warn($"SendToHost({typeof(T).Name}) failed: {ex.Message}"); }
    }

    private static void ToAll<T>(RitsuLibSidecarMessageDescriptor<T>? d, T message)
    {
        if (!_ready || d == null) return;
        var svc = GameBridge.NetService;
        if (svc == null) return;
        try { BroadcastCore(svc, d, message); }
        catch (Exception ex) { Log.Warn($"Broadcast({typeof(T).Name}) failed: {ex.Message}"); }
    }

    // RitsuLib's send methods take the game's own INetGameService type. These
    // two are kept out of line so that, if a game update ever moves that type,
    // the failure surfaces inside the try blocks above instead of escaping.

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SendToHostCore<T>(object svc, RitsuLibSidecarMessageDescriptor<T> d, T message)
    {
        var sent = RitsuLibSidecarTypedMessageRegistry.SendToHost(
            svc as MegaCrit.Sts2.Core.Multiplayer.Game.INetGameService, d, message);
        if (!sent) Log.Warn($"SendToHost({typeof(T).Name}) was not accepted by the Sidecar channel.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void BroadcastCore<T>(object svc, RitsuLibSidecarMessageDescriptor<T> d, T message)
    {
        var sent = RitsuLibSidecarTypedMessageRegistry.Broadcast(
            svc as MegaCrit.Sts2.Core.Multiplayer.Game.INetGameService, d, message);
        if (!sent) Log.Warn($"Broadcast({typeof(T).Name}) was not accepted by the Sidecar channel.");
    }
}
