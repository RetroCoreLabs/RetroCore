# Port Legacy 68K Machines into the Nuget Layout

This document plans the Nuget port for every legacy 68K-family machine in
`Emulated.Machines/`. Linked from `TODO-PRIO.md`.

The canonical pattern is established by
`src/Machines/Generic/RetroCore.Machines.M68000` (the pilot, already shipping)
and `src/Machines/DragonData/RetroCore.Machines.Dragon` (more complex, ships with
DocFX + cartridge support). Every machine here ports to the same shape:

- Inherits `MachineBase`
- Built on canonical `SystemBus` + `MachineBuilder` (no `SystemBusAdapter`)
- `[Machine]` attribute for catalogue discovery
- Implements `IConsoleMachine` + `IGraphicsMachine` + `IInputMachine` +
  `IAudioMachine` as appropriate
- Uses NuGet chip packages for every peripheral; no Emulated.* references

> **Total realistic effort for the whole port: 3–6 focused weeks of work.**
> No single session lands more than one machine; most chip ports take their
> own session.

---

## 0. Prerequisites (block everything else)

### 0.1 — Finish the MC68K canonical CPU pattern (4–6 h)

`src/CPU/RetroCore.CPU.MC68K` got the bare-minimum
`MC68KCpu : CpuBase` inheritance during the M68000 pilot but the rest of the
8-point CPU completion checklist (per `retrocore-cpu-design` skill §
"CPU Completion Checklist") is **not** met:

- No `MC68KRegisters : RegistersBase` with `[Register]`-decorated property
  wrappers that forward to fields of the existing `CpuState` struct (Musashi-
  style dual register surface — see `nuget_dual_surface_registers`).
- `CpuRegisters` is never set on the CpuBase property → debugger / DAP UI sees
  no registers via reflection.
- No `ICpuTracer` wired into the dispatch loop (the `Tracer` + `TracingEnabled`
  fields on `CpuBase` are inherited but unused).
- No `CpuBaseInheritanceTests` fixture proving `cpu is CpuBase`, `Bus` matches
  ctor, `Reset` clears base state, `CpuRegisters` is the concrete type, and
  reflection discovers every register.
- No 1M-instruction perf gate (`PerfHarness.RunAndRecord`) writing to
  `src/CPU/RetroCore.CPU.MC68K/perf/perf-history.jsonl` with a
  hard floor of `> 1M instr/sec`.
- README / CHANGELOG don't describe the CpuBase inheritance + register wiring
  + perf baseline.

This must land before any 68K machine port can pass review against the skill
standards.

### 0.2 — ~~Fix the 20 pre-existing MC68K MMU failures~~ ✅ DONE

