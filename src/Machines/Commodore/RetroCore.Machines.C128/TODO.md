# TODO — RetroCore.Machines.C128

```status
package: RetroCore.Machines.C128
phase: in-flight — D1 native BOOTS BASIC 7.0 + D2 2MHz turbo + D4 GO64 (C64 mode boots COMMODORE 64 BASIC V2) + keyboard (standard + extended) + VDC 80-col text render + dual-CPU framework (D5 groundwork)
boots: yes — native reaches BASIC 7.0 READY and types; GO64/C64 mode reaches "COMMODORE 64 BASIC V2"; VIC-IIe 40-col + VDC 80-col both render; MMU banking + page relocation via the MachineBuilder fluent model (per-page dispatch table hot path); registered in retrocore-cli + Avalonia UI
tests: 42 green (construction, native boot-to-READY, keyboard standard+extended $D02F, 2MHz turbo $D030, GO64 C64 banner, VDC render, dual-CPU $D505 select, mid-stream bank switch, disk LOAD/SAVE via the reused C64 IEC stack); registered in retrocore-cli + Avalonia UI
disk: LOAD/SAVE + IEC bus work (HLE drives, devices 8-11, .d64/.d71/.d81). The LLE (real-ROM) 1571 over the bit-level slow IEC bus WORKS: a genuine C128 boots to READY with the real-ROM 1571 seated and LOAD"...",8,1 completes (regression LoadOverBus_C128_RealKernal_ThroughGenuine1571Rom_SlowSerial). D3 burst fast-serial is an opt-in optimization on top (default OFF) and still being brought up — bug isolated to the armed-state slow ATN command reception (see HANDOFF). See src/docs/architecture/lle-1571-drive-plan.md
blocker: CP/M (D5) IN PROGRESS — big breakthroughs: Z80-FIRST power-on boot WORKS (opt-in Z80FirstBoot: Z80 is the reset CPU, runs its BIOS, hands off to the 8502 via $D505, boots BASIC; Z80 port I/O now wired to memory so the BIOS reaches CIA1 etc.); the GCR boot disk is read; the CP/M auto-boot stages the $FFD0 Z80-switch and LOADS CPM+.SYS partway. CP/M sign-on now reduces to ONE remaining bug: the burst (D3) armed-drive turnaround (the CP/M loader uses burst fast-serial at $E3BA). NOTE: the CP/M boot disk is GCR, NOT MFM — P5/WD1770 is for foreign disks, NOT the CP/M enabler. Remaining after CP/M: P5 (WD1770 MFM foreign disks) + P6 (write/SAVE). Also deferred: VDC bitmap/graphics; GO64 cartridge/C=-key auto-trigger; extended virtual-keyboard keys. HANDOFF: src/docs/architecture/c128-lle1571-HANDOFF.md
```

**Status:** **Briefed** (2026-05-17, 1043 lines) — ready for porting agent
**Wave:** 1 (higher complexity than the rest of Wave 1)
**Briefing:** [`src/docs/architecture/c128-machine-port-briefing.md`](src/docs/architecture/c128-machine-port-briefing.md)
**Key briefing decisions:** Option A dual-CPU (one `_activeCpu` pointer swapped by MMU $D505 bit 0 via `MachineBase.SwapActiveCpu` extension); 8722 wired as a chip with bus overlays (NOT `IAddressTranslator`); single class with 3 configIds + runtime mode select (Native / C64Compat / CpM). **Big honest finding:** legacy never instantiated the Z80 (`new CpuZ80` is commented out at C128Machine.cs:122) — CP/M mode is greenfield.
**Briefing-agent honest unknowns:** `MachineBuilder` overlay-precedence for `$FF00..$FF04` mirror; `MachineBase.Cpu` swap semantics; Cpu6502 / CpuZ80 common ancestor; `IDisplayChip` multi-display contract (40-col VIC-II + 80-col VDC); CIA-2 IEC stub adequacy; Z80 BIOS ROM bytes; CP/M Plus boot disk availability
**CPU dependencies:** `RetroCore.CPU.MOS6502` ✅ + `RetroCore.CPU.Z80` ✅ — **dual-CPU machine**
**Chip dependencies (survey first):** VIC-II (shared with C64), VDC 8563 (80-column), SID, CIA × 2, MMU 8722 (memory management for the 128 KB + dual-CPU swapping)
**Owner:** unassigned
**Last update:** 2026-05-17

## Scope

Port the Commodore 128 from `Emulated.Machines/Commodore/C128/`. Dual-CPU (MOS6502 + Z80 selectable via MMU), 128 KB RAM, three modes (C128 native, C64 compat, CP/M via Z80), 40-column VIC-II + 80-column VDC.

## Blockers

1. Briefing pending. **Higher complexity** than C64/VIC-20: dual-CPU coordination via MMU 8722.
2. VDC 8563 (80-column controller) probably not on master — needs port.
3. MMU 8722 not in any chip package; needs design decision on whether it belongs in `Chips.MOS` or as a machine-local chip.

## Quick start for the porting agent

1. Read briefing + `src/PORT-STATUS.md` + skills.
2. Read C64 brief first (this brief assumes you know it).
3. Survey VDC 8563, MMU 8722, CIA, SID — port missing ones first.
4. **CPU-swapping pattern:** decide before coding — is it one machine running two `CpuBase` instances, or one CPU pointer the MMU swaps? The legacy answer is in `Emulated.Machines/Commodore/C128/C128Machine.cs`.
5. Follow briefing commit cadence.
6. Boot regression gate: C128 BASIC 7.0 `READY.` prompt; C64-mode fallback bonus.

## Joystick

Done 2026-11-18: the same shared control ports as the C64 (`src/docs/architecture/controller-input-design.md`). Tests `C128JoystickTests`. Open: the C128 guide contradicts itself on which port is $DC00 (row in `Nuget/BUGS.md`).

