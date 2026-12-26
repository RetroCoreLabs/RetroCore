# How to Start a Machine

There are several distinct ways to bring up an emulated machine in the
`RetroCore.Machines.*` NuGet hierarchy. They differ in *how the
machine is selected*, *what surface the user sees*, and *what plumbing is in
front of the machine*.

This document inventories every entry point, with full paths, so a porting
agent (or `make`) can pick the right one.

> Full path to this document: `E:\Dev\Repos\Ronny\RetroCore\src\machine-run.md`

---

## 1. Conceptual paths

Three conceptual ways to instantiate a machine:

1. **Catalogue / `machine.start`** — the canonical NuGet path. Machines are
   discovered by reflection over the `[Machine(Id = "...")]` attribute,
   registered in an `IMachineCatalogue`, and brought up through an
   `IMachineSession` via the `MachineCommandModule` (`machine.start <id>`,
   `machine.create <id>`, `machine.switch <id>`). Used by every CLI host.

2. **DLL reflection** — `--dll <path>` loads a machine assembly with
   `Assembly.LoadFrom`, reflects on `[Machine]`, and instantiates via the
   parameterless ctor. Used by `GraphicsMachineRunner`. Useful for ad-hoc
   bring-up without re-running the catalogue scanner.

3. **Direct construction** — plain C# `new XxxMachine(...)` or
   `MachineBuilder` fluent composition. Used by unit tests, the
   machine implementations themselves, and one-off runners like
   `Cpm80Runner` and `DapSmokeRunner`.

---

## 2. Catalogue-driven CLI hosts (path 1)

These all use `CliIntegrationBootstrap` + `IMachineCatalogue` +
`IMachineSession`, and route through `MachineCommandModule` (`machine.start`,
`machine.create`, `machine.switch`).

| Host | Project path | Surface |
|---|---|---|
| **retrocore-cli** | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli\Program.cs` | SDL2 graphics window + F12 CLI overlay |
| **ConsoleCliDemo** | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\ConsoleCliDemo\Program.cs` | Pure text REPL, no graphics |
| **MachineRunner** | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\MachineRunner\Program.cs` | Generic runner; positional id-or-dll, optional REPL with `--cli` |
| **DapMachineHost** | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\Program.cs` | Headless + DAP server, REPL |

Shared command surface lives in
`E:\Dev\Repos\Ronny\RetroCore\src\Commands\RetroCore.Commands.BuiltIn\src\Modules\MachineCommandModule.cs`.

### Argument cheat-sheet

```
retrocore-cli:        --machine <id>  [--dap[=PORT]]  [--font <ttf>]
ConsoleCliDemo:     [script.ini]
MachineRunner:      [<id>|<dll>]  [--id <id>]  [--dll <path>]  [--cli]
                    [--script <path>]  [--machines-path <dir>]
GraphicsMachineRunner: --dll <path>  [--machine <name>]  [--input=text|matrix]  [--list]
Cpm80Runner:        <directory> <COM-file>
DapMachineHost:     [--machine <id>]  [--dll <path>]  [--dap[=PORT]]
                    [--wait]  [--eval <cmd>]  [--script <file>]
DapSmokeRunner:     [--all-transports]  [--symbols-perf]
```

All target **net9.0**; invoke with `dotnet run --project <path> -- <args>`.

---

## 3. DLL-reflection runner (path 2)

- **GraphicsMachineRunner** — `E:\Dev\Repos\Ronny\RetroCore\src\Apps\GraphicsMachineRunner\Program.cs`
  - `--dll <path>` is required.
  - `--machine <FolderName>` to disambiguate when a DLL contains multiple
    `[Machine]` classes (e.g. `Dragon` exposes both `dragon32` and
    `dragon64`).
  - `--list` enumerates `[Machine]` classes in the DLL and exits.
  - No CLI overlay — pure machine loop, input + audio + framebuffer.

---

## 4. Hard-coded / single-machine runners (path 3)

- **Cpm80Runner** — `E:\Dev\Repos\Ronny\RetroCore\src\Apps\Cpm80Runner\Program.cs`
  Directly `new CPM80Machine(...)`, wires the three console callbacks
  (blocking provider, non-blocking peek, idle yield) — the canonical
  CP/M wiring. Both args (`<directory> <COM-file>`) are required.

- **DapSmokeRunner** — `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapSmokeRunner\Program.cs`
  Inline 8080-bus DAP smoke scenarios; no real machine, no catalogue.

---

## 5. Programmatic / library (path 3)

