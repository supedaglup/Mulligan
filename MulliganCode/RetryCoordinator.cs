using System;
using Mulligan.Net;
using Mulligan.Ui;

namespace Mulligan;

internal enum RetryPhase
{
    Idle,
    FadingOut,
    /// <summary>Save and Quit issued; waiting until we are actually out of the run.</summary>
    LeavingRun,
    /// <summary>Reload issued; waiting until we are back in a run.</summary>
    Rejoining,
    FadingIn,
}

/// <summary>
/// Carries out an approved retry.
///
/// SOLO
/// Save and Quit, then Continue. The game's own behaviour does the work: a save
/// made during an encounter resumes at the start of that encounter, which is
/// precisely the "restart the fight" semantics players get today by using Save
/// and Quit by hand, or by killing the process.
///
/// CO-OP
/// The same idea, but the round trip has to go through the lobby, because in
/// co-op only the host owns a save -- clients hold no run state of their own.
/// So the host saves, re-hosts that save, and the clients rejoin. This is the
/// scripted form of the recovery dance co-op groups already do by hand when
/// somebody disconnects. It is not instantaneous, and it is honest about that:
/// the fade covers the transition rather than pretending it is seamless.
///
/// FAILURE BEHAVIOUR
/// Every phase has a deadline. If a step does not complete, the coordinator
/// fades back in and tells the player what to do by hand. Leaving someone
/// staring at a black screen would be a far worse failure than an honest
/// message, so the fade is never left up.
/// </summary>
internal sealed class RetryCoordinator
{
    private const double FadeTimeoutSeconds = 5.0;
    private const double LeaveTimeoutSeconds = 20.0;
    private const double MenuSettleSeconds = 0.25;
    private const double RejoinTimeoutSeconds = 45.0;
    private const double CoopRejoinTimeoutSeconds = 90.0;
    private const double ClientRetryIntervalSeconds = 1.5;

    /// <summary>
    /// The host leaves after the clients do. If it left first they would be
    /// thrown out with a connection error while leaving by themselves.
    /// </summary>
    private const double HostLeaveDelaySeconds = 2.5;

    private readonly FadeOverlay _fade;

    private RetryPhase _phase = RetryPhase.Idle;
    private double _phaseElapsed;
    private double _menuSettled;
    private double _nextClientAttempt;

    private RetryKind _kind;
    private ulong _salt;
    private ulong _hostNetId;
    private bool _wasMultiplayer;
    private bool _wasHost;
    private string _roomKey = string.Empty;

    public RetryCoordinator(FadeOverlay fade) => _fade = fade;

    public bool Busy => _phase != RetryPhase.Idle;

    /// <summary>
    /// Begin an approved retry. <paramref name="salt"/> is zero for a Save Scum
    /// and non-zero for a Mulligan.
    /// </summary>
    public void Begin(RetryKind kind, ulong salt, ulong hostNetId)
    {
        if (Busy)
        {
            Log.Warn("A retry is already in progress; ignoring.");
            return;
        }

        _kind = kind;
        _salt = salt;
        _hostNetId = hostNetId;
        _wasMultiplayer = GameBridge.IsMultiplayer();
        _wasHost = GameBridge.IsHost();
        _roomKey = GameBridge.CurrentRoomKey();

        // Record before anything else: once Save and Quit fires, the run state
        // we would read this from is gone.
        MulliganStore.SetPending(kind, salt, _roomKey);

        Log.Info($"Starting {kind} for room {_roomKey} " +
                 $"({(_wasMultiplayer ? _wasHost ? "co-op host" : "co-op client" : "solo")}).");

        _fade.FadeOut(MulliganConfig.FadeSeconds);
        Enter(RetryPhase.FadingOut);
    }

