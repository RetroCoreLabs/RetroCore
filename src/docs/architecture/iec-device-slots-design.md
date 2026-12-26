# IEC device slots — a standard, persistent way to populate the Commodore serial bus (v2)

**Status:** IMPLEMENTED (2026-07-02) — Option B + MachineBase-persistence shipped for C64 + C128: `IecDeviceFactory`/`IecBusManager`, the `machine.iec.list/attach/detach` CLI group, the Avalonia IEC-devices + printer windows, the machine-agnostic printer surface (`IPrinterMachine`/`IPrinterDevice`) with `machine.print.list/save/clear`, generic `MachineBase` persisted-state (Write/ReadPersistentState), and the unified `IStorageMountable.MountFile` attach/eject path. Device-number range is validated with a range-naming error (drives 8-11, printers 4-7). Still pending: Commodore LCD IEC bridge (§7 — VIA0 PB(3-5) → a new `IECBus`) and printer bit-image graphics.
**Scope:** C64, C128, Commodore LCD (every machine with a CBM IEC serial bus)
**Author:** design re-analysis, 2026-06-27
**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\iec-device-slots-design.md`

> v2 supersedes v1. v1 proposed a brand-new parallel device-mount system. The re-analysis
> showed **most of that machinery already exists** (`StorageSlotRegistry`, the
> `IExpansionCard`/`IExpansionHost` runtime-attach precedent, `RetroCoreConfigService`
> persistence, and a single unified `IStorageMountable.MountFile/Unmount` path). v2 therefore
> **reuses** those and adds only the three small pieces that are actually missing.

---

## 1. Requirements (from the decision)

1. **Option B** — choose an IEC *device kind* per bus address (1541 / 1571 / 1581 / genuine-ROM
   1571 / directory floppy / MPS-801·803 printer), via a factory + a `machine.iec` CLI group.
2. **Persistence in `MachineBase`** — a generic per-machine persisted-config surface on the base
   class, so the IEC device map (and any future machine setting) is saved/restored automatically.
   This makes the **declarative** behaviour (Option C: seed the bus from config / `--args`) fall
   out for free.
3. **One unified disk attach/eject path** for **both** CLI and the Avalonia UI: a freshly
   attached IEC drive must immediately be mountable through the **same** mechanism every other
   drive already uses — no second mounting API.

---

## 2. What already exists (verified) — and therefore must be reused, not duplicated

| Capability | Where | Reuse for IEC |
|---|---|---|
| Device classes: 1541/1571/1581 (`IECDiskDrive` + `DriveModel`), `Lle1571Drive`, `FolderDiskImage`, `IECPrinter` | `Devices.IEC` | the factory just *selects* among these |
| **Runtime** slot register/unregister | `MachineBase.Storage : StorageSlotRegistry` → `RegisterSlot(...)`, `UnregisterSlot(slotId)` (`StorageSlotRegistry.cs:50-115`) | attach a drive → register its slot here |
| **Runtime** controller add/remove | `MachineBase.AddController(id, ctrl)` / `RemoveController(id)` (`MachineBase.cs:1077`) | wire the drive's block I/O |
| Runtime-attach **precedent** | `IExpansionCard.Install(IExpansionHost)` registers slots + controllers, then UI re-queries (`Expansion/IExpansionCard.cs`, `IExpansionHost.cs`) | model an IEC device exactly like a hot-plugged card |
| **The** unified mount/eject path | `IStorageMountable.MountFile(slotId,unit,path,ro)` / `Unmount(slotId,unit)` — used verbatim by `StorageWindow.cs:259/349` **and** `MachineCommandModule.machine.mount/unmount` | IEC drives plug into this; nothing new for disk attach |
| Per-machine persistence | `RetroCoreConfigService` (Hosting): `ROOT/Machines/<FolderName>/config.json`, `MachineConfig{ Storage, Options, [JsonExtensionData] Extra }`, mounts auto-restore | persist the device map here |
| Folder id | `[Machine(FolderName="…")]` + `RetroCorePaths.GetMachineFolderName` | keys the config file |

### The three things that are genuinely MISSING
1. **A device-kind catalogue + factory** for IEC (choose 1541 vs lle1571 vs printer …).
2. **A generic persisted-state hook on `MachineBase`** (today the host owns config and the
   machine "never reads its own config"; the IEC map needs the machine to own its schema).
3. **A `StorageChanged` notification** — there is currently **no event** when the slot set or a
   mount changes; both UI and CLI only re-query on user action. Dynamic attach needs this so the
   open `StorageWindow` / CLI refreshes.

---

## 3. Architecture (v2)

### 3.1 Device catalogue + factory (Devices.IEC)
```csharp
// Neutral POCO so Abstractions/CLI can describe kinds without an IEC dependency.
public sealed class IecDeviceKindInfo            // (lives in Abstractions)
{
    public string KindId { get; }                // "1541","1571","1581","lle1571","dir","printer-mps803"
    public string DisplayName { get; }
    public IecDeviceCategory Category { get; }   // Drive | Printer
    public int MinAddress { get; }               // drives 8-11, printers 4-7
    public int MaxAddress { get; }
    public string[] FileExtensions { get; }      // drives: .d64/.d71/.d81/folder; printers: none
    public bool SupportsFolderMount { get; }
}

