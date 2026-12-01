using System;
using Godot;
using HarmonyLib;
using Mulligan.Net;
using Mulligan.Ui;

namespace Mulligan;

/// <summary>
/// Brings the mod up, once, in the right order.
///
/// Ordering matters here:
///   1. Resolve the game's internals, so every later step knows what it has.
///   2. Register persistence, so an approved retry can outlive a reload.
///   3. Register the vote transport, so co-op buttons can be offered.
///   4. Patch the pause menu.
///   5. Attach the runner node, which needs the scene tree to exist.
///
/// Step 5 is the only one that can be too early, so if the tree is not up yet
/// the runner is attached on the first opportunity afterwards instead.
/// </summary>
internal static class Bootstrap
{
    private static bool _started;
    private static bool _runnerAttached;

    internal static Harmony? Harmony { get; private set; }
    internal static VoteSession? Session { get; private set; }

    public static void Start(string via)
    {
        if (_started)
        {
            TryAttachRunner();
            return;
        }
        _started = true;

        Log.Info($"Mulligan v0.1.0 starting (via {via}).");
        Log.Verbose = MulliganConfig.VerboseLogging;

        try
        {
            GameBridge.Probe();

            MulliganStore.Register();

            VoteTransport.Initialise();

            Session = new VoteSession();
            VoteTransport.Subscribe(Session);

            Harmony = new Harmony("com.mulligan.sts2");
            PauseMenuPatch.Install(Harmony, OnButtonPressed);

            Lifecycle.Subscribe();

            TryAttachRunner();
        }
        catch (Exception ex)
        {
            Log.Error($"Startup failed: {ex}");
        }
    }

    /// <summary>
    /// A pause-menu button was pressed. Everything past this point is the
    /// session's decision, not the button's.
    /// </summary>
    private static void OnButtonPressed(RetryKind kind)
    {
        var allowed = kind == RetryKind.Mulligan
            ? RetryPolicy.CanMulliganNow(out var why)
            : RetryPolicy.CanRetryNow(out why);

        if (!allowed)
        {
            Log.Info($"{kind} refused: {why}");
            Toasts.Show(Loc.T("mulligan.tip.unavailable", why));
            return;
        }

        Session?.RequestRetry(kind);
    }

    /// <summary>Attach the runner node as soon as there is a scene tree to attach it to.</summary>
    internal static void TryAttachRunner()
    {
        if (_runnerAttached) return;

        SceneTree? tree;
        try { tree = Engine.GetMainLoop() as SceneTree; }
        catch { return; }

        var root = tree?.Root;
        if (root == null) return;

        if (Session == null) return;

        try
        {
            var runner = new MulliganRunner(Session);
            // Deferred so we never mutate the tree while it is being built.
            root.CallDeferred(Node.MethodName.AddChild, runner);
            _runnerAttached = true;
            Log.Info("Runner attached.");
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not attach the runner yet: {ex.Message}");
        }
    }
}
