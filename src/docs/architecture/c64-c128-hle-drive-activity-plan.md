# Implementation guide — C64 / C128 HLE-drive activity LEDs

**Status:** READY TO BUILD (plan only; no code written yet)
**Audience:** the agent implementing the live disk-activity pulse for the Commodore machines.
**Prereq context:** the status-bar disk-LED bar already exists and works
(`src\Apps\RetroCore.Desktop\Controls\DiskActivityLedBar.cs`). It draws a **fixed row** of
one LED per declared bay, each **dark when idle** and **lit green(read)/amber(write) only on
activity**, with the bay **label** dimmed when empty. The pulse is fed by
`StorageActivityHub` ← `MachineStorageManager.BlockActivity`. This guide adds the missing pulse for
the C64/C128, whose drives never raise that event.

---

## 1. Why the LEDs don't pulse today (verified in code)

`StorageActivityHub` (`src\Hosting\RetroCore.Hosting\src\StorageActivityHub.cs`) subscribes
**only** to `MachineStorageManager.BlockActivity(controllerId, deviceNum, isWrite)`, which is raised
from the manager's `ReadBlock` / `ReadBlockInto` / `WriteBlock`
(`src\Core\RetroCore.Machines.Base\src\Storage\MachineStorageManager.cs`).

The C64 disk path **never calls the manager**:

- `C64Machine` owns `IECDiskDrive[] _drives` (HLE drives) — built at
  `src\Machines\Commodore\RetroCore.Machines.C64\src\C64Machine.cs:378-381`
  (`DriveSlotId = "drive"`, `FirstDriveDevice = 8`, `DriveCount = 4`).
- Loads are served two ways, **both bypassing `MachineStorageManager`**:
  1. **KERNAL `$FFD5` LOAD trap** — `KernalLoadTrap()` at `C64Machine.cs:910`, which calls
     `drive.GetDirectoryProgram()` (`:954`) or `drive.GetFile(name)` (`:958`) and DMAs the bytes in.
     This is the normal fast path used in the UI.
  2. **Real IEC handshake** — `IECDiskDrive.OnTalkByte` → `Read(channel)`
     (`src\Devices\RetroCore.Devices.IEC\src\IECDiskDrive.cs:271,135`), byte-at-a-time.
- `IStorageMountable.Mount*/IsMounted/GetMountInfo` are implemented directly against `_drives`,
  not the manager.

`IECDiskDrive` exposes **no activity signal at all** today (verified: it has `Open`, `Read`,
`GetFile`, `GetDirectoryProgram`, `Mount`, `HasDisk`, `Close` — no event/delegate).

