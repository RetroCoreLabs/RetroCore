# Storage Port-Gap Analysis — Legacy controllers/units/media vs. NuGet slots

**Status:** Research deliverable for the "Redesign Slots as Bus + Per-Unit Media (Option C)" task.
**Author:** porting analysis pass, 2026-05-27.
**Gate:** This document MUST be approved by Ronny before any §2/§3 implementation begins.

> **All claims below are anchored to `file:line`.** Where a file did not contain
> something the task prompt expected, that is stated explicitly rather than
> guessed. Two of the task prompt's premises turned out to be partly wrong;
> those corrections are in §4.

---

## 1. Legacy model — Machine → Controllers → Units → Media

### 1.1 The layering

```
Machine (Emulated.HW MachineBase)
  ├── StorageManager                              (MachineBase.cs:106)
  │     owns _mountedDevices[controllerId][unit] → IStorageHandle
  │                                               (MachineStorageManager.cs:78)
  │
  └── _controllers[controllerId] → object         (MachineBase.cs:142)
        registered via AddController(id, ctrl)     (MachineBase.cs:150)
```

A **controller** is any chip registered under a string `controllerId` via
`MachineBase.AddController(string controllerId, object controller)`
(`Emulated.HW\Common\Machine\MachineBase.cs:150`). The `controllerId` is a
free-form string; the code documents `scsi0`, `floppy0` as examples
(`MachineBase.cs:139`) and historical IDs `smd0 / winchester0 / hawk0 /
papertape0 / term0 / hdlc0 / ethernet0` appear throughout the ND-100 machine.
There is **no central registry of legal names** and no enforced naming pattern —
it is convention only.

**Units** are 0-based indices *within* a controller. The storage layer keys on
`(controllerId, deviceNum)` everywhere — e.g.
`ReadBlock(string controllerId, int deviceNum, long position, int count)`
(`MachineStorageManager.cs:300`).

### 1.2 How AddController wires the callbacks

`AddController` (`MachineBase.cs:150-196`) branches on the controller's type and
injects `StorageManager`'s methods as delegates onto the controller:

| Branch (type test) | Callbacks wired | lines |
|---|---|---|
| `DeviceControllerBase` | Block R/W, BlockReadInto, Char R/W, DeviceInfo, IsMounted | `MachineBase.cs:164-174` |
| `UniBusDeviceBase` | Block R/W **only** | `MachineBase.cs:175-180` |
| `IStorageCallbackReceiver` | `WireStorageCallbacks(id, readBlock, writeBlock, isMounted, deviceInfo)` | `MachineBase.cs:181-190` |

The delegate signatures (`DeviceControllerBase.cs:30-37`) all key on
`(string controllerId, int deviceNum, …)`:

```csharp
delegate byte[] BlockReadDelegate (string controllerId, int deviceNum, long position, int count);
delegate void   BlockWriteDelegate(string controllerId, int deviceNum, long position, byte[] data);
delegate int    BlockReadIntoDelegate(string controllerId, int deviceNum, long position, byte[] buffer, int offset, int count);
delegate int    CharacterReadDelegate (string controllerId, int deviceNum, long position);
delegate void   CharacterWriteDelegate(string controllerId, int deviceNum, long position, byte value);
delegate DeviceInfo DeviceInfoDelegate(string controllerId, int deviceNum);
delegate bool   IsMountedDelegate(string controllerId, int deviceNum);
```

`IStorageCallbackReceiver` (`IStorageCallbackReceiver.cs:21,33`) is the escape
hatch for controllers that do **not** derive `DeviceControllerBase` (e.g.
`IOMemoryBase`-derived SCSI host adapters): it exposes `StorageSlotCount` and
`WireStorageCallbacks(...)`.

### 1.3 StorageManager is media-type-agnostic

`StorageManager` stores opaque handles. `Mount`, `MountFromData`, `Unmount`,
`ReadBlock`, `WriteBlock`, `ReadBlockInto`, `ReadByte`, `WriteByte`,
`GetDeviceInfo`, `IsMounted` all key on `(controllerId, deviceNum)`
(`MachineStorageManager.cs:122,172,223,300,318,333,347,363,378,417`).
`GetDeviceInfo` returns `DeviceInfo { FilePath, Size, IsReadOnly }`
(`MachineStorageManager.cs:18-34,378-395`) — **no media-type field**. So the
*storage* layer never knew or cared what kind of media a unit held: type lives
one layer up, in the controller / SCSI device object.

