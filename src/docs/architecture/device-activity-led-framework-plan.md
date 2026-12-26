# Design + implementation guide — Manager-centric device-activity LED framework

**Status:** STAGE 1 IMPLEMENTED + tested (framework + Apple II motor lamp + grouped UI). Stage 2
(serial/HDLC chip consumers + C64/C128 HLE) pending. Supersedes the storage-only LED wiring and the
C64/C128 pulse plan (they become consumers of this).
**Core idea (per user):** the **device managers are the activity source**. The machine has a central
**block-device manager** (`MachineStorageManager`) and will gain a central **character-device
manager** (`MachineCharacterDeviceManager`, NEW) for serial / HDLC ports. The LED logic is **hooked
into the managers**, not scattered across chips. One `DeviceActivityHub` aggregates both managers'
activity and the host renders LEDs grouped by kind with `|` separators.

---

## 1. Verified state of the code

- **Block manager exists:** `MachineStorageManager`
  (`src\Core\RetroCore.Machines.Base\src\Storage\MachineStorageManager.cs`) routes block
  I/O and already raises `BlockActivity(controllerId, unit, isWrite)` from `ReadBlock`/`ReadBlockInto`/
  `WriteBlock`. Its `ReadByte`/`WriteByte` are **position-addressed character-storage** (tape-like),
  **not** a serial abstraction.
- **No character-device manager exists** (verified — no `*CharacterDeviceManager`/`*SerialManager`
  class anywhere).
- **Serial chips are unmanaged:** `MC6850ACIA` exposes `event AciaTransmitHandler OnTransmitData`,
  `Generic68000Serial` exposes `OnTransmit`, `Z8530SCC`/`CiaSerial` similar — each wired ad-hoc by its
  machine to a host transport. No central owner, no ids, no activity aggregation.
- **Some devices bypass the block manager:** the Apple II Disk II card serves GCR nibbles directly
  (`DiskIICard.Access`, motor soft-switches at `:153-154`), and the C64 HLE drive serves whole files
  via the KERNAL trap — neither calls `MachineStorageManager`, so neither raises `BlockActivity`.

---

## 2. Architecture

```
 Devices/chips ──report──>  MANAGERS (central, in Machines.Base)  ──events──>  DeviceActivityHub  ──snapshot──> UI LED bar
                            ┌─────────────────────────────┐
   WD/SCSI ctrl ─ReadBlock─>│ MachineStorageManager       │ BlockActivity (pulse)
   Apple II motor ─────────>│   + drive-active (level)     │ DriveActiveChanged (level)   ┐
   C64 HLE serve ──────────>│   + ReportActivity (pulse)   │                              │
                            └─────────────────────────────┘                              ├─> hub holds one entry
                            ┌─────────────────────────────┐                              │   per registered LED:
   MC6850/Z8530/HDLC ──────>│ MachineCharacterDeviceManager│ CharacterActivity (pulse)    │   {id,label,category,
   tx/rx byte              │   (NEW): RegisterPort,        │                              ┘   group,mode,level,active}
                            │   ReportTransmit/ReportReceive│
                            └─────────────────────────────┘
```

- **No polling:** devices/managers **push** activity via events; the hub updates on the event. The UI
  only reads the already-aggregated **snapshot** on its existing status timer (rendering, not device
  polling) and fades Pulse LEDs. Level LEDs (motor-on) are held by events, never faded while active.
- **Reusable:** any future device lights an LED by calling its manager — zero UI/host changes.

---

## 3. The hub — `DeviceActivityHub` (Machines.Base, owned by `MachineBase`)

Holds one **registered entry** per indicator (metadata + live level). Generalises today's
`Hosting\StorageActivityHub`.

**New file:** `src\Core\RetroCore.Machines.Base\src\Activity\DeviceActivityHub.cs`

