# TASK: Atari ST port — execute the phase plan, starting at Phase 0

You are continuing work in the RetroCore repo at `E:\Dev\Repos\Ronny\RetroCore`.
Working directory: `E:\Dev\Repos\Ronny\RetroCore\Nuget`. Platform: Windows / PowerShell.

## Read these BEFORE writing any code

1. **The authoritative plan** (read it completely — it contains the verified audit,
   the phase list, the I/O map, and the test policy):
   `E:\Dev\Repos\Ronny\RetroCore\DOCS\Architecture\atarist-machine-port-briefing.md`
2. Skills (invoke them): `/retrocore-csharp`, `/csharp-xml-comments`,
   `/retrocore-machine-integration`. Load `/retrocore-chip-cli-decoration` when touching
   chips and `/retrocore-keyboard-input` when touching input.
3. The existing code you are improving (do NOT start from scratch — the port exists and
   is partially wrong, not absent):
   - `src\Machines\Atari\RetroCore.Machines.AtariST\src\AtariSTMachine.cs`
   - `src\Chips\RetroCore.Chips.Atari\src\` (Shifter, DMA, IKBD)

## Hard constraints (user directives — violating any of these is a failed task)

- **No text mentioning MAME or Hatari in ANY shipped artifact**: no code comments, XML
  docs, READMEs, CHANGELOGs, test names, or commit messages. Cite chip datasheets and
  Atari hardware documentation instead. The reference emulators
  (`E:\Dev\Emulators\mame`, `E:\Dev\Emulators\68k\hatari`) are private verification
  oracles only — consult them freely, never credit them in deliverables.
- **C# standard naming** per the RetroCore coding standards — never transliterate
  identifiers from reference code.
- **MachineBuilder is the only composition path.** No `AttachMemoryDevice` after
  `Build()` (the current code does this — fix it). If the builder can't express a need,
  extend the builder; never sidestep it. Never subclass `ISystemBus`.
- **Every chip is scheduler-registered** at its native frequency. No manual
  `chip.Tick()` calls in the Run loop (the current code does this — fix it).
- No LINQ, no `foreach`, no `async`, no FluentAssertions, no `Microsoft.Extensions.Logging`
  (use the purpose-built `Logger`). `[Flags]` enums use `1 << n` notation.
- **No hacks**: no TOS ROM patches, no fake register values, no error swallowing.
  If TOS stalls, find the hardware behaviour that's wrong and fix the producer.
- **Never modify existing unit tests** to make code pass — failing tests mean the code
  is wrong. Run all tests yourself (`dotnet test`); never ask the user to run them.
- Comments: rich and preserved. XML docs on every public type/member. Machine classes
  use `#region` banners with every address constant cited.
- Commits: `git commit -m "..." -- <explicit paths>` (multi-agent repo — never bare
  `git add`). No AI attribution of any kind. No branches.
- After ANY change under `Nuget\RetroCore.Machines.*\`:
  run `pwsh src\eng\scripts\sync-port-status.ps1` (then `-Sync` if drift) before
  reporting done.
- `dotnet format` before committing. Build must be warning-clean
  (`TreatWarningsAsErrors`).

## Verified facts you can rely on (audited 2026-06-12 — details in the briefing §1)

- TOS ROM: `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\tos.img`
  = TOS 2.06, 256 KB, base `$E00000`, reset PC `$E00030`.
- The machine is already attached to `src\Apps\RetroCore.Cli` (uncommitted csproj
  change) and `machine.start atarist` attaches.
- **Live symptom 1:** `cpu.pc` parks at `0x100000` with `FF FF / ILLEGAL`. This is the
  fingerprint of "no TOS ROM loaded" (parameterless ctor loads nothing; reset vectors
  come from zeroed RAM; CPU executes 0x0000 through 1 MB RAM and falls off RAM-top into
  0xFF open bus). The CPU reset path is NOT broken.
- **Live symptom 2:** black screen. Verified cause: `AtariSTShifter` never overrides
  `Tick()`, never latches `HasNewFrame`, never fires `OnVsync`, and is not
  scheduler-registered, so the host never blits.
- The `phase: done / boots: yes` fence in the package TODO.md is FALSE — your first
  job is making the recorded status honest.

## Start with Phase 0 (briefing §6) — summary of its tasks

1. Re-fence `Machines.AtariST\TODO.md` to `phase: in-progress / boots: unverified`,
   move the package out of "Already done" in `src\PORT-STATUS.md`, run the sync script.
2. Parameterless ctor auto-resolves the TOS ROM via `MachineBase.TryLoadFirmwareByFilename`
   (Sun3Machine / Sun4mMachine are the canonical shape), falling back gracefully when
   the file is absent. After the fix, `cpu.pc` must start at `$E00030`.
3. Display bring-up, Sun3 as the pattern (`Sun3Machine.cs:642`):
   `AtariSTShifter.Tick()` override latches `HasNewFrame` + fires VSync (NO rendering in
   `Tick()` — rendering stays lazy in `GetDisplayBuffer()`); machine registers the
   Shifter with the scheduler at 50 Hz field rate via `RegisterDeviceByFrequency`.
   Verify `display.status` shows `FrameCount` ticking at ~50 Hz — not 0 and not
   millions/sec.
4. Instrumented baseline boot of TOS 2.06: trace where execution parks/derails, write a
   dated baseline note under the machine package's `docs\` folder (PC, last I/O
   accesses, IRQ state).

**Phase 0 exit gate** (from the briefing — all must hold): status files truthful;
`machine.start atarist` boots with `cpu.pc` executing in ROM (start `$E00030`, never
parked at `$100000`); `display.status` reports `IGraphicsMachine: yes` + field-rate
`FrameCount`; `host.screenshot` works; baseline stall point documented; build clean;
all tests green; `dotnet format` clean; sync script run.

Then continue with Phase 1 (MachineBuilder + scheduler conformance) and onward,
phase by phase, per the briefing. Do not skip phases or reorder gates.

## How to verify live

Start the runner before using the retrocore/dap MCP tools:
`dotnet run -c Release --project src\Apps\RetroCore.Cli -- --mcp --dap`
(Release = fresh build, avoids stale DLLs). Then `machine.start atarist`, `cpu.pc`,
`display.status`, `host.screenshot`, `chip.list`. The DAP MCP (port 4711) gives
breakpoints/stepping/memory reads for the baseline trace.

## Reporting rules

Absolute honesty. Separate "what I verified" from "what I suspect". Never claim a boot
milestone without a test or a live observation backing it. Give full absolute paths for
every file you create or modify, including markdown. Do not stop to ask permission to
continue — proceed through the phase until its exit gate is met or a genuine blocker
(missing media, ambiguous hardware behaviour) forces a question.
