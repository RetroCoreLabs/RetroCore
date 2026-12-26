# Handoff prompt — paste this verbatim to the next LLM

---

You are taking over work on the **Macintosh IIci NuGet machine port**
in the RetroCore C# emulator at `E:\Dev\Repos\Ronny\RetroCore`. The
previous session ended with the RTC chip newly working, an
`AppleADBModem` class built and tested, and a full handoff document
prepared for you.

**Before doing anything else, read in this order:**

1. `C:\Users\ronny\.claude\CLAUDE.md` (global user rules — absolute honesty, no LINQ, no `foreach`, no AI attribution in commits, PowerShell on Windows, member ordering, etc.)
2. `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md` (project rules — no Claude in commits, PORT-STATUS sync after TODO changes, never mark "Done" without a verified boot anchor)
3. `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\HANDOFF.md` (the full handoff — current state, last 5 commits, what's done, what's left, coding constraints, files to read, next-task definition-of-done)
4. `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\TODO.md` (canonical status fence + 9-item roadmap)

**Your task this session: land item #1 from the TODO roadmap — wire
`AppleADBModem` into `MacIIciMachine`** in place of the stub `ADBModem`
(which is actually a CUDA chip and wrong for the IIci). The
`AppleADBModem` class already exists at
`src\Chips\RetroCore.Chips.Apple\src\ADB\AppleADBModem.cs`
with 25 green unit tests. The wiring steps are spelled out in
HANDOFF.md under "Concrete next task — wire AppleADBModem".

**Do NOT promise to reach Happy Mac in this session.** Per the user's
absolute-honesty rule: Happy Mac is a multi-iteration effort through
ADB → SCC → SCSI → RBV, with several Ghidra-disassembly blockers.
HANDOFF.md spells out the realistic scope. Your win condition is:
AppleADBModem wired, all 50 affected tests still green, and the
`RealRom_Boot_TracePcLandmarks` test either crosses **Phase 10 ADB
Init (ROM+0x444D2)** for the first time, OR produces a clear
diagnostic naming the next blocker.

**Hard reminders (full list in HANDOFF.md and the two CLAUDE.md files):**

- NO LINQ, NO `foreach`, NO closures on hot paths, NO `Action`/`EventArgs` — use named delegates.
- NO ROM-bypass patches. If the ROM expects a value, fix the chip/bus so it returns that value.
- NEVER modify a passing unit test to match new code.
- NEVER mention Claude or AI in git commit messages — absolute and non-negotiable.
- After ANY change inside `Nuget/RetroCore.Machines.*`, run
  `pwsh src\eng\scripts\sync-port-status.ps1`. If drift is reported, fix
  TODO.md first then re-run with `-Sync`.
- Always give full absolute file paths when referencing files in chat.
- PowerShell on Windows for shell — `cd /e/...` does NOT switch drives in MINGW bash.
- One blocker per commit. Don't bundle ADB + SCC + SCSI fixes.

**Start by running the takeover sanity check from the bottom of HANDOFF.md.**
If anything in that output diverges from what HANDOFF.md predicts (different
top commit, locked DLLs from a stale `testhost`, failing baseline tests),
STOP and ask the user before changing anything.
