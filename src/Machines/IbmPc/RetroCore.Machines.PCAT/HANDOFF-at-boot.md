# HANDOFF — PC/AT (pcat286) boot bring-up

**Goal:** make `pcat286` boot DOS with a real Award AT BIOS — i.e. pass the Award POST
"TESTING PROCESSOR EXCEPTION INTERRUPTS" step, reach `INT 19h`, load the boot sector, and
run PC-DOS to the "Current date" prompt.

**Date of handoff:** 2026-06-26. Written after a device-side work batch + a parallel CPU
protected-mode rework (in progress).

---

## 0. READ THESE FIRST (authoritative context)

- `src/CPU/RetroCore.CPU.Intelx86/DOCS/80286-80386-mode-handling-analysis.md`
  — the full, dosbox-x-validated divergence analysis of the 286/386 mode model (real,
  286-protected, 386-protected, V86) and the IOPL/NT/EFLAGS gap. The worklist.
- `src/CPU/RetroCore.CPU.Intelx86/DOCS/80286-80386-mode-fix-prompt.md`
  — the phased implementation plan (Phase 1 IOPL/NT → 2 privilege #GP → 3 286 descriptor
  validation → 4 reset/mode-flag → 5 386 D/B → 6 V86).
- `src/Machines/IbmPc/RetroCore.Machines.PCAT/TODO.md` — the live status fence + every
  device fix already landed + the deferred list.
