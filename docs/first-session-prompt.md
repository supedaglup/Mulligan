# First Claude Code session — prompt to paste

Copy everything in the fenced block below into Claude Code once you have this
repo open in VS Code. `CLAUDE.md` loads automatically, so the prompt only has to
set the order of work.

```text
Read CLAUDE.md first, then get this mod building and running. Work through the
stages in order and report back at each one instead of pushing straight through.

1. BUILD IT. Run the build yourself and fix what breaks. Expect failures in
   Net/VoteTransport.cs, MulliganStore.cs and Lifecycle.cs: the STS2RitsuLib
   namespace and the Sidecar descriptor shape are guesses. Inspect the actual
   STS2.RitsuLib NuGet package and correct the code against what is really
   there rather than guessing again. Also work out whether sts2.dll targets
   net8.0 or net9.0 and set TargetFramework accordingly.

2. CONFIRM THE ENTRY POINT. Nothing else matters if the game never calls into
   the DLL. Entry.cs covers several candidate contracts plus a module
   initializer, but none is confirmed. Open an installed Workshop mod's DLL in
   ILSpy and find how it exposes its entry point, then make ours match. This is
   row 15 of the README worksheet and it gates everything.

3. WORK THE WORKSHEET. Open the game's sts2.dll in ILSpy and confirm rows 1-14
   of the table in README.md. Add each confirmed name to the candidate list in
   GameBridge.cs or PauseMenuPatch.cs; do not replace the existing entries,
   since players on older game branches still need them. Do rows 1-4 and 13
   first: they gate the two buttons and the re-roll. Rows 11-12 only affect
   co-op, so leave them until solo play works.

4. FIRST RUN. Launch the game with mods enabled, then read the log lines
   starting MULLIGAN|. The startup line names every capability that failed to
   resolve. Tell me what it says before changing anything else.

5. TEST SOLO, following the Testing section of README.md. The two results that
   matter most: Save Scum must produce identical draws, and Mulligan must
   produce different ones. If Save Scum changes the draws, that is a bug in the
   salt handling, not in the re-roll.

Do not start on the known gaps listed in CLAUDE.md (settings UI, the dead
RequireUnanimous flag, hotkey, licence) until it builds, loads and works solo.

I am on Windows 10, I am a beginner, and I do not want to use a terminal. Run
builds and git operations yourself with your own tools, and when I need to do
something in an app, give me the menus and buttons to click.
```

## After it builds and runs solo

Co-op is the part that cannot be tested alone. You need a second machine or a
second Steam account, both with RitsuLib and Mulligan installed at the same
versions — the game refuses to connect players whose mod lists or load order
differ.

The co-op check that matters more than any other: after an approved Mulligan,
**both players must see the same opening hand.** If the hands differ, the salt
is not reaching both peers, and everything after that point is desynced.
