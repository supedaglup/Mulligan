using System;
using Godot;

namespace Mulligan.Ui;

/// <summary>
/// The fade to black that covers the transition.
///
/// A full-screen ColorRect on a very high CanvasLayer, so it sits above the
/// game's own UI. While clear it ignores the mouse entirely, so it can live in
/// the tree permanently without ever intercepting a click.
/// </summary>
internal sealed partial class FadeOverlay : CanvasLayer
{
    private ColorRect _rect = null!;
    private double _alpha;
    private double _target;
    private double _perSecond;

    public bool IsOpaque => _alpha >= 0.999;
    public bool IsClear  => _alpha <= 0.001;

    public override void _Ready()
    {
        // Well above the game's HUD; the pause menu itself is far below this.
        Layer = 512;
        // Keep covering the screen while the game is paused.
        ProcessMode = ProcessModeEnum.Always;

        _rect = new ColorRect
        {
            Color = new Color(0, 0, 0, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rect);

        Visible = false;
    }

    public void FadeOut(double seconds) => To(1.0, seconds);

    public void FadeIn(double seconds) => To(0.0, seconds);

    private void To(double target, double seconds)
    {
        _target = Math.Clamp(target, 0, 1);
        _perSecond = seconds <= 0.001 ? 1000.0 : 1.0 / seconds;
        Visible = true;
    }

    public override void _Process(double delta)
    {
        if (Math.Abs(_alpha - _target) < 0.0005)
        {
            if (_alpha != _target)
            {
                _alpha = _target;
                Paint();
            }
            // Drop out of the way entirely once fully clear.
            if (IsClear && Visible) Visible = false;
            return;
        }

        var step = _perSecond * delta;
        _alpha = _alpha < _target
            ? Math.Min(_target, _alpha + step)
            : Math.Max(_target, _alpha - step);

        Paint();
    }

    private void Paint()
    {
        if (_rect != null) _rect.Color = new Color(0, 0, 0, (float)_alpha);
    }

    /// <summary>Clear instantly, e.g. if a run ends mid-transition.</summary>
    public void Reset()
    {
        _alpha = 0;
        _target = 0;
        Paint();
        Visible = false;
    }
}
