# Reusable mass-storage expansion: ATA (CF/IDE) + DriveWire/becker

**Status:** Plan (not yet implemented). **Owner:** — **Last update:** 2026-06-15

This plans **two machine-agnostic storage subsystems** shared by the Tandy CoCo
1/2/3 (`Machines.Coco`), the Dragon 32/64 (`Machines.Dragon`), and any future
machine that wants them (an x86 PC gets ATA "for free"):

1. **ATA** — CompactFlash (True-IDE) + IDE/PATA hard disks (and ATAPI CD/DVD
   later). Drives the CoCo *SuperIDE* / Glenside cart and the Dragon IDE cart.
2. **DriveWire / becker** — virtual disks / printer / serial over the DriveWire
   protocol, via the memory-mapped *becker* port now and the PIA bit-banger later.

Both overlap the Dragon team's roadmap (Dragon `README.md` already flags the
65SPI/SD card and becker/DriveWire as shared work). **Build once, reuse — do not
copy per machine.** RetroCore is clean-room MIT; XRoar (`nx32`, `-cart-becker`)
and MAME (`coco_fdc.cpp`, `coco_dwsock.cpp`, `idehd.cpp`) are hardware references
only.

## Why this shape (existing conventions it mirrors)

The repo already separates a **wired bus** from the **devices** on it, and keeps
both off the `Machines.Base` tier by backing storage through delegate callbacks:

- `Buses.SCSI` (bus + `SCSIDevice` base) ← refs **Abstractions + Common** only.
- `Devices.SCSI` (`SCSIHDD` / `SCSICDROM` / `SCSITape` + `*Registration`) ← refs
  **Abstractions + Common + Buses.SCSI**.
- `Buses.IEC` / `Devices.IEC` mirror the same split.
- A device reads/writes its image through
  `BlockReadCallback(controllerId, unit, lba, byteCount)` /
  `BlockWriteCallback(...)` — the `StorageManager` seam the machine wires via
  `MachineBase.AddController(id, device)`. (Verified: `SCSIHDD.cs` uses exactly
  this; the device package never references `StorageManager`.)
- `Transports.Tcp` (`TcpConnectTransport` / `TcpListenTransport`) + the
  `ConnectionManager` / `IStreamDevice` plumbing already carry byte streams to
  external servers.

The two new subsystems slot into that pattern unchanged.

---

## Subsystem 1 — ATA (CF / IDE)

CompactFlash in *True-IDE mode* **is** ATA, so one task-file model covers CF and
PATA hard disks; CF is a thin subclass with IDENTIFY quirks. ATAPI (CD/DVD) is a
later device type on the same bus.

### Packages & namespaces

```
RetroCore.Buses.ATA          (NEW — refs Abstractions + Common)
  namespace RetroCore.Buses.ATA
    AtaBus            One IDE channel: master + slave slots, shared 8-register
                      task-file decode, 16-bit data FIFO, /INTRQ out, soft reset.
    AtaDevice         Abstract base: select/DRDY/BSY/DRQ, IDENTIFY buffer,
                      command dispatch, sector cursor.
    AtaEnums          AtaRegister (Data/Error/Features/SectorCount/LbaLow/LbaMid/
                      LbaHigh/DriveHead/Status/Command/AltStatus/DevControl),
                      [Flags] AtaStatus (BSY/DRDY/DF/DSC/DRQ/CORR/IDX/ERR),
                      AtaCommand (READ/WRITE SECTORS(+MULTIPLE), IDENTIFY DEVICE,
                      SET FEATURES, FLUSH CACHE, INIT DEV PARAMS), [Flags] AtaError.
    IAtaConfigurable  Geometry / IDENTIFY config (mirrors ISCSIConfigurable).

RetroCore.Devices.ATA        (NEW — refs Abstractions + Common + Buses.ATA)
  namespace RetroCore.Devices.ATA
    AtaHardDisk       LBA28 (+ CHS translate), READ/WRITE SECTORS via
                      BlockReadCallback/BlockWriteCallback, IDENTIFY builder.
    AtaCompactFlash   AtaHardDisk subclass — CF IDENTIFY (removable, CF signature,
                      True-IDE 8-bit option). CF and IDE share all transfer logic.
    AtapiCdrom        (LATER) packet interface for CD/DVD on the same bus.
    *Registration     Factory hooks, like SCSI*Registration.
```

### Per-machine adapters (live in the machine, NOT new packages)

