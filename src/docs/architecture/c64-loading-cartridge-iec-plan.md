# C64 Loading + Disk + Cartridge + IEC — Complete Plan & State

Status date: 2026-06-17. Owner: Ronny.

**This is the single source of truth** for making the Commodore 64 (and later the rest of the
Commodore family) load programs and disks, mount cartridges, and talk to drives over the IEC
serial bus. It contains the plan, the current state, the bit-level-bus investigation findings,
the C128 fast-serial spec, the broader family roadmap, and the commit hazards — all in one
place. Read this first.

Full path: `E:\Dev\Repos\Ronny\RetroCore\DOCS\Architecture\c64-loading-cartridge-iec-plan.md`

> Authoritative **broader** family master (C64→C128→VIC-20→LCD chip ports + CPU prereqs):
> `DOCS\Architecture\commodore-family-port-plan.md`. This document is the C64
> loading/disk/cartridge/IEC subset of that, plus everything learned implementing it.

---

## 1. Goal (the full user request)

1. **`.prg` drag-drop** onto the running machine → load it via the machine's built-in logic.
2. **Disk images** — load from `.d64`, `.d71`, `.d81`.
3. **Folder-as-disk** — point a drive at a host folder, synthesise the `$` directory, and
   `LOAD"filename",8,1` straight from that folder.
4. **Cartridge support** — `.crt` (and raw `.bin`).
5. **Sound** — DONE (SID wired + validated).

### Architecture decision (locked with the user)

- **HLE now, but over the REAL IEC bus**, AND a **KERNAL-trap fast-path shares the same drive
  code.** The drive "brain" is transport-agnostic; two transports sit on top:
  - **IEC-bus transport** — `IECDiskDrive : IecSerialDevice` on the wired-OR `IECBus`; the real
    KERNAL drives CLK/DATA/ATN byte-by-byte (authentic timing).
  - **KERNAL-trap transport** — intercept the KERNAL LOAD routine and call the *same*
    `IECDiskDrive` directly, skipping the slow serial loop (toggleable "fast load").
- **LLE is a later workstream** (real 1541/1571/1581 = 6502 + 2×VIA + GCR/MFM). An LLE drive is
  just another `IECDevice` on the *same* `IECBus`, so wiring CIA2↔IEC properly now makes the LLE
  drive (and the C128 1571) a drop-in later. HLE and LLE coexist; choose which is attached.

---

## 2. Current state — what works (verified against real ROMs)

The C64 loads programs and disks **two ways**, both verified end-to-end:

1. **KERNAL-trap fast path** (`$FFD5` LOAD intercepted in host code) — instant.
2. **Authentic bit-level IEC serial bus** (trap disabled) — the real KERNAL bit-bangs
   CLK/DATA/ATN on CIA2 and the drive's Butterfield serial FSM answers it.

**Phases 0–3 are DONE.** Test totals: **C64 70/70**, **Buses.IEC 14/14**, **Devices.IEC 37/37**
(incl. the `IecSerialController`↔`IECDiskDrive` full-transfer round-trip of all 256 byte
values), UI/drop-classifier green. C128 fast serial is **deferred** (see §6). Nothing committed.

---

## 3. What already EXISTS (do not rebuild)

### `Buses.IEC` — the bus + serial FSM
- `IECBus` — wired-OR ATN/CLK/DATA/SRQ/RESET; `IECEnums` (`IECLine`, command decode).
- `IECDevice` — abstract base (`OutputLines`, `Reads`, `OnBusChanged`, `Tick`/`NeedsClock`).
- `IecSerialDevice : IECDevice` — the **real byte-level handshake FSM** (RxWaitReady…, talker
  bit-hold, EOI timeout, TALK turnaround). Both the drive and the host-side driver share the
  identical Butterfield handshake.
- `IecController : IECDevice, IIECHostAdapter` — the host (C64) side: drives ATN/CLK/DATA via
  `SetLines(atn,clk,data)` (atomic) + `SetSrq`; reads `ClockIn`/`DataIn`/`SrqIn`/`AtnIn`.
- `IecSerialController` — a software KERNAL-equivalent host driver used to exercise the device
  FSM end-to-end (`Open` / `TalkAll`).

### `Devices.IEC` — the drive brain (HAS TESTS)
- `IDiskImage` — `DiskName/DiskId/DosType/FreeBlocks/Directory()/ReadFile(name)` (`*`/`?`
  wildcards).
- `CbmDiskImage : IDiskImage` — `.d64` (35/40-track) + `.d71` (70-track). **`.d81` NOT yet.**
- `FolderDiskImage : IDiskImage` — host folder → PRG dir entries, re-scanned every `Directory()`
  (live drop-in); `.prg` stripped from the display name; **PC64 `.p00`/`.s00`/… containers**
  recognised (embedded CBM name + type, header stripped) via `Pc64Container`.
- `IECDiskDrive : IecSerialDevice` — the HLE drive: `Mount(IDiskImage|path)`,
  `Open/Read/AtEnd/Close`, `GetDirectoryProgram()`, `GetFile(name)`, device 8 default,
  `DriveModel` (1541/1571/1581).
- `Pc64Container` — shared PC64 helper (`IsContainer`, `ReadName`, `StripHeader`,
  `TryGetTypeFromExtension`).
