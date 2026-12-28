# RetroCoreLabs Cli — User Guide

Hands-on guide for using and testing the `RetroCore.Cli.*` framework.
Covers the runner (`machinerun`), the catalogue, the REPL, scripting, and
end-to-end test recipes.

All paths in this document are repository-relative — run them from the
repo root (`E:\Dev\Repos\Ronny\RetroCore` on Windows, replace with your
checkout root).

## Table of contents

- [Who this is for](#who-this-is-for)
- [Quick start (5 minutes)](#quick-start-5-minutes)
- [The runner — `machinerun`](#the-runner--machinerun)
- [Inside the REPL](#inside-the-repl)
- [Machine catalogue](#machine-catalogue)
- [Scripting (.ini files)](#scripting-ini-files)
- [Authoring a new machine](#authoring-a-new-machine)
- [Authoring a command module](#authoring-a-command-module)
- [End-to-end test recipes](#end-to-end-test-recipes)
- [Troubleshooting](#troubleshooting)
- [Where to go next](#where-to-go-next)

---

## Who this is for

Four audiences, one document:

1. **"I just want to run a machine."** Jump to [Quick start](#quick-start-5-minutes)
   and [The runner](#the-runner--machinerun).
2. **"I'm writing a script to automate machine setup."** Read
   [Scripting (.ini files)](#scripting-ini-files).
3. **"I'm adding a new machine to the catalogue."** Read
   [Authoring a new machine](#authoring-a-new-machine).
4. **"I'm adding commands to the REPL."** Read
   [Authoring a command module](#authoring-a-command-module).

---

## Quick start (5 minutes)

### 1. Build the stack

```powershell
cd Nuget
dotnet build RetroCore.Hosting.Machines\src\RetroCore.Hosting.Machines.csproj -c Release
dotnet build Apps\MachineRunner\MachineRunner.csproj -c Release
```

Output lands in `src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe`.

### 2. Run the built-in help

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --help
```

You should see:

```
Usage: machinerun [<dll>|<id>] [OPTIONS] [-- <machine-args>]

Positional:
  <dll>  or  <id>                 First arg ending in .dll is a direct DLL path;
                                   anything else is treated as a catalogue id.

Options:
  --dll <path>                     Explicit machine DLL path.
  --id <id>                        Explicit catalogue id (see 'machine.list').
  --machines-path <dir>            Extra directory scanned for machine DLLs. Repeatable.
  --script <path>                  Run this script after attach, before the main loop.
  --cli                            After attach, drop into the Cli REPL instead of the machine-I/O loop.
  --help  /  -h                    Print this help.
  --                               Everything after this goes to IConfigurableMachine.ConfigureFromArgs.

When neither <dll>, --dll, nor --id is supplied, the runner prints a numbered picker from the catalogue.
```

### 3. List available machines via catalogue

Point the runner at a directory that contains machine DLLs:

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --machines-path src\Machines\Generic\RetroCore.Machines.CPM80\src\bin\Release\net9.0
```

You should get an interactive picker:

```
Available machines:
  1. CP/M 2.2 (8080)  [cpm80]
  q. quit
Select:
```

Press `q` to exit. (The catalogue will include every machine whose DLL sits
in any scanned path and carries a `[Machine]` attribute.)

### 4. Launch a machine by id with direct-to-REPL mode

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --id cpm80 `
    --machines-path src\Machines\Generic\RetroCore.Machines.CPM80\src\bin\Release\net9.0 `
    --cli
```

You should land in the Cli REPL:

```
[machinerun] Attached: CPM80Machine
[machinerun] CLI mode. Type 'help' for commands, 'exit' to quit.
cli>
```

Try:

- `help` — browse commands (interactive picker in Spectre-capable terminals).
- `machine.current` — see the attached machine's metadata.
- `display.status` — confirm no display surface is wired (console host).
- `debug.modules` — list every registered command module.
- `exit` — quit.

---

## The runner — `machinerun`

One executable; three launch modes.

### Mode A — positional DLL (back-compat)

```powershell
machinerun RetroCore.Machines.CPM80.dll -- ./zork ZORK1.COM
```

Equivalent to the pre-Cli runner. Loads the DLL, picks the first
`MachineBase` subclass, wires console I/O, runs until halt or Ctrl-C.

### Mode B — catalogue id

```powershell
machinerun --id cpmz80 -- --dir disks --disk 0=Disk0.dsk
```

Resolves `cpmz80` against the catalogue (scanned at startup), attaches,
forwards args through `machine.start --args "…"` to
`IConfigurableMachine.ConfigureFromArgs`.

### Mode C — interactive picker

No `--dll`, `--id`, or positional arg:

```powershell
machinerun --machines-path src\Machines\Apple\RetroCore.Machines.AppleII\src\bin\Release\net9.0
```

Prints a numbered list and waits for a selection.

### `--cli` flag

Adds the Cli REPL on top of any of the three modes above. The machine is
still attached, but instead of the machine-I/O loop grabbing stdin, you
get a `cli>` prompt.

### Startup script

```powershell
machinerun --id tiki100 --script boot.ini --cli
```

`boot.ini` runs through the Cli script host *after attach and before the
main loop*. Useful for:
- Mounting disks programmatically (`disk.mount` etc., if the machine
  contributes such commands).
- Setting script variables (`VAR NAME=…`).
- Chaining `machine.switch` or `display.open` calls.

If the catalogue entry declares a `DefaultStartupScript`, the runner uses
it when `--script` is omitted.

---

## Inside the REPL

Once you're at the `cli>` prompt (either via `--cli` or from
`src\Apps\ConsoleCliDemo` / future hosts), a fixed set of built-in
commands is always available, plus any commands the attached machine
contributes via `[CommandModule]`.

### Core commands

| Command | What it does |
|---|---|
| `help` | Browse all active commands. In Spectre terminals, opens an interactive category → command → detail browser; otherwise prints a plain list. |
| `help <path>` | Show detail for one command. |
| `echo <text>` | Echo text to the output sink. |
| `exit` | Quit the REPL (host's `ExitRequested` callback fires). |
| `version` | Print framework identifier. |
| `clear` | Clear the screen. |

### `machine.*` commands

| Command | What it does |
|---|---|
| `machine.list` | Table of every catalogue entry. |
| `machine.info <id>` | Full detail for one catalogue entry. |
| `machine.start <id>` | Attach a machine. Mutually exclusive with `--dll`. |
| `machine.start --dll <path>` | Direct-path attach, bypassing the catalogue. |
| `machine.stop` | Detach the current machine. |
| `machine.switch <id>` | Atomic swap — detach current, attach new. |
| `machine.current` | Show what's attached right now. |
| `machine.rescan` | Re-walk catalogue discovery paths and refresh entries. |

### `display.*` commands

| Command | What it does |
|---|---|
| `display.open` | Open the host's graphics surface (fails on console hosts with no surface). |
| `display.close` | Close the surface. |
| `display.status` | Report availability and state. |

### `script.*` commands

| Command | What it does |
|---|---|
| `script.run <path>` | Run a `.ini` script through the scripting DSL. |
| `script.vars` | Show current script variables. |
| `script.set <name> <value>` | Set a script variable from the REPL. |
| `script.unset <name>` | Delete a script variable. |

### `debug.*` commands

| Command | What it does |
|---|---|
| `debug.modules` | Table of every registered module + activation state. |
| `debug.commands` | Table of every currently-active command. |

### Tab completion and history

Inside the REPL:

- **Tab** — cycles command-name completions for the word under the caret.
- **↑ / ↓** — walks history.
- **`!!`** — re-run the last command.

---

## Machine catalogue

### What's in it

The catalogue is populated at startup (and on `machine.rescan`) by
reflection-scanning every `*.dll` in the discovery chain for
non-abstract classes decorated with
`RetroCore.Abstractions.Machines.MachineAttribute`.

Each entry carries: `Id`, `DisplayName`, `Family`, `Vendor`,
`ShortDescription`, `Tags[]`, `DefaultStartupScript`, `RequiredFiles[]`,
`AssemblyPath`, `MachineTypeFullName`, `FilesPresent`, `ScreenWidth`,
`ScreenHeight`. `Id`/`DisplayName` fall back to the legacy
`FolderName`/`WindowTitle` fields when blank, so older machines show up
with whatever metadata they carried before.

### Discovery chain (in order)

1. `--machines-path <dir>` — repeatable command-line paths.
2. `RETROCORE_MACHINES` environment variable — `;`-separated on Windows,
   `:`-separated elsewhere.
3. `<exe-dir>/Machines/` — next to the runner executable.
4. `<RetroCore home>\Machines\` (Windows: the home folder, moved with `storage.move`) or
   `~/Documents/RetroCore/Machines/` (Unix) — user-installed.
5. Every assembly already loaded into the process — covers the
   `--dll <path>` direct-entry case.

Duplicates (same absolute path) are collapsed to one entry.

### Verifying the catalogue picked up a machine

From inside the REPL:

```
cli> machine.list
┌──────────┬────────────────┬────────┬────────────────────┬───────┬─────────────────────┐
│ Id       │ Display name   │ Family │ Vendor             │ Files │ Tags                │
├──────────┼────────────────┼────────┼────────────────────┼───────┼─────────────────────┤
│ applei   │ Apple I        │ 6502   │ Apple Computer     │ ok    │ micro, 6502, 1976   │
│ appleii  │ Apple II       │ 6502   │ Apple Computer     │ ok    │ micro, 6502, 1977   │
│ cpm80    │ CP/M 2.2       │ 8080   │ Digital Research   │ ok    │ 8080, cp/m          │
│ cpmz80   │ Cpuville Z80   │ Z80    │ Cpuville           │ ok    │ z80, cp/m           │
│ tiki100  │ TIKI-100       │ Z80    │ Tiki Data          │ ok    │ z80, cp/m, norwegian│
└──────────┴────────────────┴────────┴────────────────────┴───────┴─────────────────────┘
```

If an entry is missing, make sure:
- The DLL is in a scanned directory.
- The `[Machine]` attribute is present and sets at least `Id` or
  `FolderName`.
- The class is non-abstract and has a parameterless constructor.

---

## Scripting (.ini files)

The Cli script host interprets a simple DSL inherited from legacy
RetroCore `.ini` files. Non-directive lines are passed through to
`ICommandDispatcher.InvokeText` — so **every REPL command is available
inside a script**, and vice versa.

### Directives

| Syntax | Meaning |
|---|---|
| `label:` | Named jump target. |
| `GOTO label` | Unconditional jump. |
| `GOSUB label` / `RETURN` | Stack-based subroutine (depth cap: 16). |
| `VAR NAME=value` | Set a script variable. |
| `UNSET NAME` | Clear a variable. |
| `%VAR%` | Expansion (case-insensitive). |
| `IF <lhs> <op> <rhs> THEN <action>` | `op` ∈ `= != <> < <= > >=` (`<>` is `!=`); action ∈ `SKIP` / `GOTO label` / `GOSUB label`. `THEN` may be left out when the words stand apart: `IF a = b SKIP`. |
| `INCLUDE file` | Merge included file at end (reachable via GOTO/GOSUB, not inline). |
| `MENUSTART title;defaultKey;timeoutSec` | Start a menu block. |
| `MENUCHOICE key;label;description` | One menu entry. |
| `MENUVAR name=value` | Menu-scoped variable. |
| `MENUEND` | Close the menu. |
| `SHOWMENU name` | Render menu via the prompter; jump to chosen label. |
| `@text` | Echo `text` to output. |
| `# comment` | Line or inline comment. |
| `EOF` | Stop the script cleanly. |

### Example — boot a machine + run a program

`boot-cpm.ini`:

```
# Boot CP/M and run Zork
@Starting CP/M…
machine.start cpm80

# Forward args to IConfigurableMachine (same effect as --args on the CLI)
script.set program ZORK1.COM

# Run the program — once CPM80 terminates, the script ends.
EOF
```

Run it:

```
machinerun --script boot-cpm.ini --cli
```

### Example — menu with timeout

`pick.ini`:

```
start:
MENUSTART Pick one;1;5
MENUCHOICE 1;goto_hello;Say hello
MENUCHOICE 2;goto_bye;Say goodbye
MENUEND
SHOWMENU start
EOF

goto_hello:
@Hello!
EOF

goto_bye:
@Goodbye!
EOF
```

If the user hits Enter or waits 5 seconds with no input, menu choice 1
wins.

### Running a script from the REPL

```
cli> script.run boot-cpm.ini
```

Works identically to `--script` at startup.

---

## Authoring a new machine

### Minimum viable `[Machine]`

A class becomes a catalogue entry the moment it has:

```csharp
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

[Machine(
    Id = "myz80",
    DisplayName = "My Z80 Board",
    FolderName = "MyZ80",
    WindowTitle = "My Z80 Board",
    Family = "Z80",
    Vendor = "Me",
    Description = "Hobbyist Z80 SBC running CP/M.",
    Tags = new[] { "z80", "cp/m", "sbc" })]
public sealed class MyZ80Machine : MachineBase
{
    public MyZ80Machine() : base(/* bus, cpu */) { /* ... */ }
}
```

Non-negotiable:
- Class is **non-abstract** and has a **parameterless constructor**.
- At least `Id` or `FolderName` is set (one is used as the catalogue key).

### Optional fields that improve UX

- `DefaultStartupScript = "scripts/boot.ini"` — runs via
  `--script` fallback.
- `RequiredFiles = new[] { "roms/board.rom" }` — `machine.info`
  reports `FilesPresent = false` when any are missing.
- `IconResource = "res/icons/myboard.png"` — picked up by future
  graphical pickers (Avalonia menu, SDL2 selection screen).

### Verifying the machine shows up

```powershell
# Build the machine package in Release
dotnet build Nuget\RetroCore.Machines.MyZ80\src\MyZ80.csproj -c Release

# Launch the runner pointing at the build output
machinerun --machines-path Nuget\RetroCore.Machines.MyZ80\src\bin\Release\net9.0 --cli

# Inside the REPL:
cli> machine.rescan
cli> machine.list
# Expect: a row with Id = "myz80"
cli> machine.info myz80
# Expect: the full metadata table
```

---

## Authoring a command module

Any class decorated with `[CommandModule]` becomes a set of REPL
commands. Reflection picks them up at startup.

### Minimum viable module

```csharp
using RetroCore.Commands.Abstractions;

[CommandModule(Name = "hello", Description = "Greeting commands.")]
public sealed class HelloCommandModule
{
    [Command("hello.say", Description = "Print a greeting.")]
    public void Say(
        [Arg(Name = "who", Description = "Who to greet", Required = false)] string who,
        ICommandContext ctx)
    {
        ctx.Output.WriteLine("Hello, " + (string.IsNullOrEmpty(who) ? "world" : who) + "!");
    }
}
```

Ship the class in any assembly loaded into the runner process. The
bootstrap scans every loaded assembly — including machine DLLs — so a
module that lives in your machine package activates the moment the
machine is loaded.

### Machine-gated commands

Decorate the module with `RequireContextType` so it's only active when
your machine is attached:

```csharp
[CommandModule(Name = "myz80",
               RequireContextType = typeof(MyZ80Machine))]
public sealed class MyZ80CommandModule
{
    private readonly MyZ80Machine _machine;
    public MyZ80CommandModule(MyZ80Machine m) { _machine = m; }

    [Command("myz80.mmu.dump")]
    public void DumpMmu(ICommandContext ctx) { /* ... */ }
}
```

The runner auto-injects the attached machine into the ctor via the
service container. `help` lists the command only when MyZ80 is
attached; when you `machine.switch` to a different machine, the command
disappears from tab completion.

### Testing your module

```powershell
# Unit-test with fakes from Cli.BuiltInCommands tests
# Copy the fakes from src\Commands\RetroCore.Commands.BuiltIn\tests\Fakes.cs
# into your test project, then:

var ctx = new RecordingContext();
var registry = new CommandRegistry();
registry.AddModule(new HelloCommandModule());
registry.BindContext(ctx);
var dispatcher = new CommandDispatcher(registry);

ICommandResult r = dispatcher.InvokeText("hello.say Alice", ctx);
Assert.That(r.Success, Is.True);
Assert.That(ctx.Sink.Lines, Does.Contain("Hello, Alice!"));
```

See `src\Commands\RetroCore.Commands.BuiltIn\tests\MachineCommandModuleTests.cs`
for the full pattern in use.

---

## End-to-end test recipes

Every step below should work against a freshly built `machinerun.exe`.
If one fails, the setup is wrong before you start debugging your own
code.

### Recipe 1 — basic sanity

**Expectation:** runner prints usage, doesn't crash.

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --help
# → usage text, exit code 0
```

### Recipe 2 — empty catalogue behaves gracefully

**Expectation:** picker reports no machines, exits cleanly.

```powershell
# Point at an empty directory
mkdir $env:TEMP\rc-empty-machines
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --machines-path $env:TEMP\rc-empty-machines
# → "[machinerun] No machines in the catalogue."
# → exit code 0
```

### Recipe 3 — CPM80 Zork smoke test

**Expectation:** CP/M banner + Zork prompt.

```powershell
dotnet build src\Machines\Generic\RetroCore.Machines.CPM80\src\RetroCore.Machines.CPM80.csproj -c Release

src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe `
    --id cpm80 `
    --machines-path src\Machines\Generic\RetroCore.Machines.CPM80\src\bin\Release\net9.0 `
    -- ./zork ZORK1.COM
# → CP/M launches, Zork banner appears, prompt waits for input
```

### Recipe 4 — CLI REPL inspection

**Expectation:** full command set visible, `help` opens browser.

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --id cpm80 `
    --machines-path src\Machines\Generic\RetroCore.Machines.CPM80\src\bin\Release\net9.0 `
    --cli

# At the cli> prompt:
cli> help
# → opens interactive help browser (Spectre) or lists commands (plain)

cli> machine.current
# → table with Id=cpm80, Display name=CP/M 2.2, etc.

cli> debug.commands
# → table of every registered command

cli> exit
# → "Goodbye." + process exits with code 0
```

### Recipe 5 — catalogue switch mid-session

**Expectation:** attach → detach → attach flow works, `HostChanged`
surfaces the change.

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --cli `
    --machines-path src\Machines\Generic\RetroCore.Machines.CPM80\src\bin\Release\net9.0 `
    --machines-path src\Machines\Generic\RetroCore.Machines.CpmZ80\src\bin\Release\net9.0

# Inside the REPL, pick CPM80 from the numbered list, then:
cli> machine.current
# → cpm80
cli> machine.switch cpmz80
# → "Switched to: Cpuville Z80 CP/M (cpmz80)."
cli> machine.current
# → cpmz80
cli> exit
```

### Recipe 6 — script smoke test

**Expectation:** script file runs, side effects visible in output sink.

Create `test.ini`:

```
@Starting test script
VAR NAME=Ronny
@Hello, %NAME%
machine.list
EOF
```

Run it:

```powershell
src\Apps\MachineRunner\bin\Release\net9.0\machinerun.exe --id cpm80 `
    --machines-path src\Machines\Generic\RetroCore.Machines.CPM80\src\bin\Release\net9.0 `
    --script test.ini `
    --cli
```

**Expectation at the REPL:** the output before `cli>` should contain
"Starting test script", "Hello, Ronny", and the catalogue table.

### Recipe 7 — full automated test suite

Every package in the Cli stack ships its own NUnit tests. Run them all:

```powershell
cd Nuget
dotnet test RetroCore.Commands\tests -c Release --nologo
dotnet test RetroCore.Commands.Scripting\tests -c Release --nologo
dotnet test RetroCore.Commands.Console\tests -c Release --nologo
dotnet test RetroCore.Commands.Console.Spectre\tests -c Release --nologo
dotnet test RetroCore.Commands.BuiltIn\tests -c Release --nologo
dotnet test RetroCore.Cli.IntegrationTests\tests -c Release --nologo
dotnet test RetroCore.Hosting.Machines\tests -c Release --nologo
```

**Expectation:** 243 passing (39 + 28 + 14 + 11 + 28 + 85 + 38) as of
April 2026. A regression against this count means either a new test
landed or something broke — check `dotnet test` output.

---

## Troubleshooting

| Symptom | Cause / Fix |
|---|---|
| `machinerun --help` runs, but no machines show up in picker | No DLLs in any scanned path. Pass `--machines-path <dir>`, set `RETROCORE_MACHINES`, or drop DLLs in `<exe-dir>/Machines/`. |
| `machine.list` shows a machine with `Files` = `missing` | The `[Machine].RequiredFiles` paths don't resolve relative to the DLL. Copy the ROMs alongside the DLL. |
| `machine.start <id>` reports "No machine with id '…'" | Id is case-insensitive but must match `[Machine].Id`. Run `machine.list` to see the canonical id. Also check `machine.rescan` — the DLL may not have been present at startup. |
| `ConfigureFromArgs` runs with garbage args | Remember: everything after `--` goes to the machine. On the CLI, quote anything containing spaces. Inside the REPL, use `machine.start <id> --args "…"`. |
| Help browser throws on `[text]` literals | Fixed in commit `2a3039d2` — make sure you're on the latest build. |
| `exit` prints "Goodbye." but doesn't quit | Fixed in commit `6286c009`. Make sure the host constructs `ConsoleCliHost` first and passes `() => host.Exit = true` to `CoreCommandModule`. |
| REPL in Spectre-capable terminal throws "Page size must be greater or equal to 3" on small menus | Fixed in commit `fcc284f5` — the prompter now clamps. |
| Catalogue misses a machine that has `[Machine]` | The class must be non-abstract and non-interface; it must have a parameterless constructor. Decorate a concrete class, not a base. |

---

## Where to go next

- **Architecture** — `DOCS/RetroCore.Hosting.Machines.Architecture.md`
  describes the runner topology, the tier split between
  `Cli.Hosts.Abstractions` and `Cli.Hosts`, and the planned phases.
- **Plan status** — `nuget_cli_hosts_phase_progress.md` tracks which
  phases are done and what's next.
- **Stack README** — `src/docs/RetroCore.Cli.README.md` has the
  per-package breakdown and dependency graph.
- **Runner docs** — `src/Apps/MachineRunner/README.md` has the
  runner-specific reference (always in sync with the latest release).

## Start options and settings (both programs)

The desktop app (`retrocore`) and `retrocore-cli` read their start options with one shared class,
`Config/StartOptions` in `RetroCore.Hosting.Machines`: `--machine`, `--setup`, `--machine-args`, `--script`,
`--speed`, `--full-speed`, `--memory-limit`, `--dap[=port]`, `--dap-cpu`, `--mcp[=port]`, `--font`,
`--force-diagnostic`, `--mac-model=`, `--mac-monitor=`, `--demozoo-key`, `--log-to`, `--log-file`, `--console-log`,
`--nats-server`, `--nats-subject` and `--help`. `--help` prints the same list in both, each with its own
notes (`StartOptions.HelpText`). A start option with a wrong or missing value stops either program with
a message naming the option and what it takes; the desktop app shows it in a message box and on the
console before its window opens. Arguments that are not start options go to the `--machine` machine
(`StartOptions.MachineSwitches`), with the `--machine-args` switches last.

`StartOptions` is RetroCore's option table on a general reader with no RetroCore knowledge,
`OptionTable` in `RetroCore.Abstractions.CommandLine` (no Avalonia, no machine types, so
any program can use it). Each option is one `OptionSpec`: its names, its kind of value (a switch, text,
a whole number in a range, a percentage, one of a list of words, a file that must exist, a port, or a
switch that may carry a port), its help line, its `.ini` line, the programs that use it and what it
means where it is ignored. The reader takes `--opt value` and `--opt=value`, keeps the arguments that
are not options for the machine, and gives one sentence per problem naming the option and what it
takes; the help text is built from the same table. A machine package adds its own small table
(`MacIIciStartOptions.Options`) through `StartOptions.Parse(args, extra)` and
`StartOptions.HelpText(host, extra)`. `OptionValues` reads a value of each kind the same way
everywhere: the `settings.speed` command and the saved ports use it too.

`--script` runs in both programs at launch: with `--machine`, while the machine is still paused, after
its own `startup-<id>.cli`, before the first instruction; without `--machine`, once start-up is done.
A machine started with `--machine` goes on the Recent list in both programs.

Both programs share the program-wide settings through `Config/AppSettings`: `config.json` (the machine
used last, the favourites, the recent list) and `preferences.txt` (the speed choice, the DAP and MCP
ports, the log choices) in the home's `Settings` folder. retrocore-cli uses the saved DAP and MCP ports
and log choices unless a start option gives its own. The `settings`, `settings.favourite` and
`settings.speed` commands show and change these settings in both programs: in retrocore-cli through the
files (`AppSettings`), in the desktop app through its in-memory settings (`WindowAppSettingsStore`, via
`IAppSettingsStore`) so its next save keeps the change.

## Where files live (both programs)

RetroCore keeps its files like this (house UI guide section 17, RetroFrame `AppFolders`):

- **The pointer file** `%USERPROFILE%\RetroCore\data-root.json` (`{"dataRoot": "..."}`) names the
  data folder. The folder `%USERPROFILE%\RetroCore` always exists; with no pointer file it is the
  data folder itself.
- **The data folder** (the data root): everything RetroCore keeps, in its own layout. `config.json`
  and `preferences.txt` (the theme choice) at the top, `Machines` (one folder per machine with all of
  its files: ROMs, disks, saved setups), `Themes` (one file per user theme), `Exports`, `Cache`,
  `Downloads`, `Screenshots`, and the marker file `retro-home.json` that says the folder is
  RetroCore's.
- **The hidden folder** `%LOCALAPPDATA%\RetroCore`: `Logs` and `crash.log` only. It never moves.
- **The environment variable `RETROCORE_HOME`**, when it is set and not empty, names the data
  folder for the run and wins over the pointer file, on Windows, WSL, Linux and macOS, for both
  programs, the `retrocore-roms` tool and the tests. The pointer file is then not read or changed,
  the logs go in the data folder's `Logs` folder, and the data folder cannot be moved from inside
  the program (as with retrocore-cli's `--home <folder>`, which wins over the variable). The value
  must be a full path. A folder that is not there is refused, never made. The `storage` command and
  Settings > Storage say when the variable is in force.

The order, first match wins: `--home <folder>` (retrocore-cli), `RETROCORE_HOME`, the folder the
pointer file names, `%USERPROFILE%\RetroCore` (`~/RetroCore`) itself.

On a PC that had RetroCore before 2026-12-04 the first start finds no pointer file and the old
folder `Documents\RetroCore` (the Documents folder Windows reports, so a Documents folder in OneDrive
is found): that folder becomes the data folder. It gets the marker file and the pointer file names
it; nothing else in it is touched, copied or moved.

- `storage` lists every folder and the pointer file; `storage sizes` adds up the size of each.
- `storage.move <folder>` moves the whole data folder: the free space is checked first, everything
  is copied and the copy checked, and only then does the pointer file name the new place. The old
  folder is kept. The new folder must not exist yet, or be empty. Restart afterwards.
- A missing data folder (a drive unplugged) is never made empty. The desktop app asks Try again / Pick the
  folder / Use the default before its window opens; retrocore-cli asks the same on its console (and
  does not start when it has no console to ask on). `storage.home retry|default|<folder>` does the
  same from a command; a picked folder must hold `retro-home.json`, or be empty.

**Export and import a setup, and whole-machine backups** (both programs, and MCP; the window app's
File > Export Setup / Import Setup / Export Machine (Backup) / Import Machine (Backup) do the same
with a file picker and a progress window with Cancel). Every file is a zip with a list (the
manifest) that says which kind it is and names every file with its size and SHA-256, plus the
machine, the RetroCore version and the date. Import checks the list, every file and the free space
before anything is in place; a wrong or damaged file is refused with a plain message and nothing is
left behind. An existing export file is never overwritten by a command. Stop the machine first for a
clean copy of its disks.

- `machine.export-setup <machine> <setup> [file]` writes ONE named setup of a machine type (put the
  setup name in quotes when it has spaces) into one `.retrocore-setup` file: the setup's own folder
  (settings and BIOS settings) and only the disk images, cartridge and ROMs that setup uses. An image
  from outside the machine folder is taken too. Without `[file]` it goes into `Exports` as
  `<folder> <setup> <date> <time>.retrocore-setup`. `machine.setup.list` shows the setups.
- `machine.import-setup <file>` (a full path, or a file name in `Exports`; quotes allowed) adds the
  setup to its machine type as a NEW setup. A name that is taken becomes `<name> (2)`, `(3)` and so
  on; other setups and the setup in use are never touched. A disk image or ROM is never overwritten:
  the same file (same SHA-256) is used as it is, a different file with the same name is saved under
  a new name (`dos (2).img`) and the setup points to it. Load it at once with `machine.setup.load` or
  in the Setups tab. A file of a machine type this RetroCore does not have is refused. In the window
  app a taken name asks: Replace (the imported setup takes the name, the old one is kept as
  `<name> (old copy <date> <time>)`), New name (`<name> (2)`), or Cancel.
- `machine.export-setup all` exports EVERY setup of every machine, one `.retrocore-setup` file per
  setup (never one large file), into a new folder `Exports\All machines <date> <time>`, named
  `<machine type> - <setup>.retrocore-setup`. The free space for the whole set is checked before the
  first file is written; a setup that names a disk image that is not on disk is left out and named.
  In the window app: File > Export Setup, then the button All machines.
- `machine.import-setup <files or folders> [new-name|overwrite] [skip <names>]` imports several files
  at once. A folder means every `.retrocore-setup` and `.retrocore-machine` file in it, so the folder of
  `machine.export-setup all` goes back in one command. It first lists each file (machine and setup,
  size, and whether the name is taken), then imports them. Where a name is taken, `new-name` (the
  default) gives `<name> (2)` and `overwrite` (or `replace`) gives the name to the imported one and keeps
  the old one as a dated copy; for a whole-machine file, `new-name` brings its setups in as new setups.
  `skip` and the names after it (a setup name, `<machine type> - <setup>`, a machine, or a file name; in
  quotes when they have spaces) leave those out. A damaged file is named and the others still go in.
  Example: `machine.import-setup "D:\Backup\All machines 2026-12-04 1200" overwrite skip c64`. In the
  window app pick several files in File > Import Setup: a list shows a check box per file (all checked)
  and, on each row whose name is taken, a dropdown New name / Overwrite; Import or Cancel. Cancel while
  it imports takes back everything the list had imported.
- `machine.export <machine> [file]` is the BACKUP: the whole machine folder (`Machines\<folder>`:
  every setup, ROM, disk and tape image) as one `.retrocore-machine` file. `<machine>` is a catalogue
  id or a folder name. Without `[file]` it goes into `Exports` as `<folder> <date> <time>.retrocore-machine`.
- `machine.import <file>` restores a backup. When that machine's folder is there already nothing
  happens and it says so; `machine.import replace <file>` then puts the backup in its place and keeps
  the old folder beside it as `<folder> (old copy <date> <time>)`; `machine.import new-name <file>`
  brings every setup in the backup in as a NEW setup of that machine (`<name> (2)` where a name is
  taken), with the disk images and ROMs it uses, and leaves what is there untouched (files in the
  backup that no setup uses are not brought in). It never makes a `<folder> (2)` machine folder, which
  no machine type would use. In the window app the same question has the buttons Replace, New name
  and Cancel.
- In the desktop app: Settings > Storage shows the data folder, the pointer file, every folder with
  its size and an Open button, and Move (done on Save).
- There is no .ini line for the data folder: the pointer file is read before anything else starts.
- The `RETROCORE_ROOT` environment variable is not read any more (since 2026-12-04): the pointer
  file took its place. Tests give their own temporary folders in code.