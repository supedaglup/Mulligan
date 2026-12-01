using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Mulligan;

/// <summary>Mirror of the game's NetGameType, so the rest of the mod never reflects.</summary>
internal enum NetKind { Unknown, None, Singleplayer, Host, Client, Replay }

/// <summary>
/// The single place where Mulligan touches Slay the Spire 2's internals.
///
/// WHY THIS FILE EXISTS
/// Everything the mod needs that is NOT part of a documented library API is
/// resolved here, by reflection, at runtime, with a named capability per
/// feature. If a game patch renames something, <see cref="Probe"/> reports
/// exactly which capability went missing, the affected button disables itself
/// with a message, and the rest of the mod keeps working.
///
/// HOW TO FIX IT AFTER A GAME UPDATE
/// Open <game>\sts2.dll in ILSpy and search for the identifiers listed in the
/// VERIFY comment above each capability. Add the new name to the candidate
/// list -- do not remove the old ones, since players on older branches still
/// need them. Candidate lists are tried in order.
/// </summary>
internal static partial class GameBridge
{
    private static readonly List<string> _missing = new();
    private static bool _probed;

    public static IReadOnlyList<string> Missing => _missing;

    // Resolved types.
    private static Type? _runManagerType;
    private static Type? _runRngEnumType;
    private static Type? _rngType;

    // Resolved members.
    private static MethodInfo? _rngRollMethod;
    private static object?[] _rngRollArgs = Array.Empty<object?>();

    /// <summary>
    /// Resolve everything once. Safe to call repeatedly; only the first call
    /// does work. Call after the game has loaded its assemblies.
    /// </summary>
    public static void Probe()
    {
        if (_probed) return;
        _probed = true;
        Reflect.Invalidate();
        _missing.Clear();

        // Confirmed v0.114.0. Full names come first: a bare name could match a
        // same-named type in another mod.
        _runManagerType = Reflect.FindType(
            "MegaCrit.Sts2.Core.Runs.RunManager", "RunManager", "Sts2.RunManager");
        if (_runManagerType == null) _missing.Add("RunManager");

        // Confirmed v0.114.0: the enum of named RNG streams. Values are UpFront,
        // Shuffle, UnknownMapPoint, CombatCardGeneration, CombatPotionGeneration,
        // CombatCardSelection, CombatEnergyCosts, CombatTargets, MonsterAi,
        // Niche, CombatOrbs, TreasureRoomRelics.
        _runRngEnumType = Reflect.FindType(
            "MegaCrit.Sts2.Core.Entities.Rngs.RunRngType", "RunRngType");
        if (_runRngEnumType == null) _missing.Add("RunRngType");

        // Confirmed v0.114.0: the Rng wrapper. Its one parameterless single-roll
        // method is NextDouble().
        _rngType = Reflect.FindType("MegaCrit.Sts2.Core.Random.Rng", "Rng", "Sts2.Rng");
        if (_rngType == null) _missing.Add("Rng");
        else ResolveRngRollMethod();

        if (_missing.Count == 0)
            Log.Info("Game bridge ready; all capabilities resolved.");
        else
            Log.Warn($"Game bridge resolved with gaps: {string.Join(", ", _missing)}. " +
                     "Affected features will disable themselves rather than misbehave.");
    }

    /// <summary>
    /// Find a method on Rng that consumes exactly one roll.
    ///
    /// IMPORTANT: we must advance the stream through the game's own wrapper, not
    /// by poking the underlying System.Random. The wrapper is what keeps the
    /// per-stream call counter that the save file stores -- the game saves "how
    /// many times each RNG has been called" and replays that many calls on load.
    /// Advancing via the wrapper therefore persists correctly through the next
    /// save and stays identical on every peer. Reaching past it would desync.
    /// </summary>
    private static void ResolveRngRollMethod()
    {
        // Prefer a parameterless roll.
        _rngRollMethod = Reflect.FindMethod(_rngType, 0,
            "NextInt", "Next", "NextFloat", "NextDouble", "Nextf", "Roll", "Random");
        if (_rngRollMethod != null)
        {
            _rngRollArgs = Array.Empty<object?>();
            Log.Debug($"Rng roll method: {_rngRollMethod.Name}()");
            return;
        }

        // Otherwise a single-int-range roll, e.g. NextInt(int max).
        var ranged = _rngType?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(m =>
                (m.Name is "NextInt" or "Next" or "Range" or "Random") &&
                m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType == typeof(int));

        if (ranged != null)
        {
            _rngRollMethod = ranged;
            _rngRollArgs = new object?[] { 2 };
            Log.Debug($"Rng roll method: {ranged.Name}(int)");
            return;
        }

        _missing.Add("Rng.<roll method>");
    }