public static class IecDeviceFactory             // (Devices.IEC — knows the concrete classes)
{
    public static IReadOnlyList<IecDeviceKindInfo> Catalogue { get; }
    public static IECDevice Create(string kindId, int deviceNumber, IecDeviceOptions options);
}
```
`IecDeviceOptions` carries what a kind needs: the 1571 ROM bytes (for `lle1571`), the host folder
path (for `dir`), etc. `lle1571` also reports that it needs the C128 burst cross-wiring (handled
by the machine, §3.4).

### 3.2 The IEC bus manager (per Commodore machine; reuses Base services)
A small `IecBusManager` owned by each Commodore machine — **the IEC analogue of `IExpansionHost`**.
It does NOT live in `Machines.Base` (keeps IEC deps out of Base, like `DebugBuses` holding buses
as `object`). It holds the machine's `IECBus` and the address→device map and, on attach/detach,
drives the machine's *generic* Base services:

```csharp
public sealed class IecBusManager
{
    public IecBusManager(IECBus bus, StorageSlotRegistry storage, AddControllerFn addController,
                         RemoveControllerFn removeController, Action onChanged);

    public bool Attach(int deviceNumber, string kindId, IecDeviceOptions opts);
    public bool Detach(int deviceNumber);
    public IReadOnlyList<(int addr, string kindId)> Devices { get; }
}
```
On `Attach(8,"lle1571")`:
1. `IECBus.AddDevice(factory.Create(...))`.
2. If the kind is a **Drive** → `storage.RegisterSlot(descriptor, mount/unmount handlers)` so it
   appears in `GetStorageSlots()` and is mountable via the **existing** `IStorageMountable` path.
   (Drives share one logical `"drive"` slot; a unit = `deviceNumber-8`, label `"Device 8 (1571)"`.)
3. If the kind is a **Printer** → register with `CharacterDevices` / `DeviceActivity` (printers
   are **not** storage — this is exactly why v1's "force everything through a storage slot" was
   wrong).
4. `onChanged()` → fire `StorageChanged` (§3.3) and mark persistent state dirty (§3.5).
`Detach` reverses it (`RemoveDevice` + `UnregisterSlot`/character-device removal + `onChanged`).

### 3.3 The missing notification — `StorageChanged`
Add an optional capability so dynamic changes refresh the UI/CLI:
```csharp
public interface IStorageChangeNotifier            // (Abstractions)
{
    event StorageChangedHandler StorageChanged;     // named delegate, no EventArgs (house style)
}
public delegate void StorageChangedHandler();
```
- `MachineBase` implements it; `StorageSlotRegistry.RegisterSlot/UnregisterSlot` and the mount
  handlers raise it (so even today's static machines get auto-refresh after a mount).
- `StorageWindow` subscribes → calls `BuildRows()` instead of only refreshing on click.
- The CLI `machine.slots` already re-queries; an interactive overlay can subscribe too.
This is the **only** new cross-cutting primitive, and it improves the existing UI immediately.

### 3.4 C64 / C128 unify onto the registry (small refactor, zero behaviour change)
Today C64/C128 hand-roll `IStorageMountable.GetStorageSlots/MountFile/Unmount` over a fixed
`IECDiskDrive[4]`. Change them to **register their drive slot through `MachineBase.Storage`** and
route the four default drives through `IecBusManager` with the default map = four `1541`s. Net
effect: identical default behaviour, all 45 C128 tests stay green, but now the drive set is
dynamic and dynamic IEC attach reuses the same registry + `StorageChanged`. The **C128 `lle1571`
attach** path carries the proven burst wiring (CIA1.OnSdrWrite ↔ drive CIA, burst flags,
`Z80FirstBoot`) from the test harness — only active when that kind is attached.

### 3.5 Persistence on `MachineBase` (Option C for free)
Add a generic, host-bridged persisted-state hook to `MachineBase`:
```csharp
public abstract class MachineBase
{
    // Machine OWNS its schema; the host owns the file. Default no-ops.
    protected virtual void WritePersistentState(IMachineStateWriter w) { }
    protected virtual void ReadPersistentState(IMachineStateReader r)  { }
    public event MachineStateDirtyHandler? PersistentStateDirty;        // raise → host saves
    protected void MarkPersistentStateDirty();                          // helper
}
```
- The Commodore machines serialize their IEC map in `WritePersistentState` (e.g. `iec.8=lle1571`,
  `iec.9=dir`), and re-`Attach` it in `ReadPersistentState`.
- **Host bridge** (one place, `RetroCoreConfigService` consumer): after construction it hands the
  per-machine config blob to `ReadPersistentState`; on `PersistentStateDirty` (and on exit) it
  pulls `WritePersistentState` into `config.json`. The blob rides in the existing
  `MachineConfig.Extra` (`[JsonExtensionData]`) or a small typed `Iec` section — no new file, no
  new location.
- **Declarative (Option C) falls out**: `config.json` is hand-editable and seedable from `--args`
  (the existing `IConfigurableMachine.ConfigureFromArgs` still applies one-shot switches). Disk
  *images* keep persisting through the existing `MachineConfig.Storage` auto-restore — so device
  map + image mounts together = full bus restore on next launch.

### 3.6 Discovery interface for CLI/UI
```csharp
public interface IIecBusMachine                  // (Abstractions; primitives only)
{
    IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds { get; }
    IReadOnlyList<IecDeviceSlotInfo> IecDevices { get; }   // addr, kindId, displayName
    bool AttachIecDevice(int deviceNumber, string kindId);
    bool DetachIecDevice(int deviceNumber);
}
```
C64/C128 (and later CLCD) implement it by delegating to their `IecBusManager`.

---

## 4. CLI & UI surface

**Disk attach/eject — unchanged, the one way for every machine:**
`machine.mount <slot> <path> [unit]` · `machine.unmount <slot> [unit]` · `machine.slots`.
A dynamically attached 1571/dir drive shows up in `machine.slots` automatically (§3.2-3.3).

**Device population — new `machine.iec` group (only this is new):**
- `machine.iec list` — catalogue + current occupants (addr → kind).
- `machine.iec attach <dev#> <kind> [path|folder]` — place a kind on the bus (path seeds `dir`).
- `machine.iec detach <dev#>`.
- `machine.iec print <dev#> save <file>` — flush an MPS printer to text/PDF.

