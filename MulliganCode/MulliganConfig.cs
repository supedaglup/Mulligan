using System.Collections.Generic;

namespace Mulligan;

/// <summary>
/// Player-facing settings. Defaults are deliberately conservative: the mod does
/// nothing at all until a button is pressed.
///
/// These are surfaced through RitsuLib's settings page (see Entry.cs). The
/// values live in a profile-scoped ModDataStore file so they survive updates.
/// </summary>
internal static class MulliganConfig
{
    /// <summary>Show the "Save Scum" button (exact replay, same seed).</summary>
    public static bool EnableSaveScum = true;

    /// <summary>Show the "Mulligan" button (replay with the seeded RNG re-rolled).</summary>
    public static bool EnableMulligan = true;

    /// <summary>How long co-op players have to answer a vote, in seconds.</summary>
    public static double VoteTimeoutSeconds = 30.0;

    /// <summary>
    /// Require unanimous agreement in co-op. Kept as a setting for honesty, but
    /// changing it is not recommended and it is host-authoritative: whatever the
    /// host has set is what the lobby uses, since the host tallies the vote.
    /// </summary>
    public static bool RequireUnanimous = true;

    /// <summary>Length of the fade to black that covers the transition, in seconds.</summary>
    public static double FadeSeconds = 0.45;

    /// <summary>
    /// Upper bound on how far each RNG stream is advanced by a Mulligan. The
    /// actual offset per stream is derived from the salt, so it varies per
    /// stream and per Mulligan. Larger values make repeat Mulligans less likely
    /// to land on a similar fight; the cost is negligible either way.
    /// </summary>
    public static int MaxReseedOffsetPerStream = 512;

    /// <summary>Write a line to the log for every RNG stream a Mulligan advances.</summary>
    public static bool VerboseLogging = false;

    /// <summary>
    /// The RNG streams a Mulligan re-rolls.
    ///
    /// Only combat-facing streams are listed. The streams that shape the run
    /// outside the fight -- UpFront, UnknownMapPoint, Niche, TreasureRoomRelics
    /// and the per-player Rewards, Shops and Transformations streams -- are left
    /// alone on purpose. A Mulligan is meant to give you a different fight, not
    /// a different run.
    ///
    /// Names are matched against the game's RunRngType enum at runtime, so a
    /// name that no longer exists is skipped rather than throwing.
    /// </summary>
    public static readonly List<string> ReseedStreams = new()
    {
        "Shuffle",                  // combat deck order -- the big one
        "MonsterAi",                // what the enemies choose to do
        "CombatCardGeneration",     // generated cards
        "CombatCardSelection",      // random card picks
        "CombatEnergyCosts",        // randomised costs
        "CombatTargets",            // random targeting
        "CombatPotionGeneration",   // combat-generated potions
        "CombatOrbs",               // orb generation
    };
}
