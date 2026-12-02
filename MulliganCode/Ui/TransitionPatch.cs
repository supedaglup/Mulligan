using System;
using System.Reflection;
using HarmonyLib;

namespace Mulligan.Ui;

/// <summary>
/// Shortens the game's own fade to black while a retry is running.
///
/// Our overlay already covers the screen then, so the player would only be
/// sitting through a second fade they cannot see. Outside a retry the game's
/// timing is untouched, and if the method cannot be found retries are just slower.
/// </summary>
internal static class TransitionPatch
{
    private const float HiddenFadeSeconds = 0.05f;

    public static void Install(Harmony harmony)
    {
        try
        {
            // Confirmed v0.114.0: NTransition.FadeOut(float time, string, CancellationToken?).
            var type = Reflect.FindType("MegaCrit.Sts2.Core.Nodes.NTransition", "NTransition");
            var fadeOut = Reflect.FindMethod(type, 3, "FadeOut");

            if (fadeOut == null || fadeOut.GetParameters()[0].ParameterType != typeof(float))
            {
                Log.Info("The game's fade was not found; retries will take slightly longer.");
                return;
            }

            var prefix = typeof(TransitionPatch).GetMethod(
                nameof(BeforeFadeOut), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(fadeOut, prefix: new HarmonyMethod(prefix));
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not shorten the game's fade: {ex.Message}");
        }
    }

    private static void BeforeFadeOut(ref float __0)
    {
        if (MulliganRunner.Current?.Retrying == true) __0 = Math.Min(__0, HiddenFadeSeconds);
    }
}