- **MachineBuilder fluent API** —
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.SystemBus\src\MachineBuilder.cs`

  ```csharp
  var bus = new MachineBuilder()
      .WithCpuType(CpuType.Intel8080)
      .Memory().Ram(0x0000, 0x10000)
              .ROM(0xF800, romBytes)
      .IO().Device(0x10, uart)
      .Build();
  ```

  Every concrete `MachineBase` subclass uses `MachineBuilder` internally;
  tests and custom hosts may call it directly.

- **Direct `new XxxMachine()`** is fine in unit tests and chip/CPU test
  fixtures, but is **not** the way to launch a machine in a host.

---

## 6. Discovery plumbing (not an entry point)

`E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Hosting.Machines\src\Catalogue\MachineCatalogueScanner.cs`
reflects loaded assemblies for `[Machine]` and populates
`MachineCatalogueEntry` records consumed by every catalogue-aware host
above. The catalogue is the single source of truth for machine `Id`s.

---

## 7. Current `[Machine]` catalogue

| Id | DisplayName | Folder |
|---|---|---|
| `applei`      | Apple I              | `RetroCore.Machines.AppleI` |
| `appleii`     | Apple II             | `RetroCore.Machines.AppleII` |
| `atarist`     | Atari ST             | `RetroCore.Machines.AtariST` |
| `cpm80`       | CP/M 80              | `RetroCore.Machines.CPM80` |
| `cpmz80`      | CP/M Z80             | `RetroCore.Machines.CpmZ80` |
| `dragon32`    | Dragon 32            | `RetroCore.Machines.Dragon` |
| `dragon64`    | Dragon 64            | `RetroCore.Machines.Dragon` |
| `generic8080` | Generic 8080         | `RetroCore.Machines.Generic8080` |
| `macclassic`  | Macintosh Classic    | `RetroCore.Machines.MacClassic` |
| `macIIci`     | Macintosh IIci       | `RetroCore.Machines.MacIIci` |
| `sun2`        | Sun-2 Workstation    | `RetroCore.Machines.Sun2` |
| `sun3`        | Sun-3 Workstation    | `RetroCore.Machines.Sun3` |
| `sun4c`       | Sun-4c Workstation   | `RetroCore.Machines.Sun4c` |
| `sun4m`       | Sun-4m Workstation   | `RetroCore.Machines.Sun4m` |
| `tiki100`     | Tiki100              | `RetroCore.Machines.Tiki100` |

This list is generated by reflection at runtime; the table above is a
human-readable snapshot. Re-scan with `machine.list` inside any CLI host.

> **Naming convention used by `make graphics-<id>`:** the catalogue `Id`
> must equal `[Machine(FolderName=...)]` case-insensitively.
> `GraphicsMachineRunner`'s `--machine` selector matches by FolderName /
> class name (not by Id), so the Makefile's `graphics-<id>` rule relies
> on the two coinciding. All 15 entries today honour this — keep new
> entries aligned (e.g. `Id = "foo"` ⇒ `FolderName = "Foo"`).

---

## 8. Makefile

A convenience `Makefile` lives next to this document at
`E:\Dev\Repos\Ronny\RetroCore\src\Makefile`. It wraps every runner
above and exposes per-machine shortcut targets.

### Defaults

- `CONFIG = Release` — every `dotnet run` / `dotnet build` goes through
  the Release configuration. Override with `make … CONFIG=Debug`.
- Extra arguments are passed through `ARGS="..."`.
- `make help` (the default goal) prints the full menu.

### Target categories

**Generic runners** (no machine pre-selected — drop into a picker or REPL):

| Target | Wraps |
|---|---|
| `sdl2` | `retrocore-cli` |
| `console` | `ConsoleCliDemo` |
| `runner` | `MachineRunner` |
| `dap-host` | `DapMachineHost` |
| `dap-smoke` | `DapSmokeRunner` |
| `graphics` | `GraphicsMachineRunner` (needs `ARGS="--dll …"`) |
| `cpm80` | `Cpm80Runner` (needs `ARGS="<dir> <COM-file>"`) |

**Per-machine shortcuts** (pattern rules across the 15-entry `MACHINES`
list — `<id>` is the catalogue Id from §7):

| Target | Effect |
|---|---|
| `sdl2-<id>` | `retrocore-cli --machine <id>` |
| `runner-<id>` | `MachineRunner <id>` |
| `dap-<id>` | `DapMachineHost --machine <id> --dap` |
| `graphics-<id>` | builds the machine package, then `GraphicsMachineRunner --dll <package-dll> --machine <id>` |
| `build-<id>` | `dotnet build` just that machine package |

**Utilities:** `build` (whole solution), `clean`, `list-machines` (print
the static Id list, one per line).

### Examples

```
make sdl2-applei
make runner-dragon32 ARGS="--cli"
make dap-macIIci ARGS="--wait"
make graphics-sun3
make cpm80 ARGS="./cpm-disk ZORK1.COM"
make build-tiki100 CONFIG=Debug
```

### Maintenance

The `MACHINES` list in the Makefile is a static mirror of the runtime
catalogue (the real source of truth is `[Machine(Id=...)]` discovered by
`MachineCatalogueScanner`). Live introspection is multi-second overhead,
so the Makefile keeps the list explicit. When a new `[Machine]` is
added: append the Id to `MACHINES` and add the corresponding
`FOLDER_<id> := <Folder>` mapping. Same one-line convention as
`Nuget/MACHINES-STATUS.md`.

`graphics-<id>` relies on `Id == FolderName` case-insensitively (see the
note at the end of §7).