Public surface:
```csharp
public enum DeviceActivityCategory { HardDisk, Floppy, Tape, SerialTransmit, SerialReceive, Network, Other }
public enum DeviceActivityMode { Level, Pulse }   // Level = held (motor); Pulse = momentary (block/byte)

public readonly struct DeviceActivitySample      // copied out for the UI, no alloc on reuse
{
    public string Id { get; }          // "floppy:0", "serial0:tx"
    public string Label { get; }       // "Drive 1", "COM1 TX"
    public string Group { get; }       // section key for |-grouping: "floppy", "serial0"
    public DeviceActivityCategory Category { get; }
    public DeviceActivityMode Mode { get; }
    public float Level { get; }         // 0..1 (1 while a Level lamp is active)
    public bool IsActive { get; }       // Level lamps: current on/off
}

public sealed class DeviceActivityHub
{
    public void Register(string id, string label, string group, DeviceActivityCategory category, DeviceActivityMode mode);
    public void Clear();                                 // on machine detach
    public void Pulse(string id);                        // momentary blink (block/byte) — coalesced, NOT per cycle
    public void SetActive(string id, bool on);           // level lamp (motor on/off)
    public void Decay(float factor = 0.78f);             // UI timer; pins Level-active LEDs at 1.0
    public void Snapshot(System.Collections.Generic.List<DeviceActivitySample> dest);
}
```
`Pulse`/`SetActive` ignore unknown ids (a manager may report before the entry is registered — log,
don't throw). Single coarse lock like the existing hub.

On `MachineBase` (beside `StorageManager`):
```csharp
public DeviceActivityHub DeviceActivity { get; } = new DeviceActivityHub();
public MachineCharacterDeviceManager CharacterDevices { get; } = new MachineCharacterDeviceManager();
```

---

## 4. Hook the BLOCK manager into the hub

**File:** `MachineStorageManager.cs` — add, alongside `BlockActivity`:
```csharp
/// <summary>Report a block access that did NOT flow through ReadBlock/WriteBlock (HLE drives that
/// serve whole files / nibbles, e.g. C64 KERNAL trap). Coalesce — one per served file/block.</summary>
public void ReportActivity(string controllerId, int deviceNum, bool isWrite) =>
    BlockActivity?.Invoke(controllerId, deviceNum, isWrite);

/// <summary>Fires when a drive's motor/busy LEVEL changes (a motor-on "in use" lamp). Used by nibble/
/// motor devices like the Apple II Disk II, where the lamp is held on while the motor spins.</summary>
public delegate void DriveActiveHandler(string controllerId, int deviceNum, bool active);
public event DriveActiveHandler? DriveActiveChanged;
public void SetDriveActive(string controllerId, int deviceNum, bool active) =>
    DriveActiveChanged?.Invoke(controllerId, deviceNum, active);
```

`MachineBase` wires these into the hub (ctor): subscribe `BlockActivity` → `DeviceActivity.Pulse(id)`,
`DriveActiveChanged` → `DeviceActivity.SetActive(id, active)`. The `id` is the slot id + unit (see §6
registration). `BlockActivity` for a controller whose id ≠ a declared slot id is matched by the same
exact-then-digit-stripped rule used in the LED bar today (`floppy0` → `floppy`).

---

## 5. NEW — `MachineCharacterDeviceManager` (serial / HDLC)

Central registry + activity source for **stream** (character) ports, mirroring how the storage
manager centralises block devices. **Scope of this PR: registration + activity reporting** (so the
LEDs work and ports have stable ids); full host-transport byte routing is a later extension the
manager can grow into (it deliberately does not own baud/flow-control yet).

**New file:** `src\Core\RetroCore.Machines.Base\src\Character\MachineCharacterDeviceManager.cs`
```csharp
/// <summary>Central manager for character/stream devices (serial + HDLC ports), parallel to
/// MachineStorageManager for block devices. Ports register here for a stable id + label, and report
/// TX/RX activity through it so the host drive/port LEDs light. (Byte-transport routing is a future
/// extension; today this owns identity + activity.)</summary>
public sealed class MachineCharacterDeviceManager
{
    /// <param name="portId">Stable port id, e.g. "serial0", "hdlc1".</param>
    /// <param name="label">UI label base, e.g. "COM1".</param>
    public void RegisterPort(string portId, string label);
    public System.Collections.Generic.IReadOnlyList<CharacterPortInfo> Ports { get; }

    /// <summary>Fires on each transmitted/received byte (coalesce — one per byte/burst, not per cycle).</summary>
    public delegate void CharacterActivityHandler(string portId, bool isTransmit);
    public event CharacterActivityHandler? CharacterActivity;
    public void ReportTransmit(string portId) => CharacterActivity?.Invoke(portId, true);
    public void ReportReceive(string portId)  => CharacterActivity?.Invoke(portId, false);
}
public readonly struct CharacterPortInfo { public string PortId {get;} public string Label {get;} }
```

`MachineBase` (ctor) subscribes `CharacterActivity` → `DeviceActivity.Pulse(portId + (isTransmit ? ":tx" : ":rx"))`.

**Stage 2** wires the serial chips: a machine registers each port and forwards the chip's TX/RX. E.g.
the chip's existing `OnTransmitData` → `CharacterDevices.ReportTransmit("serial0")`; the RX entry path
→ `ReportReceive`. A **two-port** machine (Tiki-100) registers `serial0` and `serial1`; the hub then
holds four LEDs `serial0:tx/rx`, `serial1:tx/rx`, grouped per port (§7).

---

## 6. Registration (who creates hub entries, and when)

`MachineBase.InitializeActivity()` — called by the engine at `AttachMachine` (machine fully built,
`GetStorageSlots()` ready; this is already when the UI enumerates slots, so it is safe and not an
assumption):

1. **Storage:** if the machine is `IStorageMountable`, for each `StorageSlotDescriptor` (skip
   `Cartridges`) and each unit `0..MaxUnits-1`, `DeviceActivity.Register(id=slotId+":"+unit,
   label=descriptor.LabelForUnit(unit), group=slotId, category=Map(MediaCategory), mode=Pulse)`.
   (A motor device upgrades its own entry to Level by being the one that calls `SetDriveActive`; the
   entry's `mode` only affects fade behaviour, so registering Pulse and driving SetActive is fine —
   or expose the mode per slot later. Keep Pulse default; Apple II uses SetActive which pins level.)
2. **Character:** for each `CharacterDevices.Ports` port, register two entries `portId:tx`
   (SerialTransmit) and `portId:rx` (SerialReceive), `group=portId`, `mode=Pulse`.

`Map(MachineMediaType)`: Disks→Floppy, HardDisks→HardDisk, OpticalDisks→HardDisk, Tapes→Tape,
others→Other. (Verified enum: Disks, Cartridges, Tapes, HardDisks, OpticalDisks.)

Detach: `DeviceActivity.Clear()`.

---

## 7. UI — grouped LED bar with 2px separators
**File:** rewrite `src\Apps\RetroCore.Desktop\Controls\DiskActivityLedBar.cs` → consume the hub
snapshot (rename to `DeviceActivityLedBar`; update `MainWindow` field + wiring).

- **Source:** `engine.CurrentMachine.DeviceActivity` snapshot. Storage mounted/empty label cue +
  tooltip still come from `IStorageMountable.IsMounted`/`GetMountInfo`, matched by parsing the entry id
  `slotId:unit` (only for storage categories).
- **Grouping:** bucket entries by `Group`, ordered by the category of the group's first entry in fixed
  order **HardDisk → Floppy → Tape → Serial → Network → Other**; within a group keep registration order
  (TX before RX). Draw a **2px** dim vertical divider **between non-empty groups only**.
  ```
  🖴 HDD0 | 💾 8 💾 9 💾 10 💾 11 | 📼 Tape | ▲COM1 ▼COM1 | ▲COM2 ▼COM2
   hdd       floppy controller       tape      serial port 0   serial port 1
  ```
- **Lit:** Level lamp lit while `IsActive`; Pulse lamp flashes then fades; idle = dark; empty storage
  bay = dim label (existing Option-B behaviour).
- **Colours:** storage active = **green**; serial **TX = amber, RX = green**.

---

## 8. Staging
**Stage 1 (this PR):** hub + block-manager hooks (`ReportActivity`, `SetDriveActive`/`DriveActiveChanged`)
+ the empty `MachineCharacterDeviceManager` (registration + activity API, no chip consumers yet) +
`MachineBase.InitializeActivity`/wiring + engine surfacing `DeviceActivity` + grouped UI bar +
**Apple II Disk II motor lamp** (the reported bug). The block-I/O machines (Dragon/Sun/Mac-SCSI) keep
lighting via the `BlockActivity` bridge, now eager (all declared bays shown).
**Stage 2:** wire serial chip consumers (MC6850, Z8530, CIA, HDLC) to `CharacterDevices.Report*`,
starting with a two-port machine (Tiki-100) to prove per-port grouping; C64/C128 HLE drives call
`StorageManager.ReportActivity`.

## 9. Definition of done (Stage 1)
- [ ] `DeviceActivityHub` + `DeviceActivitySample` + enums (Machines.Base).
- [ ] `MachineStorageManager`: `ReportActivity`, `DriveActiveHandler`/`DriveActiveChanged`/`SetDriveActive`.
- [ ] `MachineCharacterDeviceManager` (registration + `CharacterActivity` + `ReportTransmit/Receive`).
- [ ] `MachineBase`: `DeviceActivity`, `CharacterDevices`, `InitializeActivity()`, manager→hub wiring.
- [ ] Hosting: `EmulationEngine.DeviceActivity` surfaces the machine hub; calls `InitializeActivity()` at attach; old `StorageActivityHub` left in place but unused (do NOT delete — flag for later cleanup).
- [ ] AppleII `DiskIICard`: `SetActive` via `StorageManager.SetDriveActive("disk",0,_motorOn)` in `Access` cases 8/9 + `Reset`/`Eject`; (the card already has `StorageManager`? if not, pass the machine's manager in).
- [ ] UI `DeviceActivityLedBar`: grouped, 2px separators, colours, storage label/tooltip; `MainWindow` wired.
- [ ] Tests: hub pulse/level/decay (+ "Level lamp not faded while active"); Apple II motor → hub entry active; storage `BlockActivity` → pulse.
- [ ] `Machines.*` changed ⇒ run `pwsh src\eng\scripts\sync-port-status.ps1`.

## 10. One open decision
**Character-device manager scope for Stage 1:** build it as the **registration + activity layer only**
(recommended — gets LEDs + stable port ids now, defers the big serial-transport/baud/flow-control
design), or build it as a **full byte-routing manager** like the storage manager (large; owns host
transport). Recommend the former; confirm before Stage 2 chip wiring.
