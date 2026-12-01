using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Mulligan;

/// <summary>
/// Working out who is in the lobby.
///
/// RitsuLib's networking documentation is explicit that it does not expose an
/// interface for retrieving the full player list, so we derive it from the run
/// state, which in co-op holds per-player data. Two fallbacks follow, because
/// getting the roster wrong is the one mistake that would let a retry happen
/// without everyone's consent:
///
///   1. Net ids read off the run's player collection -- the good case.
///   2. A bare player count, if ids are unavailable. The host then waits for
///      that many ballots instead of matching them to specific players.
///   3. Neither: co-op retries disable themselves and say so.
///
/// Never guess a roster size. Silently assuming two players in a four-player
/// lobby would retry the encounter against two people's wishes, which is
/// exactly the failure this mod exists to avoid.
/// </summary>
internal static partial class GameBridge
{
    /// <summary>
    /// Net ids of every player in the run, including this machine.
    /// Empty if they could not be determined.
    /// VERIFY: the run state's player collection and the net id member on each player.
    /// </summary>
    public static IReadOnlyList<ulong> PlayerNetIds()
    {
        var run = RunState();
        if (run == null) return System.Array.Empty<ulong>();

        var collection = Reflect.Get(run, "Players")
                      ?? Reflect.Get(run, "PlayerStates")
                      ?? Reflect.Get(run, "AllPlayers");

        var ids = new List<ulong>();

        if (collection is IEnumerable seq and not string)
        {
            foreach (var player in seq)
            {
                if (player == null) continue;

                // A dictionary of netId -> player state is also plausible.
                if (player is DictionaryEntry entry)
                {
                    if (entry.Key is ulong k && k != 0) { ids.Add(k); continue; }
                    var nested = Reflect.Get(entry.Value, "NetId");
                    if (nested is ulong nk && nk != 0) ids.Add(nk);
                    continue;
                }

                var raw = Reflect.Get(player, "NetId")
                       ?? Reflect.Get(player, "PlayerId")
                       ?? Reflect.Get(player, "OwnerNetId");
                if (raw is ulong id && id != 0) ids.Add(id);
            }
        }

        // Make sure we are in our own roster even if the collection omits the host.
        var local = LocalNetId();
        if (local != 0 && !ids.Contains(local)) ids.Add(local);

        return ids.Distinct().OrderBy(x => x).ToList();
    }

    /// <summary>
    /// How many players are in the run. Used only when net ids are unavailable.
    /// Returns 0 when unknown.
    /// </summary>
    public static int PlayerCount()
    {
        var run = RunState();
        if (run == null) return 0;

        var direct = Reflect.Get(run, "PlayerCount") ?? Reflect.Get(run, "NumPlayers");
        if (direct != null && int.TryParse(direct.ToString(), out var n) && n > 0) return n;

        var collection = Reflect.Get(run, "Players")
                      ?? Reflect.Get(run, "PlayerStates")
                      ?? Reflect.Get(run, "AllPlayers");

        if (collection is ICollection c) return c.Count;
        if (collection is IEnumerable seq and not string) return seq.Cast<object>().Count();

        return 0;
    }

    /// <summary>
    /// True when we know enough about the roster to run a sound unanimous vote.
    /// </summary>
    public static bool RosterKnown() => PlayerNetIds().Count > 1 || PlayerCount() > 1;
}
