# Apple II Peripheral Support — Plan

Status (2026-06-15): **Phases 1, 2, 3, 5 DONE; Phase 4 + 6 remaining.**
- ✅ **Phase 1** Game I/O, ✅ **Phase 2** Cassette (mechanism), ✅ **Phase 3** Slot bus,
  ✅ **Phase 5** Disk II — **boots real DOS 3.3 to the Applesoft prompt**.
- ⏳ **Phase 4** ProDOS/SmartPort block device — real-ROM source identified (see Phase 4).
- ⏳ **Phase 6** Mockingboard — detailed plan in `..\..\src\Machines\Apple\RetroCore.Machines.AppleII\mockingboard-plan.md`.
- Two slot-bus infra gaps block Phase 4 & 6 — see **Slot-bus infrastructure** at the end.

## Terminology: slots, not cartridges
The Apple II has **no cartridge port**. It has **seven peripheral expansion slots**
(1–7) on an edge-connector bus. "Cartridge support" here means **slot-card support**
(Disk II controller, ProDOS HDD, Mockingboard, 80-column, Super Serial, …). The
`Cartridges` media type does not apply; we use `Disks`, `HardDisks`, and `Tapes`.

Slot address decode (the foundation Phase 3 must implement):
- **Device I/O**: `$C080 + slot*16` → slot 1 = `$C090`, … slot 7 = `$C0F0` (16 bytes each).
- **Slot ROM**: `$Cn00-$CnFF` → slot 1 = `$C100`, … slot 7 = `$C700` (256 bytes each).
- **Shared expansion ROM**: `$C800-$CFFF` (2 KB), arbitrated by accessing a slot's
  `$Cn00` and reset via `$CFFF`. Subject to `INTCXROM` / `SLOTC3ROM`.

## What RetroCore already provides (reuse)
- **Storage**: `MachineBase.AddController` + `MachineStorageManager`
  (`Mount` / `MountFromData` / `ReadBlock` / `WriteBlock`) + `StorageSlotRegistry`
  / `StorageSlotDescriptor`. `DeviceControllerBase` auto-wires block callbacks.
- **Joystick input**: `MachineBase` events `JoystickPressed/Released/Axis` +
  `RaiseJoystickAxis(port, axis, rawValue)` (axis 0/1 = stick X/Y). The SDL host
  already raises these.
- **Sound chips**: `AY-3-8910` (Chips.GeneralInstruments) and `MOS6522` VIA
  (Chips.MOS) both exist → Mockingboard is two 6522 + two AY on a `SoundMixer`.
- **GCR codec**: `AppleGcr.cs` (Chips.Apple) — for the Disk II nibble stream.
- **Expansion pattern**: `IExpansionCard` / `IExpansionHost` exist (Dragon uses
  them) but do **not** do Apple II per-slot address decode — Phase 3 adds an
  Apple II slot adapter.

## What is stubbed today
`$C020` (cassette out), `$C060-$C06F` (paddles + cassette in — only the OA/SA
buttons at `$C061`/`$C062` work), `$C070` (paddle trigger), slot I/O `$C090-$C0FF`,
and slot ROM `$C100-$CFFF` all return 0. The `IWMController` stub in Chips.Apple is
the **//c/IIgs IWM**, NOT the Disk II card's discrete Woz sequencer — Disk II is a
separate implementation.

## Phases (ordered: quick wins → foundation → big cards)

### Phase 1 — Game I/O: joystick + paddles + buttons  *(motherboard, no slot bus)*
- `$C070` (PTRIG) starts the 558 one-shots; `$C064-$C067` (PADDL0-3) read bit 7
  HIGH for ~`value * 11` CPU cycles after the trigger, then LOW. Needs a CPU-cycle
  reference in the soft switches.
- `$C061/$C062/$C063` = push-buttons 0/1/2 (PB0/PB1 already map to Open/Solid Apple).
- Wire `JoystickAxis` → PADDL0 (X) / PADDL1 (Y); `JoystickPressed(Fire)` → PB0.
- No ROM needed. Unlocks most arcade games. **← building first.**

### Phase 2 — Cassette tape  *(motherboard)*  — **DONE (mechanism)**
- `AppleIICassette`: `$C020` TAPEOUT toggles the output line (toggles captured for
  a future SAVE-to-WAV); `$C060` TAPEIN is a cycle-timed half-cycle player. Source
  = synthesised Apple II waveform from a raw payload (`MountPayload`) **or** a PCM
  `.wav` via zero-crossing (`MountWav`). Wired through the soft switches; machine
  `LoadCassette(data, isWav)` + `--tape=PATH` + `.wav` drag-drop (`TryLoadFile`).
  Half-cycle constants: leader ~770 Hz (665 cyc), '0' ~2000 Hz (256), '1' ~1000 Hz
  (512). **Caveat:** mechanism + timing unit-tested (7 tests), but END-TO-END
  Monitor `READ` loading a real tape is NOT yet verified — the ROM's read
  thresholds may need tuning against a real `.wav`. SAVE-to-WAV not written yet.

