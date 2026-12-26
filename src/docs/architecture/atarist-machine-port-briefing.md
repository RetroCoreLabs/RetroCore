# Atari ST Family — Machine Port Briefing (ST / STE / TT / Falcon)

**Date:** 2026-06-12
**Status:** Plan approved-pending; supersedes the `phase: done / boots: yes` fence in
`src\Machines\Atari\RetroCore.Machines.AtariST\TODO.md`, which is **unverified**
(see §1.4 — no boot test with a real TOS ROM exists, machine is not attached to any runner).
**Goal:** Atari ST performs the full TOS power-on self test and boots to the GEM desktop —
diskless, from floppy, and from ACSI hard disk — with regression tests locking every anchor.
Optional follow-on phases add STE, Mega ST/STE, TT030 and Falcon030.

> **IMPORTANT — reference-emulator hygiene.** This document cites third-party reference
> emulators (`E:\Dev\Emulators\mame`, `E:\Dev\Emulators\68k\hatari`) as *private verification
> oracles only*. **No shipped artifact may mention them**: not in code comments, XML docs,
> README/CHANGELOG, test names, commit messages, or package docs. All citations in shipped
> code reference the official chip documentation (MC68901 datasheet, WD1772 datasheet,
> Atari hardware documentation) instead. Identifiers follow RetroCore C# standards —
> never transliterate reference-code naming.

---

## 1. Verified current state (audited 2026-06-12)

Everything in this section was read from the repo in this session. Items marked
**(verify)** must be re-confirmed during the phase that touches them.

### 1.1 What already exists in the NuGet tree

