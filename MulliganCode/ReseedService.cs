using System;
using System.Collections.Generic;
using System.Linq;

namespace Mulligan;

/// <summary>
/// The re-roll.
///
/// HOW IT WORKS, AND WHY THIS WAY
/// Slay the Spire 2 builds around a dozen named RNG streams per run, each one
/// seeded from the run seed plus a hash of the stream's name, and each wrapping
/// a plain System.Random. The save file does not store the generators' internal
/// state -- it stores how many times each stream has been called, and on load
/// the game recreates each stream and calls it that many times, throwing the
/// results away. Position, in other words, is the whole of the state.
///
/// That hands us the clean lever. To give the player a different fight we do
/// not need to reseed anything or rewrite a save: we advance the combat streams
/// to a different position. Same generators, same determinism, different cards.
///
/// Three reasons to prefer this to reseeding:
///
///   1. It is what the game already does to itself on every load, so we are
///      using a mechanism the engine is built around rather than fighting it.
///   2. It does not touch seed derivation, which is the part that actually
///      moves between patches -- v0.109 changed the seed hash from an int to a
///      ulong XxHash64. Code that reimplements the hash breaks on those
///      patches; code that only burns rolls does not.
///   3. Advancing through the game's own Rng wrapper keeps the call counter
///      correct, so the next save records the new position and every peer stays
///      in step. Reaching past the wrapper into System.Random would desync.
///
/// WHAT IT DOES NOT DO
/// The streams are per-run, not per-encounter, so shifting a stream's position
/// also changes that stream's later rolls in the same run. There is no way
/// around this short of rebuilding the game's RNG model: position is the state,
/// so changing the fight means changing the position. In practice it means a
/// Mulligan diverges the run's future combat randomness as well as the current
/// fight, which is the intended trade for escaping an unwinnable encounter.
/// Reward, shop, map and relic streams are deliberately left untouched, so the
/// run's structure and loot are unaffected.
/// </summary>
internal static class ReseedService
{
    /// <summary>
    /// Advance the configured combat streams by salt-derived amounts.
    /// Returns the number of streams actually advanced.
    /// </summary>
    public static int Apply(ulong salt)
    {
        if (salt == 0)
        {
            // A Save Scum. Deliberately a no-op: the encounter must replay
            // exactly, so touching any stream here would be a bug.
            Log.Debug("salt is zero; no re-roll (this is a Save Scum)");
            return 0;
        }

        if (!GameBridge.CanAdvanceRng)
        {
            Log.Warn("RNG streams are not reachable on this game version; " +
                     "the retry will replay the encounter unchanged.");
            return 0;
        }

        var available = GameBridge.RngStreamNames();
        if (available.Count == 0)
        {
            Log.Warn("The game reported no RNG streams; nothing to re-roll.");
            return 0;
        }

        var cap = Math.Max(1, MulliganConfig.MaxReseedOffsetPerStream);
        var advanced = 0;
        var report = new List<string>();

        // Sort so the order of application is identical on every peer. The
        // amounts are derived per stream name, so order does not change the
        // outcome -- but keeping it stable makes logs comparable between
        // players when diagnosing a desync report.
        foreach (var name in MulliganConfig.ReseedStreams.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (!available.Contains(name))
            {
                Log.Debug($"stream '{name}' is not in this build's RunRngType; skipped");
                continue;
            }

            var offset = OffsetFor(salt, name, cap);
            var done = GameBridge.AdvanceStream(name, offset);

            if (done > 0)
            {
                advanced++;
                report.Add($"{name}+{done}");
            }

            if (done != offset)
                Log.Debug($"stream '{name}': wanted {offset}, advanced {done}");
        }

        if (advanced == 0)
        {
            Log.Warn("No RNG streams could be advanced; the encounter will replay unchanged.");
            return 0;
        }

        Log.Info($"Re-rolled {advanced} stream(s) with salt {salt:X16}" +
                 (MulliganConfig.VerboseLogging ? $": {string.Join(" ", report)}" : "."));

        return advanced;
    }

    /// <summary>
    /// Per-stream advance amount, in 1..cap.
    ///
    /// The salt is mixed with the stream name so each stream moves by a
    /// different amount -- advancing them all by the same number would leave
    /// them correlated with each other, which is the very problem the community
    /// documented in the game's own seed derivation.
    ///
    /// Pure function of (salt, name, cap), so every peer computes the same
    /// amounts without exchanging anything beyond the salt.
    /// </summary>
    private static int OffsetFor(ulong salt, string streamName, int cap)
    {
        var mixed = SplitMix64(salt ^ Fnv1a64(streamName));
        return 1 + (int)(mixed % (ulong)cap);
    }

    /// <summary>Deterministic 64-bit avalanche. Identical on every platform.</summary>
    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    /// <summary>
    /// FNV-1a over the stream name. Chosen over string.GetHashCode because that
    /// is randomised per process in .NET -- using it would give each player
    /// different offsets and desync the lobby instantly.
    /// </summary>
    private static ulong Fnv1a64(string s)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        var hash = offset;
        foreach (var ch in s)
        {
            hash ^= ch;
            hash *= prime;
        }
        return hash;
    }
}
