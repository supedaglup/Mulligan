# Installing Mulligan (co-op test build)

This build is for testing co-op. Retrying in solo play has been tested. Retrying
in co-op has **not** been tested yet, so use a run you do not mind losing.

You need Windows, Slay the Spire 2 **v0.114.0**, and RitsuLib.

## Install

The easiest way is the Steam Workshop: subscribe to Mulligan and Steam offers
RitsuLib too. The steps below are for installing a test build by hand.

Every player in the lobby does all of this.

1. **Close the game.**
2. **Get RitsuLib.** In Steam, open Slay the Spire 2, click **Workshop**, search
   for **RitsuLib** and click **Subscribe**. Wait for the download to finish.
3. **Open the mods folder.** In your Steam library, right-click Slay the Spire 2,
   choose **Manage**, then **Browse local files**, and open the `mods` folder. If
   there is no `mods` folder, make one.
4. **Copy the mod in.** Open the zip and drag the `Mulligan` folder into `mods`.
   You should end up with:

   ```
   mods\Mulligan\Mulligan.dll
   mods\Mulligan\Mulligan.json
   ```

5. **Start the game** and allow mods if it asks.
6. **Check it worked.** Enter a fight and pause. **Save Scum** and **Mulligan**
   should be just above Save and Quit.

## Before you play together

- Everyone needs the **same Mulligan zip**, the same RitsuLib version, and the
  same other mods in the same order. The game refuses to connect players whose
  mods differ.
- To check the Mulligan version, hover over the loaded-mods text in the corner of
  the main menu. It shows as `Mulligan v0.1.3`.
- Everyone should be **Steam friends with the host**. Rejoining uses the same
  route as the game's Join Friends screen.

## What should happen

Press a button during a fight and everyone else is asked to agree. If anyone
declines, or 30 seconds pass, nothing happens. If everyone agrees:

1. The screen fades to black for each player.
2. Everyone leaves the run, the host first waiting a moment for the others.
3. The host reloads the saved run and the others rejoin on their own.
4. The fight starts again once everybody is back.

The dark screen shows a progress bar and says which step it is on. Please leave
the keyboard and mouse alone until it clears. If it
cannot finish within about 90 seconds, the screen comes back with a message. Then
recover by hand: the host picks **Multiplayer**, then **Load**, and everyone else
picks **Multiplayer**, then **Join**.

## What to test

| Test | What should happen |
| --- | --- |
| Host presses Save Scum, everyone agrees | Same fight, same opening hands as before |
| Host presses Mulligan, everyone agrees | Different opening hands |
| **After a Mulligan, look at the enemies and play a few turns** | **No desync: every player sees the same thing** |
| A client presses Mulligan | The host and the others are asked |
| Someone declines | Nothing happens to the run |
| Nobody answers | Cancelled after 30 seconds |
| Save Scum after a Mulligan | The original fight comes back |

## Reporting a problem

Say what you pressed, who was hosting, and what each player saw. The game's log
helps a lot: press **Windows+R**, type `%APPDATA%\SlayTheSpire2\logs`, press Enter,
and find `godot.log`. The lines that matter start with `MULLIGAN|`.

Copy just those lines rather than posting the whole file. The full log can
include your Windows user name and Steam ID.

## Uninstall

Close the game and delete the `Mulligan` folder from `mods`.
