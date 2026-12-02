namespace Mulligan;

/// <summary>
/// The single gate deciding whether a retry is allowed at this moment.
///
/// Being strict here is what makes the mod non-intrusive. A retry is offered
/// only in situations where the game's own reload already produces a sane
/// result -- the same situations in which a player could reach the same outcome
/// by using Save and Quit by hand. It is never offered where it would let a
/// player undo something the game has already committed, such as a finished
/// fight or a claimed reward.
/// </summary>
internal static class RetryPolicy
{
    /// <summary>
    /// True when a retry may be offered. <paramref name="reason"/> explains a
    /// refusal in a form fit for the log and the disabled button's tooltip.
    /// </summary>
    public static bool CanRetryNow(out string reason)
    {
        if (!GameBridge.IsInRun())
        {
            reason = "not in a run";
            return false;
        }

        if (GameBridge.IsGameLoading())
        {
            reason = "the game is still loading";
            return false;
        }

        if (!GameBridge.IsInCombat())
        {
            reason = "you are not in a fight";
            return false;
        }

        if (!GameBridge.HasSaveToReturnTo())
        {
            reason = "this run has no save to return to";
            return false;
        }

        var kind = GameBridge.NetKindNow();

        if (kind == NetKind.Replay)
        {
            reason = "replays cannot be retried";
            return false;
        }

        if (kind is NetKind.Host or NetKind.Client)
        {
            if (!GameBridge.IsConnected())
            {
                reason = "not connected";
                return false;
            }

            if (!VoteTransportAvailable())
            {
                reason = "the vote channel is unavailable";
                return false;
            }

            if (!GameBridge.RosterKnown())
            {
                reason = "the co-op roster could not be determined";
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>A Mulligan additionally needs working access to the RNG streams.</summary>
    public static bool CanMulliganNow(out string reason)
    {
        if (!CanRetryNow(out reason)) return false;

        if (!GameBridge.CanAdvanceRng)
        {
            reason = "this game version's RNG streams could not be read";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    private static bool VoteTransportAvailable() => Net.VoteTransport.Available;
}