    /// <summary>Drive the state machine. Call once per frame.</summary>
    public void Tick(double delta)
    {
        if (_phase == RetryPhase.Idle) return;

        _phaseElapsed += delta;

        switch (_phase)
        {
            case RetryPhase.FadingOut:
                if (_fade.IsOpaque)
                {
                    if (!_wasHost || _phaseElapsed >= HostLeaveDelaySeconds) LeaveRun();
                }
                else if (_phaseElapsed > FadeTimeoutSeconds) Fail("the screen did not fade out");
                break;

            case RetryPhase.LeavingRun:
                // The run state goes away before the menu scene arrives, and
                // Continue lives on the menu, so wait for both.
                if (!GameBridge.IsInRun() && GameBridge.IsAtMainMenu())
                {
                    _menuSettled += delta;
                    if (_menuSettled >= MenuSettleSeconds) { BeginReload(); break; }
                }
                if (_phaseElapsed > LeaveTimeoutSeconds)
                    Fail("the game did not return to the menu");
                break;

            case RetryPhase.Rejoining:
                if (GameBridge.IsInRun() && GameBridge.IsRunSceneReady() && !GameBridge.IsGameLoading())
                {
                    Finish();
                    break;
                }

                // Clients cannot rejoin until the host has finished re-hosting,
                // so they keep trying rather than failing on the first attempt.
                if (_wasMultiplayer && !GameBridge.IsInRun())
                {
                    _nextClientAttempt -= delta;
                    if (_nextClientAttempt <= 0)
                    {
                        _nextClientAttempt = ClientRetryIntervalSeconds;
                        if (!_wasHost) GameBridge.RejoinHost(_hostNetId);
                        GameBridge.ReadyUpIfPossible(_wasHost);
                    }
                }

                if (_phaseElapsed > (_wasMultiplayer ? CoopRejoinTimeoutSeconds : RejoinTimeoutSeconds))
                    Fail(_wasMultiplayer && !_wasHost
                        ? "could not rejoin the host in time"
                        : _wasMultiplayer ? "not everyone rejoined in time"
                        : "the run did not reload");
                break;

            case RetryPhase.FadingIn:
                if (_fade.IsClear) Enter(RetryPhase.Idle);
                break;
        }
    }

    // --------------------------------------------------------------- the phases

    private void LeaveRun()
    {
        if (!GameBridge.SaveAndQuitToMenu())
        {
            Fail("Save and Quit is unavailable on this game version");
            return;
        }
        Enter(RetryPhase.LeavingRun);
    }

    private void BeginReload()
    {
        GameBridge.ResetCoopReload();
        _nextClientAttempt = ClientRetryIntervalSeconds;

        if (!_wasMultiplayer)
        {
            if (!GameBridge.ContinueSingleplayerRun())
            {
                Fail("Continue is unavailable on this game version");
                return;
            }
        }
        else if (_wasHost)
        {
            if (!GameBridge.HostLoadFromSave())
            {
                Fail("re-hosting the co-op save is unavailable on this game version");
                return;
            }
        }
        else
        {
            // First attempt now; Tick retries on an interval.
            GameBridge.RejoinHost(_hostNetId);
        }

        Enter(RetryPhase.Rejoining);
    }

    private void Finish()
    {
        // The reseed itself is applied from the run-loaded lifecycle event in
        // Entry.cs rather than here, so that it lands at the same moment on
        // every peer -- immediately after the game has restored each stream's
        // position and before anything draws a card.
        Log.Info($"{_kind} complete.");
        _fade.FadeIn(MulliganConfig.FadeSeconds);
        Enter(RetryPhase.FadingIn);
    }

    /// <summary>Drop a transition in flight without reporting a failure.</summary>
    public void Abort()
    {
        _fade.Reset();
        Enter(RetryPhase.Idle);
    }

    private void Fail(string reason)
    {
        Log.Error($"Retry failed: {reason}.");
        MulliganStore.ClearPending();

        Toasts.Show(Loc.T(_wasMultiplayer ? "mulligan.failed.coop" : "mulligan.failed", reason));

        // Never leave the screen black.
        _fade.FadeIn(MulliganConfig.FadeSeconds);
        Enter(RetryPhase.FadingIn);
    }

    private void Enter(RetryPhase phase)
    {
        _phase = phase;
        _phaseElapsed = 0;
        _menuSettled = 0;
    }
}
