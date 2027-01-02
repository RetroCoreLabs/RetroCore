# RetroCore.Cli — UI-agnostic command and scripting framework

A metadata-driven command framework for .NET 9. Declare commands as
annotated C# methods; the framework generates dispatch, parsing,
help, tab-completion, scripting, and UI wiring automatically.

One command surface runs in:

- a plain console REPL,
- a Spectre-styled rich console,
- an embedded `.ini`-style script interpreter,
- (future) Terminal.Gui, Avalonia, Blazor — because every UI consumes
  the same `ICommandDispatcher` + `ICommandDescriptor` + `ICommandPrompter`
  contracts.

All packages live under `Nuget/RetroCore.Cli.*`. None of them
modify the legacy `Emulated.Debugger` assembly — this is a standalone
framework; consumers port onto it on their own schedule.

---

## Table of contents

- [Why this exists](#why-this-exists)
- [Architecture](#architecture)
- [Quick start](#quick-start)
- [Commands](#commands)
  - [Modules and attributes](#modules-and-attributes)
  - [Dynamic activation](#dynamic-activation)
  - [Arguments and options](#arguments-and-options)
  - [Type conversion](#type-conversion)
  - [Return values and results](#return-values-and-results)
- [Dispatch](#dispatch)
  - [Text invocation](#text-invocation)
  - [UI-direct invocation](#ui-direct-invocation)
  - [Error handling](#error-handling)
- [Help and discovery](#help-and-discovery)
- [Tab completion](#tab-completion)
- [Scripting](#scripting)
  - [Directives](#directives)
  - [Menus](#menus)
  - [Variables and `INCLUDE`](#variables-and-include)
- [Output rendering](#output-rendering)
- [Built-in command reference](#built-in-command-reference)
  - Core / Machine / Chip browser / Sound / Video / Host surface / Debugger / Scripting / Diagnostics / Keyboard / Background / Input
- [REPL host](#repl-host)
- [Package layout](#package-layout)
- [Demo](#demo)
- [Testing](#testing)
- [Coding standards](#coding-standards)
- [Extending](#extending)
- [License](#license)

---

## Why this exists

The RetroCore debugger's original command system grew organically:

- A flat `Dictionary<string, DebugCommand>` with two-word commands
  stored as space-joined keys.
- Every handler re-parsed `string[]` arguments by hand.
- Help text, parameter metadata, and tab-completion rules were three
  independently maintained copies of the same facts.
- Avalonia bypassed the command system entirely with direct
  `cpu.Disassemble()` / `cpu.PC` calls.
- Machine-specific commands (ND500 MMU, ND100 domain ops) were
  "always visible" and cluttered help for unrelated machines.

This framework is the clean-slate rewrite. Design goals:

1. **Commands are metadata.** Declare once, reuse for dispatch,
   help, completion, UI menu binding, and DAP introspection.
2. **Two invocation sources, one pipeline.** Typed text (REPL or
   script) and UI-direct calls (menu click, palette) both build an
   `ICommandInvocation` and flow through the same dispatcher.
3. **Dynamic visibility.** Modules declare activation conditions —
   a command appears only when its context is active. ND500 MMU
   commands don't pollute help on a Tiki-100 session.
4. **UI-agnostic.** The framework never assumes a terminal. Each UI
   adapter provides an `ICommandOutputSink` and an `ICommandPrompter`;
   the core never touches `System.Console`.
5. **Scriptable everywhere.** A `.ini` DSL runs through the exact
   same dispatcher as interactive input, and its menu prompts route
   through the same `ICommandPrompter` — so the same script works
   in any UI.

---

## Architecture

Six packages, strictly tiered. Each tier depends only on tiers below.

```
┌──────────────────────────────────────────────────────────────┐
│ Tier 4 — UI adapters (future, not yet implemented)           │
│   RetroCore.Cli.TerminalGui                             │
│   RetroCore.Cli.Avalonia                                │
│   RetroCore.Cli.Blazor                                  │
├──────────────────────────────────────────────────────────────┤
│ Tier 3 — MVP UI adapters                                     │
│   RetroCore.Commands.Console         (plain text REPL)       │
│   RetroCore.Commands.Console.Spectre (rich console layer)    │
├──────────────────────────────────────────────────────────────┤
│ Tier 2 — Scripting                                           │
│   RetroCore.Commands.Scripting       (DSL interpreter)       │
├──────────────────────────────────────────────────────────────┤
│ Tier 1 — Core runtime                                        │
│   RetroCore.Commands            (registry + dispatcher) │
├──────────────────────────────────────────────────────────────┤
│ Tier 0 — Zero-dep abstractions                               │
│   RetroCore.Commands.Abstractions    (attributes, interfaces)│
└──────────────────────────────────────────────────────────────┘

Optional starter pack, depends on Core + Scripting:
  RetroCore.Commands.BuiltIn   (help/exit/echo/version/script/debug)
```

- **Abstractions** has no dependencies — UIs consume it alone.
- **Core** reflects attributes into compiled invokers, parses text,
  binds arguments, dispatches, renders help, computes completions.
- **Scripting** turns `.ini` files into a sequence of dispatcher
  calls plus `ICommandPrompter` invocations for menus.
- **Console** / **Console.Spectre** are swappable — API surface is
  identical; swap the `using` to get a rich UX or stay minimal.
- **BuiltInCommands** is optional starter content; write your own
  modules instead if you prefer.

---

## Quick start

### 1. Declare a command

```csharp
using RetroCore.Commands.Abstractions;

[CommandModule(Name = "disk", Description = "Disk image management",
               Category = "Storage")]
public sealed class DiskCommandModule
{
    [Command("disk.mount", Description = "Mount a disk image")]
    public void Mount(
        [Arg(Name = "controller", Type = ParameterType.String)] string controller,
        [Arg(Name = "device",     Type = ParameterType.Int)]    int device,
        [Arg(Name = "file",       Type = ParameterType.File)]   string file,
        [Opt(Name = "readonly", Aliases = new[] { "r" },
             Description = "Mount read-only")] bool readOnly,
        ICommandContext ctx)
    {
        ctx.Output.WriteLine($"Mounted {file} into {controller}:{device}");
    }
}
```

### 2. Register, dispatch, run

```csharp
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Console.Host;
using RetroCore.Commands.Console.Spectre;

var sink     = new SpectreOutputSink();
var prompter = new SpectreCommandPrompter();
var context  = new YourAppContext(sink);           // implements ICommandContext

var registry = new CommandRegistry();
registry.AddModule(new DiskCommandModule());
registry.BindContext(context);

var dispatcher = new CommandDispatcher(registry);
var host       = new ConsoleCliHost(dispatcher, context) { Prompt = "> " };

await host.RunAsync(CancellationToken.None);
```

### 3. Use it

```
> disk mount scsi0 0 /tmp/image.img --readonly
Mounted /tmp/image.img into scsi0:0
> disk.mount scsi0 0 /tmp/image.img -r
Mounted /tmp/image.img into scsi0:0
> help disk.mount
Command: disk.mount
Mount a disk image
Module:  disk
Category: Storage

Usage: disk.mount <controller> <device> <file> [options]
...
> exit
Goodbye.
```

A runnable end-to-end sample with two demo modules and `.ini` scripts
lives in `src/Apps/ConsoleCliDemo/`. See [Demo](#demo).

---

## Commands

### Modules and attributes

Every command lives on a plain C# class decorated with
`[CommandModule]`. Methods decorated with `[Command]` become
individual invocable commands.

```csharp
[CommandModule(Name = "demo", Description = "...", Category = "Demo")]
public sealed class DemoModule
{
    [Command("demo.ping", Description = "...",
             Aliases = new[] { "ping" })]
    public void Ping(ICommandContext ctx) => ctx.Output.WriteLine("pong");
}
```

Attribute reference:

| Attribute | Applies to | Purpose |
|---|---|---|
| `[CommandModule]` | Class | Marks a module. Controls name, description, category, and activation conditions. |
| `[Command]` | Method | Marks a command. `Name` is a dotted path (`mount.list`). Supports `Aliases`, `Hidden`, `Category` override, `DetailedHelp`, `RequiresMachineThread`. |
| `[Arg]` | Method parameter | Marks a positional argument. Optional — untagged parameters are also treated as positional args. |
| `[Opt]` | Method parameter | Marks a named option. Supports `Aliases` (short forms), `Required`, `DefaultValue`. |

Any parameter of type `ICommandContext` is auto-injected by the
dispatcher; it must be the last parameter if present.

### Dynamic activation

Modules can declare when they are active. Inactive modules are
invisible to help, tab completion, and dispatch.

**By host type:**

```csharp
[CommandModule(Name = "nd500",
               RequireContextType = typeof(INd500Machine))]
public sealed class Nd500CommandModule
{
    [Command("nd500.domload")]
    public void DomLoad([Arg(Name = "file")] string file) { ... }
}
```

On a session whose `ICommandContext.Host` is not an `INd500Machine`,
`nd500.domload` does not appear in `help`, does not tab-complete, and
returns `CommandResultKind.Inactive` when invoked.

**By capability tokens stored in `ICommandContext.State`:**

```csharp
[CommandModule(Name = "advanced",
               RequireCapabilities = new[] { "advanced-mode" })]
public sealed class AdvancedModule { ... }
```

The registry tracks the context and re-evaluates every module's
predicate on the `ICommandContext.HostChanged` event. Switch hosts at
runtime — the visible command set refreshes without a restart.

### Arguments and options

```csharp
[Command("mount")]
public void Mount(
    // Positional — order matters.
    [Arg(Name = "controller")] string controller,
    [Arg(Name = "device")]     int device,
    [Arg(Name = "file", Type = ParameterType.File)] string file,

    // Named options — any order on the command line.
    [Opt(Name = "readonly", Aliases = new[] { "r" })] bool readOnly,
    [Opt(Name = "timeout", Aliases = new[] { "t" },
         DefaultValue = 30)] int timeout,

    // Required-by-default unless you say otherwise.
    [Arg(Name = "label", Required = false)] string label,

    ICommandContext ctx) { ... }
```

Required-parameter resolution rules:

1. `[Arg(Required = true)]` → required.
2. C# parameter default value (`int timeout = 30`) → optional.
3. `[Arg(Required = false)]` on a reference type → optional (reference
   types accept null naturally).
4. Otherwise → required.

Option forms accepted by the parser:

```
--name value      // long form, value as next token
--name=value      // long form, value attached
-n value          // short alias, value as next token
-n=value          // short alias, value attached
--flag            // boolean flag, no value (sets true)
```

Options can appear in any order, before or after positional arguments.

### Type conversion

Built-in converters cover:

- `string`, `bool` (accepts `true/false/yes/no/on/off/1/0`)
- `int`, `long`, `short`, `byte`, `uint`, `ulong`, `ushort`, `sbyte`
- `double`, `float`, `decimal`
- Any `enum` (by name, case-insensitive, or numeric value)
- `FileInfo`, `DirectoryInfo`

Numeric literals accept `0x` hex, `$` hex, `0o` octal, `0b` binary,
and plain decimal with optional leading sign.

Custom types: implement `ITypeConverter` and register it with
`CommandBinder.AddConverter(converter)` before dispatching.

### Return values and results

Handlers may return `void`, any value, or `ICommandResult` directly.

| Handler return | Dispatcher packages it as |
|---|---|
| `void` | `CommandResult.Ok()` |
| `int` (or any value) | `CommandResult.Ok(value)` — value accessible via `result.ReturnValue` |
| `ICommandResult` | Returned as-is |
| Unhandled exception | `CommandResult.FromException(ex)` |
| Missing required arg | `CommandResult.BadInvocation("...")` |
| Unknown command | `CommandResult.NotFound(path)` |
| Inactive module | `CommandResult.Inactive(path, reason)` |

Classifies into `CommandResultKind`: `Success`, `Error`, `Exception`,
`NotFound`, `Inactive`, `BadInvocation`, `Cancelled`. UIs style each
kind distinctly.

---

## Dispatch

### Text invocation

```csharp
ICommandResult r = dispatcher.InvokeText("mount scsi0 0 /tmp/x.img --readonly", ctx);
```

Pipeline: tokenize → longest-match command-path resolution →
parse args and options → bind to handler parameters → activation
gate → machine-thread marshal (if `RequiresMachineThread`) → invoke
compiled delegate → wrap result.

Supports both `mount list` (space) and `mount.list` (dotted) syntax.
Longest-match wins — if `mount.list` exists, `mount list x y` resolves
to `mount.list` with args `[x, y]`.

### UI-direct invocation

Skip text parsing entirely when a UI already has structured values:

```csharp
var invocation = new CommandInvocation(
    commandPath: "disk.mount",
    arguments: new object?[] { "scsi0", 0, "/tmp/x.img" },
    options: new Dictionary<string, object?> { { "readonly", true } },
    source: CommandInvocationSource.Ui);

ICommandResult r = dispatcher.Invoke(invocation, ctx);
```

This is what future Avalonia/Terminal.Gui/Blazor adapters use: walk
`ICommandDescriptor` metadata, render a form, collect values,
construct an `ICommandInvocation`, and call `Invoke`.

### Error handling

The dispatcher never throws for user-input errors. It always returns a
`CommandResult`. Callers inspect `Success` and `Kind`:

```csharp
ICommandResult r = dispatcher.InvokeText(line, ctx);
if (r.Success) { /* ok, r.ReturnValue is the handler's return */ }
else
{
    switch (r.Kind)
    {
        case CommandResultKind.NotFound:      /* suggest alternatives */ break;
        case CommandResultKind.Inactive:      /* show InactiveReason   */ break;
        case CommandResultKind.BadInvocation: /* show ErrorMessage     */ break;
        case CommandResultKind.Exception:     /* show r.Exception       */ break;
    }
}
```

Handler exceptions are captured by `GuardedHandler` and packaged as
`CommandResultKind.Exception`. They never bubble up to the REPL loop.

---

## Help and discovery

### Metadata drives everything

Every `ICommandDescriptor` carries path, description, aliases,
category, module name, hidden flag, detailed help text, list of
parameter descriptors, list of option descriptors. The flat-text
renderer and the Spectre interactive browser both consume this
metadata — no second source of truth.

### Flat-text rendering (for pipes and CI)

```csharp
HelpIndex    index    = new HelpIndex(registry);
HelpRenderer renderer = new HelpRenderer(index);

string overview = renderer.RenderOverview();             // the groups, one line each; every command when there are at most 25
string group    = renderer.RenderGroup(2);                // the commands of group 2, null when there is none
string detail   = renderer.RenderCommand(descriptor);     // single-command usage
string search   = renderer.RenderSearch("mount");         // ranked search hits
```

Search ranks exact-name > alias > name-substring > description >
parameter-description.

### Groups

A module names its group in `[CommandModule(Category = ...)]`; one command may name another in
`[Command(Category = ...)]`. `CommandCategories` holds the groups of RetroCore and the order they are
shown in. A group of your own comes after them, and commands without one stand under "Other".

### The menu

`HelpMenu` is the menu without any drawing: groups, commands of a group, text of a command, moved by keys
and numbers. retrocore-cli draws it as text (`TextHelpMenu`), RetroCore in a window. `TypedHelp` is the
`IInteractiveHelp` of both: it opens the menu for a line a person typed and leaves `help` from a script or
over MCP to the flat text.

### Interactive browser (Spectre)

```csharp
var helpIndex    = new HelpIndex(registry);
var helpRenderer = new HelpRenderer(helpIndex);
var browser      = new InteractiveHelpBrowser(helpIndex, helpRenderer);

// When wired into CoreCommandModule, typing `help` at the prompt opens
// an arrow-navigable category → command → detail tree.
registry.AddModule(new CoreCommandModule(
    registry,
    exitRequested: () => host.Exit = true,
    interactiveHelp: browser));
```

The browser implements `IInteractiveHelp` from Abstractions, so
`CoreCommandModule` only depends on that interface — swap in a
Terminal.Gui or Blazor implementation without touching the built-ins.

Auto-degrades to flat text when `IsAvailable` returns false (stdout
redirected, dumb terminal, non-ANSI `cmd.exe`).

---

## Tab completion

Text editors (the built-in `ConsoleLineReader` or anything else that
consumes `ICommandDispatcher.GetCompletions`) call:

```csharp
IReadOnlyList<CompletionItem> items = dispatcher.GetCompletions(line, caret, ctx);
```

At the command-name position, completion suggests active command
paths ranked by prefix match. Inactive modules are excluded
automatically.

At an argument position, completion calls the parameter's
`CompletionProvider` (if set) or the default provider for the
parameter's `ParameterType`:

- `ParameterType.File` / `Directory` → filesystem paths at the
  current typed prefix (built-in providers).
- `ParameterType.Enum` → enum value names.
- Custom provider: set via `IParameterDescriptor.Completions` or
  implement your own and attach during registration.

---

## Scripting

### Directives

The scripting DSL is a verbatim port of RetroCore's `.ini` script
format. Every non-directive line is dispatched through
`ICommandDispatcher.InvokeText` — same code path as interactive input.

| Directive | Meaning |
|---|---|
| `LABEL:` | Named jump target (trailing colon; `LABEL NAME:` also accepted) |
| `GOTO label` | Unconditional jump |
| `GOSUB label` / `RETURN` | Stack-based subroutine (depth cap 16) |
| `IF left op right THEN SKIP` / `THEN GOTO lbl` / `THEN GOSUB lbl` | Conditional. Operators: `=`, `!=` (also written `<>`), `<`, `<=`, `>`, `>=`. Numeric comparison when both sides parse as integers, otherwise case-insensitive string compare. `THEN` may be left out when the words stand apart: `IF left = right SKIP`. |
| `VAR NAME=value` | Set a script variable (case-insensitive) |
| `UNSET NAME` | Remove a variable |
| `%NAME%` | Variable expansion (case-insensitive; unknown names pass through unchanged) |
| `INCLUDE file` | Append another file's contents at the end of the expanded script (depth cap 10, cycle detection) |
| `MENUSTART title;defaultKey;timeoutSec` | Begin a menu definition |
| `MENUCHOICE key;targetLabel;description` | One menu entry |
| `MENUVAR NAME=value` | Menu-scoped variable |
| `MENUEND` | End of menu definition |
| `SHOWMENU name` / `MENU name` | Render a menu and jump to the chosen target label |
| `@text` | Echo literal (with `%VAR%` expansion) |
| `#` | Line comment (also strips inline trailing comments) |
| `EOF` | Terminate script immediately |

### Menus

`SHOWMENU` calls `ICommandPrompter.ChooseAsync(title, options, defaultIndex, timeout)`.
The prompter is UI-specific — Console shows a numbered list and reads
a key; Spectre renders a `SelectionPrompt`; Terminal.Gui opens a modal
dialog; Avalonia shows a ContentDialog. **The same script works
everywhere** because it never assumes a rendering model.

Example menu script:

```ini
entry:
MENUSTART Pick a machine;1;10
MENUCHOICE 1;none;No machine
MENUCHOICE 2;nd500;ND-500
MENUEND
SHOWMENU entry
EOF

none:
machine.select none
EOF

nd500:
machine.select nd500
EOF
```

### Variables and `INCLUDE`

Variables live on the `ScriptHost`. Pre-seed them before running:

```csharp
var scriptHost = new ScriptHost(dispatcher, prompter);
scriptHost.Variables["MachineHome"] = "/opt/retro/nd500";

await scriptHost.ExecuteFileAsync("setup.ini", ctx, CancellationToken.None);
```

`INCLUDE` appends the included file's content at the **end** of the
expanded script — so included labels are reachable via `GOTO` /
`GOSUB`, not via top-down fall-through. This matches legacy RetroCore
DSL behaviour. Circular includes (a → b → a) are detected and rejected.

Variables can also be managed from the REPL via `script.set`,
`script.unset`, `script.vars` (built-in commands).

---

## Output rendering

Handlers emit structured output — tables, trees, progress — through
`ICommandContext.Output`, never through `System.Console`:

```csharp
var table = new TableModel("Controller", "Device", "Mounted");
table.AddRow("scsi0", "0", "/tmp/image.img");
table.AddRow("scsi0", "1", "-");
ctx.Output.WriteTable(table);

var root = new TreeNode("Machine");
root.AddChild("CPU: ND-500/CX");
var storage = root.AddChild("Storage");
storage.AddChild("scsi0:0 mounted");
ctx.Output.WriteTree(new TreeModel(root));

ctx.Output.WriteProgress(new ProgressModel("Loading ROM", 0.45, "sector 12/27"));
```

Each UI adapter renders these natively:

- `PlainConsoleOutputSink` — aligned text columns, ASCII tree glyphs.
- `SpectreOutputSink` — styled Spectre.Console `Table`, `Tree`,
  markup-coloured progress. Auto-falls-back to plain when ANSI
  isn't available.
- Future adapters: `TableView`/`TreeView` in Terminal.Gui, `DataGrid`
  in Avalonia, HTML tables in Blazor — all feeding from the same
  `ITableModel` / `ITreeModel`.

---

## Built-in command reference

`RetroCore.Commands.BuiltIn` ships every command listed below.
Hosts get them all automatically when they call `CliIntegrationBootstrap.
Create(...)`. Per-machine command modules (decorated with
`[CommandModule(RequireCapabilities = ...)]`) auto-discover via
reflection.

### Core (always active)

| Command                          | What it does                                                                                         |
|----------------------------------|------------------------------------------------------------------------------------------------------|
| `help [command]`                 | Render help — the groups, one group (`help 2`), or one command. A menu when the program has one.     |
| `exit`                           | Stop the REPL.                                                                                       |
| `echo <text>`                    | Echo text back.                                                                                      |
| `clear` / `cls`                  | Clear the screen.                                                                                    |
| `version`                        | Show framework version.                                                                              |
| `commands`                       | Table of every active command.                                                                       |
| `set.radix [hex\|dec\|oct\|bin]` | Show or set the session-global integer display radix. Every command rendering integers honours this. |

### Machine catalogue + lifecycle

| Command                          | What it does                                                              |
|----------------------------------|---------------------------------------------------------------------------|
| `machine.list`                   | All discovered machines — `Id`, `DisplayName`, family, vendor, tags.      |
| `machine.info <id>`              | Detail card for one machine.                                              |
| `machine.start <id>`             | Attach a machine.                                                         |
| `machine.stop`                   | Detach.                                                                   |
| `machine.switch <id>`            | Atomic detach → attach.                                                   |
| `machine.current`                | Print the attached machine's id.                                          |
| `machine.run` / `pause` / `reset`| CPU lifecycle (no-op when no machine attached).                           |
| `machine.rescan`                 | Re-scan the catalogue paths.                                              |

### Chip browser (`chip.*`)

Always active; metadata-driven via `[Chip]`, `[ChipRegisterMap]`,
`[ChipRegisterBits]`, `[Description]`. See the
`retrocore-chip-cli-decoration` skill for how to decorate chips.

| Command                                       | What it does                                                                                              |
|-----------------------------------------------|-----------------------------------------------------------------------------------------------------------|
| `chip.list [--all]`                           | Every chip with a `#` ID column + `[Chip]` metadata. Hides bus infrastructure by default; `--all` includes it. |
| `chip.info <name\|#>`                         | Full property table — `[Chip]` metadata + nominal frequency + scheduler tick rate (from `ScheduledChipInfo`) + address window. |
| `chip.ports`                                  | Without args: list every chip and whether it has a `[ChipRegisterMap]`.                                   |
| `chip.ports <name\|#>`                        | Register table for one chip: offset, name, R/W access, bit-decode enum, description, width in bytes.      |
| `chip.read <name\|#> <reg\|offset> [--live]`  | A register by name at its full width (1, 2 or 4 bytes), or one byte by offset. **Default = debug-safe peek**; `--live` invokes the side-effecting `Read*`. Auto-decodes bits when `[ChipRegisterBits]` is present. |
| `chip.write <name\|#> <reg\|offset> <value>`  | Write a register by name in one write of its full width, or one byte by offset; honours `RegisterAccess.ReadOnly`. |
| `chip.decode <name\|#> <reg> [--live]`        | Read + bit-by-bit decode via `[ChipRegisterBits]` + `[Description]`.                                      |
| `chip.bits <name\|#> <reg>`                   | Bit definitions WITHOUT reading — always safe.                                                            |
| `chip.dump <name\|#>`                         | Read every register in the chip's map using debug-safe peek; a write-only register shows the value last written when the chip keeps it, and `—` when it does not. |

### Sound (`sound.*`, gated on `chip:ISoundChip`)

Polymorphic across SID / AY-3-8910 / POKEY / YM2149 / SAA1099 / Dragon
DAC. Module disappears on machines with no sound chip.

| Command                                | What it does                                                                                                |
|----------------------------------------|-------------------------------------------------------------------------------------------------------------|
| `sound.list`                           | All sound chips with channel count + noise/envelope flags + per-chip enabled / muted / volume / pan.        |
| `sound.info [name]`                    | Full property table (defaults to first sound chip).                                                          |
| `sound.mute [name]` / `sound.unmute`   | Mute / unmute one chip (no name = all).                                                                      |
| `sound.solo <name>`                    | Keep this chip audible; mute every other.                                                                    |
| `sound.volume <name> <0.0..1.0>`       | Per-chip volume (clamped).                                                                                   |
| `sound.pan <name> <-1.0..+1.0>`        | Per-chip stereo pan (-1 = left, 0 = centre, +1 = right). Use with two SIDs for stereo.                       |
| `sound.mixer`                          | Mixer-wide statistics: peak / RMS level, clipped samples, buffer fill %, sync quality, underruns, latency. Discovers the machine's `ISoundMixer` automatically by reflecting over its public properties / fields. |

### Video (`video.*`, gated on `chip:IDisplayChip`)

Companion to the host-side `display.open` / `display.close` /
`display.status` — those manage the OS window; `video.*` inspects the
emulated display chip.

| Command                                                | What it does                                                                                                              |
|--------------------------------------------------------|---------------------------------------------------------------------------------------------------------------------------|
| `video.list`                                           | All display chips: `#`, name, type, resolution, color depth, refresh rate, current video mode, active state.              |
| `video.info [name\|#]`                                 | Full `DisplayCapabilities`: dimensions, scale factor, refresh rate, color depth, current mode, crystal, scheduler rate, plus a **separate table of every `SupportedVideoModes` entry**. |
| `video.stats [name\|#]`                                | Live `DisplayStatistics`: page-count (frames rendered), **actual measured FPS** via 1-second sliding window, dropped frames, last-frame-time ms, current video mode. |
| `video.activate <name\|#> [true\|false]`               | Toggle the chip's active flag — for machines with multiple displays (C128 VDC, etc.).                                     |

### Host surface (`display.*`)

| Command          | What it does                                                                                |
|------------------|---------------------------------------------------------------------------------------------|
| `display.open`   | Open / focus the host's graphics window.                                                    |
| `display.close`  | Close / hide the host's graphics window.                                                    |
| `display.status` | Surface availability, open state, machine native resolution, pixel-aspect factors, window size, integer scale. |

### Debugger (`debug.*`, gated on `IDapRequestSink`)

DAP-backed; active only when the host wires an `IDapRequestSink` into
`CliBootstrapOptions.ExtraServices`. Routes through the standard DAP
machinery — `register.list`, `memory.dump`, `breakpoint.set`,
`watchpoint.set`, `disassemble`, `trace`, plus thread / stack frame
inspection.

### Scripting (`script.*`)

| Command                       | What it does                                              |
|-------------------------------|-----------------------------------------------------------|
| `script.run <file>`           | Execute a `.ini` script through the dispatcher.            |
| `script.compile <file>`       | Parse + validate without executing.                        |
| `script.load <file>`          | Load a script into memory ready to run.                    |

### Diagnostics (`diag.*`)

| Command         | What it does                                              |
|-----------------|-----------------------------------------------------------|
| `diag.modules`  | List every registered command module and its activation state. |
| `diag.commands` | List every command (active + inactive) with module name.  |

### Keyboard / background / input (host-conditional)

| Command                      | Gated on                              |
|------------------------------|---------------------------------------|
| `kb.queue` (alias `kb.type`) / `kb.paste` / `kb.inject` | `PasteQueue` + `IClipboardSource`     |
| `bg.show` / `bg.hide` / `bg.toggle` | `BackgroundVisibilityState`     |
| `input.mode`                 | `InputModeState` (SDL3 runner only)   |

---

## REPL host

`ConsoleCliHost` runs the read-eval-print loop:

```csharp
var host = new ConsoleCliHost(dispatcher, ctx) { Prompt = "cli> " };
await host.RunAsync(CancellationToken.None);
```

Features built in:

- Tab completion backed by `ICommandDispatcher.GetCompletions`.
- Line history — `↑` / `↓` navigation, `!!` (last), `!n` (by index),
  `!prefix` (most recent matching).
- Basic line editing — Home, End, ←, →, Backspace, Delete, Esc.
- Handles piped stdin transparently (falls back to
  `Console.ReadLine` — scripts can drive the REPL through
  a pipe without needing a tty).
- Clean termination on EOF, on `host.Exit = true`, or on cancellation
  token.

`exit` from the built-in `CoreCommandModule` sets `host.Exit = true`
via a callback, so the next loop iteration returns cleanly.

---

## Package layout

Every package follows the same shape (inherits shared build props via
`Directory.Build.props` two levels up):

```
Nuget/RetroCore.Cli.<Name>/
  Directory.Build.props     chains to shared SourceLink / warnings / etc.
  global.json               SDK pin (net9.0.100)
  nuget.config              nuget.org source
  LICENSE                   MIT
  README.md                 package overview
  RetroCore.Cli.<Name>.sln
  src/
    RetroCore.Cli.<Name>.csproj
    docs/
      README.md             packed into the .nupkg
      CHANGELOG.md
    <source folders>
  tests/                    (optional)
    RetroCore.Cli.<Name>.Tests.csproj
    <test files>
```

Shared build configuration lives under `src/eng/build/` and is
imported automatically by every package. Central package versions live
in `src/eng/build/Directory.Packages.props`.

---

## Demo

A complete runnable sample lives in `src/Apps/ConsoleCliDemo/`.

```powershell
cd src\Apps\ConsoleCliDemo
dotnet run -c Release
```

Contains:

- Two sample modules: an always-active `demo.*` set and a
  host-gated `nd500.*` set that becomes active after
  `machine.select nd500`.
- Wires up all six Cli packages plus the optional built-ins.
- Sample scripts:
  - `scripts/hello.ini` — variable expansion, `IF ... THEN GOTO`,
    command dispatch, Spectre-rendered table.
  - `scripts/menu.ini` — menu-driven machine selection.

Run with a startup script:

```powershell
dotnet run -c Release -- scripts\hello.ini
```

Things to try at the `cli>` prompt:

- `help` — interactive Spectre browser (arrow keys, category →
  command → detail).
- `help demo.add` — detail panel for a specific command.
- `demo.ping` / `demo.add 5 7` / `demo.table`.
- `machine.select nd500` — activates `nd500.*`. `help` now shows the
  new module.
- `machine.select none` — deactivates. `nd500.status` returns
  `Module inactive`.
- `debug.modules` / `debug.commands` — inspect the registry state.
- `script.run scripts\hello.ini`.
- `exit`.

---

## Testing

Every package has its own test project under `tests/`. A cross-cutting
integration test suite lives in `src/tests/RetroCore.Cli.IntegrationTests/`
and exercises the full stack (registry + dispatcher + scripting +
REPL + built-ins) with recording sinks and scripted prompters, so no
human interaction is needed.

Run the entire suite:

```powershell
cd src\tests\RetroCore.Cli.IntegrationTests
pwsh .\run-all-tests.ps1
```

Current totals:

| Suite | Passing |
|---|---:|
| `RetroCore.Commands.Tests` | 36 |
| `RetroCore.Commands.Scripting.Tests` | 28 |
| `RetroCore.Commands.Console.Tests` | 14 |
| `RetroCore.Commands.Console.Spectre.Tests` | 11 |
| `RetroCore.Commands.BuiltIn.Tests` | 4 |
| `RetroCore.Cli.IntegrationTests` | 85 |
| **Total** | **178** |

Integration coverage includes:

- Dispatch of text and structured invocations across the full stack.
- Dynamic module activation toggling on `HostChanged` (both
  `RequireContextType` and `RequireCapabilities`).
- `[Opt]` end-to-end: long, short, `=`, flag, required, hex option
  values, aliases, hidden commands.
- Every script directive including every `IF` operator, `IF SKIP`,
  `GOSUB` stack overflow, `RETURN` without `GOSUB`, `INCLUDE`
  append-at-end semantics, `INCLUDE` cycle detection, `MENUVAR`
  scoping, comments, `UNSET`, variable expansion inside quoted
  strings.
- Built-in commands — `help`, `exit`, `echo`, `version`, `script.*`,
  `debug.*`.
- Tab completion: prefix match, exact match, inactive-module
  exclusion, empty-prefix behaviour.
- REPL exit flow: `exit` flag flips, piped EOF terminates the loop,
  commands after `exit` are not consumed from the input stream.
- Spectre regression tests for the two real bugs that slipped past
  the first test pass: `SelectionPrompt.PageSize` minimum and
  `Markup` parsing literal `[text]` in help content.

### Honest limits

- **Interactive `ConsoleLineReader`** — tab cycling, arrow keys,
  in-buffer edits — not driven by automated tests because
  `System.Console.ReadKey` can't be emulated from a headless harness.
  Covered manually by running the demo.
- **Spectre visual rendering** — covered at the API boundary
  (prompts don't throw, fallbacks kick in when `IsAvailable=false`);
  actual ANSI output still needs a human eye.
- **Registry concurrency** — `ReaderWriterLockSlim` exists but is
  not stress-tested under parallel invocation.

---

## Coding standards

Every file in the Cli stack passes the RetroCore standards at
`DOCS/CSharp_Coding_Standards.md`:

- No LINQ, no `foreach`, no bare `Action<>`/`Func<>` / `EventArgs`.
- Named delegates in `Abstractions/Delegates.cs`.
- Member order: fields → constants → delegates → events →
  constructors → properties → public → protected → internal →
  private → nested types.
- `_camelCase` private instance, `s_camelCase` private static,
  PascalCase public.
- Nullable reference types enabled; `TreatWarningsAsErrors`; CS1591
  enforced.
- One public type per file; partial classes only for splitting large
  implementations.
- Attributes in the zero-dep `Abstractions` package so host UIs
  reflect over them without the runtime dependency.
- No `Console.WriteLine` outside the Console adapter; no
  `Microsoft.Extensions.Logging`.

---

## Extending

### Port a new UI

Implement three interfaces from `Abstractions`:

1. `ICommandContext` — carry the host, output sink, state bag.
2. `ICommandOutputSink` — render text / tables / trees / progress in
   your UI's native controls.
3. `ICommandPrompter` — render interactive prompts (`ChooseAsync`
   for menus and `PromptAsync` for per-parameter input).

Optionally implement `IInteractiveHelp` to give `CoreCommandModule.help`
a native browser. That's it — dispatcher, registry, scripting,
built-ins, and every existing command module work unchanged.

### Add custom completion

```csharp
[Arg(Name = "symbol",
     Type = ParameterType.Custom,
     CompletionKey = "symbol-name")]
string symbol
```

Register the completion source once at startup:

```csharp
completionSources.Add("symbol-name", (ctx, partial) =>
{
    // return candidates matching partial
});
```

### Add a custom type

Implement `ITypeConverter`, register with
`CommandBinder.AddConverter(conv)` — it's prepended to the converter
list so your implementation wins over the defaults for matching types.

### Contribute a built-in module

Drop a new `[CommandModule]` class into
`RetroCore.Commands.BuiltIn/src/Modules/`. Reflection
discovery picks it up automatically; add an integration test under
`RetroCore.Cli.IntegrationTests/tests/`.

---

## License

MIT — see each package's `LICENSE` file. Copyright © 1985-2026
Ronny Hansen.
