using System;
using Godot;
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
/// the dark screen says which step it is on rather than pretending to be seamless.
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

    private const double PollSeconds = 0.25;
    private const double JoinAttemptSeconds = 1.0;

    /// <summary>When the countdown to giving up starts to be shown.</summary>
    private const double ShowCountdownAfterSeconds = 20.0;

    /// <summary>
    /// The host leaves once the clients have. If it left first they would be
    /// thrown out with a connection error while leaving by themselves. It does
    /// not wait past this for someone who is stuck.
    /// </summary>
    private const double HostLeaveLimitSeconds = 4.0;

    /// <summary>
    /// The game keeps a stopped host's Steam socket open for one more second. A
    /// new host started before then cannot listen on the same port: its lobby
    /// looks fine and nobody can connect to it. Counted from the moment the run
    /// is gone, so it overlaps the menu loading.
    /// </summary>
    private const double HostReopenDelaySeconds = 1.75;

    private readonly FadeOverlay _fade;

    private RetryPhase _phase = RetryPhase.Idle;
    private double _phaseElapsed;
    private double _menuSettled;
    private double _sinceLeft;
    private double _nextPoll;
    private double _nextJoinAttempt;
    private bool _hostLobbySeen;

    private ulong _startedMsec;
    private ulong _phaseStartedMsec;

    private string _stepKey = string.Empty;
    private double _stepElapsed;
    private LobbyStatus _lobby;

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
        _sinceLeft = 0;
        _hostLobbySeen = false;
        _lobby = default;
        _stepKey = string.Empty;
        _startedMsec = Time.GetTicksMsec();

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
                    if (HostMayLeave()) LeaveRun();
                }
                else if (_phaseElapsed > FadeTimeoutSeconds) Fail("the screen did not fade out");
                break;

            case RetryPhase.LeavingRun:
                TickLeaving(delta);
                break;

            case RetryPhase.Rejoining:
                TickRejoining(delta);
                break;

            case RetryPhase.FadingIn:
                if (_fade.IsClear) Enter(RetryPhase.Idle);
                break;
        }

        ReportProgress(delta);
    }

    private bool HostMayLeave()
    {
        if (!_wasHost || _phaseElapsed >= HostLeaveLimitSeconds) return true;
        return GameBridge.ConnectedClientCount() == 0;
    }

    private void TickLeaving(double delta)
    {
        if (!GameBridge.IsInRun())
        {
            _sinceLeft += delta;

            // The run state goes away before the menu scene arrives, and
            // Continue lives on the menu, so wait for both.
            if (GameBridge.IsAtMainMenu())
            {
                _menuSettled += delta;
                var socketFree = !_wasHost || _sinceLeft >= HostReopenDelaySeconds;
                if (_menuSettled >= MenuSettleSeconds && socketFree) { BeginReload(); return; }
            }
        }

        if (_phaseElapsed > LeaveTimeoutSeconds)
            Fail("the game did not return to the menu");
    }

    private void TickRejoining(double delta)
    {
        if (GameBridge.IsInRun())
        {
            if (GameBridge.IsRunSceneReady() && !GameBridge.IsGameLoading()) { Finish(); return; }
        }
        else if (_wasMultiplayer)
        {
            _nextPoll -= delta;
            _nextJoinAttempt -= delta;

            if (_nextPoll <= 0)
            {
                _nextPoll = PollSeconds;
                _lobby = GameBridge.ReadLobby();

                if (_wasHost && !HostLobbyHealthy(out var why)) { Fail(why); return; }

                // Clients cannot rejoin until the host has finished re-hosting,
                // so they keep trying rather than failing on the first attempt.
                if (!_wasHost && _nextJoinAttempt <= 0)
                {
                    _nextJoinAttempt = JoinAttemptSeconds;
                    GameBridge.RejoinHost(_hostNetId);
                }

                GameBridge.ReadyUpIfPossible(_wasHost);
            }
        }

        if (_phaseElapsed > RejoinLimit)
            Fail(_wasMultiplayer && !_wasHost
                ? "could not rejoin the host in time"
                : _wasMultiplayer ? "not everyone rejoined in time"
                : "the run did not reload");
    }

    private double RejoinLimit => _wasMultiplayer ? CoopRejoinTimeoutSeconds : RejoinTimeoutSeconds;

    /// <summary>Catch a dead lobby at once instead of sitting out the timeout.</summary>
    private bool HostLobbyHealthy(out string why)
    {
        why = string.Empty;

        if (!_lobby.Open)
        {
            why = "the lobby was closed";
            return !_hostLobbySeen;
        }

        _hostLobbySeen = true;
        why = "the game could not reopen its connection";
        return GameBridge.HostIsListening();
    }

    // ----------------------------------------------------------------- progress

    /// <summary>
    /// Tell the player which step we are on. The bar is tied to real steps: it
    /// creeps towards the end of the current one and cannot pass it until that
    /// step has actually finished.
    /// </summary>
    private void ReportProgress(double delta)
    {
        if (_phase is RetryPhase.Idle or RetryPhase.FadingIn) return;

        var (key, from, to, expected) = CurrentStep();

        if (key != _stepKey)
        {
            _stepKey = key;
            _stepElapsed = 0;
        }
        _stepElapsed += delta;

        var creep = 1.0 - Math.Exp(-_stepElapsed / expected);
        var text = Loc.T(key, _lobby.Present, _lobby.Expected);
        _fade.Report(text, from + (to - from) * creep, Hint());
    }

    private (string Key, double From, double To, double Expected) CurrentStep()
    {
        if (_phase is RetryPhase.FadingOut or RetryPhase.LeavingRun)
            return ("mulligan.step.leaving", 0.0, 0.3, 2.0);

        if (GameBridge.IsInRun() || !_wasMultiplayer)
            return ("mulligan.step.loading", _wasMultiplayer ? 0.75 : 0.3, 0.98, 3.0);

        if (_wasHost)
            return _lobby.Open && _lobby.Expected > 0
                ? ("mulligan.step.players", 0.45, 0.75, 6.0)
                : ("mulligan.step.reopening", 0.3, 0.45, 2.0);

        if (_lobby.Open) return ("mulligan.step.others", 0.65, 0.75, 3.0);

        return GameBridge.IsJoining
            ? ("mulligan.step.joining", 0.5, 0.65, 3.0)
            : ("mulligan.step.host", 0.3, 0.5, 5.0);
    }

    private string Hint()
    {
        if (!_wasMultiplayer) return string.Empty;

        if (_phase == RetryPhase.Rejoining && _phaseElapsed > ShowCountdownAfterSeconds)
            return Loc.T("mulligan.step.countdown", Math.Ceiling(Math.Max(0, RejoinLimit - _phaseElapsed)));

        return Loc.T("mulligan.step.handsoff");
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
        _nextPoll = 0;
        _nextJoinAttempt = 0;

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
        // Clients start trying from the next tick.

        Enter(RetryPhase.Rejoining);
    }

    private void Finish()
    {
        // The reseed itself is applied from the run-loaded lifecycle event in
        // Lifecycle.cs rather than here, so that it lands at the same moment on
        // every peer -- immediately after the game has restored each stream's
        // position and before anything draws a card.
        Log.Info($"{_kind} complete in {(Time.GetTicksMsec() - _startedMsec) / 1000.0:0.0}s.");
        _fade.Report(Loc.T("mulligan.step.loading"), 1.0, string.Empty);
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
        var now = Time.GetTicksMsec();
        if (_phase != RetryPhase.Idle && phase != _phase)
            Log.Info($"{_phase} took {(now - _phaseStartedMsec) / 1000.0:0.0}s.");

        _phase = phase;
        _phaseStartedMsec = now;
        _phaseElapsed = 0;
        _menuSettled = 0;
    }
}
