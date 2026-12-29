# LLE 1571 (and 1541/1581) Disk Drive + IEC Burst — Plan & Design

Status date: 2026-07-03 (phases reconciled with the 06-27 CP/M handoff). Owner: Ronny.

This is the plan for a **low-level emulated (LLE) Commodore disk drive** — a real
drive-computer running its genuine ROM — starting with the **1571**, because it is
the drive the **C128 CP/M** path needs (raw sector-level boot + fast IEC burst).
The existing HLE drives (`IECDiskDrive` over `IDiskImage`) serve file-level
`LOAD"name"` but cannot serve a raw boot-sector read; CP/M boot is therefore
blocked on a sector-accurate drive. An LLE drive is just another `IECDevice` on
the same wired-OR `IECBus`, so it is a drop-in alongside the HLE drives.

> This is the deferred "LLE 1541/1571/1581" end-goal referenced in
> `c64-loading-cartridge-iec-plan.md` §FUTURE.

---

## Drive ROM firmware (NOT shipped — Commodore copyright)

Download the genuine drive ROMs from the Zimmers CBM firmware archive and place
them under the drive's media folder (`<Documents>\RetroCore\Drives\<model>\ROMs\`):

- **1571 / 1570 / 1571CR**:
  <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1571/>
  (e.g. `1571-rom.310654-05.bin` (32 KB), `1571cr-rom.318047-02.bin`,
  `1570-rom.315090-01.bin`)
- **1541 / 1541-II**:
  <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1541/>
- **1581**:
  <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1581/>

C128 CP/M boot disks (for testing the eventual MFM/GCR boot path):
<https://www.zimmers.net/anonftp/pub/cbm/demodisks/c128/>
(e.g. `cpm.system.622-3282252.d64.gz`, `cpm.622-5002336.d81.gz`).

The ROMs are resolved through the usual `[MachineRom]`/RomManager mechanism, never
embedded.

---

## Architecture

The LLE 1571 is a self-contained 6502 computer that sits on the IEC bus:

- **CPU**: `CpuMOS6502` (the drive's 6502) running the 32 KB 1571 ROM.
- **VIA ×2**: `MOS6522` (already in `Chips.MOS`). VIA1 = IEC serial port (ATN/CLK/
  DATA + fast-serial), VIA2 = disk control (head step, motor, read/write, byte-ready).
- **WD1770 FDC**: `WD17XXFDC` (already in `Chips.WesternDigital`) for the 1571's
  **MFM** side (CP/M / MS-DOS disks).
- **Drive ROM**: 32 KB 1571 ROM (downloaded firmware).
- **Bus seat**: an `IECDevice` on the shared `IECBus` (the device-side handshake
  FSM `IecSerialDevice` already models the byte-level CLK/DATA protocol; the LLE
  drive instead lets the REAL ROM bit-bang the lines via VIA1).
- **Media model**: a **raw GCR track** representation for the 1541-compatible side
  (the ROM does GCR decode in software off the read head) — convert a `.d64`
  (`CbmDiskImage`) to GCR tracks; and **MFM** sectors via the WD1770 for CP/M.

### Reuse (do NOT rebuild)
`CpuMOS6502`, `MOS6522`, `WD17XXFDC`, `IECBus`/`IECDevice`, `CbmDiskImage` (D64
source), `CpmDirectory`. The new pieces are: the drive board (wiring those chips +
the ROM + a drive run-loop), the **GCR codec + raw-track model**, the **IEC
device-side line handling driven by the ROM**, and the **burst fast-serial**.

---

## Phases

> **STATUS (2026-07-03): P1 ✅, P2 ✅, P3 ✅, P4 ✅ (burst), P5 ⚠️ (CP/M Plus fully
> signs on — one hand-back bug from the `A>` prompt). 2026-12-26: P6 GCR writing ✅
> (MFM writing not started), real-ROM 1541 ✅.**
> The byte-level `LOAD` handshake that P3 was blocked on (06-18) was superseded by the
> **C128 burst fast-serial path (P4)**: with the genuine 1571 ROM, CP/M Plus loads its
> ENTIRE image over burst and renders the complete cold-boot sign-on
> (`BOOTING CP/M PLUS … 58K TPA`) on the VDC 80-column screen. See the reconciled truth
> in `c128-cpm-and-iec-slots-HANDOFF-2026-06-27.md` (Thread A) and the round-by-round
> burst log in `c128-lle1571-HANDOFF.md` (rounds 7a–7y). All code lives in
> `src/Devices/RetroCore.Devices.IEC/src/Lle/`. Early commits: `eff284f16` (P1),
> `5254a0307` (P2), `567b9b4ca` (P3 scaffold).
>
> **1581 LLE is DEFERRED to the future** — not needed now. The 1541 LLE was added on
> 2026-12-26 (see the 1541 entry below).

- **P1 ✅ — Drive board scaffold.** `Lle1571Drive` composes its own SystemBus via
  MachineBuilder (2 KB RAM mirrored, 2×MOS6522 at $1800/$1C00, 32 KB ROM at $8000).
  With the real ROM the drive 6502 completes power-on self-test and settles in its
  idle/IEC-wait loop ($EBFF-$EC9B). WD1770 ($2000) + 6526 CIA ($4000) left unmapped.
  Map verified vs VICE `drive/iec/memiec.c` (the $4000 device is a 6526 CIA, not a
  3rd VIA — plan corrected).
- **P2 ✅ — GCR track model + read head.** `GcrCodec` (1541 4→5 table), `GcrTrack`
  (rotating head, SYNC), `GcrDisk` (.d64→all tracks, exact 1541 framing). Read head
  wired to VIA2 (PA=GCR byte, PB7=SYNC, byte-ready→`CpuMOS6502.SetOverflow()` (new
  additive SO pin)+CA1; motor/stepper/RW decoded). Head-level decode verified
  byte-for-byte; the ROM's INTERNAL job-queue read was NOT exercised (1571 boots in
  native, not 1541-GCR mode; job-queue ZP layout not in refs) — driven via the bus
  in P3 instead.
