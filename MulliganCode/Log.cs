using Godot;

namespace Mulligan;

/// <summary>
/// Prefixed logging. Every line starts with "MULLIGAN|" so you can filter the
/// game's log quickly, and so bug reports from players are easy to read.
/// </summary>
internal static class Log
{
    private const string Prefix = "MULLIGAN|";

    public static bool Verbose;

    public static void Info(string message) => GD.Print($"{Prefix}{message}");

    public static void Warn(string message) => GD.PushWarning($"{Prefix}{message}");

    public static void Error(string message) => GD.PushError($"{Prefix}{message}");

    public static void Debug(string message)
    {
        if (Verbose) GD.Print($"{Prefix}debug| {message}");
    }
}