- `CbmDirectory`, `CbmFileEntry`, `CbmFileType`, `CpmDirectory` (CP/M groundwork), `IECPrinter`,
  `PetsciiHelper`.

### Host / UI
- `Machines.Base/IProgramLoadable` — `ProgramFileExtensions`, `LoadProgram(bytes,autoRun)`,
  default `LoadProgramFile`.
- `CpuMOS6502.RegisterPcTrap(addr, handler)` — reusable, 64 KB-gated PC-trap hook.
- `UI.RetroCore/Hosting/Drop/{DropAction,DropClassifier,DropRouter}` — drop routing (cartridge,
  **program**, disk/tape/hard-disk, keyboard-text).
- `UI.RetroCore/StorageWindow` — generic Mount/**Folder…**/Eject per unit, driven by
  `IStorageMountable` + `StorageSlotDescriptor.{UnitLabels,SupportsFolderMount}`.

---

## 4. Phased plan — status per phase

### Phase 0 — Plumbing ✅
IEC projects in the solution; `Machines.C64` references them; their tests green in-solution.

### Phase 1 — `.prg` / `.p00` drag-drop ✅
`C64Machine : IProgramLoadable`. Parses a PRG (2-byte LE load addr), DMAs to RAM (writes fall
through the read-only ROM overlays), fixes the BASIC end-of-program pointers (VARTAB/ARYTAB/
STREND `$2D/$2F/$31`) for a `$0801` load and **auto-RUNs** it by stuffing `RUN`+RETURN into the
KERNAL keyboard buffer (`KEYD $0277`/`NDX $C6`) — deterministic, no matrix-scan timing. Strips a
**PC64 `.p00`** header first. Extensions: `.prg` + `.p00`–`.p99`. Drop routing: new
`DropActionKind.Program`, checked before storage slots.

### Phase 2 — KERNAL `LOAD` trap + multi-drive + folder/.d64/.p00 ✅
- Trap at `$FFD5` (the published jump-table entry; robust vs the `$0330` vector). Reads device
  `$BA` (only devices 8–11 **with a disk mounted** are fast-pathed; tape / empty drive / verify
  decline → real KERNAL → DEVICE NOT PRESENT as on hardware), FNLEN `$B7`, FNADR `$BB/$BC`, SA
  `$B9`. `"$"`→`GetDirectoryProgram()`, else `GetFile(name)`. DMAs the body to the file's own
  address (SA≠0) or the caller's X/Y (SA=0); sets `$AE/$AF`+X/Y=end, STATUS=0, carry clear;
  missing → carry+A=4; then emulates RTS so BASIC's post-load relink runs. Toggle:
  `KernalTrapEnabled`.
- **Four drives, devices 8–11** (`IECDiskDrive[]`). `C64Machine : IStorageMountable` slot
  `"drive"` `MaxUnits=4`, per-unit labels "Device 8".."Device 11"; `MountDrive(unit, path)`;
  `.d64`/`.d71` images or a host folder (folder-as-disk). `.d64` drag-drop → MountDisk;
  `.prg`/`.p00` still win as Program (program is matched first).
- Avalonia `StorageWindow` shows the 4 drives with Mount / **Folder…** / Eject (the Folder
  button uses `OpenFolderPickerAsync`; folder mount = `FolderDiskImage`).
- Verified: real-ROM `LOAD"$",8` lists; `LOAD"NAME",8` / `,8,1` loads from a folder and from a
  `.d64`; `.p00` lists under its embedded name and loads header-stripped.

### Phase 3 — Authentic bit-level IEC serial bus (trap DISABLED) ✅
`C64Machine` owns an `IECBus` + `IecController`; CIA2 PA write drives ATN/CLK/DATA (PA3/4/5) via
one **atomic** `IecController.SetLines(...)`; PA6/7 read CLK/DATA via `SetPortAInputMask` updated
on every `IECBus.OnBusChanged`; the 4 drives are attached as serial peripherals; the bus is
`Clock()`ed once per CPU cycle; reset releases the bus. Done-gate test:
`C64KernalLoadTests.LoadOverBus_TrapDisabled_RealKernal_LoadsFile`.

**This was the hard part. The FSM was already proven correct controller↔drive
(`IecSerialTransferTests` round-trips all 256 byte values); the real-KERNAL handshake needed
these fixes — keep them, they are correct, not tuned:**

1. **Atomic line drive.** A single `$DD00` write must change ATN/CLK/DATA *together*. Driving
   them through 3 separate setters exposed fake intermediate states (ATN before CLK) that made
   the drive FSM drop its DATA ack. `IecController.SetLines` drives all three in one bus update.
2. **RFD-arming** (`IecSerialDevice`). The listener must observe CLK held **low** (the ATN ~1 ms
   setup / the gap between bytes) BEFORE it treats a CLK release as "ready-for-data" and drops
   its ATN-ack DATA. Without it, at the *fresh* ATN of the OPEN→TALK transition the device
   dropped DATA early and the real KERNAL hung at ED5A waiting for ready-for-data. **This was
   the root cause** of the OPEN→TALK hang.
3. **Protocol-cited talker bit timing** (Butterfield/Derogee table + 1541/Meatloaf, supplied by
   the protocol-source LLM). The 1541 talker holds **CLK-low ~80µs (Ts)** setup and **CLK-high
   ~70µs (Tv)** valid; *the valid window must be ≥60µs for a C64 listener — 40µs misses bits*
   (which is exactly why an earlier empirical `80` worked and `40` failed). EOI window
   `TYE=250µs`. Constants are named + cited in `IecSerialDevice.cs`
   (`TalkerSetupHoldTicks=80`, `TalkerValidHoldTicks=70`, `EoiTimeoutTicks=250`).