```
Machines.Coco/src/Cartridge/CocoIdeCartridge.cs
    IMemoryDevice wrapping AtaBus at the SuperIDE / Glenside window. The CoCo bus
    is 8-bit, so the 16-bit ATA data port uses a HIGH-BYTE LATCH (the classic
    CoCo IDE trick): a read of the data register returns the low byte and latches
    the high byte for the next read; a write buffers the high byte then commits
    the 16-bit word. Registers at e.g. $FF50-$FF58. Wires drives via
    AddController("coco-ide0", ataDevice).
Machines.Dragon/src/Cartridge/DragonIdeCartridge.cs
    Same AtaBus, Dragon's IDE cart address + latch.
```

A native 16-bit machine (future x86) attaches `AtaBus` directly — no latch.

### Backing store

`AtaHardDisk`/`AtaCompactFlash` hold the same `BlockReadCallback` /
`BlockWriteCallback` / `DeviceInfoCallback` / `IsMountedCallback` delegates as the
SCSI devices; the machine wires them through `AddController`, and the image
(`.vhd` / `.img` / raw) is mounted via `StorageManager`. No `Machines.Base`
dependency in `Devices.ATA`.

---

## Subsystem 2 — DriveWire / becker

We emulate the **DriveWire server** (the guest ROM — HDB-DOS, NitrOS-9 DW driver
— is the *client*). The protocol is transport-independent; the **becker port** is
just one hardware transport.

### Packages & namespaces

```
RetroCore.Devices.DriveWire  (NEW — refs Abstractions + Common; optional Transports.Tcp)
  namespace RetroCore.Devices.DriveWire
    DriveWireServer       Protocol FSM: OP_INIT/OP_TERM, OP_NAMEOBJ_MOUNT,
                          OP_READ/OP_READEX/OP_WRITE, OP_GETSTAT/OP_SETSTAT,
                          OP_TIME, OP_REREAD, OP_RESET, OP_SERREAD/SERWRITE
                          (virtual serial). 256-byte sectors served via
                          BlockReadCallback/BlockWriteCallback (StorageManager).
                          Consumes a request byte stream, emits a response stream.
    DriveWireOpcode       Opcode enum + CRC-16 checksum helper.
    BeckerPort            IMemoryDevice, base-address parameterized ($FF41 status
                          / $FF42 data on CoCo). Bridges guest byte I/O to an
                          IDriveWireTransport.
    IDriveWireTransport   Byte-stream seam:
                            InProcDriveWireServerTransport  → the in-tree server
                            TcpDriveWireTransport           → external DW server
                                                              via Transports.Tcp
    DriveWireBitBanger    (LATER) PIA serial bit-bang transport (no becker cart).
```

### Machine wiring

CoCo/Dragon attach a `BeckerPort` (parameterized base) and register virtual disk
paths with the `DriveWireServer`. The TCP path reuses the existing
`ConnectionManager` / `IStreamDevice` (`--connect=host:port`). Same
`AddController` / `StorageManager` seam for the in-tree disks.

---

## Tier summary (no new dependency cycles)

```
Abstractions → Common → Buses.ATA        → Devices.ATA
                      → (Transports.Tcp)  → Devices.DriveWire
Machines.Coco / Machines.Dragon → Buses.ATA + Devices.ATA + Devices.DriveWire
   (cart adapters + StorageManager wiring live here)
```

`Buses.ATA` and `Devices.ATA`/`Devices.DriveWire` never reference a machine or
`StorageManager` — identical to how SCSI/IEC stay tier-clean.

## Verification gates (per package, NUnit — no FluentAssertions, no LINQ)

- **Buses.ATA:** task-file register decode; IDENTIFY DEVICE; READ/WRITE SECTORS
  and READ/WRITE MULTIPLE against a RAM-backed `AtaDevice`; soft reset; /INTRQ.
- **Devices.ATA:** `AtaHardDisk` LBA28↔CHS round-trip; CF IDENTIFY signature;
  block-callback read/write of a known image.
- **CoCo SuperIDE adapter:** 8/16-bit latch round-trip; NitrOS-9 HDB-DOS /
  SuperIDE boots from a `.vhd` to a verified anchor (regression test).
- **Devices.DriveWire:** OP_READ/OP_WRITE/OP_GETSTAT against a mounted image
  with CRC; `BeckerPort` byte round-trip; NitrOS-9 boots from a `_dw.dsk` over
  the in-tree server, then over an external server via `Transports.Tcp`.

## Open decisions

- ATA cart base address(es): SuperIDE vs Glenside IDE differ — model both as
  config on `CocoIdeCartridge` (one adapter, selectable map).
- Whether `BeckerPort` lives in `Devices.DriveWire` (parameterized, shared) or
  per machine — **recommended: shared**, since CoCo/Dragon decode is identical.
- ATAPI CD/DVD is deferred to a later device type on `Buses.ATA`.