### 1.4 Where media type actually lives: the SCSI device model

This is the important finding. **The legacy SCSI layer already represents
heterogeneous media types per target** — it does Option C at the device layer:

- `Sun3SIBoard._devices` is `SCSIFullDevice?[]` (7 targets)
  (`Emulated.HW\Sun\SCSI\Sun3\Sun3SIBoard.cs:194`); Sun-2's
  `SCSIHostAdapter.SCSIDevices` is the same (`…\Sun2\SCSIHostAdapter.cs:92`).
  Each slot is a **polymorphic** `SCSIFullDevice`, not a fixed type.
- `SCSIConfigurableHDD : SCSIFullDevice` (`SCSIConfigurableHDD.cs:18`) and
  `SCSICDROM : SCSIFullDevice` (`SCSICDROM.cs:19`) are the concrete subclasses.
  CD-ROM sets `_config.DeviceType = SCSIDeviceType.CDROM; _config.Removable = true`
  (`SCSICDROM.cs:39-40`) and rejects WRITE (`SCSICDROM.cs:125-194`); HDD
  implements READ/WRITE_6/10, FORMAT_UNIT, MODE_SENSE (`SCSIConfigurableHDD.cs:154-262`).
- Type is reported to the guest OS via the **INQUIRY peripheral-device-type
  byte**, built in `_config.BuildInquiryData()`
  (`SCSIConfigurableHDD.cs:41`, `SCSICDROM.cs:43`).
- Dispatch is by **target ID → polymorphic object → virtual `scsi_command()`**;
  the factory `SCSIDeviceFactory.Create(bus, id, lun, config)` picks the subclass
  from `config.DeviceType` (`Sun3SIBoard.cs:325`; attach/lookup at
  `Sun3SIBoard.cs:320-341`).

So a real legacy SCSI bus **can** carry HDD on ID 0, CD-ROM on ID 6, tape on ID 4.
There is a `SCSIDeviceType` enum and a per-target `SCSIDeviceConfig.DeviceType`.

**By contrast, the ND-100 disc controller is NOT heterogeneous:**
`NDBusDiscControllerSCSI` pre-allocates `SCSIHDDMicropolis[] SCSIDisks`
(`NDBusDiscControllerSCSI.cs:627,716-723`) — every unit is the same Micropolis
HDD type; no device-type enum. NDBus terminals are a *separate* class
(`NDBusTerminal.cs:61`, `maxunits = 1` at `:415`) implementing `ICharacterDevice`,
character-only, not in the block-storage path.

**UniBus** keeps its own `IODevice?[] IOdevices` per controller
(`UniBusDeviceBase.cs:67`, attach at `:241-259`) — independent of StorageManager,
type-agnostic (generic `IODevice`, no type enum).

### 1.5 Boot path

The task prompt referenced `ResolveBootDevice` — **that method does not exist in
the legacy code** (no matches under `Emulated.HW`). The actual boot entry is
`virtual int LoadBootStrapperFromDevice(string deviceType)`
(`MachineBase.cs:679`), invoked from `MachineBaseDAP.cs:779`. Attach is via two
virtual overrides:
`virtual void AttachDeviceFilesFromConfig()` (`MachineBase.cs:668`) and
`virtual bool AttachDeviceFile(string deviceType, string fname, byte[] data, bool loadBootStrap)`
(`MachineBase.cs:673`) — both empty/`false` in the base; each concrete machine
implements them and resolves the controller by id.

---

## 2. Current NuGet model — slots + units + one fixed media category

### 2.1 The slot descriptor

`StorageSlotDescriptor` (readonly struct,
`Abstractions\src\Storage\StorageSlotDescriptor.cs`):

| Field | Type | line |
|---|---|---|
| `SlotId` | `string` | :23 |
| `MediaCategory` | `MachineMediaType` (**single value**) | :26 |
| `MaxUnits` | `int` | :29 |
| `Description` | `string` | :32 |
| `FileExtensions` | `string[]` | :35 |
| `Controller` | `object?` | :48 |

`MediaCategory` is **one** `MachineMediaType` for the whole slot. There is **no
`AcceptedMediaTypes` set** and **no `BusKind`** anywhere in the descriptor.