4. **EOI suppressed under ATN.** Command bytes are never EOI; the listener must not run its EOI
   timeout while `_commandMode`.

Investigation scaffolding (an `[Explicit]` diagnostic test + all `Debug*` accessors) was removed
after the fix; the over-bus test is the regression guard.

### Phase 4 — `.d81` ✅
`D81DiskImage : IDiskImage` (Schepers D81 spec): 80 tracks × constant 40 sectors × 256 =
819,200 bytes (822,400 with the trailing error map). Header / BAM / directory all on track 40 —
header (40/0) name `$04` / ID `$16` / DOS type "3D" `$19`; BAM 40/1 (tracks 1-40) + 40/2 (tracks
41-80), 6-byte entries from `$10`, first byte = free count, directory track excluded from
`BlocksFree` (matches the 1541 excluding track 18); directory chained from 40/3 with the
**1541-identical** 32-byte entries, so `Directory()`/`ReadFile()`/wildcards are shared in spirit
with `CbmDiskImage`. Wired into `IECDiskDrive.Mount` (`.d81` → `D81DiskImage`) and the C64 `Disks`
slot extensions (`.d64`/`.d71`/`.d81`) so drag-drop + the Storage window route `.d81`. Tests: 5
in `IecDriveTests` (directory, read-file, blocks-free, error-map, bad-size) — Devices.IEC 42/42.

### Phase 5 — Cartridge `.crt` ✅ (Type 0 + Ultimax)
`C64CrtImage` parses the documented `.crt` container (64-byte big-endian header — `C64 CARTRIDGE`
sig, hw type, EXROM/GAME bytes, name — + `CHIP` packets: type/bank/load-addr/size). Bank-0 bytes
are routed by load address into an 8 KB ROML buffer (`$8000`) and an 8 KB ROMH buffer (`$A000`
16K / `$E000` Ultimax); a single 16 KB `$8000` chip is split across both. `C64Machine`
implements **`ICartridgeMachine`** (the existing capability — no new abstraction): three toggleable
overlays (`CART_ROML`, `CART_ROMH_A000`, `CART_ROMH_E000`) installed once in the ctor over the
two cart buffers; `C64MemoryMap.Apply` now also resolves `$8000` and enables exactly the overlays the
**existing `C64Pla`** selects for the current GAME/EXROM lines. Insert sets `_game`/`_exrom`,
fills the buffers, and `ColdReset()`s so the KERNAL runs its CBM80 cold-start probe (read-only
overlays survive `ClearVolatileMemory`, so the cart stays plugged in). `[CartridgeSupport]` +
`CartridgeFileExtensions=".crt"` make the generic `DropClassifier`/`DropRouter` route `.crt` →
insert + cold reset, and the Cartridges media dir shows it. **Bank-switched mappers** (Ocean type 5 + MagicDesk type 19): `C64CrtImage` retains every CHIP
packet's bank (per-bank 8 KB ROML/ROMH); `C64IoBlock` gained a named-delegate expansion hook
(`OnExpansionWrite`/`OnExpansionRead`) for `$DE00-$DFFF`; `C64Cartridge.WriteIo` decodes the
`$DE00` bank register (Ocean: bits 0-5 → 8K bank; MagicDesk: bits 0-6 → bank, bit 7 → hide the cart
= EXROM high), swaps the bank's bytes into the ROML/ROMH buffers and re-runs `C64MemoryMap.Apply`. Bank 0
maps on insert; the hook is only wired for the banked types (Normal/Ultimax need no register).
Tests: 9 in `C64CartridgeTests` (8K/16K/bad-sig parser; insert → ROML `$8000`, ROMH `$A000`,
Ultimax `$E000`, eject; multi-bank parse; Ocean `$DE00` bank-select; MagicDesk bank + bit-7 disable)
— C64 79/79. **Not yet:** other mappers (Final Cartridge III, Funplay, EasyFlash, …) load bank 0
only; full Ultimax open-bus on the unmapped RAM windows is not enforced (ROML/ROMH/I/O are correct).

### Phase 6 — UI config persistence ✅ (mounts + cartridge)
Per-machine **mounted disks** and **inserted cartridge** now persist and restore across launches.
The DTOs already existed (`MachineConfig.Storage` = `MountedImage[]` {SlotId,Unit,Path,ReadOnly};
`MachineConfig.Cartridge` = path); this wired the capture + restore (the noted TODO). New
`RetroCoreConfigService.SetMachineStorage`/`SetMachineCartridge` (mutate-and-save, matching the
existing `Set*` helpers; an empty set drops the section via the WhenWritingNull policy).
`StorageWindow` and `CartridgeWindow` got **named-delegate** callbacks (`StorageMediaChanged` /
`CartridgeChanged` — no `Action`/`EventArgs`) fired on mount/folder/eject and insert/eject;
`MainWindow` subscribes and also persists drag-drop mounts/cartridges in `RouteDroppedFile`
(`MountDisk`/`Tape`/`HardDisk` → `RecordDiskMount`; `Cartridge` → `RecordCartridge`; a Program load
is transient and deliberately not persisted). `SwitchMachine` calls `RestoreMachineMedia` after
boot: **cartridge first** (it cold-resets, clearing RAM) then each saved disk, skipping
missing/empty files (folder-as-disk handled — `MountFile` accepts a directory). Built-in cartridges
(Dragon) are not persisted (no file path). Tests: 2 in `ConfigServiceTests` (storage/cartridge
round-trip + clear) → UI.RetroCore.Tests 57/57. Remaining UI polish (a dedicated drive-config
panel) is optional and deferred.

