# Metadata Attribute Rename — 2026-04-17

Full path: `E:\Dev\Repos\Ronny\RetroCore\DOCS\MetadataAttributeRename.md`

All NuGet metadata attributes moved to `RetroCore.Abstractions` and renamed to a consistent **noun-based** standard. This document is the authoritative migration mapping — anyone porting a chip/machine/tool from the legacy `Emulated.HW` layout should consult this for correct attribute names.

## Why

1. **Consistency** — old naming mixed `…Config` (chip) with `…Description` (machine). Both served the same role (static class-level metadata). Unified under noun-based names that describe *what the class is*.
2. **Decoupling** — attributes belong to `Abstractions` so host UIs, launchers, and tools reflect over them without linking `Machines.Base` / `Chips.Base` / the heavy runtime stack.
3. **.NET BCL convention** — framework attributes are nouns: `[Serializable]`, `[Obsolete]`, `[Flags]`, `[AttributeUsage]`. Not `[SerializableInfo]` / `[ObsoleteDescription]`.
4. **Redundancy removal** — `[MachineMediaDirectory]` on a machine class said "machine" twice. Drop the prefix.

## Attribute rename mapping

| Old name (pre-2026-04-17)             | New name                 | New namespace                                              |
|---------------------------------------|--------------------------|------------------------------------------------------------|
| `ChipConfigAttribute`                 | `ChipAttribute`          | `RetroCore.Abstractions.Chips`              |
| `MachineDescriptionAttribute`         | `MachineAttribute`       | `RetroCore.Abstractions.Machines`           |
| `MachineMediaDirectoryAttribute`      | `MediaDirectoryAttribute`| `RetroCore.Abstractions.Machines`           |
| `MachineCartridgeSupportAttribute`    | `CartridgeSupportAttribute` | `RetroCore.Abstractions.Machines`        |

Supporting types moved to `Abstractions.Machines` with their original names kept (already descriptive):

| Type                               | Kept name                 | Namespace                                          |
|------------------------------------|---------------------------|----------------------------------------------------|
| `MachineMediaType` enum            | `MachineMediaType`        | `RetroCore.Abstractions.Machines`   |
| `MouseType` enum                   | `MouseType`               | `RetroCore.Abstractions.Machines`   |
| `MachineMediaInfo`                 | `MachineMediaInfo`        | `RetroCore.Abstractions.Machines`   |
| `MachineMediaScriptVariableNames`  | `MachineMediaScriptVariableNames` | `RetroCore.Abstractions.Machines` |

`MachineAttribute` covers every property the legacy `MachineDescriptionAttribute` had — including `Frequency` (display refresh in Hz) and `Mouse` (`MouseType`) — plus catalogue extensions (`Id`, `DisplayName`, `Family`, `Vendor`, `Tags`, `IconResource`, `DefaultStartupScript`, `RequiredFiles`). Numeric values of `MachineMediaType` and `MouseType` are pinned by `EnumStabilityTests` so persisted state stays valid across the boundary.

Reflection helpers on `IChip` / `MachineBase`:

| Old method                         | New method               | Returns                                            |
|------------------------------------|--------------------------|----------------------------------------------------|
| `IChip.GetChipConfig()`            | `IChip.GetChipMetadata()`| `ChipAttribute?`                                   |
| `MachineBase.GetDescription()`     | `MachineBase.GetDescription()` (unchanged) | `MachineAttribute?`                    |
| — (new)                            | `MachineBase.GetMediaDirectories()` | `IReadOnlyList<MachineMediaInfo>`       |
| — (new)                            | `MachineBase.GetCartridgeSupport()` | `CartridgeSupportAttribute?`            |

## Before-and-after examples

### Chip class

**Before:**
```csharp
using RetroCore.Abstractions.Chips;

[ChipConfigAttribute(
    Name = "AY-3-8910",
    Manufacturer = "General Instrument",
    PartNumber = "AY-3-8910",
    Year = 1978,
    Frequency = 2_000_000)]
public class AY38910 : ChipBase, ISoundChip, IIODevice { … }
```

**After:**
```csharp
using RetroCore.Abstractions.Chips;

[Chip(
    Name = "AY-3-8910",
    Manufacturer = "General Instrument",
    PartNumber = "AY-3-8910",
    Year = 1978,
    Frequency = 2_000_000)]
public class AY38910 : ChipBase, ISoundChip, IIODevice { … }
```

### Machine class

**Before:**
```csharp
using RetroCore.Machines.Base;

[MachineDescription(
    FolderName = "Tiki100",
    WindowTitle = "TIKI 100 Emulator",
    ScreenWidth = 1024, ScreenHeight = 256,
    XFactor = 1, YFactor = 2)]
[MachineMediaDirectory(MachineMediaType.Disks,     "Disks",     "Floppy images")]
[MachineMediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard-disk images")]
public sealed class Tiki100Machine : MachineBase { … }
```

**After:**
```csharp
using RetroCore.Abstractions.Machines;   // new attributes + MachineMediaType
using RetroCore.Machines.Base;           // MachineBase still lives here

[Machine(
    FolderName = "Tiki100",
    WindowTitle = "TIKI 100 Emulator",
    ScreenWidth = 1024, ScreenHeight = 256,
    XFactor = 1, YFactor = 2)]
[MediaDirectory(MachineMediaType.Disks,     "Disks",     "Floppy images")]
[MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard-disk images")]
public sealed class Tiki100Machine : MachineBase { … }
```

### Cartridge-support declaration

**Before:**
```csharp
[MachineCartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt,.bin")]
public class C64Machine : MachineBase { … }
```

**After:**
```csharp
using RetroCore.Abstractions.Machines;

[CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt,.bin")]
public class C64Machine : MachineBase { … }
```

## Porting checklist

When porting a machine or chip from `Emulated.HW` / `Emulated.Machines` to the NuGet stack:

1. **Swap attribute names** per the table above.
2. **Add `using RetroCore.Abstractions.Machines;`** for machine classes (on top of existing `using Machines.Base;`).
3. **Keep `using Abstractions.Chips;`** for chip classes — `ChipAttribute` lives there alongside `IChip`.
4. Replace any call sites using:
   - `chip.GetChipConfig()` → `chip.GetChipMetadata()`
   - `typeof(ChipConfigAttribute)` → `typeof(ChipAttribute)`
5. Rebuild. All test suites should pass unchanged (tests #46-#54 smoke-tested on the 2026-04-17 migration commit — 76 tests across Tiki100, CpmZ80, CPM80, Generic8080, Machines.Base, Chips.GeneralInstruments, Chips.WesternDigital, Chips.Zilog all green).

## Attributes staying unchanged

These were already cleanly named and didn't move:

| Attribute                 | Namespace                                     | Role                          |
|---------------------------|-----------------------------------------------|-------------------------------|
| `OpcodeAttribute`         | `RetroCore.Abstractions.CPU`   | CPU instruction metadata      |
| `RegisterAttribute`       | `RetroCore.Abstractions.CPU`   | CPU register metadata         |
| `RegisterGroupAttribute`  | `RetroCore.Abstractions.CPU`   | CPU register-group metadata   |

## Rule for future additions

**Any new metadata attribute MUST:**
1. Live in `RetroCore.Abstractions.{Chips|Machines|CPU|Input|…}`
2. Use a noun-based name that describes what the decorated class **is**, not what the attribute **does**
3. Not repeat the target-class prefix (no `Machine…Attribute` on machine classes — the `using` already namespaces it)
4. Include a `<para>` in its XML doc pointing at this file if it supersedes an older attribute
