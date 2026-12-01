# Mulligan

A Slay the Spire 2 mod that adds two buttons to the pause menu so you can retry
the encounter you are in without closing the game — and in co-op, only when
everyone agrees.

| Button | What it does |
| --- | --- |
| **Save Scum** | Replays the encounter exactly as it was. Same seed, same draws, same enemy behaviour. The equivalent of Alt+F4 or Save and Quit, minus the quitting. |
| **Mulligan** | Replays the encounter with the combat randomness re-rolled, so you get a genuinely different fight. For when the encounter was not winnable, not just misplayed. |

In solo play the button acts immediately. In co-op it opens a vote, and the
retry happens only if **every** player agrees.

---

## Status: read this first

This is a complete, structured implementation, but it has **not been compiled or
run against the game yet** — it was written against community documentation of
the modding APIs rather than against a decompiled `sts2.dll`.

What that means in practice:

- Everything that uses a **documented library API** (the manifest, the RitsuLib
  Sidecar vote channel, lifecycle events, the mod data store, Harmony) should be
  close to correct.
- Everything that touches the **game's own internals** is resolved by reflection
  in `GameBridge.cs` and `PauseMenuPatch.cs`, with a list of candidate names per
  lookup. Some of those names are educated guesses. The
  [verification worksheet](#verification-worksheet) below is the list of things
  to confirm in ILSpy, and it is the main work left.

The design deliberately fails soft: a name that no longer resolves disables the
affected button with a reason in its tooltip and logs which capability went
missing, rather than throwing. That is not decoration — the closest prior art
for touching this game's RNG, `sts2-rng-fix`, is discontinued precisely because
it throws on current builds.

---

## How it works

### Retrying an encounter

The mod does not snapshot or rewind anything. It does not need to: Slay the
Spire 2 only autosaves on entering a room, which is exactly why Alt+F4 has always
worked as a retry. Save and Quit during a fight writes a save that resumes at the
*start* of that fight.

So a retry is just: fade to black → Save and Quit → load again → fade in. The
game does the work. That is what keeps the mod non-intrusive — it patches no
gameplay logic at all, only the pause menu.

### Re-rolling the randomness

This is the interesting part. A run builds about a dozen named RNG streams
(`Shuffle`, `MonsterAi`, `CombatCardGeneration`, …), each seeded from the run
seed plus a hash of the stream's name, each wrapping a plain `System.Random`.

Crucially, **the save file does not store generator state — it stores how many
times each stream has been called**, and on load the game recreates each stream
and burns that many rolls. Position *is* the state.

That gives a clean lever: to change the fight, advance the combat streams to a
different position. Mulligan derives a per-stream offset from a 64-bit salt and
burns that many rolls through the game's own `Rng` wrapper.

Three reasons this beats reseeding:

1. It is the same mechanism the engine already applies to itself on every load.
2. It never touches seed derivation — the part that actually moves between
   patches. (v0.109 changed the seed hash from `int` to `ulong` XxHash64. Code
   that reimplements the hash breaks on patches like that; code that only burns
   rolls does not.)
3. Going through the wrapper keeps the call counter correct, so the next save
   records the new position and every peer stays in step. Reaching past it into
   `System.Random` would desync co-op immediately.

Reward, shop, map and relic streams are deliberately left alone — a Mulligan
should give you a different fight, not a different run.

**The honest limitation:** the streams are per-run, not per-encounter. Shifting a
stream's position also changes that stream's later rolls in the same run. There
is no way around that short of rebuilding the game's RNG model, because position
is the state. A Mulligan diverges future combat randomness as well as the
current fight. That is the trade for escaping an unwinnable encounter.

### The co-op vote

The host is the only authority. It alone assigns vote ids, decides the outcome,
and mints the re-roll salt. Clients propose and answer, nothing more.

That is not politeness, it is determinism: if two peers each generated their own
salt, their RNG streams would diverge the moment the retry landed. One salt,
minted once, broadcast to everyone.

The network topology helps enforce it — RitsuLib's Sidecar lets a client send
only to the host, and only the host can broadcast, so a client cannot forge a
commit to its peers. The role checks in `VoteSession` are belt and braces on top.

Approval requires **every** player in the roster. One decline ends it; so does
the 30-second timeout. The proposer counts as a yes, since pressing the button is
consent, and they never see a prompt asking if they meant it.

One stroke of luck: the game already refuses to connect players whose mod lists
or load order differ, so everyone in a lobby is guaranteed to have Mulligan
installed. The vote never has to cope with a peer that cannot answer.

### Co-op is not seamless, and does not pretend to be

In co-op only the host owns a save; clients hold no run state. So the retry has
to go through the lobby: the host saves and re-hosts that save, and the clients
rejoin. It is the scripted form of the recovery dance co-op groups already do by
hand when someone disconnects.

It takes a few seconds and the fade covers it. If a step stalls, every phase has
a deadline and the mod fades *back in* with a message telling you to use Save and
Quit by hand. Nobody gets left on a black screen.

---

## Prerequisites

All GUI, no command line.

1. **.NET SDK 9** — download the Windows x64 installer from
   <https://dotnet.microsoft.com/download/dotnet/9.0> and run it. Restart VS Code
   afterwards so it notices.
2. **VS Code** with the **C# Dev Kit** extension. Open the Extensions sidebar
   (the four-squares icon), search `C# Dev Kit`, click Install. VS Code will
   suggest it automatically when you open this folder.
3. **RitsuLib** — subscribe on the Steam Workshop. Mulligan depends on it at
   runtime, and so will everyone you play co-op with.
4. **Slay the Spire 2**, obviously. Launch it once with **Play with Mods** so the
   `mods` folder exists.
5. **ILSpy** (for the verification pass) — <https://github.com/icsharpcode/ILSpy>.
   Grab the self-contained zip from Releases and unzip it; no installer needed.

---

## Building

1. Open this folder in VS Code (**File → Open Folder**).
2. Press **Ctrl+Shift+B**.

That is the whole build. It compiles `Mulligan.dll` and copies it with
`Mulligan.json` straight into `<game>\mods\Mulligan\`, so build *is* deploy.

If the build reports it cannot find your game folder, open
`Directory.Build.props`, uncomment the `Sts2Path` line, and set it to the folder
containing `SlayTheSpire2.exe`. No quotes, backslashes. That is the only line in
the build you should ever need to touch.

Then launch via **Play with Mods** and enable Mulligan in the mod list.

> There is no Godot project and no `.pck`. The mod ships no assets — the UI
> strings live in `Ui/Loc.cs` and the buttons are clones of the menu's own
> buttons, so they inherit the game's fonts and theme for free. That removes the
> MegaDot install and the Godot export step from your workflow entirely.

---

## Verification worksheet

This is the remaining work. Open `<game>\sts2.dll` in ILSpy and confirm each row.
Every lookup takes a **list** of candidate names and tries them in order, so
**add** the correct name, don't replace the list — players on older branches
still need the old ones.

| # | Where | Confirm | Search ILSpy for |
| --- | --- | --- | --- |
| 1 | `GameBridge.Probe` | The run singleton type and its `Instance` member | `RunManager` |
| 2 | `GameBridge.Probe` | The RNG stream enum and its members | `RunRngType` |
| 3 | `GameBridge.Probe` | The `Rng` wrapper type | `Rng` |
| 4 | `GameBridge.ResolveRngRollMethod` | The method that consumes exactly one roll | methods on `Rng` |
| 5 | `GameBridge.RunState` | How to reach live run state off `RunManager` | `RunState`, `CurrentRun` |
| 6 | `GameBridge.FindRngStream` | Whether streams are a dictionary, an array, or named fields | usages of `RunRngType` |
| 7 | `GameBridge.CurrentRoomKey` | Members for seed, act index, current node | `Seed`, `CurrentActIndex` |
| 8 | `GameBridge.PlayerNetIds` | The co-op player collection and each player's net id | `Players` on run state |
| 9 | `GameBridge.SaveAndQuitToMenu` | What the pause menu's Save and Quit calls | `SaveAndQuit` |
| 10 | `GameBridge.ContinueSingleplayerRun` | What the main menu's Continue calls | `ContinueRun`, `LoadRun` |
| 11 | `GameBridge.HostLoadFromSave` | Re-hosting a co-op save | `StartRunLobby`, `BeginRunLocally` |
| 12 | `GameBridge.RejoinHost` | Joining a host by net id | `JoinLobby` |
| 13 | `PauseMenuPatch.Install` | The pause menu type and its open/`_Ready` hook | `PauseMenu` |
| 14 | `VoteTransport` | RitsuLib's Sidecar type names and whether descriptors use init properties or a constructor | the `STS2.RitsuLib` package |
| 15 | `Entry` | How the loader actually enters a mod DLL | another working mod's entry class |

Rows 1–4 and 13 gate the headline features. Rows 11–12 gate co-op only. Row 15
gates everything, so confirm it first — check how an existing DLL-only Workshop
mod exposes its entry point.

Run the game with the mod enabled and read the log for lines starting
`MULLIGAN|`. The startup line lists exactly which capabilities failed to resolve,
which turns this table into a checklist rather than a guessing game.

---

## Testing

Test in this order. Do not skip to co-op.

**Solo, Save Scum.** Start a run, enter a fight, play a few cards, note your
hand. Pause → Save Scum. You should land back at the start of the fight with
*identical* draws. If the draws differ, Save Scum is wrongly re-rolling — check
that `ReseedService.Apply` is getting salt `0`.

**Solo, Mulligan.** Same fight, note the opening hand. Pause → Mulligan. The
opening hand and enemy behaviour should differ. Mulligan again — different again.
If nothing changes, rows 2, 3, 4 and 6 of the worksheet are the suspects.

**Solo, nothing in progress.** Pause on the map. Both buttons should be greyed
out with a reason in the tooltip.

**Co-op, two players, agree.** Both subscribe to RitsuLib and install Mulligan.
One proposes; the other should see the prompt. Agree, and both should land back
at the fight start. **Verify both players see the same opening hand** — if they
diverge, the salt is not reaching both peers, and that is the one bug that
matters most.

**Co-op, decline.** Propose, decline. The run should carry on untouched, with a
toast on both ends.

**Co-op, ignore.** Propose, let it time out. Same thing, after 30 seconds.

**Co-op, four players.** Confirm the roster is read correctly — the vote must
wait for all four. If `PlayerNetIds` comes back short, the mod would retry
against someone's wishes, which is the exact failure it exists to prevent.
`RetryPolicy` refuses to open a vote when the roster looks wrong, so a greyed-out
button here is the safe outcome, not a regression.

---

## Known limitations

- A Mulligan shifts per-run RNG streams, so it changes later combat randomness in
  the same run too, not just this fight. Explained above; inherent to the design.
- Co-op retries pass through the lobby and take a few seconds.
- Finished fights and resolved events cannot be undone — only the encounter you
  are currently in, same as the game's own reload.
- The vote prompt identifies players by the last four digits of their net id.
  Steam display names are not exposed through the documented APIs; `VotePrompt.NameFor`
  is the single place to improve that if you find a reliable lookup.
- Early Access. Expect to revisit the worksheet after game updates.

## Prior art and credit

[Quick Restart](https://github.com/erasels/StS2-Quick-Restart) (erasels, GPL-3.0)
already does the solo half of this well, and disables itself in multiplayer.
Mulligan is written from scratch and shares no code with it, but it is worth
reading, and worth saying plainly that the solo use case was solved first there.

The RNG analysis this design rests on is Andy Tockman's write-up of correlated
randomness in Slay the Spire 2, and the `sts2-rng-fix` and Rewind mods'
documentation of how seed derivation has shifted between patches.

## Licence

Pick one before publishing. MIT is the usual choice for STS2 tooling and is what
`sts2-rng-fix` uses. You are not bound by Quick Restart's GPL-3.0, because no
code was taken from it.
