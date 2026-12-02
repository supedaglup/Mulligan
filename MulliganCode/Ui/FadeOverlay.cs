using System;
using Godot;

namespace Mulligan.Ui;

/// <summary>
/// The fade to black that covers the transition, with a progress display so a
/// wait does not look like a crash.
///
/// A full-screen ColorRect on a very high CanvasLayer, so it sits above the
/// game's own UI. While clear it ignores the mouse entirely, so it can live in
/// the tree permanently without ever intercepting a click.
/// </summary>
/// <remarks>
/// A plain class holding nodes, not a Node subclass: see <see cref="MulliganRunner"/>.
/// </remarks>
internal sealed class FadeOverlay
{
    private const float BarWidth = 420f;
    private const float BarHeight = 8f;
    private const float GlintWidth = 70f;

    public CanvasLayer Layer { get; }

    private readonly ColorRect _rect;
    private readonly Control _panel;
    private readonly Label _step;
    private readonly Label _hint;
    private readonly ColorRect _fill;
    private readonly ColorRect _glint;

    private double _alpha;
    private double _target;
    private double _perSecond;

    private double _progress;
    private double _shownProgress;
    private double _clock;

    public bool IsOpaque => _alpha >= 0.999;
    public bool IsClear  => _alpha <= 0.001;

    public FadeOverlay()
    {
        Layer = new CanvasLayer
        {
            Name = "MulliganFade",
            // Well above the game's HUD; the pause menu itself is far below this.
            Layer = 512,
            // Keep covering the screen while the game is paused.
            ProcessMode = Node.ProcessModeEnum.Always,
            Visible = false,
        };

        _rect = new ColorRect
        {
            Color = new Color(0, 0, 0, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        Layer.AddChild(_rect);

        _panel = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _rect.AddChild(_panel);

        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 16);
        _panel.AddChild(column);

        _step = MakeLabel(28, new Color(1f, 0.965f, 0.886f));
        column.AddChild(_step);

        var track = new ColorRect
        {
            Color = new Color(1, 1, 1, 0.14f),
            CustomMinimumSize = new Vector2(BarWidth, BarHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            ClipContents = true,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        column.AddChild(track);

        _fill = new ColorRect
        {
            Color = new Color(0.937f, 0.784f, 0.318f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        track.AddChild(_fill);

        // Sweeps along the bar the whole time, so even a step that has to wait
        // on another player visibly has a pulse.
        _glint = new ColorRect
        {
            Color = new Color(1, 1, 1, 0.35f),
            Size = new Vector2(GlintWidth, BarHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        track.AddChild(_glint);

        _hint = MakeLabel(18, new Color(1, 1, 1, 0.6f));
        column.AddChild(_hint);
    }

    private static Label MakeLabel(int size, Color colour)
    {
        var label = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }

    /// <summary>What is happening, how far along it is (0..1), and a smaller second line.</summary>
    public void Report(string step, double progress, string hint)
    {
        if (_step.Text != step) _step.Text = step;
        if (_hint.Text != hint) _hint.Text = hint;
        // A bar that runs backwards reads as something going wrong.
        _progress = Math.Max(_progress, Math.Clamp(progress, 0, 1));
    }

    public void FadeOut(double seconds)
    {
        _progress = 0;
        _shownProgress = 0;
        Report(string.Empty, 0, string.Empty);
        To(1.0, seconds);
    }

    public void FadeIn(double seconds) => To(0.0, seconds);

    private void To(double target, double seconds)
    {
        _target = Math.Clamp(target, 0, 1);
        _perSecond = seconds <= 0.001 ? 1000.0 : 1.0 / seconds;
        Layer.Visible = true;
        // While going dark, swallow clicks so nothing underneath can be pressed.
        _rect.MouseFilter = _target > 0 ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
    }

    public void Tick(double delta)
    {
        if (!Layer.Visible) return;

        TickBar(delta);

        if (Math.Abs(_alpha - _target) < 0.0005)
        {
            if (_alpha != _target)
            {
                _alpha = _target;
                Paint();
            }
            // Drop out of the way entirely once fully clear.
            if (IsClear) Layer.Visible = false;
            return;
        }

        var step = _perSecond * delta;
        _alpha = _alpha < _target
            ? Math.Min(_target, _alpha + step)
            : Math.Max(_target, _alpha - step);

        Paint();
    }

    private void TickBar(double delta)
    {
        _clock += delta;
        _shownProgress += (_progress - _shownProgress) * Math.Min(1.0, delta * 5.0);
        _fill.Size = new Vector2((float)(BarWidth * _shownProgress), BarHeight);

        var sweep = _clock * 260.0 % (BarWidth + GlintWidth);
        _glint.Position = new Vector2((float)(sweep - GlintWidth), 0);
    }

    private void Paint()
    {
        _rect.Color = new Color(0, 0, 0, (float)_alpha);
        _panel.Modulate = new Color(1, 1, 1, (float)_alpha);
    }

    /// <summary>Clear instantly, e.g. if a run ends mid-transition.</summary>
    public void Reset()
    {
        _alpha = 0;
        _target = 0;
        Paint();
        _rect.MouseFilter = Control.MouseFilterEnum.Ignore;
        Layer.Visible = false;
    }
}
