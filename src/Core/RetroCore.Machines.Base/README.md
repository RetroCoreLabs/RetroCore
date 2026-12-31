# RetroCore.Machines.Base

Per-domain base for the RetroCoreLabs Emulation `Machines.*` family of packages.

## What's in here (v0.1.0)

- `MachineBase` — lean abstract base every concrete machine inherits from. Holds
  exactly one `ISystemBus` and one `CpuBase`; exposes `RunState` lifecycle and
  a cooperative `Stop()` signal; leaves `Reset()` and `Run(maxInstructions)` abstract
  so concrete machines can keep their hot loop non-virtual (no per-instruction
  vtable lookup — see PACKAGE-STANDARD.md §6.9).
- `MachineRunState` — Stopped / Running / Paused / Halted.
- `MachineDescriptionAttribute` — class-level metadata (folder name, window
  title, display dimensions, scale factors, description) discoverable without
  instantiating the machine.

## What's *not* in here (and why)

The `Emulated.HW\Common\Machine\MachineBase.cs` in the monorepo is ~2500 lines and
owns display chips, keyboard handling, SDL input, joystick, sound mixers, cartridge
loaders, storage managers, connection manager, DAP plumbing, ROM services,
directory services, and media services. The NuGet `Machines.Base` deliberately
includes NONE of that — those capabilities belong in separate domain packages
(`Chips.Display.*`, `Machines.Input`, `Storage.*`, `Debugger.*`, etc.) that are
added **only when a concrete machine actually needs them**. Solid completion of
one minimal machine teaches us where the real seams are; a grab-bag base class
does not.

## Depends on

- `RetroCore.Abstractions` (ISystemBus)
- `RetroCore.Common` (Logger — used by derived machines, not the base itself)
- `RetroCore.CPU.Base` (CpuBase)

## License

MIT — see [LICENSE](LICENSE)

Parts of this package come from [Dragon32-RPi-Bare-Metal](https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Base
```

## Usage

```csharp
using RetroCore.Machines.Base;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->


## Controller ports

A machine declares its joystick, paddle or other controller ports with `AddControllerPort` (or lists ports a card brings by overriding `CollectControllerPorts`) and reads them in its handler. The old `JoystickPressed` / `JoystickReleased` / `JoystickAxis` events are gone. See `src/docs/architecture/controller-input-design.md`.

A machine that can read its screen back as text implements `IScreenTextMachine` (`ReadScreenText`); the `machine.screen.text` command prints it. The C64, C128, ZX Spectrum, Dragon 32 and 64, CoCo 1 and 2, Apple II and BBC Micro have it.
