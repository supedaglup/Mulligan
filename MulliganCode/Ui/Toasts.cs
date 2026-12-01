using System;

namespace Mulligan.Ui;

/// <summary>
/// Brief on-screen messages.
///
/// Prefers RitsuLib's own toast facility, so Mulligan's notifications look like
/// every other mod's instead of inventing a style. If that is unavailable the
/// message still reaches the log, because a message the player cannot see is
/// better than a crash.
/// </summary>
internal static class Toasts
{
    private static bool _warned;

    public static void Show(string message)
    {
        if (TryRitsuLib(message)) return;

        if (!_warned)
        {
            _warned = true;
            Log.Debug("RitsuLib toasts unavailable; notifications will only appear in the log");
        }
        Log.Info($"notice: {message}");
    }

    private static bool TryRitsuLib(string message)
    {
        try
        {
            // VERIFY: RitsuLib lists a toast helper among its presentation
            // utilities. Name candidates are tried in order.
            var type = Reflect.FindType(
                "RitsuLibToast", "STS2RitsuLib.RitsuLibToast",
                "RitsuLibToasts", "ToastManager");

            if (type == null) return false;

            var method = Reflect.FindMethod(type, 1, "Show", "ShowToast", "Push", "Notify");
            if (method == null) return false;

            method.Invoke(null, new object?[] { message });
            return true;
        }
        catch (Exception ex)
        {
            Log.Debug($"toast failed: {ex.Message}");
            return false;
        }
    }
}
