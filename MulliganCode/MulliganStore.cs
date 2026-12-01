using System;
using System.Collections.Generic;
using Mulligan.Net;

namespace Mulligan;

/// <summary>Serialisable shape written to disk.</summary>
internal sealed class MulliganSaveData
{
    /// <summary>Room the pending retry belongs to; empty when nothing is pending.</summary>
    public string PendingRoomKey { get; set; } = string.Empty;

    public ulong PendingSalt { get; set; }

    /// <summary>Matches <see cref="RetryKind"/>; 0 when nothing is pending.</summary>
    public byte PendingKind { get; set; }

    public int TotalSaveScums { get; set; }
    public int TotalMulligans { get; set; }

    /// <summary>Mulligans used per room key, for the "attempt 3" line in the UI.</summary>
    public Dictionary<string, int> AttemptsByRoom { get; set; } = new();
}

/// <summary>
/// Remembers the approved retry across the reload.
///
/// WHY MEMORY FIRST
/// Mulligan never restarts the process -- a retry goes pause menu -> main menu
/// -> back into the run, all inside the same session. So the pending salt only
/// has to outlive a scene transition, which a static field does perfectly well.
/// Disk is a safety net for the case where a player quits the game outright
/// between the vote and the reload, and so that a crash does not leave a
/// half-applied Mulligan behind.
///
/// This ordering matters: it means the re-roll still works even if RitsuLib's
/// data store fails to register, instead of the headline feature depending on
/// a file write succeeding.
/// </summary>
internal static class MulliganStore
{
    private const string Key = "mulligan_state";
    private const string FileName = "mulligan_state.json";

    // Authoritative copy.
    private static string _pendingRoomKey = string.Empty;
    private static ulong _pendingSalt;
    private static RetryKind _pendingKind;

    private static bool _diskReady;

    public static bool HasPending => !string.IsNullOrEmpty(_pendingRoomKey);

    public static void Register()
    {
        try
        {
            using (STS2RitsuLib.RitsuLibFramework.BeginModDataRegistration(Entry.ModId))
            {
                var store = STS2RitsuLib.RitsuLibFramework.GetDataStore(Entry.ModId);
                store.Register<MulliganSaveData>(
                    key: Key,
                    fileName: FileName,
                    scope: STS2RitsuLib.Utils.Persistence.SaveScope.Profile,
                    defaultFactory: () => new MulliganSaveData(),
                    autoCreateIfMissing: true);
            }
            _diskReady = true;
            RestoreFromDisk();
        }
        catch (Exception ex)
        {
            _diskReady = false;
            Log.Warn($"Mod data store unavailable ({ex.Message}); " +
                     "retries will still work for this session but will not survive quitting the game.");
        }
    }

    /// <summary>Record an approved retry so it can be applied after the reload.</summary>
    public static void SetPending(RetryKind kind, ulong salt, string roomKey)
    {
        _pendingKind = kind;
        _pendingSalt = salt;
        _pendingRoomKey = roomKey ?? string.Empty;

        Log.Info($"Pending {kind} recorded for room {_pendingRoomKey} (salt {salt:X16}).");

        Modify(d =>
        {
            d.PendingRoomKey = _pendingRoomKey;
            d.PendingSalt = _pendingSalt;
            d.PendingKind = (byte)_pendingKind;

            if (kind == RetryKind.Mulligan)
            {
                d.TotalMulligans++;
                d.AttemptsByRoom.TryGetValue(_pendingRoomKey, out var n);
                d.AttemptsByRoom[_pendingRoomKey] = n + 1;
            }
            else
            {
                d.TotalSaveScums++;
            }
        });
    }

    /// <summary>
    /// Claim the pending retry if it belongs to <paramref name="roomKey"/>.
    /// Clears it either way, so a stale record can never apply to the wrong
    /// encounter or apply twice.
    /// </summary>
    public static bool TryClaim(string roomKey, out RetryKind kind, out ulong salt)
    {
        kind = default;
        salt = 0;

        if (!HasPending) return false;

        var matches = _pendingRoomKey == roomKey;
        if (matches)
        {
            kind = _pendingKind;
            salt = _pendingSalt;
        }
        else
        {
            Log.Warn($"Discarding a pending retry for {_pendingRoomKey}; we loaded into {roomKey}.");
        }

        ClearPending();
        return matches;
    }

    public static void ClearPending()
    {
        _pendingRoomKey = string.Empty;
        _pendingSalt = 0;
        _pendingKind = default;

        Modify(d =>
        {
            d.PendingRoomKey = string.Empty;
            d.PendingSalt = 0;
            d.PendingKind = 0;
        });
    }

    /// <summary>How many Mulligans have been spent on this room.</summary>
    public static int AttemptsFor(string roomKey)
    {
        var data = Read();
        if (data == null) return 0;
        return data.AttemptsByRoom.TryGetValue(roomKey, out var n) ? n : 0;
    }

    // ------------------------------------------------------------------ disk io

    private static MulliganSaveData? Read()
    {
        if (!_diskReady) return null;
        try
        {
            var store = STS2RitsuLib.RitsuLibFramework.GetDataStore(Entry.ModId);
            return store.Get<MulliganSaveData>(Key);
        }
        catch (Exception ex)
        {
            Log.Debug($"reading mod data failed: {ex.Message}");
            return null;
        }
    }

    private static void Modify(Action<MulliganSaveData> change)
    {
        if (!_diskReady) return;
        try
        {
            var store = STS2RitsuLib.RitsuLibFramework.GetDataStore(Entry.ModId);
            store.Modify<MulliganSaveData>(Key, change);
            store.Save(Key);   // Save is explicit; without it nothing is written.
        }
        catch (Exception ex)
        {
            Log.Debug($"writing mod data failed: {ex.Message}");
        }
    }

    private static void RestoreFromDisk()
    {
        var data = Read();
        if (data == null || string.IsNullOrEmpty(data.PendingRoomKey)) return;

        _pendingRoomKey = data.PendingRoomKey;
        _pendingSalt = data.PendingSalt;
        _pendingKind = (RetryKind)data.PendingKind;

        Log.Info($"Recovered a pending {_pendingKind} for room {_pendingRoomKey} from disk.");
    }
}