### SAVE ✅ (writable backends + KERNAL trap)
New `IWritableDiskImage : IDiskImage` (`WriteFile(name, fileData)`); implemented by all three
backends: `FolderDiskImage` (writes `<name>.prg`), `CbmDiskImage` (.d64/.d71 — BAM allocation on
side-1 tracks 1-35, sector-chain write, directory-slot find, same-name scratch+reclaim, optional
flush to the backing file) and `D81DiskImage` (1581 — 40/1+40/2 BAM, dir from 40/3). `IECDiskDrive.
SaveFile` routes to the writable image; `IECDiskDrive.Mount(path)` passes the host path so an
image SAVE flushes back to the file. `C64Machine.KernalSaveTrap` ($FFD8): A = ZP start-pointer
addr, X/Y = end+1, name/device from the SETNAM/SETLFS zero page (mirrors the LOAD trap) — builds
the on-disk PRG (2-byte load addr + RAM image) and writes it; non-disk device / empty drive falls
through to the KERNAL, a failed write (disk/dir full) returns WRITE ERROR. Tests: 7 in
`IecDriveTests` (folder/.d64 single+multi-sector round-trip, overwrite-reclaim, disk-full,
persist-to-file, .d81 round-trip) + 2 in `C64KernalLoadTests` (SAVE→folder PRG, non-disk
fall-through) → Devices.IEC 49/49, C64 81/81. **Limitation:** .d71 SAVE uses side 1 only (tracks
1-35); the existing-dir-chain is not extended (returns disk/dir-full when the first dir sector fills).

### Cartridge mapper roadmap (DEFERRED — framework ready, decode must be verified)

Ocean (5) + MagicDesk (19) are done. The plumbing to add any `$DE00/$DF00`-driven mapper already
exists and is reused, so adding one is "decode the register + map a bank":
- `C64CrtImage` retains every CHIP bank (`RomLowBank(n)`/`RomHighBank(n)`/`BankCount`).
- `C64IoBlock.OnExpansionWrite` / `OnExpansionRead` route the whole `$DE00-$DFFF` window (I/O1 +
  I/O2) to the machine.
- `C64Cartridge.WriteIo` swaps the bank into the ROML/ROMH overlay buffers + re-runs
  `C64MemoryMap.Apply` (and can drive `Exrom`/`Game` for disable/Ultimax-style modes).

**Do NOT hardcode the decode from memory — align each with the VICE `vice/src/c64/cart/<type>.c`
and MAME `c64_*` cartridge sources (reference-only, clean-room: read the behaviour, cite it in the
file, never copy code or name them in shipped artifacts).** Candidate types, in rough value order
(each register summary below is provisional and MUST be confirmed against those sources before
coding):

- **EasyFlash (type 32)** — highest value (most modern `.crt` releases). 256×8K ROML + 256×8K ROMH;
  `$DE00` = bank (low 6 bits), `$DE02` = control (EXROM / GAME-inverted / mode / LED bits), 256-byte
  RAM at `$DF00`. Needs the I/O2 read/write hook + a small RAM array. Verify bit layout vs
  `cart/easyflash.c`.
- **C64GS / System 3 (type 15)** — 8K banks at `$8000`; bank selected by the `$DE00+bank` address
  (value-vs-address semantics differ between C64GS and System-3 — verify vs `cart/c64gs.c` /
  `cart/gamekiller.c`/`final3` split).
- **Dinamic (type 17)** — 8K banks; bank selected by a *read* of `$DE00+bank` (uses `OnExpansionRead`).
  Verify vs `cart/dinamic.c`.
- **Final Cartridge III (type 3)** — 4×16K (ROML+ROMH), control at `$DFFF` (bank + enable + freeze
  NMI). Needs the freezer-button / NMI line too. Verify vs `cart/final3.c`.
- **Zaxxon / Super Zaxxon (type 18)** — ROML mirrored, ROMH bank chosen by which `$8000`/`$9000`
  half is read. Verify vs `cart/zaxxon.c`.

Plan when resumed: pick a type → read the VICE+MAME source for its exact register decode → extend
`C64Cartridge.WriteIo` (and `C64Cartridge.ReadIo` for read-selected types) with a `case` per `_type` →
add a synthetic-`.crt` unit test per type (multi-bank parse + each register transition), mirroring
the existing Ocean/MagicDesk tests. EasyFlash also needs the `$DF00` RAM + `$DE02` control wired
through the I/O2 hook.

