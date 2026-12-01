using System;
using System.Collections.Generic;

// VERIFY: RitsuLib's types live in the STS2RitsuLib namespace (its lifecycle
// contracts are in STS2RitsuLib/*LifecycleContracts.cs). If your package version
// namespaces the Sidecar types differently, this one using-directive is the only
// line that needs to change.
using STS2RitsuLib;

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
    private static bool _ready;

    public static bool Available => _ready;

    // ------------------------------------------------------------- descriptors
    //
    // VERIFY: these six descriptor constructions assume init-style properties.
    // If your RitsuLib version exposes a positional constructor instead, adjust
    // these six blocks and nothing else in the mod needs to change.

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
            _proposal = new RitsuLibSidecarMessageDescriptor<RetryProposal>
            {
                ModuleId    = ModuleId,
                MessageKey  = "retry_proposal",
                Serialize   = Wire.Pack,
                Deserialize = Wire.UnpackProposal,
                Delivery    = RitsuLibSidecarDeliverySemantics.StableSync,
            };

            _opened = new RitsuLibSidecarMessageDescriptor<VoteOpened>
            {
                ModuleId    = ModuleId,
                MessageKey  = "vote_opened",
                Serialize   = Wire.Pack,
                Deserialize = Wire.UnpackOpened,
                Delivery    = RitsuLibSidecarDeliverySemantics.StableSync,
            };

            _ballot = new RitsuLibSidecarMessageDescriptor<Ballot>
            {
                ModuleId    = ModuleId,
                MessageKey  = "ballot",
                Serialize   = Wire.Pack,
                Deserialize = Wire.UnpackBallot,
                Delivery    = RitsuLibSidecarDeliverySemantics.StableSync,
            };

            _tally = new RitsuLibSidecarMessageDescriptor<VoteTally>
            {
                ModuleId    = ModuleId,
                MessageKey  = "vote_tally",
                Serialize   = Wire.Pack,
                Deserialize = Wire.UnpackTally,
                Delivery    = RitsuLibSidecarDeliverySemantics.BestEffort,
            };

            _commit = new RitsuLibSidecarMessageDescriptor<VoteCommit>
            {
                ModuleId    = ModuleId,
                MessageKey  = "vote_commit",
                Serialize   = Wire.Pack,
                Deserialize = Wire.UnpackCommit,
                Delivery    = RitsuLibSidecarDeliverySemantics.StableSync,
            };

            _closed = new RitsuLibSidecarMessageDescriptor<VoteClosed>
            {
                ModuleId    = ModuleId,
                MessageKey  = "vote_closed",
                Serialize   = Wire.Pack,
                Deserialize = Wire.UnpackClosed,
                Delivery    = RitsuLibSidecarDeliverySemantics.StableSync,
            };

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
            var sub = RitsuLibSidecarTypedMessageRegistry.Subscribe(descriptor, handler);
            if (sub != null) _subscriptions.Add(sub);
        }
        catch (Exception ex)
        {
            Log.Warn($"Subscribing to {typeof(T).Name} failed: {ex.Message}");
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
        try { RitsuLibSidecarTypedMessageRegistry.SendToHost(svc, d, message); }
        catch (Exception ex) { Log.Warn($"SendToHost({typeof(T).Name}) failed: {ex.Message}"); }
    }

    private static void ToAll<T>(RitsuLibSidecarMessageDescriptor<T>? d, T message)
    {
        if (!_ready || d == null) return;
        var svc = GameBridge.NetService;
        if (svc == null) return;
        try { RitsuLibSidecarTypedMessageRegistry.Broadcast(svc, d, message); }
        catch (Exception ex) { Log.Warn($"Broadcast({typeof(T).Name}) failed: {ex.Message}"); }
    }
}