| Package | Contents | Tests (count of `[Test]`) |
|---|---|---|
| `src\Machines\Atari\RetroCore.Machines.AtariST` | `src\AtariSTMachine.cs` — single class, enum-variant configs 520/1040/MEGA2/MEGA4 | 7 wiring tests + keyboard tests; **no boot test** |
| `src\Chips\RetroCore.Chips.Atari` | `src\Shifter\AtariSTShifter.cs`, `src\DMA\AtariSTDMA.cs`, `src\IKBD\IKBDController.cs` (HLE) | Shifter / DMA / IKBD basic suites |
| `src\Chips\RetroCore.Chips.Motorola` | `src\MFP\MC68901\` (MC68901MFP + MfpTimer + Usart + Registers), `src\ACIA\MC6850\MC6850ACIA.cs` | MFP 27, ACIA 13 |
| `src\Chips\RetroCore.Chips.GeneralInstruments` | `src\YM2149\YM2149.cs` (+ AY38910 family) | YM2149 13 |
| `src\Chips\RetroCore.Chips.WesternDigital` | `src\Floppy\FD179X\WD17XXFDC.cs` + `FloppyFormats\` (**Dragon JVC/VDK only — no .st/.msa**) | WD17XX 10 + boot 6 |
| `src\CPU\RetroCore.CPU.MC68K` | `BusErrorException.cs`, `PendingInterruptVector` + `OnInterruptAcknowledged` (IACK event, `MC68KCpu.cs:280-360`) | full CPU suite |
| `src\Core\RetroCore.SystemBus` | `SetSpaceUnmappedAccessHandler` — per-space unmapped-access policy that may throw a CPU bus-error exception (`tests\UnmappedAccessPolicyTests.cs`) | policy tests exist |
| `src\Chips\RetroCore.Chips.Ncr` | NCR5380 SCSI (needed for TT phase) | — (verify) |
| `src\Chips\RetroCore.Chips.Zilog` | Z8530 SCC family (needed for Mega STE / TT) | — (verify) |

### 1.2 Legacy code (port source, for behaviour not yet carried over)

`E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\Atari\AtariST\`:
`AtariSTMachine.cs` (21.6 KB), `AtariSTMemory.cs` (35.2 KB), `AtariSTDMA.cs`,
`AtariSTVideo.cs`, `AtariSTShifterDisplayChip.cs`, `IKBDController.cs`.

The legacy memory class implements things the NuGet port **lost**:
- `$FF8001` memory-configuration register (`AtariSTMemory.cs:110, 481-`)
- Cartridge window `$FA0000-$FBFFFF`, `0xFF` when no cartridge (`AtariSTMemory.cs:427-430`)
- **Bus error thrown on unmapped access** (`AtariSTMemory.cs:440, 476`)

### 1.3 Verified media assets

| Asset | Path | Verified facts |
|---|---|---|
| TOS ROM | `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\tos.img` | 262 144 bytes (256 KB), version word at offset 2 = **0x0206 (TOS 2.06)**, ROM base `$E00000`, reset PC `$E00030` |
| TOS 2.06 distribution floppy | `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\Media\Disks\tos206uk-english-disk-10-01-1991-…` | present; geometry/format to verify in Phase 5 |

No Atari hard-disk image, no hard-disk driver software, no TOS 1.x / 3.x / 4.x ROMs
are present. See §3 acquisitions.

### 1.4 Verified gaps in the existing port (why "Done" is false)

1. ~~Not attached to any runner~~ — **RESOLVED 2026-06-12**: retrocore-cli now references
   the machine; `machine.start atarist` attaches. **Observed result: black screen.**
   Root cause verified: `AtariSTShifter` (`Chips.Atari\src\Shifter\AtariSTShifter.cs:64`)
   extends `DisplayChipBase, IDisplayChip` but never overrides `Tick()`, never latches
   `HasNewFrame`, never fires `OnVsync` — and the machine never registers it with the
   device scheduler. The host polls `HasNewFrame`, always sees `false`, never blits.
   This is the documented black-screen failure mode; fix is Phase 0 (see below).
2. **No boot regression test.** The package's own test header says boot tests "run without"
   a TOS ROM. The `boots: yes` fence has no test backing it.
3. **MachineBuilder bypassed for chips** — `BuildComponents` builds a RAM-only bus, then
   calls `bus.AttachMemoryDevice(...)` six times *after* `Build()`
   (`AtariSTMachine.cs:233-238`). Violates the golden rule; must become fluent `.Chip()`
   registrations (extend the builder if a chip's construction order can't be expressed).
4. **No scheduler** — `Run()` hand-ticks `_mfp.Tick(); _ikbd.Tick();` per instruction
   (`AtariSTMachine.cs:531-532`); PSG, FDC, ACIAs and Shifter are never ticked at all.
5. **MFP wired as auto-vector level 6** with an explicit "good enough for now" comment
   (`AtariSTMachine.cs:248-259`). The real MC68901 supplies a vector from its VR register
   during IACK; TOS programs VR = `$40`. The CPU already supports this
   (`PendingInterruptVector`, `OnInterruptAcknowledged`); the MFP package already models
   vector numbers (`HelperEnum.cs:196-`). Only the machine wiring is wrong.
6. **HBL/VBL model is a `Math.Max` clobber** on `PendingInterruptLevel`
   (`AtariSTMachine.cs:512-528`) — no pending/acknowledge semantics, HBL fires every
   scanline regardless of IPL masking cost.
7. **Shifter register map incomplete** — implemented: video base hi/mid (`$FF8201/03`),
   resolution (`$FF8260`), palette (`$FF8240-5F`). **Missing:** video address counter
   reads `$FF8205/07/09`, sync mode `$FF820A`, Shifter-only resolution `$FF8261`
   (verified by grep of `AtariSTShifter.cs`).
8. **No bus errors** — unmapped reads return `0xFF` open-bus (SystemBus default). TOS
   detects hardware (Blitter, STE registers, second MFP, …) by *catching bus errors*;
   without them POST behaves wrongly. The canonical mechanism
   (`SetSpaceUnmappedAccessHandler` throwing `BusErrorException`) already exists — unused.
9. **No `$FF8001` memory config, no cartridge window** (legacy had both — §1.2).
10. **No floppy mount path** — `MediaDirectory(Disks)` is declared but there is no
    `Storage.RegisterSlot` wiring; tests poke the exposed `FDC` property directly, which
    the storage contract forbids (`src\docs\storage.md`).
11. **No .st / .msa floppy formats** — `FD179X\FloppyFormats\` contains Dragon formats only.
12. **No ACSI hard-disk device anywhere** in the Nuget tree.
13. **No `IAudioMachine`**, no joystick (documented in package TODO), no RTC.
14. `PORT-STATUS.md` lists `Machines.AtariST` in **Already done** — must be corrected
    (Phase 0) per the PORT-STATUS rules in `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md`.

---

## 2. Non-negotiable rules for every phase

1. **Canonical composition only.** The machine is built with a single fluent
   `MachineBuilder` chain — CPU type → `.Memory()` regions + `.Chip(...)` registrations →
   `.Build()`. **No `AttachMemoryDevice` after `Build()`**, no `ISystemBus` subclassing,
   no CPU adapters. If the builder cannot express a need (e.g. a chip that requires a
   bus-read callback at construction), **extend MachineBuilder** — never sidestep it.
2. **Scheduler-driven chips.** Every chip is registered with the device scheduler at its
   native frequency (`[Chip(N)]` metadata + `RegisterScheduledChip` /
   `RegisterDeviceByFrequency`). No manual `chip.Tick()` calls from the Run loop.
   Exception per the integration skill: raster-timing (HBL/VBL generation) is derived
   from the CPU cycle counter in the machine, because it needs cycle resolution — but the
   Shifter's *frame* tick (VSYNC, `HasNewFrame`) is scheduler-driven at the field rate.
3. **No reference-emulator mentions in shipped artifacts** (§0 note). Datasheet citations
   only. C# standard naming — no transliterated identifiers from reference code.
4. **No hacks.** No TOS ROM patching, no fake register values to "get past" POST, no
   error swallowing. If TOS stalls, find the hardware behaviour we got wrong and fix the
   producer. (The reference oracles exist precisely to settle "what does real hardware do".)
5. **Tests are written first or alongside** — never adjusted to match broken code. Existing
   unit tests are never modified to accommodate new code; if they fail, the code is wrong.
6. **Per-chip test suites cite the datasheet** section/table for each register and
   behaviour they assert. Coverage target: every documented register, every documented
   mode bit, every interrupt source.
7. **Every phase ends with:** clean build (`TreatWarningsAsErrors`), `dotnet test` green
   (run them yourself), `dotnet format` clean, fence updated in `TODO.md`, then
   `pwsh src\eng\scripts\sync-port-status.ps1` (and `-Sync` if drift).
8. Commits: pathspec form (`git commit -m "..." -- <paths>`), no AI attribution, no
   branches without permission.
9. Performance: hot paths zero-alloc, no LINQ/foreach, machine-adaptive perf gate via
   committed `perf\perf-history.jsonl` once the machine boots.

---

## 3. Required acquisitions (user-supplied media — blockers flagged per phase)

| Item | Needed by | Notes |
|---|---|---|
| Hard-disk driver software (e.g. AHDI-compatible driver disk/image) | Phase 6 | Required for a *real* "boot desktop from HDD" test. Without it we can only test the ACSI protocol + boot-sector load. |
| TOS 1.04 ROM (192 KB, base `$FC0000`) | optional, Phase 7 | Broadens boot matrix (TOS 1.x vector mirror path `LoadTosRom` already supports). Not a blocker — TOS 2.06 is the primary target. |
| TOS 3.0x ROM | Phase 10 (TT) | TT-only TOS line. |
| TOS 4.0x ROM | Phase 11 (Falcon) | Falcon-only TOS line. |
| Chip datasheets for citation: MC68901, MC6850, YM2149, WD1772, HD6301 IKBD protocol, Atari ACSI/DMA spec | Phase 2+ | If a local PDF library is assembled (like the Mac one at `E:\Dev\Emulators\Apple\docs`), store under `E:\Dev\Emulators\Atari\docs` and record in memory. |

---

## 4. Verification oracles (internal use only)

| Topic | Oracle |
|---|---|
| Plain-ST I/O register map incl. bus-error vs void semantics | `E:\Dev\Emulators\68k\hatari\src\ioMemTabST.c` (complete table read 2026-06-12 — reproduced in §8) |
| Bus-error mechanics ($FF8000-$FFFFFF defaults to bus error; void entries explicitly exempt) | `E:\Dev\Emulators\68k\hatari\src\ioMem.c:283-284, 446-` |
| `$FF8001` memory config + RAM sizing | `E:\Dev\Emulators\68k\hatari\src\stMemory.c:831-997` |
| POST memory-validation sysvars | `stMemory.c:282-284` — `memvalid $420 = 0x752019F3`, `memval2 $43A = 0x237698AA`, `memval3 $51A = 0x5555AAAA`; `phystop $42E` (`:364`) |
| MFP IACK / vector / in-service protocol | `E:\Dev\Emulators\68k\hatari\src\mfp.c:700-, 804-856` (IACK 12 cycles after exception start; vector may change during IACK) |
| TOS version detection + version↔machine compatibility | `E:\Dev\Emulators\68k\hatari\src\tos.c:1026-1048, 844-923` (version word at ROM offset 2; 1.06/1.62 STE-only; 3.xx TT-only; 4.xx + 2.07 Falcon-only) |
| ACSI command packets + HDD boot | `E:\Dev\Emulators\68k\hatari\src\hdc.c` (6-byte packets via `$FF8606` with A1 line; subset of SCSI) |
| FDC/DMA protocol, .st/.msa formats | `E:\Dev\Emulators\68k\hatari\src\fdc.c, floppy.c, msa.c, createBlankImage.c` |
| IKBD HLE command set | `E:\Dev\Emulators\68k\hatari\src\ikbd.c` |
| Video timing (512 cycles/line @50 Hz, Timer-B event count on display enable) | `E:\Dev\Emulators\68k\hatari\src\video.c` |
| STE deltas (GSTMCU scroll `$FF8264/65`, video base low `$FF820D`, DMA sound `$FF8900-`, Microwire `$FF8922/24`, void-reads return 0 not FF) | `E:\Dev\Emulators\68k\hatari\src\ioMemTabSTE.c` |
| TT deltas (NCR5380, SCC, SCU/VME, NVRAM, second MFP) | `E:\Dev\Emulators\68k\hatari\src\ioMemTabTT.c` |
| Falcon deltas (VIDEL, Crossbar, DSP, IDE, NVRAM, SCC) | `E:\Dev\Emulators\68k\hatari\src\ioMemTabFalcon.c` |
| Whole-machine cross-check, model matrix, blitter | `E:\Dev\Emulators\mame\src\mame\atari\atarist.cpp` (ST/Mega ST/STe/Mega STe/TT030/Falcon030/040 model list verified), `ataristb.cpp` (blitter), `atarist_v.cpp` (video) |
| Keyboard MCU LLE option | `atarist.cpp:1385-1389` — keyboard device with TX/RX wired to ACIA 0 |

In-repo pattern references: milestone boot tests
`src\Machines\Apple\RetroCore.Machines.MacIIci\tests\MacIIciMilestoneSequenceTests.cs`;
storage contract `src\docs\storage.md`; firmware auto-resolve pattern
(`MachineBase.TryLoadFirmwareByFilename`, see Sun3Machine / Sun4mMachine).

---

## 5. Family architecture decision (Layer-6 variant rule)

Per the machine-integration skill's enum-variant vs leaf-class table:

```
AtariMachineBase (abstract, NOT [Machine]-decorated)
│   shared: MFP/ACIA/PSG/DMA/FDC wiring helpers, IKBD chain, TOS install,
│   IRQ priority encoding, milestone hooks
│
├── AtariSTMachine      [Machine Id="atarist"]   enum-variant: 520ST / 1040ST /
│                       Mega ST 2 / Mega ST 4 (Mega adds Blitter + RTC = optional
│                       chip presence → stays enum-variant)
├── AtariSTEMachine     [Machine Id="atariste"]  enum-variant: STE 1/2/4 MB /
│                       Mega STE (16 MHz + cache + SCC + VME = revisit: if the
│                       Mega STE deltas prove chip-structural, split it out)
├── AtariTTMachine      [Machine Id="ataritt"]   leaf: 68030, TT-RAM, 2× MFP,
│                       SCC, NCR5380 SCSI, NVRAM, TT video
└── AtariFalconMachine  [Machine Id="atarifalcon"] leaf: 68030@16, VIDEL,
                        Crossbar, DSP56001, IDE, SCSI, NVRAM
