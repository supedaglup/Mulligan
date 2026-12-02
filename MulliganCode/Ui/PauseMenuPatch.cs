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
        "SaveAndQuit", "SaveQuit", "QuitButton", "ExitButton", "AbandonButton", "Disconnect",
    };

    public static bool Install(Harmony harmony, Action<RetryKind> onPressed)
    {
        if (_installed) return true;
        _onPressed = onPressed;

        // Confirmed v0.114.0: NPauseMenu.
        var pauseMenuType = Reflect.FindType(
            "MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu", "NPauseMenu",
            "PauseMenu", "Sts2.UI.PauseMenu", "PauseScreen");
        if (pauseMenuType == null)
        {
            Log.Error("Could not find the PauseMenu type; the buttons cannot be added. " +
                      "Search sts2.dll in ILSpy for the pause menu class and add its name to PauseMenuPatch.");
            return false;
        }

        // Prefer a hook that fires each time the menu appears, so the buttons can
        // re-evaluate availability, and fall back to _Ready. Confirmed v0.114.0:
        // OnSubmenuOpened. Only methods the menu declares itself are eligible:
        // Show() for instance is inherited from Godot's CanvasItem, and patching
        // it would hook every control in the game.
        var target =
            DeclaredHook(pauseMenuType, "OnSubmenuOpened", "Open", "Show", "OnOpen", "Display")
            ?? DeclaredHook(pauseMenuType, "_Ready");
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

    private static MethodInfo? DeclaredHook(Type type, params string[] names) =>
        names.Select(n => Reflect.FindMethod(type, 0, n))
             .FirstOrDefault(m => m != null && m.DeclaringType == type);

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
        // Confirmed v0.114.0: %ButtonContainer. The search covers other versions.
        var container = menu.GetNodeOrNull<Control>("%ButtonContainer") ?? FindButtonContainer(menu);

        if (container == null)
        {
            Log.Warn("No button container found in the pause menu; buttons not added.");
            return;
        }

        // The probe must be container-relative -- our buttons are children of
        // the container, not of the menu root, so searching from the root would
        // always miss and we would append another pair on every menu open.
        var alreadyThere = container.GetNodeOrNull<Control>(SaveScumName) != null
                        || container.GetNodeOrNull<Control>(MulliganName) != null;

        if (!alreadyThere)
        {
            var template = PickTemplate(container);
            if (template == null)
            {
                Log.Warn("No template button to clone in the pause menu.");
                return;
            }

            var insertAt = PreferredIndex(container);

            if (MulliganConfig.EnableSaveScum)
                Insert(container, template, SaveScumName, insertAt++,
                    Loc.T("mulligan.button.savescum"), () => _onPressed?.Invoke(RetryKind.SaveScum));

            if (MulliganConfig.EnableMulligan)
                Insert(container, template, MulliganName, insertAt,
                    Loc.T("mulligan.button.mulligan"), () => _onPressed?.Invoke(RetryKind.Mulligan));

            Log.Info("Pause menu buttons added.");
        }

        RefreshAvailability(container);
        RelinkFocus(container);
    }

    // ------------------------------------------------------------------ helpers

    private const string SaveScumName = "MulliganSaveScum";
    private const string MulliganName = "MulliganMulligan";
    private const string ReleasedSignal = "Released";

    /// <summary>
    /// The game's own buttons are Controls with a Released signal, not Godot
    /// Buttons (NClickableControl on v0.114.0). Both kinds are accepted.
    /// </summary>
    private static bool IsMenuButton(Node node) =>
        node is Button || node is Control && node.HasSignal(ReleasedSignal);

    private static List<Control> MenuButtons(Node container) =>
        container.GetChildren().Where(IsMenuButton).OfType<Control>().ToList();

    /// <summary>The box or grid with the most direct menu-button children.</summary>
    private static Container? FindButtonContainer(Node root) =>
        Walk(root).OfType<Container>()
                  .Where(c => c is BoxContainer or GridContainer)
                  .Select(c => (Box: c, Count: MenuButtons(c).Count))
                  .Where(x => x.Count > 0)
                  .OrderByDescending(x => x.Count)
                  .Select(x => x.Box)
                  .FirstOrDefault();

    private static IEnumerable<Node> Walk(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            yield return child;
            foreach (var deeper in Walk(child)) yield return deeper;
        }
    }

    /// <summary>
    /// Settings by preference: it is always visible and enabled, and a clone
    /// inherits its template's greyed-out look and focus mode.
    /// </summary>
    private static Control? PickTemplate(Control container)
    {
        var buttons = MenuButtons(container)
            .Where(b => !b.Name.ToString().StartsWith("Mulligan", StringComparison.Ordinal)).ToList();

        return buttons.FirstOrDefault(b => b.Name.ToString() == "Settings")
            ?? buttons.FirstOrDefault(b => b.Visible)
            ?? buttons.FirstOrDefault();
    }

    /// <summary>
    /// Put our buttons just above Save and Quit when we can identify it, which
    /// groups all the "leave this encounter" actions together. Otherwise append.
    /// </summary>
    private static int PreferredIndex(Control container)
    {
        var children = container.GetChildren().ToList();

        for (var i = 0; i < children.Count; i++)
        {
            if (!IsMenuButton(children[i])) continue;

            var name = children[i].Name.ToString();
            var text = (children[i] as Button)?.Text ?? string.Empty;

            if (SaveAndQuitHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase)) ||
                text.Contains("Save", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("Quit", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return children.Count;
    }

    private static void Insert(
        Control container, Control template, string name, int index, string text, Action onPressed)
    {
        // Node.Duplicate's default flags INCLUDE Signals, which would copy the
        // template's own handler onto our button -- clicking "Mulligan" would
        // also open Settings. Scripts only avoids that at the source.
        var button = (Control)template.Duplicate((int)Node.DuplicateFlags.Scripts);
        button.Name = name;
        button.Visible = true;
        button.Modulate = Colors.White;

        // The hover glow is drawn with the image's material. A duplicate shares
        // it, so without its own copy, hovering us would light up the template.
        if (button.GetNodeOrNull<CanvasItem>("ButtonImage") is { Material: { } material } image)
            image.Material = (Material)material.Duplicate();

        container.AddChild(button);
        container.MoveChild(button, index);

        SetText(button, text);
        // Again once the container has sized it, so auto-sized text fits.
        Callable.From(() => { if (GodotObject.IsInstanceValid(button)) SetText(button, text); }).CallDeferred();

        if (button is Button plain) plain.Pressed += onPressed;
        else button.Connect(ReleasedSignal, Callable.From<GodotObject>(_ => onPressed()));
    }

    private static void SetText(Control button, string text)
    {
        if (button is Button plain)
        {
            plain.Text = text;
            return;
        }

        var label = button.GetNodeOrNull<Label>("Label") ?? Walk(button).OfType<Label>().FirstOrDefault();
        if (label == null)
        {
            Log.Warn($"{button.Name} has no label to set.");
            return;
        }

        var autoSize = Reflect.FindMethod(label.GetType(), 1, "SetTextAutoSize");
        if (autoSize != null) autoSize.Invoke(label, new object?[] { text });
        else label.Text = text;
    }

    private static void SetEnabled(Control button, bool enabled)
    {
        if (button is Button plain)
        {
            plain.Disabled = !enabled;
            return;
        }

        if (!Reflect.TryInvoke(button, null, out _, enabled ? "Enable" : "Disable"))
            Log.Warn($"Could not {(enabled ? "enable" : "disable")} {button.Name}.");
    }

    /// <summary>
    /// Rebuild top/bottom focus neighbours down the column so a controller walks
    /// the menu in visual order, including the entries we inserted.
    /// </summary>
    private static void RelinkFocus(Control container)
    {
        var buttons = MenuButtons(container).Where(b => b.Visible).ToList();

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
    private static void RefreshAvailability(Control container)
    {
        var saveScum = container.GetNodeOrNull<Control>(SaveScumName);
        var mulligan = container.GetNodeOrNull<Control>(MulliganName);

        if (saveScum != null)
        {
            var ok = RetryPolicy.CanRetryNow(out var why);
            SetEnabled(saveScum, ok);
            saveScum.TooltipText = ok
                ? Loc.T("mulligan.tip.savescum")
                : Loc.T("mulligan.tip.unavailable", why);
        }

        if (mulligan != null)
        {
            var ok = RetryPolicy.CanMulliganNow(out var why);
            SetEnabled(mulligan, ok);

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