`MountedMediaInfo` (`Abstractions\src\Storage\MountedMediaInfo.cs:14-40`) carries
`SlotId, Unit, Name, SizeBytes, IsReadOnly` — and **no per-unit `MediaType`**.
A mounted unit's "category" is inferred from the slot, not recorded at mount.

### 2.2 Registry + mount API

`StorageSlotRegistry` (`Machines.Base\src\Storage\StorageSlotRegistry.cs`) public
surface: `RegisterSlot` (:63), `UnregisterSlot` (:102), `GetSlots` (:118),
`Mount` (:127), `MountFile` (:145), `Unmount` (:185), `IsMounted` (:196),
`GetMountInfo` (:210), `GetController` (:228), `AutoMount` (:244). `IStorageMountable`
(`IStorageMountable.cs:32-84`) re-exposes the same surface on `MachineBase`.

### 2.3 The controller registry IS present (premise correction)

`MachineBase` (`Machines.Base\src\MachineBase.cs`) already ports the legacy
`AddController` registry:

- `AddController(string controllerId, object controller)` — :443, dup-id returns
  false (legacy parity), backed by `_controllers` dict (:129).
- `HasController` (:453), `GetControllerIds` (:463, unions storage-slot
  `Controller` back-refs + explicit entries), `RemoveController` (:487),
  `GetController` (:418-422).
- Covered by `MachineBaseControllerRegistryTests.cs` (8 tests, incl. dup-id and
  union behaviour).

**However** — the legacy `AddController` *also wired the storage callbacks*
(§1.2). The NuGet `AddController` is **only a name→object dictionary**; it wires
no callbacks. In NuGet, storage I/O flows entirely through the handlers passed to
`RegisterSlot` (`mountHandler`, `mountFileHandler`, `unmountHandler`, …). The two
registries (controller dict + slot registry) are loosely linked only via the
optional `StorageSlotDescriptor.Controller` back-ref.

### 2.4 Every NuGet `RegisterSlot` call today

| Machine | slotId | MediaCategory | MaxUnits | Controller back-ref | file:line |
|---|---|---|---|---|---|
| Tiki-100 | `floppy` | Disks | 2 | none | Tiki100Machine.cs:202 |
| Tiki-100 | `hdd` | HardDisks | 2 | none | Tiki100Machine.cs:208 |
| CP/M Z80 | `disk` | Disks | 4 | none | CpmZ80Machine.cs:98 |
| **Mac IIci** | `scsi`* | **HardDisks** | MaxScsiTargets-1 | none | MacIIciMachine.cs:336-346 |
| **Sun-3** | `hdd` | **HardDisks** | 7 | none | Sun3Machine.cs:956-966 |
| **Sun4m** | `scsi0`* | **HardDisks** | ESP MaxSCSIDevices | `_espBoard` | Sun4mMachine.cs:828-836 |
| Dragon 32 | `cart` | Cartridges | 1 | n/a | Dragon32Machine.cs:544 |
| Dragon 32 | `tape` | Tapes | 1 | n/a | Dragon32Machine.cs:565 |
| Dragon 64 | `cart` | Cartridges | 1 | n/a | Dragon64Machine.cs:530 |
| Dragon 64 | `tape` | Tapes | 1 | n/a | Dragon64Machine.cs:549 |
| Dragon DOS cart | `floppy` (`FloppySlotId`) | Disks | MaxDrives | n/a | DragonDosCartridge.cs:125 |

`*` = `slotId` value is a constant (`ScsiSlotId` / `Sun4mScsiControllerId`).
The three SCSI machines (**Sun-3, Sun4m, Mac IIci**) each declare **one slot,
`MachineMediaType.HardDisks`, N units** — even though their underlying device
layer (`SCSIFullDevice` + subclasses, `SCSIDeviceType`, INQUIRY PDT) already
supports heterogeneous media. This is exactly the flattening Ronny suspected,
but it is *only* at the registration/abstraction layer, not the device layer.

### 2.5 `machine.slots` / `machine.mount`

