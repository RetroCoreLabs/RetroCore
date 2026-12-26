# RetroCore

A multi-architecture computer emulation suite for .NET — CPU cores, peripheral
chips, complete machines, debugger, and an extensible CLI framework. Each
component ships as its own NuGet package and lives in its own GitHub
repository under [RetroCoreLabs](https://github.com/RetroCoreLabs).

This repository is the **umbrella index** for the suite. It does not contain
runtime code — every link below points to the standalone repo for that
package.

> **Suite license:** MIT across every package. Per-repo `LICENSE` files are
> authoritative.

---

## Foundations

| Package | Repo | Docs |
|---------|------|------|
| `RetroCore.Abstractions` | [repo](https://github.com/RetroCoreLabs/RetroCore.Abstractions) | [docs](https://retrocorelabs.github.io/RetroCore.Abstractions/) |
| `RetroCore.Common` | [repo](https://github.com/RetroCoreLabs/RetroCore.Common) | [docs](https://retrocorelabs.github.io/RetroCore.Common/) |
| `RetroCore.SystemBus` | [repo](https://github.com/RetroCoreLabs/RetroCore.SystemBus) | [docs](https://retrocorelabs.github.io/RetroCore.SystemBus/) |
| `RetroCore.Sdl2` | [repo](https://github.com/RetroCoreLabs/RetroCore.Sdl2) | [docs](https://retrocorelabs.github.io/RetroCore.Sdl2/) |

## CPU cores

| Package | Architecture | Repo | Docs |
|---------|--------------|------|------|
| `RetroCore.CPU.Base` | Shared base classes | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.Base) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.Base/) |
| `RetroCore.CPU.Intel8080` | Intel 8080 | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.Intel8080) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.Intel8080/) |
| `RetroCore.CPU.MC6809` | Motorola 6809 | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.MC6809) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.MC6809/) |
| `RetroCore.CPU.MC68K` | Motorola 68000 / 68020 / 68030 | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.MC68K) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.MC68K/) |
| `RetroCore.CPU.MOS6502` | MOS 6502 / 6510 | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.MOS6502) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.MOS6502/) |
| `RetroCore.CPU.PowerPC` | PowerPC | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.PowerPC) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.PowerPC/) |
| `RetroCore.CPU.SPARC` | SPARC v8 | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.SPARC) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.SPARC/) |
| `RetroCore.CPU.Z80` | Zilog Z80 | [repo](https://github.com/RetroCoreLabs/RetroCore.CPU.Z80) | [docs](https://retrocorelabs.github.io/RetroCore.CPU.Z80/) |

## Peripheral chips

| Package | Vendor / scope | Repo | Docs |
|---------|----------------|------|------|
| `RetroCore.Chips.Base` | Shared chip framework | [repo](https://github.com/RetroCoreLabs/RetroCore.Chips.Base) | [docs](https://retrocorelabs.github.io/RetroCore.Chips.Base/) |
| `RetroCore.Chips.GeneralInstruments` | AY-3-8910, etc. | [repo](https://github.com/RetroCoreLabs/RetroCore.Chips.GeneralInstruments) | [docs](https://retrocorelabs.github.io/RetroCore.Chips.GeneralInstruments/) |
| `RetroCore.Chips.Motorola` | MC6821 PIA, MC6850 ACIA, MC6883 SAM, MC6847 VDG, … | [repo](https://github.com/RetroCoreLabs/RetroCore.Chips.Motorola) | [docs](https://retrocorelabs.github.io/RetroCore.Chips.Motorola/) |
| `RetroCore.Chips.WesternDigital` | WD1770 / WD17XX FDC family | [repo](https://github.com/RetroCoreLabs/RetroCore.Chips.WesternDigital) | [docs](https://retrocorelabs.github.io/RetroCore.Chips.WesternDigital/) |
| `RetroCore.Chips.Zilog` | Z80 CTC, Z80 PIO, Z80 SIO | [repo](https://github.com/RetroCoreLabs/RetroCore.Chips.Zilog) | [docs](https://retrocorelabs.github.io/RetroCore.Chips.Zilog/) |

## Machines

| Package | System | Repo | Docs |
|---------|--------|------|------|
| `RetroCore.Machines.Base` | Shared machine framework | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.Base) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.Base/) |
| `RetroCore.Machines.Base.Scheduler` | Cycle-accurate event scheduler | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.Base.Scheduler) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.Base.Scheduler/) |
| `RetroCore.Machines.AppleI` | Apple I (1976) | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.AppleI) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.AppleI/) |
| `RetroCore.Machines.AppleII` | Apple II family | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.AppleII) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.AppleII/) |
| `RetroCore.Machines.CPM80` | Generic CP/M-80 host (Intel 8080) | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.CPM80) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.CPM80/) |
| `RetroCore.Machines.CpmZ80` | Generic CP/M-80 host (Z80) | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.CpmZ80) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.CpmZ80/) |
| `RetroCore.Machines.Dragon` | Dragon 32 / 64 (Dragon Data, 1982-83) | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.Dragon) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.Dragon/) |
| `RetroCore.Machines.Generic8080` | Bare-metal Intel 8080 test harness | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.Generic8080) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.Generic8080/) |
| `RetroCore.Machines.Tiki100` | TIKI 100 (Norway, 1984) | [repo](https://github.com/RetroCoreLabs/RetroCore.Machines.Tiki100) | [docs](https://retrocorelabs.github.io/RetroCore.Machines.Tiki100/) |

## Debugger / DAP

Debug Adapter Protocol implementation for stepping through guest code from
VS Code, Visual Studio, or any DAP-compatible client.

| Package | Role | Repo | Docs |
|---------|------|------|------|
| `RetroCore.Debugger.Abstractions` | Debugger interfaces | [repo](https://github.com/RetroCoreLabs/RetroCore.Debugger.Abstractions) | [docs](https://retrocorelabs.github.io/RetroCore.Debugger.Abstractions/) |
| `RetroCore.Debugger.Dap.Cli` | DAP CLI launcher | [repo](https://github.com/RetroCoreLabs/RetroCore.Debugger.Dap.Cli) | [docs](https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Cli/) |
| `RetroCore.Debugger.Dap.Client` | DAP client (consumes a server) | [repo](https://github.com/RetroCoreLabs/RetroCore.Debugger.Dap.Client) | [docs](https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Client/) |
| `RetroCore.Debugger.Dap.Protocol` | DAP wire types | [repo](https://github.com/RetroCoreLabs/RetroCore.Debugger.Dap.Protocol) | [docs](https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Protocol/) |
| `RetroCore.Debugger.Dap.Server` | DAP server (hosts an emulated machine) | [repo](https://github.com/RetroCoreLabs/RetroCore.Debugger.Dap.Server) | [docs](https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Server/) |

## CLI framework

Reusable command-line and TUI infrastructure for emulator hosts.

| Package | Role | Repo | Docs |
|---------|------|------|------|
| `RetroCore.Commands.Abstractions` | Command interfaces | [repo](https://github.com/RetroCoreLabs/RetroCore.Commands.Abstractions) | [docs](https://retrocorelabs.github.io/RetroCore.Commands.Abstractions/) |
| `RetroCore.Commands.BuiltIn` | machine.* / display.* / storage.* commands | [repo](https://github.com/RetroCoreLabs/RetroCore.Commands.BuiltIn) | [docs](https://retrocorelabs.github.io/RetroCore.Commands.BuiltIn/) |
| `RetroCore.Commands.Console` | Plain console host | [repo](https://github.com/RetroCoreLabs/RetroCore.Commands.Console) | [docs](https://retrocorelabs.github.io/RetroCore.Commands.Console/) |
| `RetroCore.Commands.Console.Spectre` | Spectre.Console renderer | [repo](https://github.com/RetroCoreLabs/RetroCore.Commands.Console.Spectre) | [docs](https://retrocorelabs.github.io/RetroCore.Commands.Console.Spectre/) |
| `RetroCore.Commands` | Discovery + dispatch | [repo](https://github.com/RetroCoreLabs/RetroCore.Commands) | [docs](https://retrocorelabs.github.io/RetroCore.Commands/) |
| `RetroCore.Hosting.Machines` | Tier-1 host runtime | [repo](https://github.com/RetroCoreLabs/RetroCore.Hosting.Machines) | [docs](https://retrocorelabs.github.io/RetroCore.Hosting.Machines/) |
| `RetroCore.Hosting.Abstractions` | Host interfaces (zero-dep) | [repo](https://github.com/RetroCoreLabs/RetroCore.Hosting.Abstractions) | [docs](https://retrocorelabs.github.io/RetroCore.Hosting.Abstractions/) |
| `RetroCore.UI.Sdl2` | SDL2-backed graphics host | [repo](https://github.com/RetroCoreLabs/RetroCore.UI.Sdl2) | [docs](https://retrocorelabs.github.io/RetroCore.UI.Sdl2/) |
| `RetroCore.UI.TextOverlay` | F12 CLI overlay over a running machine | [repo](https://github.com/RetroCoreLabs/RetroCore.UI.TextOverlay) | [docs](https://retrocorelabs.github.io/RetroCore.UI.TextOverlay/) |
| `RetroCore.Commands.Scripting` | Scripting / batch command execution | [repo](https://github.com/RetroCoreLabs/RetroCore.Commands.Scripting) | [docs](https://retrocorelabs.github.io/RetroCore.Commands.Scripting/) |

## Diagnostics

| Package | Role | Repo | Docs |
|---------|------|------|------|
| `RetroCore.Diagnostics.Perf` | Per-package perf history (JSONL, machine-local median) | [repo](https://github.com/RetroCoreLabs/RetroCore.Diagnostics.Perf) | [docs](https://retrocorelabs.github.io/RetroCore.Diagnostics.Perf/) |

---

## Get started

Pick a machine package — it transitively pulls in the CPU, chip, and
foundation packages it needs.

```bash
dotnet add package RetroCore.Machines.Dragon
dotnet add package RetroCore.UI.Sdl2   # for an SDL2 windowed host
```

```csharp
using RetroCore.Machines.Dragon;

Dragon32Machine machine = new Dragon32Machine();
machine.Storage.MountFile("cart", "MyCart.rom");
machine.Run(maxInstructions: 1_000_000);
```

Each per-package docs site contains a runnable quickstart and the full API
reference for that package.

---

## Conventions

All packages follow a single set of standards:

- **.NET 9**, `LangVersion=latest`, NRT enabled.
- **No LINQ, no `foreach`** — explicit `for` loops, `Span<T>`, `ArrayPool<T>`.
- **Mutable `CpuState` struct** with public fields and `ref`-passed register access.
- **SourceLink** enabled (multi-provider GitHub + Azure Repos) so consumers can
  step into the package source from any debugger.
- **Symbol packages** (`.snupkg`) shipped alongside every release.
- **DocFX** API site published per package on every push to `master`.

Full coding standards (general C# + CPU emulation specifics) ship with
`RetroCore.CPU.Base` and `RetroCore.Abstractions`.

---

## License

MIT, copyright (c) 1985-2026 Ronny Hansen / RetroCore Labs. Per-repo
`LICENSE` files are authoritative.