### FUTURE — LLE
- **LLE 1541/1571/1581** (own 6502 + 2×VIA + GCR/MFM) as an `IECDevice` on the same bus →
  fastloaders, copy protection. **1571 MFM + C128 CP/M boot is the stated end goal.**
  Full plan + design + phases: **`DOCS\Architecture\lle-1571-drive-plan.md`**.
  Drive ROM firmware (NOT shipped — Commodore copyright) from the Zimmers archive:
  1571 <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1571/> ·
  1541 <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1541/> ·
  1581 <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1581/>.
  Building blocks all exist: `CpuMOS6502`, `MOS6522` (Chips.MOS), `WD17XXFDC`
  (Chips.WesternDigital), `IECDevice`/`IECBus` (Buses.IEC), `CbmDiskImage`/`CpmDirectory`
  (Devices.IEC). New work = the drive board + a GCR codec/raw-track model + ROM-driven IEC
  lines + burst fast-serial.

---

## 5. Key technical notes

- **PRG format:** bytes[0..1] = load address (little-endian); rest = data. BASIC programs load
  at `$0801`; fix `$2D/$2E` (VARTAB) etc. for `RUN`. `,8,1` (secondary 1) = load to the file's
  own address; `,8` / `,8,0` = relocate to BASIC start.
- **PC64 `.p00`:** 26-byte header = `C64File`+`$00` signature, 16-byte CBM name, REL record
  size, reserved; then the file data (for PRG that's load-addr + program). Extension letter =
  type (P=PRG, S=SEQ, U=USR, R=REL, D=DEL), digits = uniquifier. Listed under the embedded name.
- **CIA2 PA IEC bits:** PA3 ATN-out, PA4 CLK-out, PA5 DATA-out (1 = assert = pull low), PA6
  CLK-in, PA7 DATA-in (line low → bit 0). `OnPortWrite` passes `latch | ~ddr`, so the bit map is
  correct once the KERNAL sets DDR_A=`$3F`.
- **`LOAD"$",8,1` is an authentic footgun:** the directory's own load address is `$0401` (screen
  RAM), so `,8,1` dumps it onto the screen and `LIST` shows nothing. Use `LOAD"$",8` (no `,1`).
- **Folder filenames:** `.prg` is stripped (a real 1541 has no extension), so `LOAD"PROG",8` is
  authentic; `ReadFile` also accepts the `.prg` suffix as a host convenience.
- **`.crt`:** 64-byte header (`C64 CARTRIDGE` sig, hw type, EXROM/GAME) + `CHIP` packets (load
  addr + bank + ROM bytes).
- **`Devices.IEC` / `Buses.IEC` are MIT clean-room;** MAME (BSD) + VICE (GPLv2) are
  reference-only, never copied, never named in shipped artifacts.

---

## 6. Broader Commodore family roadmap (C128 / VIC-20 / Commodore LCD)

This loading/IEC plan is one workstream inside the larger Commodore-family port. Authoritative
master: `commodore-family-port-plan.md` (+ per-machine briefings). Summary folded in here so the
context isn't lost. **Nothing below is started except the C64 (this plan) and the IEC bus.**

### Scope, order, locked decisions
- **Four machines:** **C64 → C128 → VIC-20 → Commodore LCD** (LCD lowest priority, greenfield).
- **IEC fidelity:** HLE now, LLE-ready bus (ATN/CLK/DATA/SRQ/RESET wired-OR).
- **CPU policy:** `CPU.MOS6502` for all four — **no 6510/8502 core** (the `$00/$01` port is a
  tiny bus-mapped device). **SID:** CadaverSID now, reSID re-port later. **CIA:** v1
  (floooh/chips zlib lineage) + **complete its serial shift register** for burst (v2/v3
  abandoned). **Printers:** MPS-801/803 graphic + text → `.txt`/PDF. **Not in scope:** TED
  (Plus/4, C16).
- **Clean-room/licensing:** RetroCore is MIT; MAME/VICE reference-only; `E:\Dev\RetroDocs`
  datasheets are the authority (cite manual+section).

### CPU prerequisites (verified 2026-06-14)
- **65C02 — ✅ already in `CPU.MOS6502`** (full CMOS set) — clears the LCD CPU prereq.
- **NMOS illegal opcodes — ✅ all 81 present** — clears C64/C128 compat.
- **`$00/$01` port — no CPU change** (bus-mapped device).
- **RDY / badline cycle-steal — needs a CPU-level `RaiseHalt`/`ClearHalt` (or RDY)** so VIC-II
  badlines stall the 6502 ~40–43 cyc. *(The C64 here already consumes a `SetRdy` hook from the
  VIC — confirm the generic CPU-package extension is landed before the family VIC-II work.)*
- **Two CPUs, one active (C128 CP/M) — MODEST `MachineBase` work (~1–2 days), not a rewrite.**
  `CpuMOS6502` and `CpuZ80` share `ISystemBus`; needs an active-CPU switch + one-CPU
  scheduler/debugger wiring. `CPU.Z80` already exists (Tiki100).

### Shared chip ports still needed (into `Chips.MOS`)
C64 already has VIC-II (6567/6569), SID (CadaverSID), CIA (6526 v1), PLA, `$00/$01` port. The
family adds: **VDC MOS8563** (C128 80-col), **MMU MOS8722** (C128 banking/Z80 map), **VIC-I
MOS6560/6561** (VIC-20 video+sound+ADC, legacy is a stub → new impl), and the **CIA serial
shift-register completion** (SP/CNT ↔ SRQ/DATA, for burst — see the `C128-CIA1-SRQIN-CNT.png`
wiring reference).

