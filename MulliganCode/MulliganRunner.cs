using Godot;
using Mulligan.Net;
using Mulligan.Ui;

namespace Mulligan;

/// <summary>
/// The one node Mulligan adds to the scene tree.
///
/// It owns the fade and the prompt, and drives the two things that need a clock:
/// the vote's countdown and the retry's phase machine. ProcessModeEnum.Always
/// is essential -- the pause menu pauses the tree, and a vote proposed from the
/// pause menu has to keep counting down while it is open.
/// </summary>
internal sealed partial class MulliganRunner : Node
{
    internal static MulliganRunner? Current { get; private set; }

    private readonly VoteSession _session;

    private FadeOverlay _fade = null!;
    private VotePrompt _prompt = null!;
    private RetryCoordinator _coordinator = null!;

    public MulliganRunner(VoteSession session)
    {
        _session = session;
        Name = "MulliganRunner";
    }

    public override void _Ready()
    {
        Current = this;
        ProcessMode = ProcessModeEnum.Always;

        _fade = new FadeOverlay { Name = "MulliganFade" };
        AddChild(_fade);

        _prompt = new VotePrompt { Name = "MulliganVotePrompt" };
        AddChild(_prompt);
        _prompt.Bind(_session);

        _coordinator = new RetryCoordinator(_fade);

        _session.RetryApproved += (kind, salt, hostNetId) =>
            _coordinator.Begin(kind, salt, hostNetId);

        Log.Info("Runner ready.");
    }

    public override void _Process(double delta)
    {
        _session.Tick(delta);
        _coordinator.Tick(delta);
    }

    /// <summary>Clear any transition in flight, e.g. when a run ends.</summary>
    internal void AbortTransition()
    {
        _session.Abort();
        _fade.Reset();
    }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
    }
}
