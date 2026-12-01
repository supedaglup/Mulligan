using System;
using System.Runtime.CompilerServices;

namespace Mulligan;

/// <summary>
/// The mod's entry point.
///
/// The community convention, and what RitsuLib's own documentation assumes
/// ("subscribe in Entry.Init"), is a type called Entry with a static Init that
/// the game's mod loader calls after the assembly is loaded.
///
/// Because that contract is convention rather than documented API, a module
/// initialiser is included as a second route: if the loader only loads the
/// assembly without calling anything, the initialiser still fires the moment
/// any of our code is touched. <see cref="Bootstrap"/> is idempotent, so
/// whichever path runs first wins and the other is a no-op.
/// </summary>
public static class Entry
{
    public const string ModId = "Mulligan";

    /// <summary>Called by the mod loader.</summary>
    public static void Init()
    {
        Bootstrap.Start("Entry.Init");
    }

    /// <summary>Some loaders look for a parameterless Load or Initialize instead.</summary>
    public static void Load() => Init();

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