### C128 (Phase D) — three "fast" meanings + dual CPU
Briefing: `c128-machine-port-briefing.md`. "Fast" = all three: 2 MHz turbo, burst fast serial,
CP/M Z80.
- **D1 native (1 MHz):** 8502-as-6502 + VIC-II (40-col) + VDC (80-col) + 2×CIA + 8722 MMU + SID.
  Anchor: `COMMODORE BASIC V7.0` on **both** outputs.
- **D2 2 MHz FAST:** CPU clock-doubling with VIC-II blanked in native mode.
- **D3 burst-mode fast serial:** completed CIA serial + SRQ + a 1571/1581 HLE drive that
  understands burst. **Spec: §7 below.** Test: burst LOAD faster and byte-identical to slow.
  **Deferred until the C128 machine exists to test against.**
- **D4 C64 mode (GO64):** maps to a C64 personality; reuse the C64 anchor.
- **D5 CP/M / Z80 (greenfield):** Z80 in, 8502 halted; anchor = CP/M sign-on. May stay
  in-flight; flag, don't fake. **1571 LLE + C128 CP/M boot is the workstream's end goal.**

### VIC-20 (Phase E)
Briefing: `vic20-machine-port-briefing.md`. Needs VIC-I (new impl) + 2×6522 VIA (ported) + IEC.
VIA1/VIA2 = keyboard/joystick/IEC/timers/restore-NMI; drive #8 + printer; cart windows. Anchor:
`**** CBM BASIC V2 ****` / `3583 BYTES FREE` / `READY.` + dir list + PRG run from d64.

### Commodore LCD (Phase F) — lowest priority, greenfield
No briefing yet (master plan + `LCD_Preliminary_Spec.pdf`). 65C02 + 256 KB banked RAM + 5 ROM
banks (kizapr/sizapr/sept-M/SS-CALC + char) + 2×6522 VIA + ACIA 6551 (modem) + RTC + LCD
gate-array video (256×192 mono). Best-effort to the BASIC prompt with the panel rendering; lock
whatever anchor is reached. Acceptable to remain in-flight (no false Done).

### Family sequence
```
Phase A  IEC bus + HLE drives + printers (LLE-ready)   ← Buses.IEC/Devices.IEC (built)
Phase B  Chips into Chips.MOS ($00/$01 → PLA → CIA → VIC-II → SID → VDC → 8722 → VIC-I)
Phase C  C64   ← THIS plan's host (boots; loads via trap AND bit-level IEC bus — done)
Phase D  C128  D1 native → D2 2MHz → D3 burst(§7) → D4 C64-mode → D5 CP/M(Z80)
Phase E  VIC-20
Phase F  Commodore LCD
Later    reSID re-port · LLE 1541/1571/1581 · CIA v2/v3 eval
```

### Reference docs (authoritative — `E:\Dev\RetroDocs`, never guess)
6502/65C02 + NMOS-illegal-opcodes; 6526 CIA (+ **`C128-CIA1-SRQIN-CNT.png`** burst wiring);
6567/6569 VIC-II; 6560/6561 VIC-I; 8563 VDC; 6581 SID; 8722 MMU; C64 + C128 Programmer's Ref
Guides + schematics + memory maps; `c64_pla_dissected` (PLA); IEC `serial-bus.pdf` +
`Inside_Commodore_DOS.pdf`; `LCD_Preliminary_Spec.pdf`. **Gaps to source:** 1541/1571/1581 drive
datasheets and MPS-801/803 printer manuals are NOT in RetroDocs.

---

## 7. C128 Native Fast Serial (Burst Mode) — spec

