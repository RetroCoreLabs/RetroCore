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

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Base/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Base/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Base/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

A machine declares its joystick, paddle or other controller ports with `AddControllerPort` (or lists ports a card brings by overriding `CollectControllerPorts`) and reads them in its handler. The old `JoystickPressed` / `JoystickReleased` / `JoystickAxis` events are gone. See `src/docs/architecture/controller-input-design.md`.

A machine that can read its screen back as text implements `IScreenTextMachine` (`ReadScreenText`); the `machine.screen.text` command prints it. The C64, C128, ZX Spectrum, Dragon 32 and 64, CoCo 1 and 2, Apple II and BBC Micro have it.
