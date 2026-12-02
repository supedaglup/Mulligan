using System;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace Mulligan.Ui;

/// <summary>
/// Adds our version to the list shown when hovering over the loaded-mods label
/// on the main menu, so players can check they are on the same build. The game
/// lists mod names only. No other mod's entry is touched.
/// </summary>
internal static class VersionLabelPatch
{
    private const string ModName = "Mulligan";

    public static void Install(Harmony harmony)
    {
        try
        {
            // Confirmed v0.114.0: NDebugInfoLabelManager.UpdateText(string? commitId).
            var type = Reflect.FindType(
                "MegaCrit.Sts2.Core.Nodes.Debug.NDebugInfoLabelManager", "NDebugInfoLabelManager");
            var update = Reflect.FindMethod(type, 1, "UpdateText");

            if (update == null)
            {
                Log.Info("Main menu mod list not found; the version is only in the log.");
                return;
            }

            harmony.Patch(update, postfix: new HarmonyMethod(typeof(VersionLabelPatch).GetMethod(
                nameof(AfterUpdateText), BindingFlags.Static | BindingFlags.NonPublic)));
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not add the version to the main menu: {ex.Message}");
        }
    }

    private static void AfterUpdateText(object __instance)
    {
        try
        {
            if (Reflect.Get(__instance, "_modWarningLabel") is not RichTextLabel label) return;

            var versioned = $"{ModName} {Entry.Version}";
            var text = label.Text ?? string.Empty;
            if (text.Contains(versioned, StringComparison.Ordinal)) return;

            var at = text.IndexOf(ModName, StringComparison.Ordinal);
            if (at >= 0) label.Text = text.Remove(at, ModName.Length).Insert(at, versioned);
        }
        catch (Exception ex)
        {
            Log.Debug($"version label: {ex.Message}");
        }
    }
}
