using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;

namespace Mulligan;

/// <summary>The co-op load lobby: whether it is up, and how many players are back.</summary>
internal readonly record struct LobbyStatus(bool Open, int Present, int Expected);

/// <summary>
/// The co-op round trip: the host re-hosts the save, clients rejoin, everyone
/// readies up. Names confirmed on v0.114.0 (worksheet rows 11 and 12).
///
/// This presses the game's own menu buttons rather than rebuilding the lobby, so
/// every check the game makes on the way in still happens. The game also sends
/// the host's RNG to every client as the room loads, after our re-roll.
/// </summary>
internal static partial class GameBridge
{
    private static Task? _joinTask;

    /// <summary>Forget any earlier attempt. Call when a reload begins.</summary>
    public static void ResetCoopReload() => _joinTask = null;

    /// <summary>
    /// Host: press Multiplayer, then Load. False if there is no co-op save or the
    /// menu could not be driven.
    /// </summary>
    private static bool HostLoadFromMenu()
    {
        var type = Reflect.FindType("MegaCrit.Sts2.Core.Saves.SaveManager", "SaveManager");
        if (Reflect.Get(Reflect.Get(null, "Instance", type), "HasMultiplayerRunSave") is false)
        {
            Log.Error("There is no co-op save to re-host.");
            return false;
        }

        ClearPopups();

        var menu = Reflect.Get(Game, "MainMenu");
        if (menu == null || !Reflect.TryInvoke(menu, null, out var submenu, "OpenMultiplayerSubmenu"))
            return false;

        return InvokeWith(submenu, "StartLoad", new object?[] { null }, out _);
    }

    /// <summary>
    /// Client: start joining the host, unless an attempt is still running or we
    /// are already in the lobby. Safe to call repeatedly.
    /// </summary>
    private static bool RejoinFromMenu(ulong hostNetId)
    {
        var menu = Reflect.Get(Game, "MainMenu");
        if (menu == null) return false;

        if (IsJoining || LoadLobby(out _) != null || IsInRun()) return true;

        // Wait for the host's new lobby rather than failing against its absence:
        // every failed attempt raises an error popup.
        if (!HasOpenLobby(hostNetId)) return true;

        Log.Info("The host's lobby is open; joining.");

        var initType = Reflect.FindType(
            "MegaCrit.Sts2.Core.Multiplayer.Connection.SteamClientConnectionInitializer",
            "SteamClientConnectionInitializer");
        var fromPlayer = Reflect.FindMethod(initType, 1, "FromPlayer");
        if (fromPlayer == null) return false;

        // The last failed attempt leaves an error popup behind.
        ClearPopups();

        object? task;
        var target = fromPlayer.Invoke(null, new object?[] { hostNetId });
        var top = TopSubmenu();
        var started = Reflect.FindMethod(top?.GetType(), 1, "JoinGameAsync") != null
            ? InvokeWith(top, "JoinGameAsync", new[] { target }, out task)   // still on the join screen
            : InvokeWith(menu, "JoinGame", new[] { target }, out task);

        _joinTask = task as Task;
        LogIfFaulted(task, "Rejoining the host");
        return started;
    }

    /// <summary>
    /// Once in the lobby, ready up. The host waits for every player in the save:
    /// starting without one would drop them from a retry they agreed to.
    /// </summary>
    public static void ReadyUpIfPossible(bool isHost)
    {
        var lobby = LoadLobby(out var screen);
        if (lobby == null) return;

        if (isHost)
        {
            var expected = Count(Reflect.Get(Reflect.Get(lobby, "Run"), "Players"));
            if (expected == 0 || Count(Reflect.Get(lobby, "Players")) < expected) return;
        }

        var me = Reflect.Get(Reflect.Get(lobby, "NetService"), "NetId");
        if (me is not ulong) return;
        if (!InvokeWith(lobby, "IsPlayerReady", new[] { me }, out var ready) || ready is true) return;

        Log.Info("In the lobby; readying up.");
        InvokeWith(screen, "OnEmbarkPressed", new object?[] { null }, out _);
    }