    // ---------------------------------------------------------------- run state

    public static object? RunManagerInstance =>
        Reflect.Get(null, "Instance", _runManagerType);

    public static object? NetService =>
        Reflect.Get(RunManagerInstance, "NetService");

    /// <summary>Current network role. Documented values: None, Singleplayer, Host, Client, Replay.</summary>
    public static NetKind NetKindNow()
    {
        var svc = NetService;
        if (svc == null) return NetKind.Unknown;

        var raw = Reflect.Get(svc, "Type");
        if (raw == null) return NetKind.Unknown;

        return raw.ToString() switch
        {
            "None"         => NetKind.None,
            "Singleplayer" => NetKind.Singleplayer,
            "Host"         => NetKind.Host,
            "Client"       => NetKind.Client,
            "Replay"       => NetKind.Replay,
            _              => NetKind.Unknown,
        };
    }

    public static bool IsMultiplayer()
    {
        var k = NetKindNow();
        return k is NetKind.Host or NetKind.Client;
    }

    public static bool IsHost() => NetKindNow() == NetKind.Host;

    /// <summary>This machine's network id, used to identify players in votes.</summary>
    public static ulong LocalNetId()
    {
        var raw = Reflect.Get(NetService, "NetId");
        return raw is ulong u ? u : 0UL;
    }

    public static bool IsConnected()
    {
        var raw = Reflect.Get(NetService, "IsConnected");
        return raw is bool b && b;
    }

    public static bool IsGameLoading()
    {
        var raw = Reflect.Get(NetService, "IsGameLoading");
        return raw is bool b && b;
    }

    /// <summary>The live run state object, or null outside a run.</summary>
    public static object? RunState()
    {
        var rm = RunManagerInstance;
        return Reflect.Get(rm, "RunState")
            ?? Reflect.Get(rm, "CurrentRun")
            ?? Reflect.Get(rm, "Run")
            ?? Reflect.Get(rm, "State");   // v0.114.0 (private property)
    }

    public static bool IsInRun() => RunState() != null;

    /// <summary>
    /// A stable key for the room we are in, used so a stored re-roll applies to
    /// the encounter it was voted for and nothing else.
    /// Confirmed v0.114.0: Rng.StringSeed, CurrentActIndex, CurrentMapCoord. The
    /// coordinate is tried before any room id because it is written to the save:
    /// room ids are handed out afresh on load, so they would not match.
    /// </summary>
    public static string CurrentRoomKey()
    {
        var run = RunState();
        if (run == null) return "no-run";

        var seed = Reflect.Get(run, "Seed") ?? Reflect.Get(run, "RunSeed")
                ?? Reflect.Get(Reflect.Get(run, "Rng"), "StringSeed") ?? "s?";
        var act  = Reflect.Get(run, "CurrentActIndex") ?? Reflect.Get(run, "ActIndex") ?? "a?";
        var node = Reflect.Get(run, "CurrentMapCoord")
                ?? Reflect.Get(run, "CurrentMapNodeId")
                ?? Reflect.Get(run, "CurrentRoomId")
                ?? Reflect.Get(Reflect.Get(run, "CurrentRoom"), "Id")
                ?? "n?";

        return $"{seed}:{act}:{node}";
    }

    // ------------------------------------------------------------ RNG advancing

    /// <summary>
    /// Locate the live Rng instance for a named stream. Handles the three shapes
    /// the collection plausibly takes: a dictionary keyed by the enum, an array
    /// indexed by the enum's integer value, or one field per stream.
    /// </summary>
    private static object? FindRngStream(string streamName)
    {
        var run = RunState();
        if (run == null || _rngType == null) return null;

        // Shape 1: a named field/property per stream, e.g. run.Shuffle
        var direct = Reflect.Get(run, streamName);
        if (direct != null && _rngType.IsInstanceOfType(direct)) return direct;

        // Shapes 2 and 3: a collection somewhere on the run state.
        var owners = new[] { Reflect.Get(run, "Rng"), run, Reflect.Get(run, "Rngs"), Reflect.Get(run, "RunRngs"), Reflect.Get(run, "Random") }
                     .Where(o => o != null);