The C128 reuses the **same** `IECDiskDrive` class, so it has the identical gap. (The
`Machines.C128` package has no drive wiring in `src\` yet — when it lands it must do the same
forwarding step 4 below.)

---

## 2. Design constraints (must follow)

1. **Reuse the existing pipe.** Light the *same* `StorageActivityHub` the LED bar already consumes.
   Do **not** add a second activity feed, a second hub, or any UI-side change. The LED bar and
   status bar stay untouched.
2. **One hook on the shared drive class** covers C64 + C128 + VIC-20 + any future LLE 1541/1571,
   since they all are / will be `IECDiskDrive` (or its `IecSerialDevice` base) on the IEC bus.
3. **Controller id must equal the declared `SlotId`.** Forward activity with `DriveSlotId`
   (`"drive"`) so the LED matcher hits the declared bay *exactly* (no digit-stripping fallback).
   The unit number is `device - FirstDriveDevice` (IEC address 8 → unit 0).
4. **Coalesce — never per byte.** `Read` is byte-at-a-time. Pulse **once per file open/serve**
   (and once per write when SAVE exists), not per byte. The hub just re-sets level 1.0 each pulse,
   so per-byte would be wasteful churn.
5. **Project conventions:** named delegate (NOT `event Action`, NOT `EventArgs`); no LINQ; no
   `foreach` on hot paths; keep all comments; follow the standard C# member order; never mention
   AI in commits. `Machines.*` change ⇒ run `pwsh src\eng\scripts\sync-port-status.ps1` before
   reporting done (see §7).

---

## 3. Step 1 — Add a pass-through on `MachineStorageManager`

This is the single sink that turns any off-manager activity into the existing `BlockActivity`
event the hub already listens to. Reuses the existing delegate type and event verbatim.

**File:** `src\Core\RetroCore.Machines.Base\src\Storage\MachineStorageManager.cs`
(the `BlockActivity` event is already declared near the top, ~line 70).

Add this public method (place it with the other public methods, e.g. just after `WriteBlock`):

```csharp
/// <summary>
/// Report a storage access that did NOT flow through this manager's own block I/O — e.g. an HLE
/// drive (C64/C128 IECDiskDrive) that serves whole CBM files via a KERNAL trap or the IEC
/// handshake instead of calling <see cref="ReadBlock"/>/<see cref="WriteBlock"/>. Raises the same
/// <see cref="BlockActivity"/> event so the host's drive LEDs pulse identically to manager-served
/// I/O. Coalesce calls to one per served file / block — do NOT call this per byte.
/// </summary>
/// <param name="controllerId">Controller / slot identifier (use the machine's declared SlotId).</param>
/// <param name="deviceNum">Device (unit) number within the controller (0-based).</param>
/// <param name="isWrite">True for a write access, false for a read.</param>
public void ReportActivity(string controllerId, int deviceNum, bool isWrite)
{
    BlockActivity?.Invoke(controllerId, deviceNum, isWrite);
}
```

No other change here. `StorageActivityHub` already subscribes to `BlockActivity`, so anything that
calls `ReportActivity` lights the LEDs with zero UI work.

---

## 4. Step 2 — Add an activity delegate to the shared drive

Give `IECDiskDrive` a named activity signal it raises at each serve point. This is the one hook that
serves every Commodore machine.

**File:** `src\Devices\RetroCore.Devices.IEC\src\IECDiskDrive.cs`

### 4a. Declare the delegate + event (member order: delegates, then events, before ctor)

```csharp
/// <summary>
/// Raised when the drive serves data for a unit — once per file/directory read (and per write
/// when writes are supported), NOT per byte. The machine forwards this to its storage hub so the
/// host drive LED pulses. <paramref name="deviceNumber"/> is the IEC address (8-11);
/// <paramref name="isWrite"/> is false for the read-serve paths that exist today.
/// </summary>
/// <param name="deviceNumber">The drive's IEC bus address (see <see cref="IecSerialDevice.DeviceNumber"/>).</param>
/// <param name="isWrite">True for a write access; false for a read.</param>
public delegate void DriveActivityHandler(int deviceNumber, bool isWrite);

/// <summary>Fires on each coalesced read/write serve. See <see cref="DriveActivityHandler"/>.</summary>
public event DriveActivityHandler? DriveActivity;
```

### 4b. Raise it at the (coalesced) serve points

There are exactly two read-serve entry points; raise once in each. Add a small private helper and
call it:

```csharp
/// <summary>Coalesced activity pulse — one per served file/listing, never per byte.</summary>
/// <param name="isWrite">True for a write serve; false for a read serve.</param>
private void RaiseActivity(bool isWrite) => DriveActivity?.Invoke(DeviceNumber, isWrite);
```

- In **`GetDirectoryProgram()`** (`:96`) — raise a read pulse when a disk is present:
  ```csharp
  public byte[] GetDirectoryProgram()
  {
      if (_image is null) return System.Array.Empty<byte>();
      RaiseActivity(isWrite: false);          // directory listing served
      return CbmDirectory.Build(_image);
  }
  ```
- In **`GetFile(string name)`** (`:104`) — raise a read pulse when a file is actually found:
  ```csharp
  public byte[]? GetFile(string name)
  {
      byte[]? data = _image?.ReadFile(name);
      if (data != null) RaiseActivity(isWrite: false);
      return data;
  }
  ```

Both the KERNAL trap (it calls `GetDirectoryProgram`/`GetFile` directly) **and** the real-IEC path
(its `Open` at `:115` calls the same code via `GetDirectoryProgram`/`_image.ReadFile`) flow through
these two methods, so a single pulse per serve covers both transports. Do **not** add a pulse inside
`Read(channel)` (`:135`) — that is the per-byte path.

> Note: `Open()` currently calls `_image?.ReadFile(name)` directly for non-`$` names rather than
> `GetFile`. Either route it through `GetFile` (preferred — one serve point) or add a `RaiseActivity`
> there too. Routing through `GetFile` keeps a single pulse site.

---

## 5. Step 3 — Forward drive activity to the hub in each machine

Subscribe each drive's `DriveActivity` and forward to the manager pass-through using the **declared
slot id** and the **unit index**.

**File:** `src\Machines\Commodore\RetroCore.Machines.C64\src\C64Machine.cs`
**Where:** the drive-construction loop at `:378-381`.

```csharp
_drives = new IECDiskDrive[DriveCount];
for (int i = 0; i < DriveCount; i++)
{
    _drives[i] = new IECDiskDrive(FirstDriveDevice + i);

    // Forward HLE-drive serves to the storage hub so the host drive LED pulses. The HLE drive
    // bypasses MachineStorageManager block I/O (KERNAL $FFD5 trap / IEC handshake), so without
    // this the LED would never light. Map the IEC address back to the 0-based unit and use the
    // declared DriveSlotId so the LED matches the declared bay exactly.
    _drives[i].DriveActivity += (deviceNumber, isWrite) =>
        StorageManager.ReportActivity(DriveSlotId, deviceNumber - FirstDriveDevice, isWrite);
}
```

`StorageManager` is the always-present `MachineBase.StorageManager`
(`src\Core\RetroCore.Machines.Base\src\MachineBase.cs:127`).

> Lambda vs. method: a captured lambda is fine here (cold path, runs at boot once per drive). If you
> prefer to honour "no lambdas" strictly, add a private method `OnDriveActivity(int, bool)` and
> subscribe that — but it needs the `FirstDriveDevice`/`DriveSlotId` constants, which are on the
> class, so the method form is clean too.

**C128:** when `Machines.C128` gains its drive wiring, do the identical subscription against its own
`IECDiskDrive` instances and its declared drive slot id. No further framework change is needed.

---

## 6. Tests to add

1. **`Devices.IEC` unit test** — mount a tiny in-memory `IDiskImage`, subscribe `DriveActivity`,
   call `GetFile`/`GetDirectoryProgram`, assert the handler fired exactly once per serve with the
   right `deviceNumber` and `isWrite == false`; assert it does **not** fire when the file is missing
   or no disk is mounted. (Test project: the existing `Devices.IEC` tests, e.g.
   `src\Devices\RetroCore.Devices.IEC\tests\`.)
2. **`Machines.C64` integration test** — boot C64, mount a `.d64` on unit 0, drive a `LOAD"$",8`
   (or call the trap path), and assert `StorageManager.BlockActivity` fired with
   `controllerId == "drive"`, `deviceNum == 0`, `isWrite == false`. Reuse the existing C64 test
   harness (`src\Machines\Commodore\RetroCore.Machines.C64\tests\`).
3. **No-LINQ / build**: `dotnet build` the three touched packages + `dotnet test` them.

---

## 7. Definition of done

- [ ] `MachineStorageManager.ReportActivity` added (+ XML docs).
- [ ] `IECDiskDrive.DriveActivityHandler` + `DriveActivity` + coalesced raises at the two serve
      points; **no per-byte pulse**.
- [ ] `C64Machine` forwards `DriveActivity` → `ReportActivity(DriveSlotId, unit, isWrite)`.
- [ ] C128 forwarding added (or a TODO noted in the C128 package if its drives don't exist yet).
- [ ] Tests in §6 green.
- [ ] Manual check: boot C64, mount a `.d64`, `LOAD"$",8` or `LOAD"name",8` → the Device-8 LED
      flashes **green** during the load and returns to dark; the bay label is bright while mounted.
- [ ] **Because `Machines.*` changed**, run `pwsh src\eng\scripts\sync-port-status.ps1` (check mode);
      reconcile `PORT-STATUS.md` if it reports drift.

## 8. Out of scope / notes

- **SAVE / writes:** the C64 HLE path has no writable backend yet (tracked in
  `DOCS\Architecture\c64-loading-cartridge-iec-plan.md`). The `isWrite: true` pulse lands when SAVE
  does; the read pulse works immediately. Wire the delegate now so it's ready.
- **LLE drives:** a future real 1541/1571 (its own 6502 + ROM on the same bus) can raise the same
  `DriveActivity`, so the LEDs keep working with no host/UI change.
- **Why not route the HLE drive through `MachineStorageManager`?** Rejected: the drive serves whole
  CBM files / directory programs, not raw LBA blocks — re-plumbing it to `ReadBlock` is large, risky,
  and buys nothing for the LED goal.
```