- **P3 ✅ — IEC device protocol (authentic).** `Lle1571Drive : IECDevice` seated on
  the shared `IECBus` via VIA1 (PB1=DATAout, PB3=CLKout DDRB-gated, ATNA auto-pull,
  PB0/2/7=DATA/CLK/ATN in, CA1←ATN→ROM ATN IRQ, device# from PB5/6). Verified vs
  the drive-side line handling in the read-only references. With real ROMs the drive
  leaves idle, enters its ATN-service handler (~$9DDE), and ACKs DATA under ATN.
  The byte-level slow-serial `LOAD` co-clocking that was the 06-18 blocker is no
  longer on the critical path: the C128 CP/M work drives everything over **burst**
  (P4), which converges. (A cycle-exact slow-serial `LOAD` remains a nice-to-have
  polish item, not a blocker.)
- **P4 ✅ — Burst fast serial.** The C128 burst protocol (CIA shift register / SRQ on
  the host side ↔ VIA fast-serial on the drive side) works: CP/M Plus loads its
  ENTIRE image over burst, byte-correct (`driveBurstBytes` grows linearly, IDs match,
  sync found). Spec: the C128 fast-serial section in `c64-loading-cartridge-iec-plan.md`
  §7. Round-by-round log: `c128-lle1571-HANDOFF.md` (rounds 7a–7y).
- **P5 ⚠️ — MFM/GCR boot + C128 CP/M sign-on.** The C128 BOOT reads the CP/M system
  through the LLE drive and **CP/M Plus fully signs on** — the VDC 80-col screen shows
  the complete cold-boot banner ending in `58K TPA` (the last line before the CCP `A>`).
  **REMAINING (the only thing left in P5):** after `58K TPA` the 8502 disk-server sticks
  in a KERNAL burst loop (`$E3E6→…→$E3E6`, C128 KERNAL `$23xx` file offset) driven from
  CP/M's 8502-side helper at `$315x`, and never hands back to the parked Z80 (`$FFED`)
  to start the CCP. It is a **terminate/hand-back failure, not a read failure** — reads
  succeed (head re-sweeps tracks 18↔1, IDs/sync good). This is the active work item.
  See `c128-cpm-and-iec-slots-HANDOFF-2026-06-27.md` Thread A for the PC-flow evidence
  (`lle1571-c128-cpm-autoboot.txt` / `…-pcflow.txt`). Test target: boot the real
  `cpm.system.*.d64` all the way to the `A>` prompt.
- **P6 — Write / SAVE / format.** GCR side done (2026-12-26); MFM side not started.
  - **Write head.** `GcrDriveMechanism` (one copy, used by the 1571 and the 1541): while
    VIA2 CB2 is low and the motor runs, the byte on the VIA2 port A pins is put on the track,
    one byte per byte-ready period. Byte-ready reaches the CPU's SO pin only while VIA2 CA2
    is high, and on the 1571 also VIA1 PA7 (the 2 MHz write loop of ROM 310654-05 at
    `$978C` polls that pin). The write-protect sensor (VIA2 PB4) follows the image: a
    read-only file or a read-only mount is a protected disk, and the head then changes
    nothing.
  - **Speed zones.** `GcrSpeedZone`: the bit cell is (16 - zone)/4 microseconds, so a turn of
    200 ms holds 7692 / 7142 / 6666 / 6250 bytes in zones 3 / 2 / 1 / 0, and every track is
    one full turn long. Before this the four zones ran at one rate over short tracks.
  - **Both sides.** `GcrDisk` holds two sides; a `.d71` puts tracks 36-70 on side 1 (header
    track numbers 36-70), selected by VIA1 PA2.
  - **Back to the image.** `GcrTrackDecoder` + `GcrImageWriteBack`: when the head stops
    writing (and before a step, a side change, motor off or an eject) the track is decoded
    and every sector that reads cleanly and differs is written into the image and, when the
    image came from a file, into the file at once (256 bytes at the sector's place). A
    sector that does not decode leaves the image as it was, stays as GCR in memory, is
    counted and logged.
  - **Proof.** `LleDriveWriteTests` (1541 and 1571), `Lle1571WriteTests`, `GcrWriteTests` in
    `src/Devices/RetroCore.Devices.IEC/tests/`: SAVE, scratch, block write and read in all
    four zones, format (`N0:`), write protect (DOS error 26), drive programs sent with M-W
    and run with M-E (through the job queue, and with the register sequence of the GEOS
    disk drivers), all with the real ROMs over the serial bus, each checked in the image
    file after the disk is taken out.
  - **Later (decided 2026-12-28): MFM disks in the 1571.** The drive's WD1770 is there but never
    gets a disk, so MFM disks can be neither read nor formatted. The ROM's MFM format (command `U0`
    with the byte `$06` and a mode byte with bit 7 set) sends the WD1770 the Write Track command
    `$F8`, which the chip refuses; BASIC then shows `4 READ ERROR 0 0` and the disk file does not
    change. What needs it: the kinds `FORMAT` of CP/M 3 offers beside the Commodore ones: IBM single
    and double sided, KayPro II/IV, Epson QX10 and Osborne DD.
  - **Not done.** Tracks that do not hold standard sectors (copy protection) cannot be stored
    in a `.d64`/`.d71`; a `.g64` writer would be the place for them.

- **1541 ✅ (2026-12-26).** `Lle1541Drive`: 6502, 2 KB RAM, VIA1 `$1800`, VIA2 `$1C00`, the
  16 KB ROM `1541-II.251968-03.bin` at `$C000`, found under `Drives/1541/ROMs` through
  `LleDriveRoms`. It and `Lle1571Drive` both derive from `LleGcrDriveBoard`, which holds what
  the two boards share (the two VIAs, the serial-bus wiring of VIA1 port B, the run loop and
  the GCR mechanism). The device-kind entry `lle1541` in `IecDeviceFactory` is not added yet.

**Deferred to the future (NOT in scope now):** 1581 LLE (8502 + WD1772 MFM + 8520 CIA).

---

## CP/M dependency chain (why this unblocks D5)

C128 CP/M boot (Phase D5) needs, in order: **LLE 1571 P1→P3** (a real drive that
serves raw sectors) → **P5** (MFM + the BOOT/boot-sector path) + the **D5 dual-CPU
framework** (already done: 8502↔Z80 swap on MMU $D505 bit 0, Z80 BIOS runs) +
the **Z80 I/O map** + the **KERNAL↔Z80 hand-off**. Burst (P4) is a speed-up, not
strictly required for the first sign-on.

---

## Cross-references
- `DOCS\Architecture\c64-loading-cartridge-iec-plan.md` (HLE drives, IEC bus, §7 burst spec).
- Clean-room reference: VICE `src/drive/` (the LLE drive cores) + MAME — read
  behaviour, cite, never copy/name. See `[[reference_vice_mame_c64_c128_source]]`.
- Drive datasheets (6502/6522/WD1770) + the 1571 User's/Service guide via
  `$RETRO_DOCS` (`[[reference_retrodocs_library]]`).
