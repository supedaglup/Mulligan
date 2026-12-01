# Verification worksheet

Every row was checked against game **v0.114.0**. Rows 11 and 12 match the game's code
but have not been run in a real co-op session yet. Recheck these after a game
update.

Open `<game>\data_sts2_windows_x86_64\sts2.dll` in ILSpy and confirm each row.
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
| 11 | `GameBridge.HostLoadFromSave` | Re-hosting a co-op save | `NMultiplayerSubmenu.StartLoad` |
| 12 | `GameBridge.RejoinHost` | Joining a host by net id | `NMainMenu.JoinGame` |
| 13 | `PauseMenuPatch.Install` | The pause menu type and its open/`_Ready` hook | `PauseMenu` |
| 14 | `VoteTransport` | RitsuLib's Sidecar type names and whether descriptors use init properties or a constructor | the `STS2.RitsuLib` package |
| 15 | `Entry` | How the loader actually enters a mod DLL | another working mod's entry class |

Rows 1–4 and 13 gate the headline features. Rows 11–12 gate co-op only. Row 15
gates everything, so confirm it first — check how an existing DLL-only Workshop
mod exposes its entry point.

Run the game with the mod enabled and read the log for lines starting
`MULLIGAN|`. The startup line lists exactly which capabilities failed to resolve,
which turns this table into a checklist rather than a guessing game.