`MachineCommandModule.cs` (`Cli.BuiltInCommands\src\Modules\`):

- `machine.slots` table columns (`:528`): Slot, Controller, Unit, Category,
  State, File, Size, Extensions. One row per unit (`:534-563`). The **Category
  column (`:558`) prints `slot.MediaCategory` for every unit, occupied or empty**
  — so empty SCSI units falsely read `HardDisks`. Controller column rendered once
  per slot on unit 0 (`:556`); `FormatController` (`:575-586`) reads the `[Chip]`
  attribute and appends `@0xADDR` (IMemoryDevice) or `:0xPORT` (IIODevice).
- `machine.mount` (`:595-651`) takes `slot, path, --unit, --readonly` and calls
  `mountable.MountFile(slot, unit, absPath, ro)` (`:637`). **No `--as=` media-type
  override exists.** Media type is whatever the slot's fixed category says.

---

## 3. The gap — what the port lost (and what it didn't)

| Capability | Legacy | NuGet | Lost? |
|---|---|---|---|
| Per-target/unit media **type** | Yes — `SCSIFullDevice` subclasses + `SCSIDeviceType` + INQUIRY PDT (§1.4) | No — single `MediaCategory` per slot, `MountedMediaInfo` has no type | **YES** (abstraction layer only) |
| Heterogeneous media on one bus | Yes (SCSI) | No — slot is one category | **YES** (abstraction layer only) |
| `AcceptedMediaTypes` (legal set) | Implicit (any `SCSIFullDevice` subclass) | No | **YES** |
| `BusKind` (Scsi/…) metadata | No explicit enum; bus identity implicit in controller class | No | not in either — *new* |
| Controller registry (`AddController`) | Yes (`MachineBase.cs:150`) | **Yes** (`MachineBase.cs:443`) | **NO — already ported** |
| Storage callbacks wired *by* AddController | Yes (§1.2) | No — wired by `RegisterSlot` handlers instead | changed by design |
| Mount-time media-type override (`--as=`) | n/a (type from config/factory) | No | **YES (new need)** |
| `machine.slots` truthful empty units | n/a | No — empty units show slot category | **bug to fix** |
| Character/stream devices in storage registry | No — separate (`ConnectionManager`, `ICharacterDevice`) | No — same split | **NO** (parity) |

**Net:** the suspicion is **half right**. Controllers were *not* dropped — the
registry is present and tested. What was flattened is the **per-unit media-type
dimension**: NuGet collapses the legacy `SCSIFullDevice`-subclass-per-target model
into one `MachineMediaType.HardDisks` slot. The device plane underneath
(`SCSIConfigurableHDD`, `SCSICDROM`, `SCSIDeviceType`, the factory and presets)
is *the legacy code, reused as-is* — Sun4m even calls
`SCSIConfigurableHDDRegistration.Register()` (`Sun4mMachine.cs:819`) and
`SCSIDevicePresets` (`:847`). So CD-ROM/tape are already expressible at the device
layer; only the registration/abstraction layer hides them.

---

## 4. Surprises / corrections to the task prompt

1. **`AddController` was NOT lost.** It exists at `Machines.Base\MachineBase.cs:443`
   with `HasController`/`GetControllerIds`/`RemoveController` and an 8-test suite.
   Acceptance criterion #6 ("controllers addressable again *if* §1 confirmed they
   were lost") is therefore largely already satisfied; the remaining work is
   *surfacing* it (a `machine.controllers` command or a `machine.slots` column
   that reads `GetControllerIds()` / `GetController()`), not rebuilding it.

2. **`ResolveBootDevice` does not exist in legacy.** The real boot entry is
   `LoadBootStrapperFromDevice(string deviceType)` (`MachineBase.cs:679`) plus the
   `AttachDeviceFile*` virtual overrides. Any design text referencing
   `ResolveBootDevice` is referencing something that isn't there.

3. **The legacy SCSI device model already implements "Option C" at the device
   layer** (§1.4) and that code is the same code NuGet runs. So this task is
   *un-flattening the registration layer to expose what the device layer already
   knows*, **not** inventing a new media model. Per
   `feedback_port_verbatim_no_improvements`, the right move is to thread the
   existing `SCSIDeviceType` up into `MountedMediaInfo`, not design a fresh enum.

4. **Legacy `AddController` wired storage callbacks; NuGet's does not.** This is a
   genuine design divergence (callbacks moved into `RegisterSlot` handlers). It is
   not obviously wrong, but if Option C wants controllers to own their units'
   media types, we must decide whether type lives on the slot, on the mount, or on
   the controller object. (Open question Q3.)

---

## 5. DECISION (locked 2026-05-27) — drop slots, port legacy verbatim

Ronny chose **direction #1**: drop the `StorageSlotDescriptor` / `StorageSlotRegistry`
abstraction and **port the legacy `(controllerId, unit) + per-unit device object`
model into NuGet, with `MachineStorageManager` ported verbatim**. Per-unit media
type comes from the device object (legacy `SCSIDeviceType` / INQUIRY PDT), exactly
as legacy does it. No new invented abstraction.

Standing rule reinforced (memory `feedback_port_100_percent_no_new_models`):
*when porting, port 100% functionally-equal; do not invent a new model — ask first.*

### 5.1 Target NuGet shape (mirror of §1)

```
MachineBase (Machines.Base)
  ├── StorageManager  ← port Emulated.HW MachineStorageManager VERBATIM
  │       keyed (controllerId, deviceNum) → IStorageHandle
  │       Mount / MountFromData / Unmount / ReadBlock / WriteBlock /
  │       ReadBlockInto / ReadByte / WriteByte / GetDeviceInfo / IsMounted
  │
  └── AddController(controllerId, controller)  ← already present (:443);
          EXTEND so it wires the storage callbacks like legacy
          MachineBase.cs:164-190 (Block/Char/DeviceInfo/IsMounted),
          not just stores name→object.
```

`machine.mount` / `machine.slots` / `machine.unmount` re-target onto
`(controllerId, unit)`; `machine.slots` becomes an enumeration over registered
controllers and their units (controller id, unit, **device-object media type**,
mounted file, size, RO). `StorageSlotRegistry` shrinks to that enumeration view
or is removed.

### 5.2 Ordered work (each step builds + tests green before the next)

1. Port `MachineStorageManager` → `Machines.Base\src\Storage\` verbatim
   (signatures, `IStorageHandle`, `DeviceInfo`, `MemfsStorageHandle`, events).
   No LINQ/foreach/async; XML docs; comments preserved verbatim.
2. Port the `DeviceControllerBase` callback delegates + the `AddController`
   type-branch wiring (`DeviceControllerBase` / `IStorageCallbackReceiver`) into
   NuGet `MachineBase.AddController`.
3. Re-target `MachineCommandModule` (`machine.slots`/`mount`/`unmount`) and the
   CLI `--<dev>=N=path` / auto-mount onto `(controllerId, unit)`; media type read
   from the device object so empty units show `—` and occupied show real type.
4. Migrate the 3 SCSI machines (Sun-3, Sun4m, Mac IIci) to register their SCSI
   board via `AddController` + per-target `SCSIFullDevice` subclasses (already on
   the bus); drop their `RegisterSlot` HDD-only declarations.
5. Migrate the NuGet-native machines (Tiki, CpmZ80, Dragon) — **see §6 Q1**, this
   is the one part with no legacy form to port from.
6. Update each touched machine's TODO.md + `Nuget/MACHINES-STATUS.md` in the same
   commit; run `pwsh src\eng\scripts\sync-port-status.ps1`.
7. `dotnet build` + `dotnet test` green; `dotnet format`; verify Sun-3 SunOS 4.1.1
   boot still reaches multi-user login.

---

## 6. Remaining gate question (one genuine unknown — answer before coding step 5)

Everything above is a faithful port **for the controller-based machines
(ND-100 / Sun / Mac)** — they have a legacy `AddController` + `StorageManager`
form to copy. **The NuGet-native machines have no legacy form to port from:**
Tiki-100, CP/M-Z80, and Dragon were authored *fresh* on the slot model
(`Tiki100Machine.cs:202`, `CpmZ80Machine.cs:98`, `Dragon32Machine.cs:544`,
`DragonDosCartridge.cs:125`). There is no `Emulated.HW` Tiki/CP/M/Dragon
controller to mirror. So "port verbatim" is undefined for them.

**Q1.** For Tiki-100 / CP/M-Z80 / Dragon, do you want me to:
  (a) hand-author equivalent `DeviceControllerBase`-style controllers + register
      them via `AddController` (consistent shape, but invented — not a port), or
  (b) leave them on a minimal compatibility shim until each gets a proper
      controller, or
  (c) something else?

I will not invent (a) without your say-so — flagging per your own rule.

The other earlier open items (BusKind, `--as=`, slot rename) are **moot** under
direction #1: legacy has no slots and no BusKind; media type and bus identity
come from the controller + device object. Tape demo (acceptance #4): legacy has
HDD/CDROM `SCSIFullDevice` subclasses only — no `SCSITapeDrive`. Confirm whether
a stub `SCSITapeDrive : SCSIFullDevice` (tape PDT, read not-implemented) is in
scope or `.tap` is rejected in v1. **(Q2)**

---

**STOP.** §1–§4 research complete and direction locked (#1, verbatim
StorageManager). Awaiting answers to §6 Q1 (and Q2) before starting the port.

---

## 7. FINALIZED DESIGN (all forks answered 2026-05-27)

The slot model is removed. Everything is the legacy
`AddController(controllerId, controller)` + `StorageManager` + `(controllerId, unit)`
model, ported verbatim. Both implementation forks resolved to the
maximum-alignment option:

- **Controller object:** port `DeviceControllerBase` + its callback delegates +
  the `IStorageCallbackReceiver` escape hatch **verbatim**. Each machine wires a
  thin machine-side controller adapter (exactly like legacy / NDBus). Chips stay
  pure (`feedback_chip_packages_stay_pure`).
- **I/O model:** `StorageManager` is the **backing store**. Controllers pull
  blocks on demand via `BlockRead/WriteCallback` (DMA-style), as ND-100 does.
  Existing NuGet 8-bit chips that held the image internally get re-pointed to read
  through `StorageManager`. Single source of truth for mount/size/RO/eject.

### 7.1 Controller taxonomy (how each machine maps)

| Shape | Examples | Units | Media type | Registered |
|---|---|---|---|---|
| **A. Fixed single-type controller** | Tiki `floppy0`/`hdd0`, Dragon `tape0`/serial, most 8-bit FDC/HDC | 0..N drives, all one type | per-controller (uniform) | machine ctor |
| **B. Heterogeneous bus** | SCSI (Sun/Mac), Commodore IEC | units = target/device IDs, polymorphic device objects | per-unit (device object) | ctor or config |
| **C. Expansion-added controller** | Dragon DOS cart (adds FDC), Apple Disk II, C64 REU | as A/B | as A/B | at cart insert; `RemoveController` at eject |

- Shape A = legacy `DeviceControllerBase`, uniform units.
- Shape B = legacy SCSI / `SCSIFullDevice`-subclass-per-target. **Commodore IEC is
  Shape B** — a 1541 at device #8 is block, a printer at #4 is character; future
  `Buses.IEC` package (`nuget_buses_namespace_family`).
- Shape C = legacy dynamic `AddController`/`RemoveController` at cart insert/eject.

### 7.2 Decisions that became moot under direction #1

- **No `AcceptedMediaTypes` set, no `BusKind`, no slot descriptor.** Media type is a
  property of the controller (Shape A: uniform) or device object (Shape B: per-unit),
  read live by `machine.controllers` — so it can never "lie" the way the slot
  category did.
- **Eject == `Unmount(controllerId, unit)`.** Floppy insert = `Mount`, eject =
  `Unmount`; the chip is notified via its callbacks / `IsMounted`.
- **Fixed machines default controllers on:** Tiki registers `floppy0` (2) **and**
  `hdd0` (2) in the ctor; Dragon registers cassette/serial + `cart0`.

### 7.3 Updated work order (supersedes §5.2)

1. ✅ **DONE (2026-05-27)** Port `MachineStorageManager` + `IStorageHandle` +
   `IStorageBackend` + `DeviceInfo` + `FileSystem`/`Memfs` handles+backends verbatim
   → `Machines.Base\src\Storage\`. Builds clean (event → named `StorageActivityHandler`
   delegate per house style; nullable annotations for NRT — behaviour unchanged).
2. ✅ **DONE (2026-05-27)** Port `DeviceControllerBase` (callback delegates) +
   `IStorageCallbackReceiver`; add `MachineStorageManager StorageManager` to
   `MachineBase`; extend `MachineBase.AddController` to wire callbacks by type-branch
   (legacy `MachineBase.cs:164-190`). 8 new tests in `StorageManagerTests.cs`
   (round-trip, write+activity, unmount, device-info, **heterogeneous units on one
   bus**, DeviceControllerBase wiring, IStorageCallbackReceiver wiring, FileSystem
   backend) — all green; 87/87 `Machines.Base` tests pass, no regression.
3. ⏳ Re-target `machine.mount`/`unmount`/`slots` (rename to `machine.controllers`)
   + CLI `--<ctrl>=N=path` + auto-mount onto `(controllerId, unit)`; add
   `machine.eject`. **Open design point — see §7.5.**
4. ⏳ Migrate Shape-B SCSI machines (Sun-3, Sun4m, Mac IIci): register the SCSI board
   via `AddController`, drop `RegisterSlot`; per-target `SCSIFullDevice` subclasses
   (already in `Devices.SCSI`). Apply the safe SCSI bug fixes (T-1/C-1/C-3/X-1/T-7/T-2)
   in `Devices.SCSI` here, guarded by the Sun-3 boot test.
5. ⏳ Migrate Shape-A machines (Tiki, CP/M-Z80, Dragon): hand-author thin
   `DeviceControllerBase` adapters over their FDC/HDC chips, register in ctor.
   Dragon DOS cart → Shape C (`AddController` on insert).
6. ⏳ TODO.md + `Nuget/MACHINES-STATUS.md` per touched machine package, same commit;
   `pwsh src\eng\scripts\sync-port-status.ps1`.
7. ⏳ `dotnet build` + `dotnet test` green; `dotnet format`; Sun-3 SunOS 4.1.1 still
   boots to multi-user login.

### 7.5 Open design point for step 3 — how the CLI shows a unit's media type

`StorageManager` (verbatim legacy) tracks per-unit **mount facts only** (path, size,
read-only) via `DeviceInfo` — it does **not** track a media *type*. In the legacy
model, type is intrinsic to the controller's device object (a tape controller's units
are tapes; a SCSI bus's units are whatever `SCSIFullDevice` subclass sits at each
target). So `machine.slots` "lying" is fixed not by adding a type field to the mount,
but by replacing the slot view (one fixed `MachineMediaType` painted on every unit,
empty or not) with a **controller+unit view** that prints only facts:
`controllerId · unit · mounted? · size · R/O · controller-chip-name`. The media kind
is conveyed by which controller hosts the unit. **No new "unit media type" interface
is invented** unless heterogeneous-bus per-unit type display is explicitly wanted
later — flagged rather than assumed.

### 7.4 SCSI device family — already complete in legacy, port verbatim

**Correction to §6 Q2:** legacy is NOT missing tape. The full family exists in
`Emulated.HW\Common\SCSI\`:
`SCSIFullDevice` (base), `SCSIConfigurableHDD`, `SCSIHDD`/`SCSIHDDImage`/`SCSIHDDMicropolis`,
`SCSICDROM`, `SCSIFloppy`, **`SCSITape` + `SCSITapeFile`**, plus
`SCSIDeviceFactory`, `SCSIDeviceConfig`, `SCSIEnums`, `SCSIDevicePresets`, `SCSIBus`.
`SCSITape.cs` is a port of MAME `nscsi/tape.cpp` (BSD-3, Mietek Bak — cited in the
file header) and `SCSICDROM.cs` of the MAME CD-ROM device; both already apply our
ArrayPool/zero-alloc discipline.

**Plan:** port these legacy SCSI files verbatim into the NuGet ecosystem (target:
`Buses.SCSI` per `nuget_buses_namespace_family`, or wherever the SCSI bus package
lands). No fresh MAME port required. Acceptance #4 (`.img`+`.iso`+`.tap`) is fully
satisfiable with the real devices, not stubs.

**MAME correctness cross-check** (separate verification deliverable): diff our
ported `SCSITape`/`SCSICDROM` SCSI-command behaviour (INQUIRY PDT, READ/WRITE,
MODE SENSE/SELECT, READ TOC, REWIND/SPACE, sense keys) against MAME
`nscsi/tape.cpp` / `nscsi/cd.cpp`. MAME sources not found locally at
`E:\Dev\Emulators\mame` — cross-check fetches the GitHub URLs cited in the legacy
headers. Owned by us; may be delegated to a background research agent that
produces a discrepancy report we then act on.