        foreach (var owner in owners)
        {
            foreach (var member in EnumerateValues(owner!))
            {
                if (member == null) continue;

                // Dictionary keyed by RunRngType (or by its name).
                if (member is IDictionary dict)
                {
                    foreach (DictionaryEntry e in dict)
                    {
                        if (e.Key?.ToString() == streamName && _rngType.IsInstanceOfType(e.Value))
                            return e.Value;
                    }
                }

                // Array / list indexed by the enum value.
                if (member is IList list && _runRngEnumType != null)
                {
                    var match = Reflect.EnumValues(_runRngEnumType)
                                       .FirstOrDefault(v => v.Name == streamName);
                    if (match.Name != null)
                    {
                        var idx = Convert.ToInt32(match.Value);
                        if (idx >= 0 && idx < list.Count && _rngType.IsInstanceOfType(list[idx]))
                            return list[idx];
                    }
                }
            }
        }

        return null;
    }

    private static IEnumerable<object?> EnumerateValues(object owner)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var type = owner.GetType();

        foreach (var f in type.GetFields(flags))
        {
            object? v = null;
            try { v = f.GetValue(owner); } catch { }
            yield return v;
        }

        foreach (var p in type.GetProperties(flags))
        {
            if (p.GetIndexParameters().Length > 0 || !p.CanRead) continue;
            object? v = null;
            try { v = p.GetValue(owner); } catch { }
            yield return v;
        }
    }

    /// <summary>All stream names the current build declares.</summary>
    public static IReadOnlyList<string> RngStreamNames() =>
        Reflect.EnumValues(_runRngEnumType).Select(v => v.Name).ToList();

    /// <summary>
    /// Burn <paramref name="count"/> rolls from one named stream. Returns the
    /// number actually consumed, so the caller can log a faithful record and
    /// detect a partial application.
    /// </summary>
    public static int AdvanceStream(string streamName, int count)
    {
        if (_rngRollMethod == null || count <= 0) return 0;

        var rng = FindRngStream(streamName);
        if (rng == null)
        {
            Log.Debug($"stream '{streamName}' not found; skipped");
            return 0;
        }

        var done = 0;
        for (var i = 0; i < count; i++)
        {
            try
            {
                _rngRollMethod.Invoke(rng, _rngRollArgs);
                done++;
            }
            catch (Exception ex)
            {
                Log.Warn($"advancing '{streamName}' failed after {done}: {ex.InnerException?.Message ?? ex.Message}");
                break;
            }
        }
        return done;
    }

    public static bool CanAdvanceRng => _rngRollMethod != null && _runRngEnumType != null;

    // ---------------------------------------------------------- where we are now

    private static object? Game =>
        Reflect.Get(null, "Instance", Reflect.FindType("MegaCrit.Sts2.Core.Nodes.NGame", "NGame"));

    /// <summary>The main menu scene is up. Assumed true where it cannot be read.</summary>
    public static bool IsAtMainMenu()
    {
        var game = Game;
        return game == null || Reflect.Get(game, "MainMenu") is Godot.Node menu && menu.IsNodeReady();
    }

    /// <summary>
    /// The run's scene is up and its room entered. The run state alone is not
    /// enough: the game sets it well before the scene loads.
    /// </summary>
    public static bool IsRunSceneReady()
    {
        var game = Game;
        if (game == null) return true;
        return Reflect.Get(game, "CurrentRunNode") != null
            && Reflect.Get(RunManagerInstance, "IsChangingRooms") is not true
            && Reflect.Get(RunState(), "CurrentRoom") != null;
    }

    /// <summary>True only while a fight is actually being played.</summary>
    public static bool IsInCombat()
    {
        var type = Reflect.FindType("MegaCrit.Sts2.Core.Combat.CombatManager", "CombatManager");
        var combat = Reflect.Get(null, "Instance", type);
        return Reflect.Get(combat, "IsInProgress") is true
            && Reflect.Get(combat, "IsOverOrEnding") is not true;
    }

    /// <summary>
    /// False when this run is known to have no save behind it, where leaving
    /// would lose the run rather than retry it.
    /// </summary>
    public static bool HasSaveToReturnTo()
    {
        // Only the host owns a co-op save; a client has nothing to check.
        var kind = NetKindNow();
        if (kind == NetKind.Client) return true;
        if (Reflect.Get(RunManagerInstance, "ShouldSave") is false) return false;

        var type = Reflect.FindType("MegaCrit.Sts2.Core.Saves.SaveManager", "SaveManager");
        var saves = Reflect.Get(null, "Instance", type);
        return Reflect.Get(saves, kind == NetKind.Host ? "HasMultiplayerRunSave" : "HasRunSave") is not false;
    }

    private static void LogIfFaulted(object? task, string what)
    {
        if (task is System.Threading.Tasks.Task t)
            t.ContinueWith(x => Log.Error($"{what} failed: {x.Exception?.GetBaseException().Message}"),
                System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
    }

    // ------------------------------------------------------- session transitions

    /// <summary>
    /// Save and return to the main menu -- the same action as the pause menu's
    /// own "Save and Quit". In combat this writes a save that resumes at the
    /// start of the encounter, which is exactly the behaviour Mulligan relies on.
    /// </summary>
    public static bool SaveAndQuitToMenu()
    {
        // v0.114.0: the pause menu's Save and Quit calls NGame.ReturnToMainMenu.
        // It writes nothing: the save on disk is the one made on entering the room.
        var game = Game;
        if (game != null && Reflect.TryInvoke(game, null, out var task, "ReturnToMainMenu"))
        {
            LogIfFaulted(task, "ReturnToMainMenu");
            return true;
        }

        var rm = RunManagerInstance;
        if (Reflect.TryInvoke(rm, null, out _, "SaveAndQuit", "SaveAndExit", "SaveAndQuitToMenu", "ExitToMenu"))
            return true;

        var saveManagerType = Reflect.FindType("SaveManager");
        var saveManager = Reflect.Get(null, "Instance", saveManagerType);
        if (Reflect.TryInvoke(saveManager, saveManagerType, out _, "SaveAndQuit", "SaveAndExit"))
            return true;

        Log.Error("Could not find the game's Save and Quit entry point.");
        return false;
    }

    /// <summary>Resume the solo run from its last autosave, i.e. the Continue button.</summary>
    public static bool ContinueSingleplayerRun()
    {
        // v0.114.0: the main menu's own Continue handler.
        var menu = Reflect.Get(Game, "MainMenu");
        var handler = Reflect.FindMethod(menu?.GetType(), 1, "OnContinueButtonPressed");
        if (menu != null && handler != null)
        {
            // With no readable save the handler opens an error popup underneath
            // our fade, so find out first.
            var save = Reflect.Get(menu, "_readRunSaveResult");
            if (save == null || Reflect.Get(save, "Success") is false)
            {
                Log.Error("The main menu has no readable run save to continue.");
                return false;
            }

            try
            {
                handler.Invoke(menu, new object?[] { null });
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"Continue failed: {ex.InnerException?.Message ?? ex.Message}");
                return false;
            }
        }

        var rm = RunManagerInstance;
        if (Reflect.TryInvoke(rm, null, out _, "ContinueRun", "LoadRun", "ResumeRun", "Continue"))
            return true;

        Log.Error("Could not find the game's Continue entry point.");
        return false;
    }

    /// <summary>
    /// Host side of the co-op retry: re-host the multiplayer save, which is the
    /// scripted equivalent of Multiplayer -> Host -> Load from save.
    /// VERIFY: StartRunLobby is named in community notes on act RNG derivation
    /// (BeginRunLocally lives there), so it is a good place to start in ILSpy.
    /// </summary>
    public static bool HostLoadFromSave()
    {
        if (HostLoadFromMenu()) return true;

        var lobbyType = Reflect.FindType("StartRunLobby", "MultiplayerLobby", "LobbyManager");
        var lobby = Reflect.Get(null, "Instance", lobbyType);

        if (Reflect.TryInvoke(lobby, lobbyType, out _, "HostLoadFromSave", "LoadMultiplayerSave", "HostFromSave"))
            return true;

        Log.Error("Could not find a host-load-from-save entry point.");
        return false;
    }

    /// <summary>Client side of the co-op retry: rejoin the host we were just with.</summary>
    public static bool RejoinHost(ulong hostNetId)
    {
        if (RejoinFromMenu(hostNetId)) return true;

        var lobbyType = Reflect.FindType("StartRunLobby", "MultiplayerLobby", "LobbyManager");
        var lobby = Reflect.Get(null, "Instance", lobbyType);
        var join = Reflect.FindMethod(lobbyType, 1, "JoinLobby", "Join", "JoinHost");

        if (join != null && lobby != null)
        {
            try
            {
                join.Invoke(lobby, new object?[] { hostNetId });
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"RejoinHost failed: {ex.InnerException?.Message ?? ex.Message}");
            }
        }

        Log.Error("Could not find a rejoin entry point.");
        return false;
    }
}
