# Mulligan — working notes for Claude Code

A Slay the Spire 2 mod. Two pause-menu buttons retry the encounter you are in
without closing the game; in co-op the retry needs every player's agreement.

| Button | Behaviour |
| --- | --- |
| **Save Scum** | Replays the encounter exactly. Same seed, same draws. |
| **Mulligan** | Replays it with the combat RNG re-rolled, for an encounter that was unwinnable rather than misplayed. |

## Who you are working with

Windows 10, VS Code, **beginner, and does not want terminal steps.** So:

- Run builds and git operations yourself with your own tools. Do not hand over a
  command to paste.
- When something must happen in an app, give GUI directions — menus, buttons,
  keystrokes.
- Explain plainly. Say what a thing does before naming it.

## State of play

**This code has never been compiled or run against the game.** It was written
against community API documentation, not a decompiled `sts2.dll`.

Expect the first build to fail in the three files that talk to RitsuLib —
`Net/VoteTransport.cs`, `MulliganStore.cs`, `Lifecycle.cs` — because the
namespace (`STS2RitsuLib`) and the Sidecar descriptor shape are guesses. Those
compile errors are the fastest route to the real API. Fix them from what the
compiler says, not from what the comments assume.

## Layout

```
Mulligan.json            manifest (id, deps, affects_gameplay: true)
Mulligan.csproj          plain class library; references sts2.dll from the game install
Directory.Build.props    Sts2Path lives here — the one path to edit
MulliganCode/
  Entry.cs               entry point; several candidate contracts + module initializer
  Bootstrap.cs           startup order
  GameBridge.cs          >>> ALL game-internal reflection lives here <<<
  GameBridge.Players.cs  co-op roster resolution
  Reflect.cs             tolerant reflection helpers
  RetryPolicy.cs         the single gate on whether a retry is allowed now
  RetryCoordinator.cs    phase machine: fade, Save and Quit, reload, fade back
  ReseedService.cs       the RNG re-roll
  MulliganStore.cs       remembers an approved retry across the reload
  Lifecycle.cs           where the re-roll is applied, via RitsuLib lifecycle events
  MulliganRunner.cs      the one Node added to the scene tree; drives the clocks
  MulliganConfig.cs      settings — currently code-only, see Known gaps
  Net/VoteProtocol.cs    six message types + hand-rolled wire format
  Net/VoteSession.cs     the consensus state machine
  Net/VoteTransport.cs   RitsuLib Sidecar plumbing
  Ui/PauseMenuPatch.cs   clones menu buttons, relinks controller focus
  Ui/VotePrompt.cs       the consent prompt
  Ui/FadeOverlay.cs      fade to black
  Ui/Loc.cs              strings, in code (English + Simplified Chinese)
  Ui/Toasts.cs           brief notifications
```

## Design invariants — do not "improve" these

These exist for reasons that are not obvious from the code alone. Changing one
without understanding why it is there will produce a mod that desyncs co-op or
silently corrupts runs.

1. **Save Scum must never touch the RNG.** It is a salt of `0`, and
   `ReseedService.Apply` returns early on zero. If a Save Scum changes the
   draws, that is the bug.

2. **Only the host mints the salt.** If two peers each generated one, their RNG
   streams diverge the instant a retry lands. Clients propose and answer; they
   never decide and never generate.

3. **Advance the RNG through the game's own `Rng` wrapper, never the underlying
   `System.Random`.** The save stores each stream's *call count* and replays it
   on load — position is the state. Going through the wrapper keeps that counter
   correct so the next save records the new position. Reaching past it desyncs
   co-op and corrupts resume.

4. **Never reimplement the game's seed hash.** That is the part that moves
   between patches: v0.109 changed it from `int` to `ulong` XxHash64. Burning
   rolls is version-stable; rederiving seeds is not. This is why we advance
   position rather than reseed.

5. **`MulliganStore.TryClaim` is single-shot by design.** Two lifecycle events
   race to apply the pending re-roll and the first one wins. Applying twice
   would double every offset, and peers may not fire the two events in the same
   order — so a double-apply is a desync.

6. **Reflection candidate lists are append-only.** When you confirm a real name
   in ILSpy, *add* it; players on older game branches still need the old ones.

7. **Fail soft, never throw.** A missing capability disables a button with a
   reason in its tooltip and logs which lookup failed. `sts2-rng-fix` is
   discontinued because it throws on current builds — that is the outcome this
   design is avoiding.

8. **Never leave the screen black.** Every phase in `RetryCoordinator` has a
   deadline and fades back in with an explanation if it stalls.

9. **No vote if the roster is unknown.** `RetryPolicy` refuses rather than
   guessing a player count. Guessing two in a four-player lobby would retry
   against two people's wishes — the exact harm the mod exists to prevent.

10. **Unanimity, and the proposer counts as a yes.** One decline ends it; so
    does the timeout. The proposer never sees a prompt about their own click.

## Things not to do

- **Do not copy code from [Quick Restart](https://github.com/erasels/StS2-Quick-Restart).**
  It is GPL-3.0 and solves the solo half well, so it is worth *reading* — but
  Mulligan is clean-room and must stay that way, or it inherits GPL-3.0.
- **Do not add a `.pck` or the Godot SDK.** The mod deliberately ships no
  assets: strings are in `Ui/Loc.cs` and buttons are clones of the menu's own,
  so they inherit the game's theme. That is what removes the MegaDot install and
  the Godot export step from the workflow.
- **Do not move game-internal reflection out of `GameBridge`.** One file to fix
  after a game update is the entire point.
- **Do not widen the re-rolled stream list** to reward, shop, map or relic
  streams. A Mulligan gives a different fight, not a different run.

## Building

`Ctrl+Shift+B`, or the `Build Mulligan` task. It compiles and copies
`Mulligan.dll` + `Mulligan.json` into `<game>\mods\Mulligan\`, so build is also
deploy. Then launch via **Play with Mods**.

Two likely first-build stumbles:

- *Cannot find the game folder* → uncomment `Sts2Path` in
  `Directory.Build.props`. No quotes, backslashes.
- *Assembly version complaints* → change `net8.0` to `net9.0` in
  `Mulligan.csproj`. Which one `sts2.dll` targets is unconfirmed.

Needs the .NET SDK 9 and a Workshop subscription to RitsuLib.

## Known gaps

Beyond the 15-row verification worksheet in `README.md`:

- **No settings UI.** `MulliganConfig` is plain static fields. Nothing registers
  them with RitsuLib's settings page and nothing loads or saves them, so players
  cannot change the vote timeout, fade length or re-roll spread.
- **`RequireUnanimous` is dead config** — never read; unanimity is hardcoded in
  `VoteSession.OnBallotReceived`.
- **No hotkey.** Pause menu only.
- **Players are identified by the last four digits of their net id** in the vote
  prompt. Steam display names are not exposed through the documented APIs;
  `VotePrompt.NameFor` is the single place to improve this.
- **No licence chosen.** MIT is the usual choice for STS2 tooling. Nothing
  obliges GPL, since no Quick Restart code was used.
- **No tests**, and no practical way to unit-test the parts that matter without
  the game's assemblies. The wire format in `Net/VoteProtocol.cs` and the offset
  derivation in `ReseedService` are the two pieces that *are* testable in
  isolation, and the two where a silent bug is most costly.

## Logging

Everything is prefixed `MULLIGAN|`, so the game log can be filtered. The startup
line lists exactly which capabilities failed to resolve — read it first when
something does not work, before reading any code.
