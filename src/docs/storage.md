# Storage & Media Mounting

Authoritative guide for how NuGet-ecosystem machines expose floppy, hard-disk, tape, and CD-ROM media to hosts, runners, and UIs.

> **Block storage is controller-based.** A machine registers each storage
> controller with `AddController(controllerId, chip)`; the controller is a
> **block device** that pulls/pushes sectors through `MachineStorageManager`
> (the single backing store) by `(controllerId, unit)`. The **single**
> per-subsystem storage backend for block media is gone — the parallel
> `Buses.SCSI.ISCSIStorageBackend` / `FileBackedScsiStorage` were removed;
> everything reads through `MachineStorageManager`.
>
> **Migration is partial (honest current state):**
> - **Tiki-100, CP/M-80, Dragon-DOS floppy** — pure controller model, no slot.
>   Mount via the machine's typed helpers / `--floppy=`/`--disk=` args (which
>   call `StorageManager`), and the chip reads via the wired callbacks.
> - **Sun-3, Sun4m, Mac IIci** — `AddController` wires the SCSI board's
>   callbacks, **but** these machines still `RegisterSlot` a thin slot
>   (`hdd` / `scsi0` / `scsi`) whose mount handlers now route to
>   `StorageManager` and create the SCSI target. So `machine.mount <slot>`
>   and `machine.slots` still work for them — the slot is just a mount-API
>   shim over `StorageManager` until the CLI flip lands.
> - **ROM cartridges + cassette tapes** (Dragon `cart`/`tape`) — genuinely
>   still the slot model (not block devices). See "Cartridges & cassette".
>
> The end goal is to flip the CLI fully onto `machine.controllers` and delete
> `StorageSlotRegistry` / `IStorageMountable` / `StorageSlotDescriptor`; that
> last step (and rehoming cart/tape) is not yet done.

---

## TL;DR

```
  runner / UI / test ─▶ machine.controllers / machine.mount(controllerId, unit, path)
                                   │
                                   ▼
                    MachineBase.AddController(controllerId, chip)
                                   │  wires block callbacks
                                   ▼
                    MachineStorageManager   (the single backing store)
                       (controllerId, unit) → IStorageHandle (file or memfs)
                                   ▲
                                   │ BlockRead / BlockWrite / IsMounted / DeviceInfo
                    controller chip (block device — no Stream held)
```

- A machine registers each controller in its ctor: `AddController("floppy0", fdc)`, `AddController("hdd0", hdc)`, `AddController("scsi0", scsiBoard)`.
- `AddController` wires the `MachineStorageManager` callbacks into the controller (by type-branch — see below) so the chip reads/writes sectors via `(controllerId, unit)`.
- Hosts/UIs discover controllers + their units + mounted media through `machine.controllers`; they mount via `MachineStorageManager` (no chip APIs).
- Per-unit media type lives on the controller's device object (e.g. a SCSI target's `SCSIFullDevice` subclass), exactly as the legacy hardware did — not painted onto a slot.

---

## The one contract: `IStorageCallbackReceiver` + `MachineStorageManager`

All block storage flows through **one** path. The callback delegate types live in
`RetroCore.Abstractions.Storage` (so pure `Chips.*` packages can be
block devices without depending on the machine runtime):

```csharp
public delegate byte[] BlockReadDelegate (string controllerId, int unit, long offset, int count);
public delegate void   BlockWriteDelegate(string controllerId, int unit, long offset, byte[] data);
public delegate int    BlockReadIntoDelegate(...);            // zero-copy read (used by DeviceControllerBase)
public delegate int    CharacterReadDelegate (string controllerId, int unit, long pos);   // serial / tape char I/O
public delegate void   CharacterWriteDelegate(string controllerId, int unit, long pos, byte value);
public delegate DeviceInfo? DeviceInfoDelegate(string controllerId, int unit);  // path / size / read-only
public delegate bool   IsMountedDelegate(string controllerId, int unit);
```

`MachineBase.StorageManager` (a `MachineStorageManager`, ported verbatim from the
legacy `Emulated.HW` storage model) owns all mounted media keyed by
`(controllerId, unit)`:

