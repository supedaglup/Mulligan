# Mulligan

A Slay the Spire 2 mod that adds two buttons to the pause menu so you can retry
the fight you are in without closing the game. Co-op compatible.

| Button | What it does |
| --- | --- |
| **Save Scum** | Replays the fight exactly as it was: same draws, same enemy behaviour. The equivalent of Save and Quit then Continue, minus the menus. |
| **Mulligan** | Replays the fight with the combat randomness re-rolled, so you get a genuinely different fight. For when the encounter was not winnable, not just misplayed. |

---

## Status

Early test release for game **v0.114.0**, currently on Steam's public beta
branch.

## Install

 see [docs/INSTALL.md](docs/INSTALL.md).

In co-op, every player needs Mulligan and the same set of mods. The game
refuses to connect players whose mods differ.

---

## Using it

Pause during a fight. The two buttons sit just above **Save and Quit**

**Solo:** the screen fades out, the run reloads at the start of the fight, and
the screen fades back in. It takes a few seconds.

**Co-op:** everyone else is asked to agree, with a 30-second timer. If anyone
declines or the time runs out, nothing happens. If everyone agrees, every player
leaves the run, the host reopens the lobby, and the others rejoin on their own.
A progress screen shows each step. If a step stalls, the screen comes back with
a message rather than leaving you on a black screen.

---

## How it works

### Retrying a fight

Slay the Spire 2 autosaves when you enter a room. A save scum retry functions exactly
the same as simply closing the game and restarting the room encounter.

### Re-rolling the randomness

A run has a dozen named random number streams. To give
you a different fight, Mulligan advances the combat streams to a new position,
by an amount derived from a random 64-bit value, just after the save loads.

- It goes through the game's own random number code, so the next save records
  the new position correctly and every player stays in step.
- Reward, shop, map and relic streams are left alone. A Mulligan gives you a
  different fight, not a different run.

The streams are per run, not per fight, so a Mulligan also changes later combat
randomness in the same run. That is the trade for escaping an unwinnable fight.

### The co-op vote

The host is the only authority: it opens the vote, decides the outcome, and
picks the random value for a Mulligan. Clients only propose and answer.

Vote messages travel over RitsuLib's side channel, outside the game's own action
queue, so a vote never interferes with play.


## Compatibility notes

- **RitsuLib** is required.

## Known limitations

- A Mulligan changes later combat randomness in the same run too.
- Co-op retries pass through the lobby and take a few seconds. Players need to be
  Steam friends with the host to rejoin automatically.
- The vote prompt names players by the last four digits of their network ID.

## Reporting problems

Open an issue with what you pressed, who was hosting, and what each player saw.
The game's log helps most: press **Windows+R**, type
`%APPDATA%\SlayTheSpire2\logs`, and open `godot.log`. Copy the lines starting
`MULLIGAN|`. Please do not post the whole file: it includes your Windows user
name and Steam ID.

---

## Building from source

1. Install the **.NET SDK 9** from <https://dotnet.microsoft.com/download/dotnet/9.0>.
2. Install **VS Code** with the **C# Dev Kit** extension.
3. Subscribe to **RitsuLib** on the Steam Workshop.
4. Open this folder in VS Code and press **Ctrl+Shift+B**.

The build compiles `Mulligan.dll` and copies it, with `Mulligan.json`, into the
game's `mods\Mulligan` folder. If it cannot find the game, set `Sts2Path` in
`Directory.Build.props` to the folder containing `SlayTheSpire2.exe`.

There is no Godot project and no `.pck`. The UI strings live in `Ui/Loc.cs`, and
the buttons are copies of the menu's own buttons, so they match the game's look.

After a game update, [docs/VERIFICATION.md](docs/VERIFICATION.md) lists every
game name the mod relies on and where to check it.

## Prior art and credit

The RNG analysis this design rests on is Andy Tockman's write-up of correlated
randomness in Slay the Spire 2, and the `sts2-rng-fix` and Rewind mods'
documentation of how seed derivation has shifted between patches.
