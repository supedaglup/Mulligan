using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using Mulligan.Net;

namespace Mulligan.Ui;

/// <summary>
/// Adds the two buttons to the pause menu.
///
/// APPROACH
/// The buttons are clones of a button the menu already has, so they inherit the
/// game's font, size, theme and hover behaviour without the mod shipping any
/// styling of its own. That is what keeps this non-intrusive: nothing about the
/// menu's appearance is overridden, and a theme change in a game update carries
/// over to our buttons for free.
///
/// Controller focus is relinked across the whole column afterwards. Without
/// that, inserting a node into the middle of a menu leaves gamepad navigation
/// jumping over the new entries or dead-ending on them.
///
/// INSTALLATION
/// Patched manually rather than through Harmony's PatchAll, so that a renamed
/// game method produces a warning in the log and a mod that still works solo,
/// instead of an exception during startup that takes the whole mod down.
/// </summary>
internal static class PauseMenuPatch
{
    private static Action<RetryKind>? _onPressed;
    private static bool _installed;

    /// <summary>Names we have seen used for the pause menu's own Save and Quit entry.</summary>
    private static readonly string[] SaveAndQuitHints =
    {
        "SaveAndQuit", "SaveQuit", "QuitButton", "ExitButton", "AbandonButton",
    };

    public static bool Install(Harmony harmony, Action<RetryKind> onPressed)
    {
        if (_installed) return true;
        _onPressed = onPressed;

        // VERIFY: the pause menu class. ILSpy: search sts2.dll for "PauseMenu".
        var pauseMenuType = Reflect.FindType("PauseMenu", "Sts2.UI.PauseMenu", "PauseScreen");
        if (pauseMenuType == null)
        {
            Log.Error("Could not find the PauseMenu type; the buttons cannot be added. " +
                      "Search sts2.dll in ILSpy for the pause menu class and add its name to PauseMenuPatch.");
            return false;
        }

        // Patch whichever lifecycle hook exists. _Ready fires once when the menu
        // is built; a show/open method fires each time it appears. We prefer the
        // latter where available so the buttons can re-evaluate availability,
        // and fall back to _Ready otherwise.
        var target =
            Reflect.FindMethod(pauseMenuType, 0, "Open", "Show", "OnOpen", "Display")
            ?? Reflect.FindMethod(pauseMenuType, 0, "_Ready");

        if (target == null)
        {
            Log.Error($"Found {pauseMenuType.Name} but no _Ready/Open method to patch.");
            return false;
        }

        try
        {
            var postfix = typeof(PauseMenuPatch).GetMethod(
                nameof(AfterMenuShown), BindingFlags.Static | BindingFlags.NonPublic);

            harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            _installed = true;
            Log.Info($"Pause menu buttons attached via {pauseMenuType.Name}.{target.Name}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Patching {pauseMenuType.Name}.{target.Name} failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Harmony postfix. __instance is the pause menu.</summary>
    private static void AfterMenuShown(object __instance)
    {
        try
        {
            if (__instance is not Node menu) return;
            Decorate(menu);
        }
        catch (Exception ex)
        {
            // Never let a UI problem break the player's ability to pause.
            Log.Warn($"Decorating the pause menu failed: {ex.Message}");
        }
    }

    private static void Decorate(Node menu)
    {
        var container = FindButtonContainer(menu);

        if (container == null)
        {
            Log.Warn("No button container found in the pause menu; buttons not added.");
            return;
        }

        // Already present: just refresh whether they are usable right now.
        // The probe must be container-relative -- our buttons are children of
        // the container, not of the menu root, so searching from the root would
        // always miss and we would append another pair on every menu open.
        var alreadyThere = container.GetNodeOrNull<Button>("MulliganSaveScum") != null
                        || container.GetNodeOrNull<Button>("MulliganMulligan") != null;

        if (alreadyThere)
        {
            RefreshAvailability(container);
            return;
        }

        var template = PickTemplate(container);
        if (template == null)
        {
            Log.Warn("No template button to clone in the pause menu.");
            return;
        }

        var insertAt = PreferredIndex(container);

        if (MulliganConfig.EnableSaveScum)
        {
            var b = Clone(template, "MulliganSaveScum",
                Loc.T("mulligan.button.savescum"),
                Loc.T("mulligan.tip.savescum"),
                () => _onPressed?.Invoke(RetryKind.SaveScum));
            container.AddChild(b);
            container.MoveChild(b, insertAt++);
        }

        if (MulliganConfig.EnableMulligan)
        {
            var b = Clone(template, "MulliganMulligan",
                Loc.T("mulligan.button.mulligan"),
                Loc.T("mulligan.tip.mulligan"),
                () => _onPressed?.Invoke(RetryKind.Mulligan));
            container.AddChild(b);
            container.MoveChild(b, insertAt++);
        }

        RelinkFocus(container);
        RefreshAvailability(container);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// The container holding the menu's buttons: whichever box container has the
    /// most direct Button children.
    /// </summary>
    private static Container? FindButtonContainer(Node root)
    {
        Container? best = null;
        var bestCount = 0;

        foreach (var node in Walk(root))
        {
            if (node is not Container c) continue;
            if (c is not BoxContainer && c is not GridContainer) continue;

            var count = c.GetChildren().OfType<Button>().Count();
            if (count > bestCount)
            {
                bestCount = count;
                best = c;
            }
        }

        return bestCount >= 1 ? best : null;
    }

    private static IEnumerable<Node> Walk(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            yield return child;
            foreach (var deeper in Walk(child)) yield return deeper;
        }
    }

    private static Button? PickTemplate(Container container) =>
        container.GetChildren().OfType<Button>().FirstOrDefault(b => !b.Name.ToString().StartsWith("Mulligan"));

    /// <summary>
    /// Put our buttons just above Save and Quit when we can identify it, which
    /// groups all the "leave this encounter" actions together. Otherwise append.
    /// </summary>
    private static int PreferredIndex(Container container)
    {
        var children = container.GetChildren().ToList();

        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is not Button b) continue;

            var name = b.Name.ToString();
            var text = b.Text ?? string.Empty;

            if (SaveAndQuitHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase)) ||
                text.Contains("Save", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("Quit", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return children.Count;
    }

    private static Button Clone(Button template, string name, string text, string tooltip, Action onPressed)
    {
        // Duplicate carries the theme, font, min size and stylebox overrides,
        // which is the whole reason for cloning rather than building a button.
        //
        // Node.Duplicate's default flags INCLUDE Signals, which would copy the
        // template's own Pressed handler onto our button -- clicking "Mulligan"
        // would also trigger whatever the cloned button did. Passing Scripts
        // only avoids that at the source instead of disconnecting afterwards.
        var button = (Button)template.Duplicate((int)Node.DuplicateFlags.Scripts);
        button.Name = name;
        button.Text = text;
        button.TooltipText = tooltip;
        button.Visible = true;
        button.Disabled = false;
        button.Pressed += onPressed;
        return button;
    }

    /// <summary>
    /// Rebuild top/bottom focus neighbours down the column so a controller walks
    /// the menu in visual order, including the entries we inserted.
    /// </summary>
    private static void RelinkFocus(Container container)
    {
        var buttons = container.GetChildren()
                               .OfType<Button>()
                               .Where(b => b.Visible)
                               .ToList();

        if (buttons.Count < 2) return;

        for (var i = 0; i < buttons.Count; i++)
        {
            var above = buttons[(i - 1 + buttons.Count) % buttons.Count];
            var below = buttons[(i + 1) % buttons.Count];

            try
            {
                buttons[i].FocusNeighborTop = above.GetPath();
                buttons[i].FocusNeighborBottom = below.GetPath();
                buttons[i].FocusPrevious = above.GetPath();
                buttons[i].FocusNext = below.GetPath();
            }
            catch (Exception ex)
            {
                Log.Debug($"focus relink failed on {buttons[i].Name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Grey out a button the player cannot use right now, and say why in the
    /// tooltip. Showing a disabled button with a reason is friendlier than
    /// hiding it and leaving them wondering whether the mod loaded.
    /// </summary>
    private static void RefreshAvailability(Container container)
    {
        var saveScum = container.GetNodeOrNull<Button>("MulliganSaveScum");
        var mulligan = container.GetNodeOrNull<Button>("MulliganMulligan");

        if (saveScum != null)
        {
            var ok = RetryPolicy.CanRetryNow(out var why);
            saveScum.Disabled = !ok;
            saveScum.TooltipText = ok
                ? Loc.T("mulligan.tip.savescum")
                : Loc.T("mulligan.tip.unavailable", why);
        }

        if (mulligan != null)
        {
            var ok = RetryPolicy.CanMulliganNow(out var why);
            mulligan.Disabled = !ok;

            if (!ok)
            {
                mulligan.TooltipText = Loc.T("mulligan.tip.unavailable", why);
            }
            else
            {
                var attempts = MulliganStore.AttemptsFor(GameBridge.CurrentRoomKey());
                mulligan.TooltipText = attempts > 0
                    ? $"{Loc.T("mulligan.tip.mulligan")} {Loc.T("mulligan.attempt", attempts + 1)}"
                    : Loc.T("mulligan.tip.mulligan");
            }
        }
    }
}