| Method | Purpose |
|---|---|
| `Mount(controllerId, unit, path, readOnly)` | File-backed mount (persistent — guest writes flush to the host file). |
| `MountFromData(controllerId, unit, name, byte[], readOnly)` | In-memory mount (copy-on-write; volatile). |
| `Unmount(controllerId, unit)` | Eject. |
| `IsMounted(controllerId, unit)` | Mount-state query. |
| `ReadBlock` / `WriteBlock` / `ReadBlockInto` / `ReadByte` / `WriteByte` | The block / character I/O the controller callbacks invoke. |
| `GetDeviceInfo(controllerId, unit)` | `DeviceInfo?` (FilePath / Size / IsReadOnly). |

`FileSystemStorageBackend` opens images with `FileShare.ReadWrite` so a fresh mount
of the same image (or a concurrent reader) doesn't fault.

---

## `AddController` wiring (the type-branch)

`MachineBase.AddController(controllerId, chip)` registers the chip and wires its
storage callbacks, mirroring legacy `MachineBase.cs`:

- **`chip is DeviceControllerBase`** → sets `ControllerId` and the `BlockRead/Write/ReadInto/CharacterRead/Write/DeviceInfo/IsMounted` callback properties. Use this for a machine-side controller (lives in the machine package, can reference `Machines.Base`).
- **`chip is IStorageCallbackReceiver`** → calls `WireStorageCallbacks(controllerId, read, write, isMounted, deviceInfo)`. Use this for a **pure `Chips.*` chip** (can't reference `Machines.Base`); the chip stores the callbacks and pulls sectors through them.
- Otherwise the chip is registered for discovery only (no storage wiring).

---

## Controller shapes (how each machine maps)

| Shape | Examples | Units | Media type | Registered |
|---|---|---|---|---|
| **A. Machine-local controller** | CP/M-80 `CpmDiskController` | 0..N, uniform | per-controller | ctor, derives `DeviceControllerBase` |
| **B. Pure-chip controller** | Tiki WD1797/WD1010, Dragon WD2797, SCSI host adapters | 0..N | per-unit (device object) | ctor / cart, implements `IStorageCallbackReceiver` |
| **C. Expansion-added controller** | Dragon DOS cart (adds WD2797 drives) | as A/B | as A/B | at cart insert via `IExpansionHost.AddController` |

### A — machine-local (`CpmZ80`)

```csharp
_disk = new CpmDiskController();        // : DeviceControllerBase, MaxDevices = 4
AddController("disk0", _disk);          // wires StorageManager callbacks
// mount:
StorageManager.Mount("disk0", drive, path, readOnly: false);   // --disk N=path
StorageManager.MountFromData("disk0", drive, name, bytes, false); // MountDisk(Stream)
```

### B — pure chip (`Tiki-100`, single-unit FDC instances)

Each `WD17XXFDC` is one drive (Tiki holds an array, one per physical drive):

```csharp
AddController("floppy0", _floppy.GetController(0)!);   // WD1797 : IStorageCallbackReceiver, StorageSlotCount = 1
AddController("floppy1", _floppy.GetController(1)!);
AddController("hdd0",    _hdc);                         // WD1010 : IStorageCallbackReceiver, 2 drives
// mount floppy (then tell the chip to read its geometry from the mounted unit):
StorageManager.Mount("floppy0", 0, path, readOnly: false);
_floppy.InsertMounted(0, writeProtected: false);       // chip reads header + sectors via callbacks
```

The chip holds **no `Stream`** — `FloppyDisk`/`FloppyDriver` read header + sectors via
`ReadAt`/`WriteAt`, which call the wired `BlockRead`/`BlockWrite`.

### B — SCSI host adapter (`Sun-3`, `Sun4m`, `Mac IIci`)

The board (`Sun3SIBoard` / `SunESPBoard` / `Sun2SCSIBoard`) implements
`IStorageCallbackReceiver`; `WireStorageCallbacks` distributes the callbacks +
`(ControllerId, unit)` to every `SCSIFullDevice` target it hosts. Heterogeneous
media is natural — a `SCSIConfigurableHDD` on target 0, `SCSICDROM` on 6,
`SCSITape` on 4 — each target's type is its own `SCSIFullDevice` subclass:

```csharp
AddController(scsiBoard.ControllerId, scsiBoard);       // distributes callbacks to targets
// mount → create the target on the bus, then mount media at (controllerId, unit):
scsiBoard.CreateSCSIDevice(unit, preset);
StorageManager.Mount("scsi0", unit, path, readOnly: false);
```

### C — expansion-added (`Dragon` DOS cartridge)

`IExpansionHost` carries `StorageManager` + `AddController`, so a cart can register
its own block-device controllers on install:

```csharp
void Install(IExpansionHost host)
{
    for (byte d = 0; d < MaxDrives; d++)
        host.AddController($"dragondos-floppy{d}", _fdc.GetDrive(d));   // WD2797 per drive
}
// mount: host.StorageManager.MountFromData("dragondos-floppy0", 0, name, bytes, ro) + fdc.InsertMountedFloppy()
```

---

## Block-device chips hold no Stream

A storage-capable chip is a **block device**: it pulls/pushes sectors through the
wired callbacks, never an internal `Stream`/`FileStream`/resident `byte[]`. Format
detection (e.g. Dragon JVC/VDK headers) reads the header bytes via `BlockRead` into a
transient buffer. This is non-negotiable — see the WD1010/WD1797 refactor for the
reference pattern.

---

## CLI

| Command | Action |
|---|---|
| `machine.controllers` | List controllers: Controller · Chip · Unit · State · File · Size. Reads `GetControllerIds()` + `StorageManager`. |
| `machine.mount <controllerId> <path> --unit=N --readonly` | `StorageManager.Mount(controllerId, unit, path, ro)`. |
| `machine.unmount <controllerId> --unit=N` | `StorageManager.Unmount`. |

Unit count for the listing comes from `DeviceControllerBase.MaxDevices` /
`IStorageCallbackReceiver.StorageSlotCount`; a unit's media type/size is read live
from the controller's device object — so the list never "lies" about empty units.

---

## Cartridges & cassette (still slot-based)

ROM cartridges (`MachineMediaType.Cartridges`) and cassette tapes
(`MachineMediaType.Tapes`) are **not block devices**, so they still register through
`StorageSlotRegistry.RegisterSlot` and mount via `machine.mount <slot> <path>` /
`[CartridgeSupport]`. Dragon 32/64 register a `cart` slot (the ROM-cart insertion
point that installs an `IExpansionCard`) and a `tape` slot (cassette). Cartridge and
cassette are the only *intrinsic* slot users (not block devices); the Sun/Mac disk
slots are transitional mount-API shims over `StorageManager` (see the top note).
Migrating cart/tape off the slot registry and deleting `StorageSlotRegistry` /
`IStorageMountable` / `StorageSlotDescriptor` is future work.

### Active cartridges — `IExpansionCard`

A cart that brings hardware (Dragon DOS FDC, Apple Disk II) implements
`IExpansionCard` and, on `Install(IExpansionHost host)`, reaches into the host:
`host.Bus.InstallOverlay`/`AttachMemoryDevice`, the interrupt raisers, and — new —
`host.StorageManager` + `host.AddController` for any block-device controllers it adds.
`DefaultExpansionHost` is constructed by the machine with `storageManager:` +
`addController:` so these are available; passive ROM-only carts leave them null.

---

## Checklist for adding storage to a new machine

1. Construct the controller chip(s) in the ctor.
2. If the chip is machine-local, derive `DeviceControllerBase`; if it's a pure
   `Chips.*` chip, implement `IStorageCallbackReceiver` (read sectors via the wired
   callbacks — never a held `Stream`).
3. `AddController("<id>", chip)` in the ctor (one per controller; number from 0).
4. Expose typed mount helpers that call `StorageManager.Mount` (file, persistent) or
   `MountFromData` (stream/bytes, volatile), then tell the chip to (re)read the unit
   if it needs geometry up front (e.g. `InsertMounted`).
5. Smoke test: `StorageManager.MountFromData(id, 0, "t", bytes, false)` → run the
   controller → assert it reads the expected sectors. (`StorageManagerTests` is the
   reference; the heterogeneous-units-on-one-bus case is covered there.)

## What NOT to do

- **Do not** create a per-subsystem storage backend or a second `DeviceInfo` (the
  deleted `Buses.SCSI.ISCSIStorageBackend` was exactly this mistake). One backend,
  one contract.
- **Do not** make a storage chip hold a `Stream` / resident image — it's a block
  device that pulls via callbacks.
- **Do not** open `FileStream`s in the machine ctor — let `StorageManager.Mount`
  manage the file.
- **Do not** conflate unit-count with controller-count — one WD1797 with two drives
  on a machine is two single-unit controllers (`floppy0`, `floppy1`); one SCSI bus
  with 7 targets is one controller (`scsi0`) with 7 units.