    /// <summary>The load lobby as it stands now.</summary>
    public static LobbyStatus ReadLobby()
    {
        var lobby = LoadLobby(out _);
        return lobby == null
            ? default
            : new LobbyStatus(true,
                Count(Reflect.Get(lobby, "Players")),
                Count(Reflect.Get(Reflect.Get(lobby, "Run"), "Players")));
    }

    /// <summary>A join attempt is under way.</summary>
    public static bool IsJoining => _joinTask is { IsCompleted: false };

    /// <summary>Host only: clients still connected, or -1 if that cannot be read.</summary>
    public static int ConnectedClientCount()
    {
        var peers = Reflect.Get(NetService, "ConnectedPeers");
        return peers == null ? -1 : Count(peers);
    }

    /// <summary>
    /// False when the re-opened host is known to have no Steam listen socket, so
    /// nobody could ever connect. Anything unreadable counts as fine.
    /// </summary>
    public static bool HostIsListening()
    {
        var netHost = Reflect.Get(Reflect.Get(LoadLobby(out _), "NetService"), "_netHost");
        var handle = Reflect.Get(Reflect.Get(netHost, "_socket"), "m_HSteamListenSocket");
        return handle is not 0u;
    }

    /// <summary>
    /// Whether the game's own Join Friends list would show this host right now.
    /// True if that cannot be read, so that we try rather than wait forever.
    /// </summary>
    private static bool HasOpenLobby(ulong hostNetId)
    {
        try
        {
            var util = Reflect.FindType("MegaCrit.Sts2.Core.Platform.PlatformUtil", "PlatformUtil");
            var method = Reflect.FindMethod(util, 1, "GetFriendsWithOpenLobbies");
            if (method == null) return true;

            var steam = Enum.Parse(method.GetParameters()[0].ParameterType, "Steam");
            if (method.Invoke(null, new[] { steam }) is not Task { IsCompletedSuccessfully: true } task) return true;

            return Reflect.Get(task, "Result") is not IEnumerable ids
                || ids.Cast<object>().Any(id => id is ulong u && u == hostNetId);
        }
        catch (Exception ex)
        {
            Log.Debug($"reading open lobbies failed: {ex.Message}");
            return true;
        }
    }

    // ------------------------------------------------------------------ helpers

    private static object? TopSubmenu()
    {
        var stack = Reflect.Get(Reflect.Get(Game, "MainMenu"), "SubmenuStack");
        return Reflect.TryInvoke(stack, null, out var top, "Peek") ? top : null;
    }

    /// <summary>The lobby behind whichever load screen is open, or null.</summary>
    private static object? LoadLobby(out object? screen)
    {
        screen = TopSubmenu();
        var lobby = Reflect.Get(screen, "_runLobby") ?? Reflect.Get(screen, "_lobby");
        return lobby?.GetType().Name == "LoadRunLobby" ? lobby : null;
    }

    private static void ClearPopups()
    {
        var type = Reflect.FindType("MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer", "NModalContainer");
        var modals = Reflect.Get(null, "Instance", type);
        if (modals != null) Reflect.TryInvoke(modals, null, out _, "Clear");
    }

    private static int Count(object? collection) => collection switch
    {
        ICollection c => c.Count,
        IEnumerable e => e.Cast<object>().Count(),
        _ => 0,
    };

    private static bool InvokeWith(object? instance, string name, object?[] args, out object? result)
    {
        result = null;
        var method = Reflect.FindMethod(instance?.GetType(), args.Length, name);
        if (method == null) return false;
        try
        {
            result = method.Invoke(instance, args);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Call to {name} threw: {ex.InnerException?.Message ?? ex.Message}");
            return false;
        }
    }
}
