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
/// <remarks>
/// A plain class holding nodes, not a Node subclass: see <see cref="MulliganRunner"/>.
/// </remarks>
internal sealed class FadeOverlay
{
    public CanvasLayer Layer { get; }

    private readonly ColorRect _rect;
    private double _alpha;
    private double _target;
    private double _perSecond;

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
    }

    public void FadeOut(double seconds) => To(1.0, seconds);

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
        if (Math.Abs(_alpha - _target) < 0.0005)
        {
            if (_alpha != _target)
            {
                _alpha = _target;
                Paint();
            }
            // Drop out of the way entirely once fully clear.
            if (IsClear && Layer.Visible) Layer.Visible = false;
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
        _rect.Color = new Color(0, 0, 0, (float)_alpha);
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
