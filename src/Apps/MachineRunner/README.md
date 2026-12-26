# machinerun

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for `make runner` / `make runner-<id>` shortcuts.

Generic interactive console runner for RetroCoreLabs emulated machines.
Wired into the `RetroCore.Cli.*` framework via `CliIntegrationBootstrap` —
machines can be launched by catalogue id, by DLL path, or picked interactively
from a numbered list, and every built-in command (`help`, `machine.list`,
`machine.info`, `display.status`, `script.run`, `debug.modules`, …) is
available in the REPL when the runner is launched with `--cli`.

## Usage

```
machinerun [<dll>|<id>] [OPTIONS] [-- <machine-specific args>]
```

### Machine selection

The first non-option argument, `--dll`, and `--id` are mutually exclusive
selectors. When none is supplied, the runner lists the catalogue and prompts
for a numbered choice.

| Option | Meaning |
|---|---|
| `<dll>` (positional) | First arg that ends in `.dll` is a direct path. |
| `<id>` (positional) | First arg that does not end in `.dll` is a catalogue id. |
| `--dll <path>` | Explicit machine DLL path (bypasses catalogue). |
| `--id <id>` | Explicit catalogue id (see `machine.list` inside the runner). |

### Other options

| Option | Meaning |
|---|---|
| `--machines-path <dir>` | Extra directory scanned for machine DLLs. Repeatable. |
| `--script <path>` | Runs this script through the Cli script host after attach, before the main loop. |
| `--cli` | After attach, drop into the Cli REPL instead of the machine-I/O loop. |
| `--help` / `-h` | Print usage. |
| `--` | Everything after goes to `IConfigurableMachine.ConfigureFromArgs`. |

## Examples

**Catalogue pick (interactive):**
```
machinerun --machines-path ./Machines
```

**Launch by catalogue id + forwarded args:**
```
machinerun cpmz80 -- --dir disks --disk 0=Disk0.dsk
```

**Back-compat — positional DLL path (the pre-Cli flow still works):**
```
machinerun RetroCore.Machines.CPM80.dll -- ./zork ZORK1.COM
```

**Attach then drop into the REPL for interactive debugging:**
```
machinerun --id tiki100 --cli
```

Inside the REPL (`--cli`):
- `help` — browse commands
- `machine.list`, `machine.info <id>`, `machine.switch <id>`, `machine.stop`
- `display.status` / `display.open` / `display.close`
- `script.run <path>` — run a `.ini` script
- `exit` — quit

## Contracts the runner honours

| Interface (in `Machines.Base`) | Provides |
|---|---|
| `IConsoleMachine` | Runner wires `OnConsoleWrite` to `Console.Write`, `ConsoleInputProvider` to `Console.ReadKey`, `ConsoleInputAvailable` to `Console.KeyAvailable`, `OnConsoleIdle` to a 1 ms sleep. |
| `IConfigurableMachine` | `ConfigureFromArgs(string[])` — runner forwards every arg after the `--` separator through `machine.start --args "..."`. |

## Exit codes

| Code | Meaning |
|------|---------|
| 0 | Machine terminated cleanly, user pressed Ctrl-C, or picker cancelled. |
| 3 | Machine attach failed (assembly load, missing type, constructor threw, or `--dll`/`--id` not found in catalogue). |