```

Rationale: within ST and STE the variants differ by RAM size / optional chips
(enum-variant column); STE→TT→Falcon differ by memory controller, video chip, DMA
model, interrupt sources and CPU (leaf column). Mirrors the Sun-3 / Sun-3x precedent.

Chip placement (three-tier rule — silicon by vendor, Atari customs in Chips.Atari):

| New chip | Package | Phase |
|---|---|---|
| `AtariSTMmu` (memory config `$FF8001`, RAM banking, phystop semantics) | Chips.Atari | 2 |
| ACSI hard-disk controller + drive | Chips.Atari (controller speaks the Atari DMA port protocol) | 6 |
| Blitter | Chips.Atari | 8/9 |
| STE GSTMCU video extensions (fold into Shifter as STE mode or sibling chip — decide in Phase 8 design spike) | Chips.Atari | 8 |
| STE DMA sound + Microwire (LMC1992 volume/tone) | Chips.Atari (+ NationalSemi if LMC1992 is modelled discretely) | 8 |
| RTC (RP5C15 family, `$FFFC21-`) | Chips.Ricoh (new) or Chips.Atari — decide when implemented | 9 |
| VIDEL, Crossbar, DSP56001 host port | Chips.Atari (+ `CPU.DSP56K` package for the DSP core) | 11 |

`.st`/`.msa` floppy formats: implement alongside the existing
`Chips.WesternDigital\src\Floppy\FD179X\FloppyFormats\` (same pattern as the Dragon
formats — the WD17XX consumes them; the formats are container parsers, not Atari silicon).

---

## 6. Phase plan

Phases 0-7 deliver the user-facing goal (ST: POST → desktop, floppy boot, HDD boot).
Phases 8-11 are the optional variant tracks. Each phase lists **Exit gate** — the phase
is not done until the gate is met and §2.7 process steps have run.

### Phase 0 — Truth reset + baseline boot attempt
*Honesty first: make the recorded status match reality, then measure where boot actually stalls.*

- Re-fence `Machines.AtariST\TODO.md`: `phase: in-progress`, `boots: unverified`,
  blocker text; run `sync-port-status.ps1 -Sync`; move the package out of
  **Already done** in `PORT-STATUS.md` into In-flight.
- ~~Add `ProjectReference` to retrocore-cli~~ — **already done (2026-06-12)**;
  `machine.start atarist` attaches but shows a black screen (§1.4 item 1).
- **Display bring-up (the black-screen fix), Sun3 as the canonical pattern:**
  1. `AtariSTShifter` overrides `Tick()` as its per-field frame tick: latch the
     `HasNewFrame` flag, fire the VSync event, NO rendering inside `Tick()` —
     rendering stays lazy in `GetDisplayBuffer()` (Path C / Layer 7 rules).
  2. Machine registers the Shifter with the device scheduler at its nominal field
     rate — same shape as `Sun3Machine.cs:642`
     (`RegisterDeviceByFrequency(_bwtwo, 66.0, "SunBwTwo (framebuffer, 66 Hz VSYNC)")`):
     50 Hz initially (PAL sync mode default); Phase 4 makes the rate follow
     `$FF820A` sync / `$FF8260` resolution (50 / 60 / mono 71 Hz).
  3. Verify with `display.status`: `IGraphicsMachine: yes` AND `FrameCount`
     advancing at ~50 Hz — not 0 (never ticked) and not millions/sec (registered
     at CPU clock instead of field rate — the documented anti-pattern).
  4. `host.screenshot` path functional. Note: the image may legitimately remain
     black until boot progresses (Shifter renders whatever the video base points
     at) — Phase 0 proves the *display chain*, the non-black framebuffer gate
     belongs to Phase 4.
- Parameterless ctor must produce a runnable machine: auto-resolve
  `%MyDocuments%\RetroCore\Machines\AtariST\ROMs\tos.img` via
  `MachineBase.TryLoadFirmwareByFilename` (Sun3Machine pattern), falling back to
  constructible-but-ROMless. Catalogue requirement: public parameterless ctor + `Reset()`
  as last ctor line (already present).
  **Observed symptom this fixes (live session 2026-06-12):** after `machine.start
  atarist`, `cpu.pc` parks at `0x100000` and the disassembler shows `FF FF / ILLEGAL`.
  Diagnosis (verified): `MachineSession.Attach` uses the parameterless ctor, which loads
  no TOS ROM (`AtariSTMachine.cs:137` — unchanged; only the runner csproj was touched).
  Reset therefore fetches SSP/PC from all-zeros RAM → PC = 0 → the CPU executes
  `0x0000` opcodes through the full 1 MB RAM of the default "1040" config and falls off
  RAM-top at `$100000`, where unmapped open-bus reads return `0xFF` (`FFFF` = ILLEGAL)
  with a zeroed vector table and SSP = 0. PC = RAM-top is the fingerprint of
  "no TOS ROM installed" — the CPU and its reset path are behaving correctly.
  (Once Phase 2 lands, off-RAM execution raises a proper bus error instead of
  open-bus `0xFF` — a second, independent guard against this silent garbage run.)
  After the ROM auto-resolve lands, the same check must show `cpu.pc` starting from
  the ROM header reset PC (`$E00030` for the verified TOS 2.06 image).
- First instrumented boot of TOS 2.06: trace where execution parks/derails. Produce a
  dated baseline note in the package `docs\` recording PC, last I/O accesses, IRQ state.
- **Exit gate:** status files truthful; `machine.start atarist` attaches with the TOS
  ROM auto-loaded and `cpu.pc` executing in the ROM region (initial PC = `$E00030` from
  the TOS 2.06 header — never parked at RAM-top `$100000`); `display.status` reports
  `IGraphicsMachine: yes` with `FrameCount` ticking at the field rate (scheduler-driven,
  Sun3 pattern); `host.screenshot` works; baseline stall point documented.

### Phase 1 — Canonical composition: MachineBuilder + scheduler
*The two structural directives; no behaviour change beyond timing correctness.*

- Rewrite `BuildComponents` as one fluent chain:
  `new MachineBuilder().WithCpuType(MC68000).Memory().Ram(...).Chip(shifter,...).Chip(dma,...).Chip(psg,...).Chip(mfp,...).Chip(kbdAcia,...).Chip(midiAcia,...).Build()`.
  The Shifter/DMA need bus accessors at construction → builder-friendly solution
  (post-build `SetMemoryAccessors` setters are acceptable on the *chip*; the *bus
  attachment* itself must be fluent). If ordering genuinely cannot be expressed,
  extend MachineBuilder with the missing verb.
- Scheduler registration at native rates: MFP timer prescaler clock 2.4576 MHz (model
  at chip level; scheduler tick may be coarser with internal accumulation — design note
  required), PSG 2 MHz, ACIAs at their E-clock, FDC motor/index timing, IKBD queue,
  Shifter frame tick at field rate (50/60/71 Hz by sync/resolution mode). Remove all
  manual `Tick()` calls from `Run()`.
- Keep HBL/VBL generation cycle-derived in the Run loop (skill-sanctioned exception),
  but restructure per Phase 3's interrupt model.
- **Exit gate:** zero `AttachMemoryDevice`-after-Build calls; zero manual chip ticks;
  all existing tests green; `chip.list` shows every chip.

### Phase 2 — Bus truth: MMU chip, bus errors, cartridge window
*TOS hardware-probing prerequisite.*

- New `AtariSTMmu` chip (Chips.Atari): `$FF8001` memory configuration register with
  bank-size semantics and read-back; controls effective RAM mapping vs configured size.
  Port behaviour from legacy `AtariSTMemory.cs` + oracle `stMemory.c:831-997`.
- Unmapped-access policy: `SetSpaceUnmappedAccessHandler` throws MC68K
  `BusErrorException` for the I/O region and for RAM beyond the configured top; the
  **void-read/void-write exemption list** (addresses that must NOT bus-error, §8 table)
  is encoded as explicit no-op registrations.
- Cartridge window `$FA0000-$FBFFFF`: reads `0xFF` with no cartridge; cartridge image
  install API (+ `MediaDirectory(Cartridges)`).
- MC68K group-0 exception frame correctness for these bus errors (verify existing CPU
  tests cover format; add if not).
- **Tests:** table-driven bus-error matrix over the full §8 map (every address → expect
  register / void / bus error); memory-config sizing matrix (512 KB/1 MB/2 MB/4 MB);
  cartridge-absent reads.
- **Exit gate:** matrix test green; TOS 2.06 POST progresses past memory sizing
  (observed via baseline tracing, recorded).

### Phase 3 — Interrupt architecture (vectored MFP, GLUE HBL/VBL)

- Machine supplies the MFP vector during IACK: on CPU interrupt dispatch for level 6,
  set `PendingInterruptVector` from the MFP's highest-priority pending channel
  (VR base + channel number); use `OnInterruptAcknowledged` to drive the MFP's
  in-service/pending transition (software-EOI vs auto-EOI per VR bit 3). Extend
  `MC68901MFP` with the IACK-side API if missing (chip package change + tests).
- GPIP wiring complete per ST schematic: bit 4 ACIA IRQ (active low, both ACIAs wired-AND),
  bit 5 FDC/DMA IRQ, bit 7 monochrome monitor detect; bits 0-3 as documented
  (Centronics busy, RS-232 DCD/CTS, reserved) — cite the Atari hardware doc.
- GLUE auto-vector model: HBL = level 2, VBL = level 4 with real pending/clear
  semantics (no `Math.Max` clobber; respect IPL masking; a lower pending level must not
  be lost when a higher one dispatches).
- Timer B event-count mode driven by display-enable per scanline.
- **Tests (chip):** MFP suite expansion — vector supply incl. VR rewrite during pending,
  in-service blocking, both EOI modes, all four timer modes incl. event count, USART IRQs.
  **Tests (machine):** IRQ chain integration — ACIA RX full → GPIP4 → IPL6 → correct
  vector on stack; HBL/VBL ordering under masking.
- **Exit gate:** TOS reaches and services its first VBL with the vectored MFP installed
  (VR written = `$40` observed); no auto-vector fallback for the MFP path remains.

### Phase 4 — Video completion (Shifter + sync)

- Add missing registers: video address counter reads `$FF8205/07/09` (live, mid-frame
  correct), sync mode `$FF820A` (50/60 Hz field rate switch), `$FF8261` Shifter-only
  resolution; palette read-back semantics; resolution `$FF8260` as the GLUE/Shifter pair.
- Rendering for all three modes: 320×200×16 low, 640×200×4 medium, 640×400 mono high;
  mono mode pairs with GPIP7 monitor detect (machine config: colour vs mono monitor).
- Frame pacing: scheduler frame tick sets `HasNewFrame` + fires VSync; rendering lazy in
  `GetDisplayBuffer()`; zero per-frame allocation.
- **Tests:** register semantics incl. counter progression across a frame; known-pattern
  rendering per mode (bitplane decode against hand-computed pixels); palette decode;
  sync-mode line-count switch.
- **Exit gate:** diskless TOS 2.06 boot shows the GEM desktop in the SDL window
  (manual screenshot recorded); framebuffer test asserts non-black + stable signature.

### Phase 5 — Floppy: formats, storage registry, DMA protocol

- `.st` raw-image format (+ `.msa` if low-cost) under `FD179X\FloppyFormats\` with
  geometry detection from size/boot sector; WD17XX consumes them like the Dragon formats.
- Storage contract: `Storage.RegisterSlot` for `floppy0` / `floppy1`;
  `AutoMountFromDirectory`; remove any public direct-FDC mount path from the machine.
- Complete the DMA register protocol against the datasheet/oracle: sector-count write
  semantics, status bits (no-error / sector-count-zero / DRQ), direction, FDC register
  select through the mode word; 16-byte FIFO behaviour if TOS-visible (verify).
- **Tests (chip):** DMA protocol suite; WD17XX `.st` read/write round-trip; Type I-IV
  command coverage review against the WD1772 datasheet (extend the existing 16 tests to
  full command/status-bit coverage).
  **Tests (machine):** boot-sector load path — mount image, run TOS, assert sector 0
  lands in RAM via DMA and an executable boot sector (word-checksum `$1234`) gets called.
- **Exit gate:** TOS 2.06 boots **from the verified TOS 2.06 floppy image** to the
  desktop; regression test locks it (uses the real image when present, `Assert.Ignore`
  with explicit reason when media is absent).

### Phase 6 — ACSI hard disk

- New ACSI controller + drive device: 6-byte command packets written through the DMA
  chip's `$FF8606` HDC-select path with the A1 line distinction; command subset per the
  Atari ACSI spec (test-unit-ready, request-sense, inquiry, read/write, capacity — final
  list fixed against the spec + oracle during implementation); completion IRQ on GPIP5;
  status byte through the DMA port.
- Image handling: raw sector image via `Storage.RegisterSlot("hdd0", ...)` +
  `MountHardDiskFile` (FileStream R/W so guest writes persist);
  `MediaDirectory(HardDisks)`.
- Bootable-image tooling: a test-fixture builder that writes a valid partition table +
  boot sector (checksum `$1234`). Real desktop-boot additionally needs driver software
  (§3 acquisition) — protocol tests must not depend on it.
- **Tests (chip):** packet state machine, each command, DMA transfer both directions,
  error/sense path. **Tests (machine):** ROM boot path reads HDD boot sector when no
  floppy is present; with driver media available, full boot-to-desktop from HDD.
- **Exit gate:** ACSI protocol suite green; HDD boot-sector execution verified; full
  HDD desktop boot locked in a test the moment driver media is supplied.

### Phase 7 — Boot regression suite: POST → desktop (the deliverable)

Milestone-sequence tests modelled on `MacIIciMilestoneSequenceTests.cs` — ordered
anchors, each a bus/CPU observation, asserted in sequence with generous instruction
budgets:

1. Reset fetch: SSP/PC read from ROM header at `$E00000` (vector mirror at `$0-$7`).
2. `$FF8001` memory-config written (MMU chip observes first write).
3. Memory validation sysvars written by TOS: `memvalid $420 = $752019F3`,
   `memval2 $43A = $237698AA`, `memval3 $51A = $5555AAAA`, `phystop $42E` = configured
   RAM top. (Anchor values verified against oracle; confirm by tracing our own boot
   before locking — TOS writes them itself after its memory test.)
4. MFP vector register written (`VR = $40`) + first MFP interrupt serviced.
5. IKBD reset command sequence observed on the keyboard ACIA (`$80 $01`) + IKBD
   self-test response consumed.
6. Screen base programmed (`$FF8201/03`) and first VBL taken.
7. GEMDOS ready: trap #1 vector installed (vector table `$84` non-zero) — refine to a
   stronger AES-alive anchor during implementation if available.
8. Desktop visible: stable framebuffer signature over N consecutive frames (hash of
   the rendered buffer; tolerant of mouse-cursor region) — diskless, floppy, HDD variants.
9. Keyboard E2E per the keyboard-input skill: `kb.queue` text reaches the desktop
   (live two-tier validation: unit test + screenshot evidence).

Plus: perf history (`perf\perf-history.jsonl`) committed once boot is stable; package
README/CHANGELOG; DAP smoke (attach, break, registers) since MC68K already carries the
debugger surface.

- **Exit gate:** all three boot tests (diskless / floppy / HDD-protocol-level) green in
  CI conditions; only now may `TODO.md` say `phase: done / boots: yes`, followed by
  `sync-port-status.ps1 -Sync` moving it to **Already done** with the anchor named.

### Phase 8 — STE (optional track A)

- Design spike first: GSTMCU video deltas as Shifter mode vs sibling chip (decide with
  datasheet + oracle table; STE void-reads return `0` not `FF` — affects bus policy).
- STE additions: video base low byte `$FF820D` (live), writable video counter,
  hardware fine scroll `$FF8264/65`, 4096-colour palette (bit-4 LSB encoding),
  DMA sound `$FF8900-$FF8913` + mode `$FF8921` + Microwire `$FF8922/24` (LMC1992),
  Blitter (full register file `$FF8A00-$FF8A3D`: halftone RAM, X/Y increments,
  source/dest addresses, endmasks, HOP/OP, line count, skew/NFSR/FXSR, hog/shared
  restart semantics), extended joystick/paddle ports.
- `AtariSTEMachine` leaf with `AtariMachineBase` extraction (§5); TOS 2.06 boots STE;
  TOS 1.06/1.62 supported when ROMs acquired.
- Comprehensive per-chip suites as always (Blitter especially: op/HOP matrix ×
  endmask × NFSR/FXSR cases).
- **Exit gate:** STE POST → desktop locked by milestone suite (its own anchors).

### Phase 9 — Mega ST / Mega STE options (optional track A2)

- Mega ST: Blitter-equipped ST + RTC (RP5C15-family at `$FFFC21-$FFFC3F`, register/bank
  semantics per datasheet) as enum-variant config of `AtariSTMachine`.
- Mega STE: 16 MHz/cache control, SCC, VME window — assess enum vs leaf split per the
  Layer-6 rule once register-level deltas are enumerated.

### Phase 10 — TT030 (optional track B)

- 68030 CPU level (already proven by MacIIci), TT-RAM (fast RAM nodes), second MFP at
  `$FFFA80` (TT MFP has IACK priority over the main MFP), SCC (Chips.Zilog), NCR5380
  SCSI (Chips.Ncr), SCU/VME, NVRAM+RTC, TT video modes, TOS 3.0x (ROM acquisition).
- Leaf `AtariTTMachine`; milestone suite for TT POST → desktop.

### Phase 11 — Falcon030 (optional track C — largest)

- VIDEL video, Crossbar audio matrix, DSP56001 (new `CPU.DSP56K` package — its own
  CPU-porting briefing + full test suite per the CPU porting skill before the machine
  consumes it), IDE, SCSI, NVRAM, TOS 4.0x (acquisition).
- Research task up front: whether TOS 4 boots to desktop with the DSP stubbed-absent
  (bus-error probed) — determines whether the DSP package blocks first desktop boot.

---

## 7. Test alignment policy (chips ⇄ documentation ⇄ oracles)

For every chip touched in any phase, the test suite must satisfy:

1. **Datasheet coverage table** in the test file header (plain comment): register →
   datasheet section → test method(s). Gaps listed explicitly.
2. **Behavioural parity spot-checks** developed against the oracle (run the scenario
   in the reference emulator, hard-code the observed sequence as the expected fixture —
   *the fixture comment cites the datasheet behaviour, not the oracle*).
3. **Interrupt/timing contracts** tested at chip level (no machine needed) via the
   chip's named delegates.
4. Machine-level integration tests only for cross-chip chains (IRQ chain, DMA chain,
   keyboard chain) and boot milestones — not for chip-internal behaviour.

---

## 8. Plain-ST I/O map (verified, drives the Phase 2 bus-error matrix test)

Semantics: **REG** = device register; **VOID** = read/write tolerated, no bus error
(reads return open-bus); everything else in `$FF8000-$FFFFFF` (and word/long touching it)
= **BUS ERROR**. Sourced from the oracle table read 2026-06-12; shipped test cites the
Atari hardware documentation.

| Address | Sem | Meaning |
|---|---|---|
| `$FF8001` | REG | Memory configuration (MMU) |
| `$FF8201/$FF8203` | REG | Video base high/mid |
| `$FF8205/07/09` | REG | Video address counter (read) |
| `$FF820A` | REG | Sync mode |
| `$FF820B`, `$FF820D` | VOID | (STE uses `$FF820D` as video base low) |
| `$FF8240-$FF825E` | REG | Palette 0-15 (word each) |
| `$FF8260` | REG | Resolution (GLUE/Shifter) |
| `$FF8261` | REG | Resolution (Shifter only) |
| `$FF8262-$FF827F` | VOID | |
| `$FF8604` | REG | FDC/HDC data & disk-controller access (word) |
| `$FF8606` | REG | DMA status (R) / mode control (W) (word) |
| `$FF8609/0B/0D` | REG | DMA base address high/mid/low |
| `$FF8800-$FF8803` | REG | PSG select/read, write data (mirrors; `$8801/03` void-like writes with wait states) |
| `$FF8A00-$FF8A3D` | — | Blitter on machines that have one; **BUS ERROR on plain ST** (TOS probes this) |
| `$FFFA01-$FFFA25` | REG | MFP: GPIP, AER, DDR, IERA/B, IPRA/B, ISRA/B, IMRA/B, VR, TACR/TBCR/TCDCR, TADR/TBDR/TCDR/TDDR (odd addresses) |
| `$FFFA27-$FFFA2F` | REG | MFP USART: SCR, UCR, RSR, TSR, UDR |
| `$FFFA31-$FFFA3F` | VOID | |
| `$FFFC00/02` | REG | Keyboard ACIA control/status, data |
| `$FFFC04/06` | REG | MIDI ACIA control/status, data |
| `$FFFC01/03/05` + `$FFFC07-$FFFC1F` | VOID | |
| `$FFFC21-$FFFC3F` (odd) | REG/VOID | RTC registers on Mega ST; VOID/clock-test bytes interleaved — plain ST: per-machine decision, encode exactly in the variant's map |
| `$FFFC40-$FFFFFF` | VOID | |
| `$FA0000-$FBFFFF` | REG | Cartridge window (`$FF` when empty) |

STE/TT/Falcon maps extend this per their oracle tables (Phase 8/10/11 reproduce them
in their own design notes before implementation).

---

## 9. Risks / open items

| Risk | Mitigation |
|---|---|
| `boots: yes` heritage code may hide more deviations than §1.4 lists | Phase 0 baseline trace before any rework; every phase re-runs the boot and records the new stall/progress point |
| MFP IACK-side API may require chip-package surgery used by other machines | MFP changes are additive (IACK query + EOI hooks); existing MFP tests must stay green untouched |
| Scheduler granularity vs 2.4576 MHz MFP timers + 7812.5 baud ACIA timing | Chip-internal accumulators; design note + tests for timer period accuracy before wiring |
| HDD desktop boot blocked on driver software | Split protocol-level tests (no driver needed) from the full boot test; flag acquisition early (§3) |
| Bus-error coverage may surprise MC68K group-0 frame handling under real TOS load | Phase 2 adds CPU-level frame tests first; TOS itself is then the integration test |
| STE void-reads return `0` not `$FF` | Encoded per-variant in the bus policy; matrix test parameterised by model |
| Falcon DSP56001 is a full CPU port | Own briefing + package; researched go/no-go on DSP-less desktop boot first |

---

*Process reminders for every implementing agent: run the tests yourself; never patch the
ROM; never modify existing unit tests; pathspec commits; no AI attribution; update the
TODO fence and run `pwsh src\eng\scripts\sync-port-status.ps1` before reporting done.*
