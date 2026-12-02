using System;
using Godot;
using Mulligan.Net;

namespace Mulligan.Ui;

/// <summary>
/// The co-op consent prompt.
///
/// Built in code rather than from a scene file, because the mod ships no .pck.
/// Deliberately plain: it has to be legible on top of a combat screen and
/// readable in the half-second a player gives it, so it says who asked, which
/// kind of retry, and how long is left, and nothing else.
///
/// It is NOT shown to the player who pressed the button -- pressing it is
/// consent, and asking someone to confirm their own click is noise.
/// </summary>
/// <remarks>
/// A plain class holding nodes, not a Node subclass: see <see cref="MulliganRunner"/>.
/// </remarks>
internal sealed class VotePrompt
{
    public CanvasLayer Layer { get; }

    private readonly PanelContainer _panel;
    private readonly Label _title;
    private readonly Label _body;
    private readonly Label _status;
    private readonly Button _accept;
    private readonly Button _decline;

    private VoteSession? _session;
    private bool _open;

    public VotePrompt()
    {
        Layer = new CanvasLayer
        {
            Name = "MulliganVotePrompt",
            Layer = 500,                                    // above the HUD, below the fade
            ProcessMode = Node.ProcessModeEnum.Always,      // the pause menu pauses the tree
            Visible = false,
        };

        var centre = new CenterContainer();
        centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        Layer.AddChild(centre);

        _panel = new PanelContainer { CustomMinimumSize = new Vector2(460, 0) };
        centre.AddChild(_panel);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 24);
        margin.AddThemeConstantOverride("margin_right", 24);
        margin.AddThemeConstantOverride("margin_top", 20);
        margin.AddThemeConstantOverride("margin_bottom", 20);
        _panel.AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        margin.AddChild(column);

        _title = new Label
        {
            Text = Loc.T("mulligan.vote.title"),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _title.AddThemeFontSizeOverride("font_size", 24);
        column.AddChild(_title);

        _body = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        column.AddChild(_body);

        _status = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = new Color(1, 1, 1, 0.7f),
        };
        column.AddChild(_status);

        var buttons = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        buttons.AddThemeConstantOverride("separation", 16);
        column.AddChild(buttons);

        _accept = new Button { Text = Loc.T("mulligan.vote.accept"), CustomMinimumSize = new Vector2(140, 40) };
        _decline = new Button { Text = Loc.T("mulligan.vote.decline"), CustomMinimumSize = new Vector2(140, 40) };
        buttons.AddChild(_accept);
        buttons.AddChild(_decline);

        _accept.Pressed += () => Answer(true);
        _decline.Pressed += () => Answer(false);
    }

    public void Bind(VoteSession session)
    {
        _session = session;
        session.VoteOpenedLocally += OnOpened;
        session.TallyChanged      += OnTally;
        session.VoteFailed        += OnFailed;
        session.RetryApproved     += (_, _, _) => Close();
    }

    private void OnOpened(RetryKind kind, ulong proposer)
    {
        // The proposer already consented by pressing the button.
        if (proposer == GameBridge.LocalNetId())
        {
            Toasts.Show(Loc.T("mulligan.vote.proposed"));
            return;
        }

        var who = NameFor(proposer);
        _body.Text = kind == RetryKind.Mulligan
            ? Loc.T("mulligan.vote.mulligan", who)
            : Loc.T("mulligan.vote.savescum", who);

        _status.Text = string.Empty;
        _accept.Disabled = false;
        _decline.Disabled = false;

        _open = true;
        Layer.Visible = true;
        _accept.GrabFocus();                  // so a controller can answer
    }

    private void OnTally(int accepted, int total)
    {
        if (!_open) return;
        _status.Text = Loc.T("mulligan.vote.waiting", accepted, total);
    }

    private void OnFailed(VoteOutcome outcome, ulong by)
    {
        Close();

        Toasts.Show(outcome switch
        {
            VoteOutcome.Declined => by != 0
                ? Loc.T("mulligan.vote.declinedby", NameFor(by))
                : Loc.T("mulligan.vote.declined"),
            VoteOutcome.TimedOut => Loc.T("mulligan.vote.timedout"),
            _                    => Loc.T("mulligan.vote.aborted"),
        });
    }

    private void Answer(bool accept)
    {
        _accept.Disabled = true;
        _decline.Disabled = true;
        _session?.SubmitLocalBallot(accept);

        // Keep the panel up showing the tally until the host resolves it, so a
        // player who agreed can see they are waiting on someone else.
        if (!accept) Close();
    }

    private void Close()
    {
        _open = false;
        Layer.Visible = false;
    }

    public void Tick()
    {
        if (!_open || _session == null) return;

        var left = _session.SecondsRemaining;
        if (left <= 0) return;

        var countdown = Loc.T("mulligan.vote.countdown", Math.Ceiling(left));
        _title.Text = $"{Loc.T("mulligan.vote.title")}  {countdown}";
    }

    /// <summary>
    /// A readable name for a peer. Steam display names are not exposed through
    /// the documented APIs, so this shows a short form of the net id rather than
    /// inventing a lookup that might break. If you later find a reliable way to
    /// read lobby member names, this is the one place to change.
    /// </summary>
    private static string NameFor(ulong netId)
    {
        if (netId == GameBridge.LocalNetId()) return Loc.T("mulligan.you");

        var text = netId.ToString();
        var tail = text.Length <= 4 ? text : text[^4..];
        return Loc.T("mulligan.player", tail);
    }
}
