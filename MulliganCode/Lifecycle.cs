using System;
using System.Collections.Generic;
using Mulligan.Net;

// VERIFY: RitsuLib's lifecycle contracts live in the STS2RitsuLib namespace.
using STS2RitsuLib;

namespace Mulligan;

/// <summary>
/// Where the re-roll is actually applied.
///
/// TIMING
/// A Mulligan's stream advance has to land after the game has restored each
/// stream's saved position and before anything consumes a roll -- before the
/// opening hand is dealt. RunLoadedEvent is that moment: it fires when a run is
/// loaded from a save and continued, which is exactly the path a retry takes.
///
/// CombatStartingEvent is subscribed as a safety net, not a second application.
/// MulliganStore.TryClaim is single-shot: it hands the pending retry to the
/// first caller and clears it, so whichever event fires first applies the
/// re-roll and the other finds nothing to do. That matters -- applying the
/// advance twice would double every offset and desync a co-op lobby, since
/// peers might not fire the two events in the same order.
/// </summary>
internal static class Lifecycle
{
    private static readonly List<IDisposable> _subscriptions = new();
    private static bool _subscribed;

    public static void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;

        Try(() => RitsuLibFramework.SubscribeLifecycle<RunLoadedEvent>(_ =>
        {
            Bootstrap.TryAttachRunner();
            ApplyPendingRetry("run loaded");
        }), nameof(RunLoadedEvent));

        Try(() => RitsuLibFramework.SubscribeLifecycle<CombatStartingEvent>(_ =>
        {
            ApplyPendingRetry("combat starting");
        }), nameof(CombatStartingEvent));

        Try(() => RitsuLibFramework.SubscribeLifecycle<RunStartedEvent>(_ =>
        {
            Bootstrap.TryAttachRunner();
            // A brand new run cannot have a retry owing to it.
            MulliganStore.ClearPending();
        }), nameof(RunStartedEvent));

        Try(() => RitsuLibFramework.SubscribeLifecycle<RunEndedEvent>(_ =>
        {
            MulliganStore.ClearPending();
            MulliganRunner.Current?.AbortTransition();
        }), nameof(RunEndedEvent));

        Log.Info($"Lifecycle hooks registered ({_subscriptions.Count} active).");
    }

    /// <summary>
    /// Claim and apply a pending retry, if the one on record belongs to the room
    /// we have actually loaded into.
    /// </summary>
    private static void ApplyPendingRetry(string trigger)
    {
        if (!MulliganStore.HasPending) return;

        var roomKey = GameBridge.CurrentRoomKey();

        if (!MulliganStore.TryClaim(roomKey, out var kind, out var salt))
            return;

        Log.Info($"Applying pending {kind} at '{trigger}' for room {roomKey}.");

        if (kind == RetryKind.SaveScum)
        {
            // Nothing to do, and that is the point: a Save Scum must replay the
            // encounter untouched.
            return;
        }

        var advanced = ReseedService.Apply(salt);

        if (advanced == 0)
        {
            Ui.Toasts.Show(Ui.Loc.T("mulligan.failed", "the randomness could not be re-rolled"));
        }
    }

    private static void Try(Func<IDisposable?> subscribe, string what)
    {
        try
        {
            var sub = subscribe();
            if (sub != null) _subscriptions.Add(sub);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not subscribe to {what}: {ex.Message}. " +
                     "If this is the run-loaded hook, Mulligan will still retry but will not re-roll.");
        }
    }

    public static void Dispose()
    {
        foreach (var s in _subscriptions)
        {
            try { s.Dispose(); } catch { }
        }
        _subscriptions.Clear();
        _subscribed = false;
    }
}