- Reference: dosbox-x at `E:\Dev\Emulators\x86\dosbox-x\src` (cpu/cpu.cpp, paging.cpp,
  include/regs.h, include/cpu.h, hardware/*.cpp). Cite file:line for every behavioural change.

---

## 1. CURRENT BUILD STATE — ⚠️ CPU DOES NOT COMPILE (fix this FIRST)

As of this snapshot `RetroCore.CPU.Intelx86` fails to build:

```
InstructionsString.cs: CS0103 'StosDwordOnce' / 'LodsDwordOnce' / 'ScasDwordOnce'
  (and earlier 'MovsDwordOnce' / 'CmpsDwordOnce') do not exist in the current context.
```

This is a **mid-refactor**: the 32-bit (dword) variants of the REP string ops are being
added (`MovsByteOnce`/`MovsWordOnce` exist → `MovsDwordOnce` is the new sibling). At snapshot
time `Movs`/`Cmps` dword helpers were defined (lines ~160/~262) but `Stos`/`Lods`/`Scas`
dword helpers were still dangling. **First task: get a clean compile** — finish the three
missing `*DwordOnce` helpers following the exact `*ByteOnce`/`*WordOnce` pattern already in
the file (operate on `EAX`/full-32-bit, `delta = ±4`, honour direction flag), OR revert the
dword call sites if the refactor is being abandoned.

**Consequence you MUST know:** because the CPU did not build, `dotnet test` on PCAT silently
ran against **stale cached assemblies**. Any boot result captured before a clean CPU build is
**invalid** — re-measure after the CPU compiles. (The Award POST showing
"PROCESSOR EXCEPTION INTERRUPTS…FAIL" was measured on the OLD CPU — do not trust it.)

Build gate before any boot test:
```
dotnet build src/CPU/RetroCore.CPU.Intelx86/src/...csproj   # must be 0 errors
dotnet test  src/CPU/RetroCore.CPU.Intelx86/tests/...       # SingleStepTests 286/386 stay green
```

---

## 2. WHAT IS DONE

### Device side — COMPLETE + verified (against the last good CPU build)
All three are green and reference-validated; none touch CPU files.

1. **Device-POST regression anchor** — `PcAtFloppyBootTests.cs` →
   `Award286_passes_device_POST_through_protected_mode`. Asserts Award clears every
   device-dependent POST line (PIC #1/#2, CMOS battery+checksum, 640K, protected mode,
   1664K memory-in-protected-mode) and reaches the CPU exception test. **When the exception
   test passes, FLIP this to assert the DOS prompt.**
2. **MC146818 RTC clock + IRQ8** — `Chips.Motorola/src/RTC/MC146818/MC146818.cs`. Added
   `Clock(in SchedulerTick)` (periodic 2 Hz–8192 Hz, once-per-second clock advance with
   BCD/binary + 12/24-hour carry, update-ended + alarm), Register-C IRQF synthesis, scheduler
   registration in `PcAtMachineBase` at 16384 Hz. Rate formula + IRQF logic match dosbox-x
   `cmos.cpp` exactly; flags latch per the datasheet (poll-without-enable supported). 11 tests.
3. **DMA2 16-bit page-mapping** — `PcAtMachineBase.cs` DMA2 `OnMemoryRead/Write` now pass
   `ActiveChannel + 4` (the I8237A reports its internal 0-3 index; AT DMA2 = channels 4-7), so
   ch5/6/7 hit the correct scrambled page ports 0x8B/0x89/0x8A. Test in `PcAtMachineSmokeTests`.

TODO + `src/PORT-STATUS.md` are in sync (run `pwsh src\eng\scripts\sync-port-status.ps1`).

### CPU side — IN PROGRESS (the actual boot blocker)
The 286/386 protected-mode "magic" is being reworked per the two DOCS above. Known landed /
in-flight items: 32-bit string-op dword variants (the build break above). The IOPL/NT/EFLAGS
foundation (Phase 1) and the privilege #GP gates (Phase 2) and 286 descriptor validation
(Phase 3) are the items that should make Award's exception test pass — verify how far they got.

---

## 3. THE BOOT BLOCKER — Award "PROCESSOR EXCEPTION INTERRUPTS" (measured on OLD CPU)

What we established BEFORE the CPU rework (re-confirm on the fresh build):
- Award reaches POST 0x26 and runs its processor-exception test entirely in **protected mode**.
- It triggers a `BOUND` whose index is out of range → **#BR (INT 5)** at `CS:IP=0008:23C2`,
  `CPL=0`, `SS:SP=0010:5AFE`, `IF=0`.
- The IDT gate is valid: IDTR base `0x00F400` limit `0x0400`; `gate[5] = 46 23 08 00 00 87 00 00`
  → present, **16-bit trap gate (type 0x7)**, DPL 0, target `0008:2346`.
- Our CPU raises exactly ONE INT 5 (no fault loop), the gate dispatch + pushed return IP are
  mechanically correct — yet the test FAILs right after.
- **Leading hypothesis (from the analysis doc):** the stacked FLAGS image is wrong because
  **IOPL (bits 12-13) and NT (bit 14) are not modelled** (`FlagCompute.PackFlags/UnpackFlags`
  only handle the 9 arithmetic/control flags). A 286 exception test that compares the stacked
  CS:IP:**FLAGS** frame would fail. The same test also probes CLI/STI/IN/OUT `#GP` (IOPL-gated),
  which the old CPU never raised. → Phase 1 + Phase 2 of the fix-prompt are the expected fix.
- **To pin it definitively:** trace the handler at `0008:2346` and see whether it reads/compares
  the pushed FLAGS word (reuse the `Trace_286_award_interrupts` diagnostic, which already dumps
  the INT 5 gate and the vector histogram).

---

## 4. REMAINING TASKS (prioritized)

- **P0 — clean CPU build** (§1). SingleStepTests 286/386 stay green.
- **P1 — finish CPU Phase 1-3** (fix-prompt): IOPL/NT state + masked POPF/IRET; CLI/STI/IN/OUT
  IOPL `#GP`; 286 descriptor type/DPL/RPL/present validation + `#GP`/`#NP`/`#SS`. Target: Award's
  exception test PASSES.
- **P2 — re-run the AT boot.** `Boot_286_award_long` (Explicit) tracks POST progression + detects
  the DOS prompt and dumps the screen to the scratchpad. Confirm it clears the exception test →
  `INT 19h` → boot sector. Also re-run the device-POST anchor + the full PCAT suite (no regression).
- **P3 — flip the anchor** to assert the DOS boot prompt instead of "reaches exception test".
- **P4 — finish the DOS file-load.** A separate known issue exists with the *SysVue/FOSCO* BIOS
  (the INT 14h tick-wait with IF=0 — see the TODO `floppy boot:` line), but with a REAL Award/AT
  BIOS the path may differ; trace with `Bus.IOAccessed` + the ATA/serial sniffers.
- **Deferred device items (latent, low priority):** PIC cascade double-EOI; PIT mode-2/3
  bare-count-write deferred reload. Both touch the load-bearing IRQ0/refresh timing — only do
  them with care + dosbox-x validation + tests. (RTC + DMA2 already done.)
- **Secondary machines (updated 2026-09-06):** the "rombios32 self-relocation derail" was the
  CPU fetching at the 16-bit IP after a far jump into a 32-bit code segment — fixed, together
  with the cached-segment-base and IDT-fault-escalation gaps. The Bochs rombios needs `CPUID`,
  so it now lives on the new `pcat486`, which boots PC-DOS from floppy. `pcat386` is a faithful
  386 waiting for a real 386 BIOS. Plan: `src\docs\pcat386-boot-plan.md`.

---

## 5. HOW TO TEST (diagnostics already in the tree)

All in `src/Machines/IbmPc/RetroCore.Machines.PCAT/tests/PcAtFloppyBootTests.cs`
(most are `[Explicit]` — run by `--filter`):
- `Boot_286_award_long` — boots Award up to 2B instr, logs POST progression + DOS detection,
  dumps the final CGA screen to `…/scratchpad/pcat-award-long.txt`.
- `Trace_286_award_interrupts` — vector histogram + the INT 5 gate detail + screen; the tool
  that pinned the exception test. (Contains a temporary `Cpu8086.DebugVectorRaised` hook in
  `Cpu8086.cs` + `InstructionsInterrupts.cs` — REMOVE it once the diagnosis is closed.)
- `Sweep_286_bioses_for_a_booting_one` — runs every staged BIOS.
- `Award286_passes_device_POST_through_protected_mode` — the non-Explicit regression anchor.

**ROM override mechanism:** write `roms.override.json` (`{ "bios": "<forward/slash/path>" }`)
into the machine home `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\`. Staged
sweep ROMs (`sweep_award286.rom` etc.) live there; the genuine Award 286 BIOS is a file of
65,536 bytes with SHA-1 `c40a15c2636cf734e83ddf22213f637766f6456e`. `pcdos330.img` goes in
`Machines/PCAT/Media/Disks/` of the data folder; it is not in this repository
(size and checksum: [docs/pc-dos-3.30.md](docs/pc-dos-3.30.md)).

---

## 6. HARD CONSTRAINTS (from CLAUDE.md — non-negotiable)

- No LINQ. No `foreach`. Named delegates (no bare `Action`/`Func`, no `EventArgs`).
- Hot path: `ref CpuState8086`, branch-free, `[MethodImpl(AggressiveInlining)]`.
- Keep/extend comments generously; cite dosbox-x/SDM/datasheet in comments. Don't delete a
  correct comment.
- **Always compile + run the relevant tests before claiming success.** NUnit only (no
  FluentAssertions). No standalone test programs.
- PowerShell on Windows (the Bash tool is POSIX; don't `cd E:\…` expecting a drive change).
- **Any change under `Machines.*` → run `pwsh src\eng\scripts\sync-port-status.ps1`** before
  reporting done; `-Sync` if TODO is the source of truth.
- Never mention AI/Claude in git commits. Don't create a git branch unless asked — commit to master.
- Full paths for any markdown you create.

---

## 7. ONE-LINE STATUS

Device side done (RTC + DMA2 + POST anchor, all green). CPU protected-mode rework in
progress and **currently not compiling** (InstructionsString dword string-ops). Fix the build,
finish Phase 1-3 of the fix-prompt, then the Award exception test should pass and the AT should
boot DOS — the device path below POST is ready.