Fixed in commit `a4e4a2f78` ("CPU.MC68K: fix PMOVE encoding + page-walk
test bugs (20 MMU failures)"). All 39 `MmuTests` now pass; the MC68030
MMU is functional for MacIIci.

If more 68030 MMU edge cases surface during the MacIIci boot, file new
tests against the spec — don't change the working ones.

### 0.3 — ~~Wire the visual terminal~~ ✅ DONE

Landed across commits `c65c1a1c3`, `dd2f989f6`, `d6cb5e8a8`, `56f54aecb`,
`d9370b96d`. New package `RetroCore.Chips.Terminal` ships
`TerminalDisplay : IDisplayChip` plus the full bitmap font set
(VT100 / VT220 / VT320 / VDU301 / TDV2200) and a zero-alloc rasteriser.
M68000 implements `IGraphicsMachine` + `IInputMachine` via the terminal,
with a framebuffer snapshot regression test.

Reusable for every text-mode 68K machine going forward (Sun-2/3 console,
AtariST low-res text, Mac classic via debug port).

---

## 1. Machine inventory

| # | Legacy machine | Lines | Status | New Nuget package |
|---|----------------|------:|--------|-------------------|
| 1 | `Machine68000` (generic test bench) | 539 | ✅ DONE | `RetroCore.Machines.M68000` |
| 2 | `AtariSTMachine` (520ST/1040ST/Mega) | 539 (+ 1776 helpers) | Next | `RetroCore.Machines.AtariST` |
| 3 | `MachineMachintosh` (Mac classic — Plus / SE / SE/30) | 333 (+ 781 mem/disp) | Pending | `RetroCore.Machines.MacClassic` |
| 4 | `MachineMacIIci` (Mac IIci) | 432 (+ 546 mem) | Pending | `RetroCore.Machines.MacIIci` |
| 5 | `MachineSun2` (Sun-2/120 / Sun-2/50) | 597 (+ 2301 mem/devices) | Pending | `RetroCore.Machines.Sun2` |
| 6 | `MachineSun3` (Sun-3 + Sun-3x family) | 610 (+ 4306 mem) | Pending | `RetroCore.Machines.Sun3` |

(SPARC machines — Sun-4 family — are SPARC, not 68K; covered separately.)

---

## 2. Chip dependencies — the real long pole

Each chip needs its own Nuget home before any consuming machine can land. Most
chips are reused across multiple machines, so the cost amortises.

### 2.1 — Already in Nuget today (verify parity, don't re-port)

| Chip | Nuget package | Used by |
|------|---------------|---------|
| `MC6850` ACIA | `Chips.Motorola` | AtariST × 2, Dragon 64 |
| `WD17XX` floppy controller | `Chips.WesternDigital` | AtariST, Dragon DOS cart |
| `YM2149` PSG | `Chips.GeneralInstruments` | AtariST |

Verify the existing impls cover what AtariST actually exercises. If not,
extend in place — don't fork.

### 2.2 — Chips to port into existing Nuget packages (incremental)

| Chip | Target package | Hours | Used by |
|------|----------------|------:|---------|
| `MC68901 MFP` (timers/serial/GPIO/IRQ) | `Chips.Motorola` | 4–8 | AtariST |
| `MOS6522 VIA` | NEW: `Chips.MOSTechnology` (or fold into existing `Chips.Motorola`) | 4–8 | Mac classic, MacIIci |
| `Z8530 SCC` | `Chips.Zilog` | 4–8 | Mac classic, MacIIci, Sun-2 (×2), Sun-3 (×2) |

### 2.3 — New Nuget chip packages required

#### `RetroCore.Chips.Apple`

| Chip | Hours | Used by |
|------|------:|---------|
| `IWMController` (Integrated Woz Machine — floppy) | 4–8 | Mac classic |
| `SWIM1Controller` (Sander-Woz Integrated Machine — floppy v2) | 4–6 | MacIIci |
| `AppleSoundChip` (ASC) | 4–8 | MacIIci |
| `RBV` (RAM-Based Video controller) | 4–8 | MacIIci |
| `MacRTC` (Apple custom 343-0042-B + 256B PRAM) | 1–2 | MacIIci |
| `ADBBus` + `ADBModem` | 2–4 | MacIIci |
| `MacSCSI` (Apple wrapper around NCR5380) | 2–4 | Mac classic, MacIIci |
| `DAFB` (Display Adapter / FrameBuffer — IIci video) | 4–8 | MacIIci |
| **Subtotal** | **25–48** |

#### `RetroCore.Chips.Atari`

| Chip | Hours | Used by |
|------|------:|---------|
| `AtariSTDMA` (custom DMA controller) | 2–4 | AtariST |
| `AtariSTShifterDisplayChip` (video shifter) | 4–8 | AtariST |
| `IKBDController` (HD6301 protocol-level) | 2–4 | AtariST |
| **Subtotal** | **8–16** |

#### `RetroCore.Chips.Sun`

| Chip | Hours | Used by |
|------|------:|---------|
| `Sun2MMU` | 4–8 | Sun-2 |
| `Sun3MMU` | 4–8 | Sun-3 |
| `SunBwTwo` (B&W framebuffer) | 2–4 | Sun-2, Sun-3 |
| `SunCgTwoBoard` (8-bit colour) | 4–8 | Sun-3 |
| `SunCgFour` (8-bit colour, P4) | 4–8 | Sun-3 |
| `SunCgSix` (24-bit + GX accelerator) | 4–8 | Sun-3 |
| `SunSerialMouse` | 1–2 | Sun-3 |
| `SunESPBoard` (NCR53xx SCSI — already partly ported to other Sun packages) | 4–8 | Sun-3 |
| `Sun3SIBoard` (Sun-3 SCSI/Floppy) | 4–8 | Sun-3 |
| `SunLance` (AMD AM7990 LANCE Ethernet) | 2–4 | Sun-3 |
| `SunDevices` (Sun-2 misc I/O) | 2–4 | Sun-2 |
| **Subtotal** | **35–70** |

#### Other small chip packages (or fold into `Chips.Other`)

| Chip | Target package | Hours | Used by |
|------|----------------|------:|---------|
| `Intersil7170` RTC | NEW: `Chips.Intersil` (or `Chips.Other`) | 1–2 | Sun-3 |
| `MM58167B` RTC | NEW: `Chips.Microchip` (or `Chips.Other`) | 1–2 | Sun-2 |
| `Am9513STC` 5-channel timer | `Chips.AMD` (new) | 4–8 | Sun-2 |
| `AM7990 LANCE` Ethernet | `Chips.AMD` (new) | covered by SunLance | Sun-3 |
| `NCR53xx` SCSI | `Chips.NCR` (new — separate from Sun wrappers) | 4–8 | Mac classic, MacIIci, Sun-3 |
| **Subtotal** | | **10–20** |

### 2.4 — Total chip-port work

**78–154 hours** of focused chip-port work before all the machine-port work
can begin.

---

## 3. Machine-port phases (after the chips land)

For every machine, the per-machine work is:

1. Create `Nuget/RetroCore.Machines.<Name>/` (src + tests + docs).
2. Add the package to `Nuget/RetroCore.slnx` under `Machines/<Name>`.
3. Build `<Name>Machine.cs` against `MachineBuilder` — strict per-region
   memory map, `useFastPath:false` on RAM that overlaps any chip range.
4. Wire interrupts/events between chips and the CPU.
5. Implement `IConsoleMachine` (where appropriate) + `IGraphicsMachine` +
   `IInputMachine` + `IAudioMachine`.
6. Boot test: run N instructions, assert framebuffer non-blank or UART/ROM
   produces expected text.
7. Decorate with `[Machine]` so the catalogue picks it up — runner attaches
   via `--id <name>` or `--dll <path>`.
8. Update `Nuget/RetroCore/README.md` umbrella catalog with the new entry.

Per-machine effort estimate (assuming all required chips already shipped):

| Machine | Hours | Critical chips | Notes |
|---------|------:|----------------|-------|
| AtariST | 6–10 | MFP, Shifter, DMA, IKBD, ACIA × 2, YM2149, WD17XX | Smallest after pilot. PAL 50 Hz timing. TOS ROM external. |
| Mac classic | 8–12 | VIA, SCC, IWM, MacSCSI, MacRTC | DiskEmu — figure out if it stays inside the package or graduates. |
| MacIIci | 12–20 | RBV, SWIM1, ASC, SCC, VIA, ADB, MacSCSI, MacRTC, DAFB | 68030 MMU MUST be working (prerequisite §0.2). |
| Sun-2 | 12–20 | Sun2MMU, BwTwo, SCC × 2, MM58167B, Am9513STC, SCSIHostAdapter | Multibus and VME variants. |
| Sun-3 | 20–30 | Sun3MMU, BwTwo + CgTwo + CgFour + CgSix, SCC × 2, Intersil7170, ESP/SI SCSI, LANCE, Sun3x extras | The biggest by far. Sun-3 + Sun-3x are partially separate machines. |
| **Subtotal** | **58–92** | | |

---

## 4. Total effort

| Bucket | Hours |
|--------|------:|
| 0. Prerequisites — MC68K canonical pattern only (MMU + terminal ✅ done) | 4–6 |
| 2. Chip ports | 78–154 |
| 3. Machine ports | 58–92 |
| **Total remaining** | **140–252 hours** |

**3–6 weeks of focused full-time work.** Realistic at 1–2 sessions per
chip / per machine, with verification + commits per session.

---

## 5. Recommended execution order (smallest-blast-radius first)

### Wave 1 — Prerequisites

1. Complete MC68K canonical pattern (§ 0.1) — 4–6 h ⬅ remaining
2. ✅ MMU fix landed (commit `a4e4a2f78`)
3. ✅ Visual terminal landed (commits `c65c1a1c3` … `d9370b96d`)

### Wave 2 — AtariST stack

4. `Chips.Motorola.MC68901_MFP` — 4–8 h
5. Verify YM2149 + WD17XX + MC6850 ACIA parity in existing packages — 1–2 h
6. NEW package `Chips.Atari` with DMA + Shifter + IKBD — 8–16 h
7. `Machines.AtariST` — 6–10 h
8. Boot test: TOS prompt visible in `GraphicsMachineRunner` window

### Wave 3 — Mac classic stack (proves shared chip reuse pays off)

9. NEW package `Chips.MOSTechnology.MOS6522VIA` — 4–8 h
10. NEW chip `Chips.Zilog.Z8530SCC` (extend existing Chips.Zilog) — 4–8 h
11. NEW package `Chips.Apple` with IWM + MacSCSI + MacRTC — 7–14 h
12. `Machines.MacClassic` — 8–12 h
13. Boot test: Mac SE happy-mac icon

### Wave 4 — MacIIci (depends on Wave 3; MMU prerequisite ✅ done)

14. Extend `Chips.Apple` with SWIM1 + ASC + RBV + ADB + DAFB — 18–34 h
15. `Machines.MacIIci` — 12–20 h
16. Boot test: System 7 boot screen / desktop

### Wave 5 — Sun-2 (mostly independent of Apple wave)

18. NEW package `Chips.Sun` with Sun2MMU + BwTwo + SCSIHostAdapter +
    `SunDevices` — 12–20 h
19. NEW chip `Chips.AMD.Am9513STC` (or fold in `Chips.Other`) — 4–8 h
20. NEW chip `Chips.Microchip.MM58167B` (or fold in `Chips.Other`) — 1–2 h
21. `Machines.Sun2` — 12–20 h
22. Boot test: SunOS 4 PROM banner

### Wave 6 — Sun-3 (largest, leans on Wave 5 chips)

23. Extend `Chips.Sun` with Sun3MMU + CgTwo/CgFour/CgSix + ESP/SI/LANCE +
    SunSerialMouse — 25–55 h
24. NEW chip `Chips.Intersil.Intersil7170` — 1–2 h
25. `Machines.Sun3` — 20–30 h
26. Boot test: SunOS 4 console banner on bwtwo + login prompt

---

## 6. Cleanup at the end

After every machine and chip is ported and every consumer migrated:

1. Delete `Emulated.HW/Common/Chips/SystemBusAdapter.cs` — banned in the
   Nuget tree, must not return.
2. Delete `Emulated.Machines/68K/Cpu680xx*.cs` — the legacy CPU adapter is
   no longer reachable.
3. Delete the legacy machine files under `Emulated.Machines/`.
4. Delete the obsolete legacy chip files in `Emulated.HW/` once nothing
   references them.
5. Verify the umbrella sln `Nuget/RetroCore.slnx` builds clean and
   `dotnet test` passes for every Nuget package.
6. Update `Nuget/RetroCore/README.md` umbrella catalog with every new
   machine + chip package + GitHub repo / docs URL.
7. Add an `xref` entry for each new package's `xrefmap.yml` to the
   eventual umbrella DocFX site (see `TODO-PRIO.md` — *DocFX umbrella
   site for RetroCore*).

---

## 7. References

- **Pilot**: `src/Machines/Generic/RetroCore.Machines.M68000/` — read this
  end-to-end before starting any new machine port.
- **Chip pattern**: `src/Chips/RetroCore.Chips.Motorola/src/`
  (PIA, ACIA, SAM, VDG) — canonical chip Nuget shape.
- **Machine pattern**: `src/Machines/DragonData/RetroCore.Machines.Dragon/src/Dragon32Machine.cs`
  — the most-decorated reference machine (graphics + cartridge + cassette + sound).
- **Standards**:
  - `C:\Users\ronny\.claude\skills\retrocore-csharp\skill.md`
  - `C:\Users\ronny\.claude\skills\retrocore-cpu-design\skill.md`
- **Per-package porting recipe**: `~/.claude/projects/E--Dev-Repos-Ronny-RetroCore/memory/feedback_finish_cpu_before_next.md`
  (don't start the next CPU/machine until the current one ticks every box).
