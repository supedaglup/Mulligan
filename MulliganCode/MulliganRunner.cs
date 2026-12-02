using System;
using Godot;
using Mulligan.Net;
using Mulligan.Ui;

namespace Mulligan;

/// <summary>
/// Owns the fade and the prompt, and drives the two things that need a clock:
/// the vote's countdown and the retry's phase machine.
///
/// NOT A NODE, ON PURPOSE
/// Godot only calls a C# override such as _Ready or _Process if code generated
/// by the Godot SDK declares it. We deliberately build without that SDK, so a
/// Node subclass here would compile and then silently never run. Instead this
/// holds stock Godot nodes and ticks off SceneTree.ProcessFrame, a plain signal
/// which also keeps firing while the pause menu has the tree paused.
/// </summary>
internal sealed class MulliganRunner
{
    internal static MulliganRunner? Current { get; private set; }

    /// <summary>A retry is being carried out right now.</summary>
    internal bool Retrying => _coordinator.Busy;

    private readonly VoteSession _session;
    private readonly FadeOverlay _fade = new();
    private readonly VotePrompt _prompt = new();
    private readonly RetryCoordinator _coordinator;

    private ulong _lastUsec;
    private bool _tickFailed;

    public MulliganRunner(VoteSession session)
    {
        _session = session;
        _coordinator = new RetryCoordinator(_fade);
        _prompt.Bind(session);
        _session.RetryApproved += _coordinator.Begin;
    }

    /// <summary>Put our nodes in the tree and start the clock.</summary>
    public void Attach(SceneTree tree)
    {
        Current = this;

        var holder = new Node { Name = "MulliganRunner", ProcessMode = Node.ProcessModeEnum.Always };
        holder.AddChild(_fade.Layer);
        holder.AddChild(_prompt.Layer);

        // Deferred so we never mutate the tree while it is being built.
        tree.Root.CallDeferred(Node.MethodName.AddChild, holder);

        _lastUsec = Time.GetTicksUsec();
        tree.ProcessFrame += OnFrame;
    }

    private void OnFrame()
    {
        var now = Time.GetTicksUsec();
        // Cap the step: one long loading frame must not eat a phase's deadline.
        var delta = Math.Min((now - _lastUsec) / 1_000_000.0, 0.25);
        _lastUsec = now;

        try
        {
            VoteTransport.Pump();
            _session.Tick(delta);
            _fade.Tick(delta);
            _prompt.Tick();
            _coordinator.Tick(delta);
        }
        catch (Exception ex)
        {
            // Runs every frame, so report once and never leave the screen black.
            if (!_tickFailed) Log.Error($"Frame update failed: {ex}");
            _tickFailed = true;
            _coordinator.Abort();
        }
    }

    /// <summary>Clear any transition in flight, e.g. when a run ends.</summary>
    internal void AbortTransition()
    {
        _session.Abort();
        _coordinator.Abort();
    }
}
