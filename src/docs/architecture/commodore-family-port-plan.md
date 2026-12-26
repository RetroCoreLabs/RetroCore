# Commodore Family Port — Master Plan

Status: **PLAN / not started** · Date: 2026-06-14 · Owner: Ronny

This is the **master coordination plan** for porting the Commodore machines from
the legacy `Emulated.*` namespace into the new `RetroCore.*` NuGet
ecosystem. It sequences the shared infrastructure (IEC bus + chip ports) and the
four machines, and references the existing per-machine briefings rather than
duplicating them:

- `DOCS\Architecture\c64-machine-port-briefing.md`   (1094 lines, exists)
- `DOCS\Architecture\c128-machine-port-briefing.md`  (1043 lines, exists)
- `DOCS\Architecture\vic20-machine-port-briefing.md` (827 lines, exists)
- Commodore LCD — no briefing yet; this plan defines it (lowest priority).

> **Reference emulators** live at `E:\Dev\Emulators\mame` (and others). Use them
> freely for cross-checking behaviour when in doubt. **Never name them in any
> shipped artifact** — not in code comments, XML docs, READMEs, CHANGELOGs, or
> commit messages. When a legacy comment we are porting contains such a reference
> URL, scrub *only* that reference and keep the rest of the comment verbatim.
> (Legacy CIA v1's floooh/chips zlib attribution is legitimate and stays.)

---

## 0. Decisions locked (interview 2026-06-14)

| Topic | Decision |
|---|---|
| **Machine scope** | All four: **C64, C128, VIC-20, Commodore LCD**. |
| **Order** | **C64 → C128 → VIC-20 → LCD**. |
| **IEC drive fidelity** | **HLE now, LLE-ready bus.** Build a real signal-level IEC bus (ATN/CLK/DATA/SRQ/RESET, wired-OR) so a true LLE 1541 can drop in later; ship HLE drives + printers first. |
| **C128 "fast mode"** | **All three meanings**: (a) 2 MHz turbo (FAST / VIC-II blank), (b) burst-mode fast serial (CIA shift register over IEC, C128 + 1571/1581), (c) CP/M Z80 mode (dual-CPU — greenfield). |
| **SID** | Port **CadaverSID** (active) now. Queue a *clean re-port from original reSID source* into a better model as a later accuracy upgrade. |
| **CIA** | Port **v1** (floooh/chips lineage, the only working one) and **complete its serial shift register** for burst mode. v2/v3 are abandoned — do not port. |
| **Printers** | **MPS-801/803** graphic dot-matrix IEC printers **+** text passthrough, with output saved to **text file or PDF**. |
| **LCD** | Full plan, **lowest priority**; acceptable to remain in-flight after the others are Done. Legacy is mostly `NotImplemented` stubs, so this is effectively a new implementation aligned to the reference. |

---

## 1. Target package layout

Mirrors the existing SCSI split (`Buses.SCSI` + `Devices.SCSI` + controller in
`Chips.*`). Commodore silicon (MOS Technology = Commodore's chip arm) goes into
the existing **`Chips.MOS`** package alongside the already-ported 6522 VIA.

```
NEW packages
├── RetroCore.Buses.IEC          ← the serial bus (template: Buses.SCSI)
│     IECBus.cs                 wired-OR ATN/CLK/DATA/SRQ/RESET signal bus
│     IECDevice.cs              abstract device base (template: SCSIDevice)
│     IECEnums.cs               signal lines, bus phases, LISTEN/TALK/OPEN/CLOSE, secondary addr
│     IECDeviceConfig.cs        data-driven device descriptor (template: SCSIDeviceConfig)
│     IECDeviceFactory.cs       factory + registration hooks (template: SCSIDeviceFactory)
│     IIECHostAdapter.cs        what a machine wires (template: ISCSIHostAdapter)
│
├── RetroCore.Devices.IEC         ← HLE peripherals (template: Devices.SCSI)
│     IECDiskDrive.cs           HLE 1541/1571/1581 serving d64/d71/d81 via storage callbacks
│     IECPrinter.cs             MPS-801/803 graphic + text; sinks to text/PDF
│     (future) Lle1541Drive.cs  drop-in LLE drive (own 6502 + 2× VIA + GCR) — NOT this pass
│
EXISTING packages (extend)
├── RetroCore.Chips.MOS           ← already has MOS6522 VIA
│     VIC-II/   MOS6567 (NTSC) + MOS6569 (PAL) video
│     VIC-I/    MOS6560/6561 video (VIC-20)
│     VDC/      MOS8563 80-column video (C128)
│     SID/      CadaverSID (active port)  [+ future reSID rework]
│     CIA/      MOS6526 (v1 + completed serial)
│     PLA/      C64 PLA banking decoder
│     MMU/      CPU $00/$01 I/O-port latch (NO 6510/8502 core)  +  MOS8722 MMU (C128)
│
NEW machine packages (template: Machines.Dragon / Machines.AppleII)
├── RetroCore.Machines.C64
├── RetroCore.Machines.C128
├── RetroCore.Machines.Vic20
└── RetroCore.Machines.CommodoreLCD
```

**Not in scope:** TED (7360/8360) — that is Plus/4 and C16, which are not among the
four machines. Skip it.

---

## 2. Prerequisites to VERIFY first (no assumptions)

These gate the plan and must be checked against the actual code before relying on
them. Do **not** assume any are true.

> **CPU policy (decided):** we use **`CPU.MOS6502`** for all four machines. We do
> **NOT** create a 6510/8502 CPU variant — the 6510/8502 are an NMOS 6502 core
> plus an on-chip `$00/$01` I/O port (see B1). **Extend `CPU.MOS6502` only if
> needed** (e.g. if the zero-page port intercept or a missing opcode can't be
> handled cleanly outside the core).

1. **65C02 support in `CPU.MOS6502`** — the Commodore LCD uses a 65C02 (extra
   opcodes + addressing modes). VERIFY the package covers 65C02; if not, that is a
   CPU-package extension that precedes LCD.
2. **NMOS 6502 illegal/undocumented opcodes** — many C64/C128 titles rely on them
   (the 6510/8502 share the NMOS 6502 core). VERIFY coverage in `CPU.MOS6502`;
   if missing, extend the core. Record the gap (affects compatibility, not boot).
3. **Two CPUs in one machine** — C128 CP/M mode needs an 8502 **and** a Z80 on the
   same bus with only one active at a time (the legacy `_activeCpu` swap idea).
   VERIFY whether `MachineBase` / the scheduler can host and switch between two
   CPU instances; if not, this is an architecture task inside the C128 phase.
4. **`CPU.Z80` reuse** — Tiki100 already uses `CPU.Z80`. VERIFY it can be attached
   to a shared `SystemBus` the same way the 8502 is.
5. **Scheduler frequency registration** — confirm the per-chip
   `RegisterDeviceByFrequency` pattern (used by SCSI/Sun) is the same one VIC-II /
   SID / CIA should use, and confirm sub-φ timing (VIC-II dot clock) is expressible.

### 2.1 Findings (verified 2026-06-14)

Read-only investigation of `CPU.MOS6502` and `Machines.Base` resolved most of the
above:

 - **65C02 — ✅ already implemented.** `CpuMOS6502(ISystemBus, CpuLevel6502.CMOS_65C02)`; full CMOS set (STZ/BRA/PHX·PHY·PLX·PLY/TRB·TSB/RMB·SMB/BBR·BBS, `(zp)`, `($nnnn,X)`) and the fixed JMP-indirect. LCD CPU prereq cleared.
 - **NMOS illegal opcodes — ✅ already implemented** (all 81, incl. SLO/RLA/SRE/RRA/DCP/ISC/LAX/SAX/SBX and the unstable SHA/SHX/SHY/TAS/LAS). C64/C128 compat prereq cleared. (On 65C02 they execute as sized NOPs.)
 - **`$00/$01` port — no CPU change needed.** All access goes through `ISystemBus`; a bus-mapped device at `$00-$01` intercepts naturally. Confirms B1's "prefer a tiny device" path.
 - **IRQ — ✅ level-sensitive/latched** (`RaiseInterrupt`/`ClearInterrupt(IrqType.IRQ)`, latch held while I-flag set). Correct for the CIA.
 - **RDY / badline cycle-steal — ❌ NOT present.** This is the **one CPU extension we will need**: add a `RaiseHalt`/`ClearHalt` (the execute loop already honours `stopMode`) or an RDY line, so VIC-II badlines stall the 6502 ~40–43 cyc. Extend `CPU.MOS6502` (allowed by the CPU policy).
 - **Two CPUs, one active (C128 CP/M) — feasible with MODEST `Machines.Base` changes (~1–2 days), NOT an architecture rewrite.** Both `CpuMOS6502` and `CpuZ80` take the same `ISystemBus`; `MachineBuilder` already builds the bus separately from the CPU (Dragon pattern). What needs touching: `MachineBase` holds a single `Cpu` (add active-CPU switch), the scheduler tracks one `_currentCpuTick`, and `AttachDebugger` wires one CPU. C128 CP/M (D5) stays in scope.
 - **Shape:** `CpuMOS6502 : CpuBase`, `CpuState6502` struct + `MOS6502Registers` props (dual surface), non-virtual `int ExecuteOne()`.

---

## 3. The IEC bus — architecture (Phase A)

Model the **electrical bus**, following the SCSI bus pattern, so an LLE drive can
later replace an HLE drive with no machine changes.

### 3.1 Signals (wired-OR, open-collector — like SCSI control lines)

The Commodore serial bus has three driven lines plus reset, and the C128/1571
fast-serial extension adds SRQ:

- **ATN** — Attention (controller → all; begins a command sequence).
- **CLK** — Clock (handshake).
- **DATA** — Data (handshake; also the EOI / "I'm here" signalling).
- **SRQ** — Fast-serial clock (C128 burst mode; idle on standard bus).
- **RESET** — bus reset.

Every device contributes via wired-OR exactly as `SCSIBus` ORs `SCSIControl`. The
bus is **passive**: it ORs line states and notifies waiting devices on edges
(`IECDevice.OnBusChanged()`, template `SCSIDevice.scsi_ctrl_changed()`).

### 3.2 Protocol layer (HLE timing-aware)

The standard serial protocol is a byte-level handshake over CLK/DATA driven by
ATN sequences:

- Controller asserts **ATN**, sends **LISTEN <dev>** / **TALK <dev>** /
  **UNLISTEN** / **UNTALK** / **OPEN/CLOSE <secondary>** under attention.
- Then byte transfer with the CLK/DATA handshake (talker→listener), including the
  **EOI** (end-of-info) timing handshake and the **turnaround** when the
  controller becomes a listener after TALK.

Model these as an FSM on `IECDevice` (template: `SCSIFullDevice.step()` /
`STATE` enum). HLE devices implement the *protocol*, not a drive CPU — they map
LISTEN/TALK + secondary address + filename to storage operations.

### 3.3 Burst-mode fast serial (C128 + 1571/1581)

Burst mode bypasses the slow CLK/DATA handshake: bytes are clocked through the
**CIA shift register** using **SRQ** as the clock and **DATA** as the bit line.
This requires:

- The **completed CIA serial shift register** (Phase B) wired so the host CIA's
  SP/CNT pins connect to the bus SRQ/DATA lines.
- The HLE drive understanding the burst command channel.

This is why CIA v1's serial path must be finished, not left "fake".

### 3.4 Host-adapter + storage

`IIECHostAdapter` (template `ISCSIHostAdapter`): a machine creates an `IECBus`,
attaches devices at bus addresses **8–11** (drives) and **4–7** (printers), and
wires storage callbacks (`BlockRead/BlockWrite/IsMounted/DeviceInfo`) to the
existing `StorageManager`. Drives are backed by `.d64/.d71/.d81` images through
those callbacks — no image parsing inside the bus.

### 3.5 Phase-A deliverables & tests

- `Buses.IEC` + `Devices.IEC` packages build clean, SourceLink inherited.
- Unit tests (NUnit, no LINQ/foreach):
  - line wired-OR / edge-notification correctness;
  - ATN command sequence (LISTEN/TALK/UNLISTEN/UNTALK);
  - byte handshake incl. EOI + turnaround;
  - OPEN/READ a PRG from a `.d64` via the HLE drive → bytes match the image;
  - two drives (8 + 9) addressable independently;
  - printer device (4) captures CHROUT bytes;
  - burst-mode shift sequence (after Phase B) round-trips a block.

---

## 4. Chip ports (Phase B) — into `Chips.MOS`

Each chip follows the existing `Chips.MOS` conventions: `[Chip]` identity,
`[ChipRegisterMap]` + register enum with `[Description]`, `[ChipRegisterBits]`
`[Flags]` decode, `ChipBase` + `IMemoryDevice`/`ISoundChip`, `PeekByte` for
debug-safe reads, named delegates (no `Action`/`EventArgs`), and the
`retrocore-chip-cli-decoration` recipe. **Bring every legacy comment over
verbatim** (datasheet cites, gotchas) — scrub only reference-emulator names.

Port order is dependency-driven, not machine-driven, so C64 has everything it
needs first.

| # | Chip | New type(s) | Legacy source | Notes |
|---|---|---|---|---|
| B1 | **CPU $00/$01 I/O port** | `CpuIoPort` (or a `CPU.MOS6502` extension) | logic in `Emulated.HW\MOS\MMU\MOS6510CpuPort.cs` | We use `CPU.MOS6502` — **no 6510/8502 core**. Model the on-chip `$00/$01` data-direction + I/O port that drives LORAM/HIRAM/CHAREN. **Prefer** a tiny bus-mapped `IMemoryDevice` at `$00-$01`; extend `CPU.MOS6502` only if the zero-page intercept can't be done cleanly at the bus level. |
| B2 | **C64 PLA** | `Pla906114` (or `C64Pla`) | banking logic in `Emulated.Machines\Commodore\C64\C64Memory.cs` | Decodes 6510-port + GAME/EXROM into a bank config; machine applies it via `InstallOverlay`/`SetOverlayEnabled` (Tiki100 pattern). |
| B3 | **CIA 6526** | `MOS6526` + Timer/Port/Serial/Interrupt/TimeOfDay | `Emulated.HW\MOS\CIA\` (v1) | Port v1 **and complete the serial shift register** (bidirectional + SP/CNT ↔ bus SRQ/DATA) for burst mode. Use the §4.1 references to get serial/TOD timing right. |
| B4 | **VIC-II** | `MOS6567` (NTSC) + `MOS6569` (PAL) | `Emulated.HW\MOS\Video\VIC-II\` | Full raster/sprite/badline engine + modular Border/Graphics/Memory/Raster/Sprite units + `ColorMap`. Drives the φ stretch / badline cycle-stealing the CPU must honour. |
| B5 | **SID** | `CadaverSID` (name TBD) | `Emulated.HW\MOS\Sound\CadaverSID\` | Active SID. Implement `ISoundChip` → `SoundMixer` (MacIIci ASC is the worked example). reSID rework is a *later* task. |
| B6 | **VDC 8563** | `MOS8563` | `Emulated.HW\MOS\Video\VDC\` | C128 80-column. Own 16 KB/64 KB video RAM, register-indexed. |
| B7 | **MMU 8722** | `MOS8722` | `Emulated.HW\MOS\MMU\MOS8722.cs` | C128 bank switching / shared RAM / common areas / Z80 mapping. |
| B8 | **VIC-I** | `MOS6560` (NTSC) + `MOS6561` (PAL) | `Emulated.HW\MOS\Video\Vic-I\MOS6561.cs` (44-line **stub**) | Legacy is a stub → effectively a **new implementation** aligned to reference. Includes VIC-I's sound + ADC/joystick reads. |

### 4.1 Reference sources for the CIA (clean-room — reference only, never copied)

**Licensing reality (verified 2026-06-14):** RetroCore ships under **MIT**
(`E:\Dev\Repos\Ronny\RetroCore\LICENSE`). Therefore:

- **Our CIA code stays the floooh/chips-derived C# v1** — its lineage is **zlib**,
  which is MIT-compatible. That attribution is legitimate and stays in the header.
- **VICE is GPLv2** (`E:\Dev\Emulators\C64\vice-emu-code\vice\COPYING`) — we may
  **NOT** copy any VICE source into our MIT packages.
- **MAME `mos6526.cpp` is BSD-3-Clause** — copying it would require reproducing its
  copyright notice, which collides with the "never name reference emulators in
  shipped artifacts" rule. So it too is **reference-only**.

We therefore complete the CIA (especially the serial shift register + TOD timing)
**clean-room**: read the references to understand behaviour, then write our own
code. No copied lines, no attribution to MAME/VICE in any shipped artifact.

CIA reference files (read for behaviour, do not copy):

 - MAME 6526/8520 core: `E:\Dev\Emulators\mame\src\devices\machine\mos6526.cpp` (+ `.h`).
 - VICE generic CIA core: `E:\Dev\Emulators\C64\vice-emu-code\vice\src\core\ciacore.c` and `ciatimer.c` (+ `cia.h`) — authoritative for timer pipeline, ICR semantics, and the serial shift register.
 - VICE drive-side burst CIAs: `E:\Dev\Emulators\C64\vice-emu-code\vice\src\drive\iec\cia1571d.c` and `cia1581d.c` — directly relevant to **C128 burst-mode fast serial** (SP/CNT ↔ SRQ/DATA wiring).

The same clean-room, reference-only policy applies to every other chip and machine
in this plan (VIC-II, SID, VDC, etc.): MAME + VICE are documentation, not source.

Each chip ships with its own unit-test fixture before the machine that needs it:
register read/write semantics, timer/IRQ behaviour, video raster/sprite output
sampled to a framebuffer, SID register + sample generation, CIA TOD + serial
shift sequence.

---

## 5. Machine ports

Each machine package mirrors `Machines.Dragon`: `src/ tests/ docs/ docfx/
README.md TODO.md` with a `\`\`\`status\`\`\`` fence, `[Machine]` +
`[MediaDirectory]` + `[CartridgeSupport]` attributes, `MachineBuilder` for the
bus, chips attached via `AttachMemoryDevice`/`RegisterDevice`, ROM embedded as
byte arrays, `#region` + section-banner structure with rich comments. Bring over
legacy comments verbatim.

**"Done" bar (per repo CLAUDE.md):** boot must reach a verified late anchor locked
by a regression test. "Builds + smoke tests pass" is *not* Done. After any change
under `Machines.*`, run `pwsh src\eng\scripts\sync-port-status.ps1` and reconcile
`PORT-STATUS.md`.

### 5.1 C64 (Phase C) — first, proves the whole stack

Briefing: `c64-machine-port-briefing.md`. Needs B1–B5 + Phase A.

- Memory map + banking: RAM / BASIC / KERNAL / CHARGEN / I/O ($D000–$DFFF) /
  cartridge windows, switched by 6510 port + PLA via overlays.
- Chips: VIC-II (+ color RAM at `$D800`), SID (`$D400`), CIA1 (`$DC00`,
  keyboard/joystick/IRQ), CIA2 (`$DD00`, IEC serial + NMI + VIC bank).
- IEC: attach `IECBus`, drive #8 (HLE), printer #4.
- Cartridge: `.crt` via the `IExpansionPort`/`IExpansionCard` pattern (Dragon is
  the template); port the 4 legacy cart types (Normal/AtomicPower/Ocean/Zaxxon).
- Keyboard: C64 matrix via `IInputMachine`/`IMatrixKeyboardMachine`.
- **Anchor:** framebuffer shows `**** COMMODORE 64 BASIC V2 ****` / `38911 BASIC
  BYTES FREE` / `READY.` + flashing cursor. Regression test asserts non-black
  framebuffer + OCR/byte-match of the banner region. Plus: `LOAD"$",8` lists a
  d64 directory; `LOAD"*",8,1` + `RUN` runs a PRG.

### 5.2 C128 (Phase D) — heaviest; three "fast" features + dual CPU

Briefing: `c128-machine-port-briefing.md`. Needs B3,B4,B5,B6,B7 + Phase A + the
CPU prerequisites (§2.3/2.4).

Sub-phases:

- **D1 — C128 native mode (1 MHz):** 8502 + VIC-II (40-col) + VDC (80-col) + 2×
  CIA + 8722 MMU + SID. Anchor: `COMMODORE BASIC V7.0` banner on **both** the
  40-col (VIC-II) and 80-col (VDC) outputs.
- **D2 — 2 MHz FAST:** CPU clock-doubling with VIC-II blanked in native mode.
  Scheduler honours the speed switch; test asserts instruction throughput doubles
  while VIC-II display is suppressed.
- **D3 — Burst-mode fast serial:** completed CIA serial (B3) + SRQ wiring +
  1571/1581 HLE drive understanding burst. Test: burst LOAD measurably faster and
  byte-identical to slow LOAD.
- **D4 — C64 mode:** GO64 path maps the machine to a C64 personality. Reuse the
  C64 anchor test from the C128 in C64 mode.
- **D5 — CP/M / Z80 (greenfield):** resolve §2.3 (two CPUs, one active). Z80
  mapped in, 8502 halted. Anchor: CP/M sign-on from the CP/M system disk. May
  remain in-flight if §2.3 needs broader `MachineBase` work — flag, don't fake.

### 5.3 VIC-20 (Phase E)

Briefing: `vic20-machine-port-briefing.md`. Needs **B8 (VIC-I, new impl)** + 2×
6522 VIA (already ported) + Phase A.

- Memory: unexpanded 5 KB + RAM-expansion blocks; VIC-I registers; color RAM.
- VIA1/VIA2: keyboard, joystick, IEC serial, timers, restore-key NMI.
- IEC: drive #8 + printer.
- Cartridge: VIC-20 cart windows.
- **Anchor:** `**** CBM BASIC V2 ****` / `3583 BYTES FREE` / `READY.` framebuffer
  match; directory list + PRG run from d64.

### 5.4 Commodore LCD (Phase F) — lowest priority, new implementation

No briefing yet (this plan + reference). Legacy is `NotImplemented` stubs, so this
is mostly greenfield. Needs §2.1 (65C02 in `CPU.MOS6502`) resolved first.

- 65C02 + 256 KB banked RAM + 5 ROM banks (kizapr/sizapr/sept-M/SS-CALC + char).
- 2× 6522 VIA, ACIA/6551 (modem), RTC, LCD gate-array video (256×192 mono).
- Bring over the legacy ROM byte arrays + the `Docs/` schematics references.
- **Bar:** best-effort to the BASIC prompt with the LCD panel rendering; lock
  whatever anchor we actually reach with a regression test. Acceptable to stay
  in-flight (no false Done).

---

## 6. Cross-cutting requirements

- **Reference manuals are authoritative:** when behaviour is in doubt, align with
  the primary hardware **datasheets / programmer's reference manuals** (MOS 6526,
  6567/6569 VIC-II, 6581/8580 SID, 8563 VDC, 8722 MMU, 6502/65C02), not guesswork.
  MAME + VICE are behavioural cross-checks (clean-room, §4.1); the datasheet wins
  when they disagree. Cite the manual + section in the code comment.
- **Comments:** preserve every legacy comment verbatim; add thorough XML docs +
  inline comments per repo standards (`feedback_xml_doc_comments_required`,
  `feedback_machine_class_structure_and_comments`). Scrub only reference-emulator
  names. No `<list>/<item>` — plain `-` bullets (`csharp-xml-comments`).
- **C# standards:** no LINQ, no `foreach`, named delegates, `[Flags]` with
  `1 << n`, member ordering, `MachineBuilder` only, never subclass `ISystemBus`,
  no ROM-bypass hacks / fake values / swallowed errors (`feedback_no_rom_bypass_hacks`).
- **Tests:** comprehensive NUnit per machine and per chip — boot-to-anchor
  framebuffer regression, chip-level correctness, IEC protocol + drive + printer,
  cartridge, keyboard matrix, banking. Run `dotnet test` and report real results;
  never claim pass without running.
- **CLI:** wire each machine into `RetroCore.Cli` (`cli-attach-machine`
  skill) so `machine.start c64` etc. work.
- **PORT-STATUS:** keep TODO `\`\`\`status\`\`\`` fences truthful; run
  `sync-port-status.ps1` after every `Machines.*` change.
- **Printers:** MPS-801/803 graphic + text; output sink writes a `.txt` and/or
  renders pages to **PDF** (choose a dependency-light PDF writer or emit
  PostScript/PDF directly — decide in Phase A printer task).

---

## 7. Sequencing summary

```
Phase A  IEC bus + HLE devices + printers (LLE-ready)         ── unblocks all machines' storage
Phase B  Chips into Chips.MOS  (B1 $00/$01 port → B2 PLA → B3 CIA → B4 VIC-II → B5 SID → B6 VDC → B7 8722 → B8 VIC-I)
Phase C  C64        (needs A + B1..B5)         ── proves the stack
Phase D  C128       (needs A + B3..B7 + CPU prereqs)   D1 native → D2 2MHz → D3 burst → D4 C64-mode → D5 CP/M(Z80)
Phase E  VIC-20     (needs A + B8 + 6522)
Phase F  LCD        (needs 65C02 verify; lowest priority)
```

Later (queued, not this pass):
- Clean **reSID** re-port from original source into a better model (SID accuracy).
- **LLE 1541** drive (own 6502 + 2× VIA + GCR) dropping into the Phase-A bus —
  enables fastloaders / copy protection / demos.
- CIA v2/v3 evaluation as an accuracy upgrade (only if a real gap appears).

---

## 7a. Reference documentation (authoritative — `E:\Dev\RetroDocs`)

Primary datasheets / programmer's manuals live in the local RetroDocs library
(organised by chip under `…\Public\docs\reference\chips\` and by machine under
`…\Public\docs\reference\machines\commodore\`). **These are the authority** per §6;
MAME/VICE are only behavioural cross-checks. Cite the manual + section in code.

Key files (full paths):

 - **CPU** — `…\reference\chips\cpu\mcs6500\mcs6500_family_hardware_manual.pdf` + `…_programming_manual.pdf`; `…\cpu\MOS_6510\mos_6510_mpu.pdf`; `…\cpu\MOS_6510\NoMoreSecrets-NMOS6510UnintendedOpcodes-20142412.pdf` (illegal opcodes); `…\cpu\MOS_65C02\w65c02s.pdf` (LCD).
 - **CIA 6526** — `…\reference\chips\io\MOS_6526_CIA\MOS_6526_CIA_Datasheet.pdf`; `…\reference\CIA\A Software Model of the CIA6526.doc` + `cia6526_software_model.tar.gz`; **`…\reference\CIA\C128-CIA1-SRQIN-CNT.png`** (burst-mode SRQ/CNT pin wiring — directly for D3).
 - **VIC-II** — `…\reference\chips\video\MOS_6567-6569_C64_application.txt`; `…\video\VIC-Article.txt`. **VIC-I** — `…\video\MOS_Technology_VIC.md`. **VDC 8563** — `…\video\MOS_Technology_VDC.md`.
 - **SID** — `…\reference\chips\sound\MOS_6581_SID\Commodore_SID_6581_Datasheet.pdf`.
 - **MMU 8722** — `…\reference\chips\mmu\MOS_8722.md`.
 - **C64** — full Programmer's Reference Guide (8 chapters + `-08-schematics.pdf`) and User's Guide under `…\reference\machines\commodore\C64\`; `…\C64\Commodore_64_memory_map.pdf`; `…\C64\c64_pla_dissected_r1.1_a4ds.pdf` (PLA banking — for B2).
 - **C128** — `…\machines\commodore\C128\Commodore_128_Programmers_Reference_Guide.pdf`; `…\Public\docs\machines\commodore\C128_Memory_Mapping.pdf` (banking/MMU).
 - **IEC bus / DOS** — `…\machines\commodore\Peripherals\serial-bus.pdf` (IEC protocol) + `Inside_Commodore_DOS.pdf` (drive/DOS behaviour — for Phase A HLE drives).
 - **LCD** — `…\Public\docs\machines\commodore\LCD_Preliminary_Spec.pdf`.

**Documentation GAPS to source (no assumptions until found):** 1541/1571/1581
drive datasheets and **MPS-801/803 printer** manuals are *not* in RetroDocs. For
Phase A HLE drives, `Inside_Commodore_DOS.pdf` + `serial-bus.pdf` cover the bus +
DOS layer; for printers and any LLE-drive follow-up, locate proper manuals (or use
the reference emulators' behaviour clean-room) before implementing — do not guess.

## 8. Open questions / risks

1. **C128 dual-CPU** — RESOLVED to *modest* `MachineBase` work (§2.1), not a
   rewrite. Still the largest single task; if it slips, D5 (CP/M) stays in-flight
   while D1–D4 ship.
2. **65C02** — RESOLVED (§2.1): already in `CPU.MOS6502`. No longer a risk.
3. **VIC-II cycle-stealing** — CONFIRMED MISSING (§2.1). Concrete task: add a
   `RaiseHalt`/`ClearHalt` (or RDY) to `CPU.MOS6502` so badlines stall the 6502.
   First real CPU-package change; do it early in Phase B (before B4 VIC-II).
4. **PDF output** dependency choice for printers — keep it dependency-light
   (emit PDF/PostScript directly or a tiny writer; decide in the Phase-A printer task).
5. **Burst-mode correctness** depends on completing CIA serial *and* matching the
   1571/1581 burst command channel — validate against the datasheet + the
   `C128-CIA1-SRQIN-CNT.png` wiring (§7a), no guessing.
6. **Doc gaps** — 1541/1571/1581 and MPS-801/803 manuals are not in RetroDocs
   (§7a). Source them before LLE-drive / printer-graphics work.