### Phase 3 — Apple II slot bus  *(foundation for all cards)*  — **DONE**
- `IAppleIICard` (Name, SlotRom[256], ExpansionRom[2K], ReadIo/WriteIo, Reset) +
  `AppleIISlotManager` (slots 1-7). Device I/O `$C0n0` ($C080+slot*16) routed via
  `AppleIISoftSwitches` ($C090-$C0FF); slot ROM `$Cn00` + shared expansion ROM
  `$C800-$CFFF` routed via `AppleIIMemoryMap.ReadCxRom` when `INTCXROM` is clear
  (the II+ never sets it, so slots are always live there). Expansion-window
  arbitration: touching `$Cn00` claims `$C800`; a read of `$CFFF` releases it.
  Machine: `InstallCard(slot, card)` + `Slots`; cards reset on machine reset.
  6 slot tests. **Card-in-slot config + CLI (`--slot6=diskii`) still TODO** (no
  cards ship yet — that's Phase 4+).

### Phase 4 — ProDOS / SmartPort block device  *(needs Phase 3; NOT done)*
Block-level HDD path: boot a `.po`/`.hdv`/`.2mg` ProDOS/HD image via
`MachineStorageManager`. No GCR. **The firmware MUST be a real card's ROM — never
synthesise it** (a first attempt that hand-wrote a 6502 ProDOS driver was wrong and
was deleted; this is the canonical "don't fabricate firmware" lesson).

**Real ROM sources identified (2026-06-15):**
- **Apple II SCSI Card** — the recommended fit: reuses the existing `Chips.Ncr`
  NCR5380 + `Buses.SCSI` + `Devices.SCSI`. Real firmware revisions: `341-0112A`
  (rev A), `341-0112B` (rev B), **`341-0437-A` (rev C, 16 KB)** — sixteen 1 KB
  banks at `$CC00`, bank 0 (boot/ID) shadowed at `$Cn00`. Apple-copyrighted →
  resolve via `[MachineRom]` from the `ROMs` folder, reported-missing if absent
  (exactly like the Disk II `341-0027`); NEVER bundle/synthesise. Commented
  disassembly: github `gorlik/a2scsi-rom`.
- **TJBoldt ProDOS ROM Drive** — an **open-source** bootable ProDOS solid-state
  disk; firmware source on github `tjboldt/ProDOS-ROM-Drive`. No copyright issue →
  could be built and even shipped. The cleanest "real ROM, zero fabrication" route
  if a full SCSI stack is overkill.
- (`//c`/`IIgs` carry SmartPort in their *system* ROM — different machines, not a card.)
- Refs: ProDOS-8 Technote #21 (block-device / SmartPort identification),
  Csa2 Apple II HD/SCSI FAQ.

### Phase 5 — Disk II floppy controller  *(needs Phase 3; high effort)* — **DONE**
- ✅ **Boots real Apple DOS 3.3 to the `]` prompt** through the slot-6 Disk II with
  the real `341-0027` boot ROM. Locked by `AppleIIDiskBootTests.RealDisk_BootsDos33_ToGreetingBanner`.
  The blocking bug was NOT GCR — it was an MOS6502 indexed-read phantom soft-switch
  read (fixed; see the CPU package). **Remaining (lower priority):** disk WRITE
  support + `.nib`/`.woz` formats.
- **Real P5 boot ROM** from a dump: `...\AppleII\x\3410027A.bin` (341-0027-A, 256
  bytes) — the card's `SlotRom` loads this, NEVER synthesised. (User: move it into
  `ROMs\`; the slot's `[MachineRom]` will resolve it, reported missing if absent.)
- **Increment 1 DONE** — `DiskIIGcr`: the 5.25" 16-sector 6-and-2 codec (sector
  nibblize + 4-and-4 address fields + DE AA EB epilogues + full-track builder +
  DOS3.3/ProDOS interleave tables). Pure + round-trip unit-tested (6 tests proving
  the encode↔decode math, independent of booting).
- **Increment 2 TODO** — the `DiskIICard : IAppleIICard`: `$C0E0-$C0EF` soft
  switches (PHASE0-3 stepper → track, motor on/off, drive 1/2, Q6/Q7 read latches),
  a rotating nibble position advanced by CPU cycles, `ReadIo($C)` streams the GCR
  nibble; `MountDisk(.dsk/.do/.po)`; install in slot 6. Then host wiring + booting
  a REAL disk (interleave direction + read-pulse timing need verification against
  an actual DOS 3.3 disk — flagged). Write support + `.nib`/`.woz` later.
- Slot-6 card: 256-byte P5/P6 boot ROM at `$C600` + the 16 sequencer switches at
  `$C0E0-$C0EF` (stepper phases, motor, drive select, read/write/shift,
  write-protect) + the Woz logic-state-sequencer driving a rotating GCR nibble
  stream. Reuse `AppleGcr`. Formats: `.dsk`/`.do`/`.po` (sector→GCR on the fly) +
  `.nib`, then `.woz` (flux-accurate) later. The largest single effort.

### Phase 6 — Mockingboard sound card  *(needs Phase 3; NOT done)*
- **Detailed plan:** `..\..\src\Machines\Apple\RetroCore.Machines.AppleII\mockingboard-plan.md`.
- The common configuration to emulate is a **Mockingboard C-compatible** card,
  typically installed in **slot 4**, with **two 6522 VIAs and two AY-3-8910** sound
  generators. Some software assumes slot 4; other software detects the card. All
  chips exist (`Chips.GeneralInstruments\AY38910`, `Chips.MOS\MOS6522VIA`); the
  mixer (`ISoundMixer`) is stereo.
- Blocked on the same two slot-bus gaps as Phase 4 (writable `$Cn00` I/O + card→CPU
  IRQ) — see **Slot-bus infrastructure** below.

### Later / optional
- Super Serial Card (needs a **6551 ACIA** — not in the tree, must port),
  80-column card for the ][+, parallel printer, RamWorks memory expansion.

## Slot-bus infrastructure (blocks Phase 4 & 6; generic base-class work)

Two capabilities the current slot bus lacks. Both are **generic** (any I/O card needs
them) so they belong in the slot infrastructure, not in a single card:

1. **Writable I/O in the `$Cn00` page.** Today `AppleIIMemoryMap` routes `$C100-$CFFF`
   reads to read-only ROM and **drops writes**. The Mockingboard's VIAs (`$C400`/
   `$C480`) and the SCSI card's registers live there and need read **and** write.
   Fix: add optional slot-page I/O to `IAppleIICard` (`HasSlotIo` + `ReadSlotIo`/
   `WriteSlotIo`) and route reads/writes through `AppleIISlotManager`.
2. **Card → CPU IRQ aggregation.** No card can currently raise the 6502 IRQ
   (`IAppleIICard`/`AppleIISlotManager` have no IRQ line). The Mockingboard's VIA
   Timer 1 and the SCSI card both need it. Fix: `IAppleIICard.IrqAsserted` +
   `SlotManager.AnyIrqAsserted()` + machine-level wire to the CPU IRQ line.

### Migration debt: config-driven controller attach was LOST
The legacy `Emulated.*` had a 3-tier "add controller cards to a bus" system; only
tier 1 survived the NuGet migration:
- **Tier 1 (framework)** — `MachineBase.AddController(id, ctrl)` + virtual
  `CreateController(type, id)` + storage callbacks → **survived** (but
  `CreateController` is never called).
- **Tier 2 (data)** — `MachineConfig.json` declaring each machine's cards
  (`SMD`/`SCSI`/`TERM`/…) → **lost** (not ported).
- **Tier 3 (orchestration)** — `MachineWithConfig` + config-driven `CreateController`
  + `RegisterDiskControllers()` enumeration → **lost**.

Three parallel card mechanisms exist and none give a generic *per-slot
address-decoded* bus: `AddController`+`MachineStorageManager` (storage only),
`IExpansionCard`/`IExpansionHost`/`IExpansionPort` (single edge connector + IRQ
lines, Dragon/CoCo), and `AppleIISlotManager`/`IAppleIICard` (Apple-II-specific,
the only per-slot decode).

**Generic restore plan (Machines.Base, reusable):**
1. A `ControllerDescriptor` list on the machine + base orchestration that calls the
   existing `CreateController`/`AddController` — re-homes tier 2/3 generically (not
   ND-specific JSON).
2. Promote the Apple II slot concepts (per-slot windows + writable I/O + IRQ
   aggregation) into a reusable `IExpansionSlotBus`/`ISlotCard` in `Machines.Base`
   so Apple II, the SCSI card, the Mockingboard, and other machines share one bus
   model instead of re-rolling `AppleIISlotManager`.

## Key file references
- `src\Machines\Apple\RetroCore.Machines.AppleII\src\AppleIISoftSwitches.cs` — `$C0xx` I/O.
- `src\Machines\Apple\RetroCore.Machines.AppleII\src\AppleIIMemoryMap.cs` — `$C100-$CFFF` routing.
- `src\Core\RetroCore.Machines.Base\src\MachineBase.cs` — `AddController`, joystick events.
- `src\Core\RetroCore.Machines.Base\src\Storage\MachineStorageManager.cs` — mount / block I/O.
- `src\Chips\RetroCore.Chips.Apple\src\FDD\AppleGcr.cs` — GCR codec (Disk II).
- `src\Chips\RetroCore.Chips.GeneralInstruments\src\AY38910.cs` + `Chips.MOS` MOS6522 — Mockingboard.