> **UPDATE 2026-06-24 — ready to implement.** The prerequisites now exist: the C128 machine
> boots, and the LLE 1571 (1571 mode, real ROM) does a full slow `LOAD` over the bit-level bus
> (P3 complete). Burst on the cable is **BIT-LEVEL** — there aren't enough physical lines for a
> byte; SRQ is the fast clock and one bit crosses per SRQ edge on DATA (CIA SP=DATA, CNT=SRQ).
> The faithful RetroCore model wires those CIA pins to the wired-OR bus and lets the real ROMs
> clock the bits, exactly as the slow serial does. (NOTE: VICE's `c128/c128fastiec.c` uses a
> byte-level CIA-SDR shortcut that skips SRQ/CNT — that is an emulator cheat valid only because
> both ends are emulated CIAs, NOT the protocol; do not copy it for the LLE path.) The 6526
> already has the bit-level serial port (`SetCntInput`/`SetSpInput`/`OnCntOutput`/`OnSpOutput`,
> locked by `MOS6526SerialTests`). Concrete plan + prerequisite risks: `c128-lle1571-HANDOFF.md`
> → "THE NEXT TASK: P4". The functional description below is accurate for the wire protocol.
>
> Groundwork present: `IECLine.Srq` + `IecController.SetSrq`/`SrqIn` (covered by `IecBusTests`).
> Functional description (clean-room, no emulator source). Further reading:
> [Fast serial bus protocol (C64-Wiki)](https://www.c64-wiki.com/wiki/Fast_serial_bus_protocol) ·
> [Albert Hoffmann — burst mode notes](https://a1bert.kapsi.fi/Dev/burst/).

C128 **fast serial** (burst mode) is Commodore's own high-speed extension of the IEC bus — not a
third-party parallel loader (DolphinDOS, JiffyDOS). It exists only in the **C128 + compatible
drive** ecosystem (1571, 1581, some CMD devices). A C64 host does not use it natively.

**Purpose & speed.** Standard IEC moves one bit per CLK/DATA handshake edge with tens-to-hundreds
of µs per bit → ~300–400 bytes/s. Burst adds a **second, much faster clock on SRQ**; after a
short normal-speed negotiation, bulk data moves at ~**4 µs/bit** class timing (~10× faster). The
gain is entirely on the serial lines (CLK, DATA, SRQ) — no parallel cable.

**Line roles when burst is active.** ATN — same; asserting it **aborts** burst. CLK & DATA —
still used; participate in the XOR encoding. **SRQ — the fast clock**, toggling at burst bit
rate (idle on a C64). RESET — unchanged. Open-collector wired-AND unchanged (devices only pull
low). During burst, bits are NOT sent with the slow one-bit-at-a-time CLK/DATA dance; the talker
clocks bytes out on **SRQ** while DATA/CLK carry an **XOR-encoded** value (both data lines toggle
enough for reliable edge timing at speed).

**Prerequisites:** host is a C128 in C128 mode; fast serial enabled on the host; drive supports
burst and is exposing it (e.g. 1571 in 1571 mode, not 1541 emulation); standard IEC setup
(device present, channel open, file located) already succeeded — burst is an acceleration layer
on top of normal OPEN/TALK/LISTEN, not a replacement. If negotiation fails or the drive isn't
burst-capable, the KERNAL **falls back to slow IEC**.

**Two phases.**
- **Phase 1 — slow IEC negotiation** (normal CLK/DATA/ATN timing): ATN asserted; LISTEN (+
  secondary); a **burst command** sent as data byte(s) under ATN (encodes burst read / burst
  write / status-poll); UNLISTEN/UNTALK as the command needs; ATN released. The drive answers
  with normal IEC handshaking. On accept, both sides enter a defined **turnaround** (roles
  fixed, CLK/DATA in a known idle pattern) and the drive may start the SRQ fast clock. On NAK /
  timeout / unimplemented → no SRQ appears → slow mode.
- **Phase 2 — fast serial bulk transfer:** the talker (drive on read, host on write) drives
  DATA/CLK per the XOR rules; the listener samples on **SRQ edges**; one byte = 8 fast bits +
  burst **EOI** for the last byte. **ATN low at any time cancels burst.** No mixed mode per
  byte — once in burst, the whole block runs fast until EOI/end or abort.

**XOR encoding (conceptual).** The talker encodes each bit so DATA and CLK are not static; their
relationship to the SRQ clock carries the bit. The listener: wait for an SRQ transition, sample
DATA/CLK at the defined edge, **XOR-combine** the relevant line states (current/previous per the
Commodore definition) to recover 0/1, repeat ×8. SRQ is mandatory: it's the stable fast timebase
independent of the slow CLK handshake.

**Burst read (LOAD path):** `[Slow] OPEN/setup → [Slow] ATN+burst-read negotiation →
[Turnaround] host=listener, drive=talker → [Fast] drive clocks bytes on SRQ; host receives →
[Fast EOI] last byte via burst-EOI rules (not slow-IEC EOI) → [Slow] end burst, CLOSE`. The host
acts as listener, recovers bits on each SRQ edge, detects end via burst EOI; the drive starts SRQ
after seeing listener-ready and asserts burst EOI on the last byte.

**Burst write (SAVE path):** symmetric, roles swapped — host = SRQ-paced talker, drive =
listener writing media. Turnaround timing is strict: starting SRQ too early / before the
listener is ready causes frame errors or hang.

**EOI & framing in burst.** Slow-IEC EOI = talker holds CLK high on the final bit. **Burst EOI =
a defined pattern on SRQ/CLK/DATA after the last data byte** so the listener stops without
confusing a normal data byte (a common clone-drive interop bug). Inter-byte gaps are much
shorter than slow IEC's ~100 µs class, but not zero — respect minimum SRQ setup/hold.

**Turnaround & ownership.** On any direction change, the slow-IEC rules apply at the boundary
(release ATN; wait CLK high where required; listener hold-off on DATA; then enter fast). During
fast transfer there is exactly **one talker**; the other is a pure SRQ listener. Violating
turnaround (both driving DATA, or SRQ started before CLK/DATA idle) → garbled bytes or infinite
wait.

**Abort/error/timeout.** ATN asserted → burst stops immediately, back to slow command handling.
RESET → full bus reset, burst state discarded. Listener timeout → host may report device not
present / read error. Drive error mid-burst → drive releases SRQ + lines; host falls back /
reports I/O error. Unsupported command → negotiation fails → slow IEC. There is **no separate
error channel on SRQ.**

**KERNAL vs explicit DOS.** (1) KERNAL-integrated LOAD/SAVE in C128 mode: OPEN on slow IEC, check
capability, auto-issue burst negotiation, run fast transfer, CLOSE on slow IEC — no special user
command. (2) Explicit burst DOS commands (burst read/write/poll) on channel 15: command text
goes over slow IEC, payload over the same negotiate+SRQ machinery. Both converge on **negotiate
slow → transfer fast on SRQ → return slow**.

**"Burst-capable drive"** = a real 1571 (1571 mode, fast serial enabled) or 1581 that recognises
burst negotiation bytes under ATN, generates/receives the SRQ clock at fast timing, does XOR
encode/decode on CLK/DATA, handles burst EOI, and returns cleanly to 1541-compatible slow IEC.
Many third-party/SD interfaces omit or partially implement burst → from the C128's view that's
just "negotiation failed → slow load." Burst is as much a **drive firmware** feature as a host
feature.

**Timing (orders of magnitude):** slow IEC bit ~50–80 µs; slow inter-byte ~100 µs+; fast serial
bit ~4 µs (SRQ-paced); ATN response up to ~1 ms (device not present); turnaround after ATN tens
of µs. Exact numbers vary by KERNAL/firmware — the key distinction is SRQ-paced ~µs bits vs
CLK-handshake ~10² µs bits.

**Open follow-ups before implementing:** the exact negotiation byte layouts (listen addr +
secondary + burst subcommand codes) and a cycle-by-cycle timeline for one fast byte (XOR
encode/decode keyed off SRQ edges).

**RetroCore build order when resumed:** C128 machine first → wire SRQ to its CIA shift register
(CNT/SP) → implement host-side burst negotiate+receive against a real C128 KERNAL ROM → add the
drive-side burst FSM → validate a real `LOAD` is faster and byte-for-byte correct. Treat the
existing slow path as the fallback the negotiation drops back to.

---

## 8. Files this workstream touched (the commit set) + commit hazards

### Commit set (this workstream only — exclude others' WIP)
```
Abstractions/src/Storage/StorageSlotDescriptor.cs        (UnitLabels, SupportsFolderMount)
Machines.Base/src/IProgramLoadable.cs                    (new)
CPU.MOS6502/src/CpuMOS6502.cs                             (RegisterPcTrap)
Buses.IEC/src/IecController.cs                            (SetLines, SetSrq)
Buses.IEC/src/IIECHostAdapter.cs                         (SetSrq)
Buses.IEC/src/IecSerialDevice.cs                         (RFD-arming, talker timing, EOI-under-ATN)
Buses.IEC/tests/IecBusTests.cs                           (SetLines + SRQ tests)
Devices.IEC/src/Pc64Container.cs                         (new)
Devices.IEC/src/FolderDiskImage.cs                       (.p00 + .prg-suffix tolerance)
Devices.IEC/src/IECDiskDrive.cs
Devices.IEC/tests/IecDriveTests.cs, IecSerialTransferTests.cs (new)
Machines.C64/src/C64Machine.cs                           (loading, multi-drive, IEC wiring)
Machines.C64/tests/C64ProgramLoadTests.cs, C64KernalLoadTests.cs,
                   C64IecBusWiringTests.cs, C64TestSupport.cs (new)
Machines.C64/README.md, TODO.md
UI.RetroCore/Hosting/Drop/{DropAction,DropClassifier,DropRouter}.cs
UI.RetroCore/StorageWindow.cs
UI.RetroCore.Tests/DropClassifierTests.cs
DOCS/Architecture/c64-loading-cartridge-iec-plan.md   (THIS doc)
```

### ⚠️ Commit hazards (read before committing)
- **Multiple agents commit to this same working tree concurrently.** A parallel ZXSpectrum
  agent's commit (`937e6a547`) once swept up staged C64 files. Stage **explicitly** (no
  `git add -A`); check `git diff --cached` first.
- **HEAD is already non-buildable in isolation:** committed code references untracked files
  (`Machines.Base/src/Roms/RomManager.cs`, `RomSlotResult.cs`,
  `Abstractions/src/Machines/MachineRomAttribute.cs`, the whole `Buses.ATA`/`Devices.ATA`
  projects) — other people's in-flight work. A clean C64-loading commit needs `C64Machine.cs`
  **and** those RomManager files (C64Machine.cs at HEAD already calls `RomManager.Resolve`).
- **Do NOT `git stash --include-untracked`** here — it removes the untracked-but-referenced ATA
  projects and breaks the solution build.

### How to run / verify
- Real-ROM tests self-skip if the Commodore ROMs aren't in `Emulated.Machines/ROMS/C64/`.
- App (Release):
  `dotnet run --project src\Apps\RetroCore.Desktop\RetroCore.Desktop.csproj -c Release`
  → boot **c64** → **💾 Disks** → Mount a `.d64` or **Folder…** per device → `LOAD"$",8` /
  `LOAD"NAME",8,1`.
- Suites: `dotnet test` on `Buses.IEC\tests`, `Devices.IEC\tests`, `Machines.C64\tests`
  (~5 min, real-ROM), plus the UI drop-classifier tests.
- After any `Machines.*` change: `pwsh src\eng\scripts\sync-port-status.ps1`.

---

## 9. Cross-references
- `DOCS\Architecture\commodore-family-port-plan.md` — broader family master (chips, CPU prereqs).
- Per-machine briefings: `c64-machine-port-briefing.md`, `c128-machine-port-briefing.md`,
  `vic20-machine-port-briefing.md` (Commodore LCD has no briefing yet).
- Memory: `[[project_c64_loading_iec_cartridge_plan]]` (points here),
  `[[project_commodore_family_port_plan]]`, `[[project_iec_bus_phase_a]]`,
  `[[project_c64_machine_phase_c]]`, `[[project_iexpansion_port]]`,
  `[[project_retrocore_dragdrop_autoload]]`, `[[project_retrocore_config_persistence]]`.
