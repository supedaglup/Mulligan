using System;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Modding;

namespace Mulligan;

/// <summary>
/// The mod's entry point.
///
/// Confirmed on game v0.114.0: ModManager looks for classes carrying
/// [ModInitializer("MethodName")] and calls that static method once the assembly
/// is loaded. Without the attribute it only runs Harmony.PatchAll, which finds
/// nothing here, so none of our code executes.
///
/// The module initialiser stays as a second route: it fires the moment any of
/// our code is touched. <see cref="Bootstrap"/> is idempotent, so whichever path
/// runs first wins and the other is a no-op.
/// </summary>
[ModInitializer(nameof(Initialize))]
public static class Entry
{
    public const string ModId = "Mulligan";

    /// <summary>This build, e.g. "v0.1.3". Set by Version in Mulligan.csproj.</summary>
    public static string Version { get; } =
        "v" + (typeof(Entry).Assembly.GetName().Version?.ToString(3) ?? "?");

    public static void Init()
    {
        Bootstrap.Start("Entry.Init");
    }

    public static void Load() => Init();

    /// <summary>Called by the game's mod loader, via the attribute above.</summary>
    public static void Initialize() => Init();

    [ModuleInitializer]
    internal static void OnAssemblyLoaded()
    {
        // Deliberately does not touch the scene tree: at this point it may not
        // exist. Bootstrap handles that and defers what it must.
        try { Bootstrap.Start("module initializer"); }
        catch (Exception ex) { Log.Warn($"early bootstrap skipped: {ex.Message}"); }
    }
}
