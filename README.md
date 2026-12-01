# Mulligan

A Slay the Spire 2 mod that adds two buttons to the pause menu so you can retry
the encounter you are in without closing the game — and in co-op, only when
everyone agrees.

| Button | What it does |
| --- | --- |
| **Save Scum** | Replays the encounter exactly as it was. Same seed, same draws, same enemy behavior. The equivalent of Alt+F4 or Save and Quit, minus the quitting. |
| **Mulligan** | Replays the encounter with the combat randomness re-rolled, so you get a genuinely different fight. For when the encounter was not winnable, not just misplayed. |

In solo play the button acts immediately. In co-op it opens a vote, and the
retry happens only if **every** player agrees.

---


### The co-op vote

The host is the only authority.  Clients propose and answer.

Approval requires **every** player in the roster. One decline ends it; so does
the 30-second timeout. The proposer counts as a yes, since pressing the button is
consent, and they never see a prompt asking if they meant it.

---

## Prerequisites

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

## Known limitations

- A Mulligan shifts per-run RNG streams, so it changes later combat randomness in
  the same run too, not just this fight.
- Co-op retries pass through the lobby and take a few seconds.
- Finished fights and resolved events cannot be undone — only the encounter you
  are currently in, same as the game's own reload.
- The vote prompt identifies players by the last four digits of their net id.
  Steam display names are not exposed through the documented APIs; `VotePrompt.NameFor`
  is the single place to improve that if you find a reliable lookup.

## Prior art and credit

The RNG analysis this design rests on is Andy Tockman's write-up of correlated
randomness in Slay the Spire 2, and the `sts2-rng-fix` and Rewind mods'
documentation of how seed derivation has shifted between patches.