**Avalonia:** `StorageWindow` gains auto-refresh via `StorageChanged` (disk side needs nothing
else). Device population (attach kind) is a low-frequency, config-like action → surfaced in the
machine config/options panel (which already persists through `RetroCoreConfigService`), not the
hot disk dialog.

---

## 5. Delivery sequence

1. **Abstractions:** `IStorageChangeNotifier` + raise it from `StorageSlotRegistry`; wire
   `StorageWindow` auto-refresh. (Self-contained, immediately useful.)
2. **MachineBase:** `WritePersistentState`/`ReadPersistentState` + `PersistentStateDirty`; host
   bridge in the `RetroCoreConfigService` consumer.
3. **Devices.IEC:** `IecDeviceKindInfo` (Abstractions) + `IecDeviceFactory` (catalogue: 1541,
   1571, 1581, lle1571, dir, printer-mps803).
4. **C64 + C128:** `IecBusManager`; migrate their drive slot onto `MachineBase.Storage`; implement
   `IIecBusMachine`; default map = four 1541s (no regression). C128 `lle1571` attach carries the
   burst + `Z80FirstBoot` wiring.
5. **CLI:** `machine.iec` group.
6. **`start-c128cpm.bat`:** `machine.create c128` → `machine.iec attach 8 lle1571` →
   `machine.mount drive <cpm.d64>` → `machine.run`.
7. **Commodore LCD** (separate task): bridge VIA0 PB(3-5) ↔ a new `IECBus`, give it an
   `IecBusManager`; the same catalogue/CLI/persistence then apply.

**Ships now, independent of all the above:** `start-128.bat` (already created — plain C128 boot,
four HLE drives, live `machine.mount drive`).

---

## 6. Why this satisfies the three requirements

- **B**: factory + `machine.iec` choose the device kind per address.
- **Persistence in MachineBase → declarative for free**: the generic
  `Write/ReadPersistentState` hook means the IEC map (and any machine setting) round-trips through
  `config.json`, which is also hand-editable / `--args`-seedable (Option C).
- **One disk attach/eject path, CLI + UI**: attached IEC drives register into the **existing**
  `StorageSlotRegistry`, so `IStorageMountable.MountFile/Unmount` (the single path the CLI and
  `StorageWindow` already share) handles them with no new mounting API — only a `StorageChanged`
  event is added so the views refresh.

## 7. Open questions / risks
- **C64/C128 slot migration** must be behaviour-preserving (45 C128 tests + C64 tests are the
  guard). Default map = today's four 1541s.
- **CLCD IEC** needs the VIA0 PB DATA-in read path confirmed before promising external IEC.
- **`lle1571` + non-C128 hosts:** the burst path is C128-specific; on a C64 the genuine 1571
  would run standard (non-burst) serial — confirm that's in scope or restrict the kind per machine.
- **Persisted-state blob shape:** `MachineConfig.Extra` (zero schema churn) vs. a typed `Iec`
  section (discoverable) — lean to a typed section for the IEC map, `Extra` for anything ad-hoc.
