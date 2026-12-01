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

## Status

Early test build for game **v0.114.0**. Solo retries have been tested. Co-op
retries are written but **not yet tested**, so use a run you do not mind losing.

## Install

See [docs/INSTALL.md](docs/INSTALL.md). You need
RitsuLib from the Steam Workshop, and in co-op every player needs the same files.

## The co-op vote

The host is the only authority.  Clients propose and answer.

Approval requires **every** player in the roster. One decline ends it; so does
the 30-second timeout. The proposer counts as a yes, since pressing the button is
consent, and they never see a prompt asking if they meant it.

---

## Building from source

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
5. **ILSpy**, only for re-checking the mod after a game update: see
   [docs/VERIFICATION.md](docs/VERIFICATION.md). Get it from
   <https://github.com/icsharpcode/ILSpy>.

---

### Build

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

## Known limitations

- A Mulligan shifts per-run RNG streams, so it changes later combat randomness in
  the same run too, not just this fight.
- Save Scum always returns to the original fight, even after a Mulligan. So does
  quitting and continuing.
- Only fights can be retried.
- Co-op retries pass through the lobby and take a few seconds. Clients need to be
  Steam friends with the host to rejoin.
- Finished fights and resolved events cannot be undone — only the encounter you
  are currently in, same as the game's own reload.
- The vote prompt identifies players by the last four digits of their net id.
  Steam display names are not exposed through the documented APIs; `VotePrompt.NameFor`
  is the single place to improve that if you find a reliable lookup.

## Prior art and credit

The RNG analysis this design rests on is Andy Tockman's write-up of correlated
randomness in Slay the Spire 2, and the `sts2-rng-fix` and Rewind mods'
documentation of how seed derivation has shifted between patches.
