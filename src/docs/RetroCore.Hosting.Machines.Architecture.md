# Cli Hosts — Architecture

How the `RetroCore.Cli.*` framework plugs into the existing
runner hosts — `MachineRunner` (console) and `GraphicsMachineRunner`
(SDL2) — plus a new `AvaloniaMachineRunner` sibling. Adds command
surfaces, scripting, and interactive UI to the runners that today
execute machines as pure emulation harnesses.

All paths are repository-relative. The Cli framework itself is
already shipped under `Nuget/RetroCore.Cli.*`. The runners are
already shipped under `src/Apps/MachineRunner/` and
`src/Apps/GraphicsMachineRunner/`. This document describes the
glue between them.

> **Scope reminder:** These hosts live entirely in the new NuGet
> ecosystem. They do not reference `Emulated.Debugger`,
> `Emulated.UI.Avalon`, `Emulated.UI.SDL2`, or any other `Emulated.*`
> assembly. The legacy UIs remain on the legacy command system until
> they themselves move to NuGet.

---

## Table of contents

- [Goals](#goals)
- [Prior art — the existing runners](#prior-art--the-existing-runners)
- [New packages](#new-packages)
- [Three runners, three personalities](#three-runners-three-personalities)
- [Capability-interface pattern](#capability-interface-pattern)
- [Machine catalogue](#machine-catalogue)
- [IMachineSession lifecycle](#imachinesession-lifecycle)
- [Cli framework integration layer](#cli-framework-integration-layer)
- [Three output streams](#three-output-streams)
- [IDisplaySurface — per-runner graphics handoff](#idisplaysurface--per-runner-graphics-handoff)
- [Module discovery](#module-discovery)
- [SDL2 dropdown overlay](#sdl2-dropdown-overlay)
- [MachineRunner CLI/machine-IO coexistence](#machinerunner-climachine-io-coexistence)
- [Avalonia surfaces](#avalonia-surfaces)
- [DAP as a Cli module](#dap-as-a-cli-module)
- [Startup flow](#startup-flow)
- [Build layout](#build-layout)
- [Phased implementation](#phased-implementation)
- [Answering the "no callback" requirement](#answering-the-no-callback-requirement)
- [Resolved decisions](#resolved-decisions)

---

## Goals

1. **Commands everywhere, one surface.** Typed into a console REPL,
   typed into an SDL2 dropdown overlay, clicked from an Avalonia
   menu, or issued by a startup script — all paths route through the
   same `ICommandDispatcher` and execute the same `[CommandModule]`
   handlers.
2. **Machines stay plug-ins.** The runner pattern (DLL loaded at
   startup via `Assembly.LoadFrom`, capability interfaces advertise
   what the machine supports) is preserved unchanged. Cli integration
   layers on top; it doesn't replace the plug-in model.
3. **Dynamic command contributions.** Modules contributed by the
   loaded machine assembly and by the DAP package get discovered
   automatically. The active command set reflects what's attached.
4. **No callback-from-CLI-to-main-routine.** Each runner owns its
   own main loop and registers its graphics surface (or lack of one)
   as an `IDisplaySurface` service. Commands ask the service, never
   a global host callback.
5. **Three output streams stay separate.** Command output, app trace,
   machine I/O — each to its own sink and its own destination in each
   UI.

---

## Prior art — the existing runners

Today `Nuget/Tools/` ships two runner executables. Both work. This
architecture preserves them and extends them; it does not replace
them.

| Runner | Target | Shape |
|---|---|---|
| `MachineRunner` (`machinerun`) | Character-oriented machines (CP/M, 8080, serial BBS…) | Loads a machine DLL, wires `IConsoleMachine` to stdin/stdout, runs a simple `while(!halted) { Run(N); }` loop. |
| `GraphicsMachineRunner` (`graphicsmachinerun`) | Framebuffer machines (Apple II, Tiki-100, C64) | Loads a machine DLL, opens SDL2 window, pumps `IInputMachine` + `IGraphicsMachine` + `IAudioMachine`, runs at ~60 Hz. |

What they share:

- `Assembly.LoadFrom(--dll <path>)` — no compile-time machine refs.
- Find the `MachineBase` subclass, instantiate with default ctor.
- `is IConfigurableMachine` → forward remaining CLI args to
  `ConfigureFromArgs(string[])`.
- Query capability interfaces, wire only what's implemented.

What they don't have yet:

- No `RetroCore.Cli.*` integration. The runner main loops are
  the only driver; there's no `CommandRegistry`, no `ICommandDispatcher`,
  no scripting, no interactive commands.

That's what this architecture adds.

The runner docs live at `src/tools/Docs/Runners.md` and are the
source of truth for the plug-in model. Read them before making
changes to the runner contracts.

---

## New packages

```
RetroCore.Hosting.Abstractions     — zero-dep contracts: IDisplaySurface, IMachineSession, IMachineCatalogue, ILogBridge, delegates
RetroCore.Hosting.Machines                  — runtime impls: MachineCatalogue, MachineSession, NullDisplaySurface, RunnerServiceCollection, CliIntegrationBootstrap
RetroCore.UI.Sdl2             — SDL2 overlay + IDisplaySurface + command-sink + prompter
RetroCore.Hosting.Machines.Avalonia         — Avalonia surfaces (menu, REPL pane, log pane, terminal pane) — NOTE: never built; the Avalonia host was instead realized as RetroCore.Desktop (see note in "Avalonia surfaces" below)
RetroCore.Debugger.Dap.Cli — DAP server as a [CommandModule]
```

Existing Cli packages stay unchanged:

```
RetroCore.Commands.Abstractions
RetroCore.Commands
RetroCore.Commands.Scripting
RetroCore.Commands.Console
RetroCore.Commands.Console.Spectre
RetroCore.Commands.BuiltIn
```

Existing runner executables gain Cli integration:

```
src/Apps/MachineRunner          → adds refs to Cli.Console + Cli.Scripting + Hosts.Abstractions
src/Apps/GraphicsMachineRunner  → adds refs to Cli.Scripting + Hosts.Sdl2 + Hosts.Abstractions
```

And a new runner appears:

```
Nuget/Tools/AvaloniaMachineRunner  → refs Cli.Scripting + Hosts.Avalonia + Hosts.Abstractions
```

---

## Three runners, three personalities

One runner per UI personality. No `--ui` flag forcing one binary
to be two things; pick the runner that matches what the user wants.

| Runner | CLI access | Graphics | Startup script | Primary user |
|---|---|---|---|---|
| `MachineRunner` (`machinerun`) | REPL in the host terminal | Via `Process.Start` of `graphicsmachinerun` on command, or not at all | Before REPL opens | Text adventures, CP/M tools, test harnesses, CI |
| `GraphicsMachineRunner` (`graphicsmachinerun`) | Dropdown overlay in the SDL2 window (toggle on backquote / F12) | Yes (SDL2 framebuffer) | Before SDL window opens | Apple II, Tiki-100, C64 users; the "normal" desktop case |
| `AvaloniaMachineRunner` (`avaloniamachinerun`) | Dockable REPL pane + auto-generated menu bar + form dialogs | Yes (Avalonia control hosting framebuffer) | Before window shows | Power users, developers, anyone wanting menus + introspection |

### Transitioning mid-run

The user's stated discomfort ("today the architecture for opening
the SDL2 window is not the way I like it — with callback from CLI
to some main routine") is resolved by **process boundaries**, not
by a runtime transition inside one process. If you launched
`machinerun` and want graphics, exit and relaunch with
`graphicsmachinerun`. If you started `graphicsmachinerun`, you
already have CLI in the overlay — no transition needed.

The one exception where a transition is useful: `machinerun` can
offer a `display.open` command that calls `Process.Start("graphicsmachinerun", ...)`
against the same DLL, letting you spawn a graphics window from a
console session. That's an explicit command going through the
normal service (`IDisplaySurface` implemented as a process-launching
surface) — no hidden callback to a host main routine.

---

## Capability-interface pattern

Already present in `src/Core/RetroCore.Machines.Base`.
Unchanged by this architecture:

| Interface | Declares that the machine… |
|---|---|
| `IConsoleMachine` | Reads/writes character streams; `MachineRunner` wires stdin/stdout. |
| `IGraphicsMachine` | Produces an ARGB framebuffer; `GraphicsMachineRunner` renders it. |
| `IInputMachine` | Consumes keyboard / text input; runners translate and forward. |
| `IAudioMachine` | Produces audio samples via `ISoundMixer`. |
| `IConfigurableMachine` | Accepts CLI args via `ConfigureFromArgs(string[])`. |

The runner asks `machine is IFoo` and wires only what's there.
Machines silently miss what they don't implement.

The architecture extensions in this doc layer Cli wiring **on top**
of these capabilities. No machine is required to change to gain
CLI access — the `[CommandModule]` classes that contribute commands
can live in the machine package but they're optional. A machine
without command modules still runs; the available commands are just
the host built-ins plus whatever DAP contributes.

---

## Machine catalogue

Every runner and UI must be able to enumerate available machines
without hard-coding them. The catalogue is the metadata layer that
turns a directory of machine DLLs into a browsable, startable,
CLI-visible list. Avalonia builds its "Machine" menu from it;
`graphicsmachinerun` shows a selection screen when launched without
`--dll`; `machinerun` shows a numbered list; scripts can iterate it.

### `[Machine]` attribute (extended)

The existing `RetroCore.Abstractions.Machines.MachineAttribute`
is extended with the catalogue-specific fields. No parallel attribute
is introduced — existing consumers keep using `[Machine]`, and the
catalogue layer reads the additional properties when they're set:

```csharp
[Machine(
    FolderName = "Tiki100",
    WindowTitle = "Tiki-100",
    ScreenWidth = 1024, ScreenHeight = 256,

    // catalogue-specific additions:
    Id = "tiki100",
    DisplayName = "Tiki-100",
    Family = "Z80",
    Vendor = "Tiki Data",
    DefaultStartupScript = "scripts/boot.ini",
    RequiredFiles = new[] { "roms/tiki100.rom" },
    Tags = new[] { "micro", "cp/m" })]
public sealed class Tiki100Machine : MachineBase { ... }
```

When the new fields are not supplied, the catalogue falls back
sensibly: `Id` → `FolderName`, `DisplayName` → `WindowTitle`. Old
machines that haven't been re-decorated still appear in the
catalogue — they just show up with less metadata.

Lives in `RetroCore.Abstractions` per the repo rule
that metadata attributes live in the Abstractions package and hosts
reflect over them without depending on runtime.

### `IMachineCatalogue`

```csharp
public interface IMachineCatalogue
{
    IReadOnlyList<MachineCatalogueEntry> Entries { get; }
    event CatalogueChanged? OnChanged;
    void Rescan();
    MachineCatalogueEntry? FindById(string id);
    MachineCatalogueEntry? FindByDisplayName(string name);
}

public delegate void CatalogueChanged(IMachineCatalogue catalogue);

public sealed class MachineCatalogueEntry
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Family { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string ShortDescription { get; init; } = "";
    public string? IconResource { get; init; }
    public string? DefaultStartupScript { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public string AssemblyPath { get; init; } = "";   // absolute, for Assembly.LoadFrom
    public string MachineTypeFullName { get; init; } = "";
    public bool FilesPresent { get; init; }           // RequiredFiles resolved?
}
```

### Discovery paths

`IMachineCatalogue` scans a configurable set of directories, in
order:

1. `--machines-path <dir>` command-line flag (repeatable).
2. `RETROCORE_MACHINES` environment variable (`;`-separated on
   Windows, `:`-separated elsewhere).
3. `<exe-dir>/Machines/` next to each runner executable.
4. `<RetroCore home>\Machines\` (Windows: the home from RetroFrame `AppFolders`, `RetroCorePaths.GetRoot`; see "Where files live" below) /
   `~/Documents/RetroCore/Machines/` (Unix) — user-installed
   machines without sudo/admin.
5. Any assembly already loaded into the process (covers the
   `--dll <path>` direct-entry case — that DLL's entry appears in
   the catalogue even if it wasn't in any search path).

Each path is walked shallowly (no recursion) for `*.dll`. Each DLL
is loaded into a reflection-only context, scanned for
`[Machine]`-annotated `MachineBase` subclasses, then
unloaded. Only DLLs with at least one descriptor make it into the
catalogue — ordinary support libraries never appear.

### `machine.*` built-in commands

Ship in `RetroCore.Commands.BuiltIn` as a `MachineCommandModule`:

| Command | Description |
|---|---|
| `machine.list` | Table of `Id / DisplayName / Family / Vendor / Tags`. |
| `machine.info <id>` | Full descriptor including path, required files, default script. |
| `machine.start <id>` | Attach the catalogue entry; optional `--args "…"` passed to `IConfigurableMachine`, optional `--script <path>` overriding the default. |
| `machine.start --dll <path>` | Alternative entry — bypass catalogue, load a specific DLL directly. |
| `machine.stop` | Detach the current machine (see `IMachineSession`). |
| `machine.switch <id>` | Atomic detach + attach; preserves dispatcher, services, scripts. |
| `machine.current` | Show what's attached right now. |
| `machine.rescan` | Re-walk the discovery paths; fires `OnChanged`. |

`machine.start`'s `<id>` argument has a `CompletionProvider` that
returns the live catalogue — so tab-completion in the REPL and
`ComboBox` population in the Avalonia form dialog both work
without any extra wiring.

### Metadata → UI, end-to-end

The same catalogue drives three UX flows:

- **`machinerun` (console)** — if launched without `--dll`, prints a
  numbered `machine.list`, prompts `Select a machine:`, forwards
  the choice to `machine.start`.
- **`graphicsmachinerun` (SDL2)** — if launched without `--dll`,
  renders a selection screen in the SDL framebuffer (reuses the
  overlay's bitmap font). Arrow keys + Enter to pick; overlay
  toggle still opens the REPL.
- **`avaloniamachinerun` (Avalonia)** — the main window's **Machine**
  menu is auto-built from `IMachineCatalogue.Entries`, grouped by
  `Family`. Each entry fires `machine.start <id>`. A **Rescan**
  item calls `IMachineCatalogue.Rescan()`.

In all three runners, `--dll <path>` remains a first-class alternative
entry that bypasses the catalogue. The catalogue exists to make
discovery pleasant, not to gatekeep.

---

### Where files live

Both runners take their folders from one shared class, `Config/RetroCoreHome`, over RetroFrame's
`AppFolders.For("RetroCore")` (house UI guide section 17; Cli.Hosts references the
`RetroFrame.Storage` package for it: RetroFrame's folder code with no Avalonia in it, so retrocore-cli
gets no window toolkit; the desktop app gets the same package through `RetroFrame.Avalonia`). The
pointer file `%USERPROFILE%\RetroCore\data-root.json` names the data root (`AppFolders.Home`):
everything RetroCore keeps, in its own layout (`config.json` at the top, `Machines`, `Themes`,
`Exports`, `Cache`, `Downloads`, `Screenshots`). The hidden folder (`AppFolders.Data`,
`%LOCALAPPDATA%\RetroCore`) holds `Logs` and `crash.log` only. Both are handed to
`RetroCorePaths.UseFolders` at start, before any machine or log file is opened, and again after the
data root moved; every package asks `RetroCorePaths` (`GetRoot`, `GetSettingsRoot` (the data root
itself), `GetThemesRoot`, `GetExportsRoot`, `GetCacheRoot`, `GetDataRoot`, `GetLogsRoot`).
Machine folders come from each machine class's own description under `Machines`;
`AppFolders.Create` makes none. Emulation.Abstractions has no RetroFrame dependency, so for code
that never calls `UseFolders` (the tests of every package, small tools, the legacy `Emulated.*`
programs) `RetroCorePaths.ResolveUserDataRoot` reads the same pointer file itself, and only reads
it. It follows the one rule the programs follow: the environment variable `RETROCORE_HOME` when it
is set, else the folder the pointer file names, else `%USERPROFILE%\RetroCore` (`~/RetroCore`)
itself. (Until 2026-12-26 such code got the old platform folder, `GetPlatformRoot`, which is another
folder on Linux and macOS and never read the pointer file.)

`RetroCoreHome.OpenForThisProcess` reads `RETROCORE_HOME` too: when it is set, the folder it names is
opened for the run exactly as `--home` is (`AppFolders.ForOneRun`; the user's pointer file is neither
read nor written), and `Describe` / `DescribePointer` say the variable is in force. `--home` wins.

- First start with no pointer file, a fixed folder never used as a data root (no marker in it), and
  the old `Documents\RetroCore` there (asked from Windows with `SpecialFolder.MyDocuments`): it is
  taken over with `AppFolders.UseHome(folder, takeOver: true)`, which writes only its marker and
  the pointer file; nothing else is touched.
- A missing data root is reported (`RetroCoreHome.IsMissing`) and never made empty; the host asks Try
  again / Pick the folder / Use the default (the desktop app in a window before its main window,
  retrocore-cli on its console). The logs still go to the hidden folder meanwhile.
- `storage`, `storage.move`, `storage.home` (`Config/StorageCommandModule`) do the same work as
  Settings > Storage, for both runners and MCP. `MachineArchive.ForThisProcess` takes
  `AppFolders.Machines` and `AppFolders.Exports`.
- The pointer file replaced the `RETROCORE_ROOT` environment variable on 2026-12-04; nothing reads
  it any more. A test gives its own folders in code: `RetroCorePaths.UseFoldersUntilDisposed(home,
  hidden)`, or `RetroCoreHome.UseForThisProcess` with a `RetroCoreHome` over
  `new AppFolders("RetroCore", homeRoot, localRoot, oldRoot, freeSpace)` built on temporary roots.
  `RetroCoreHome.OpenForThisProcess` returns a home a test already gave and never reads or writes
  the user's folders then.
## IMachineSession lifecycle

`IMachineSession` owns exactly one machine instance at a time and
mediates attach/detach/switch. Every command that touches the
machine goes through `session.Current` (or — for async work — uses
`session.Current.WithMachineAccess(...)` to marshal onto the
machine thread).

```csharp
public interface IMachineSession
{
    MachineBase? Current { get; }
    MachineCatalogueEntry? CurrentEntry { get; }
    bool IsAttached { get; }

    Task AttachAsync(MachineCatalogueEntry entry, CancellationToken ct);
    Task DetachAsync(CancellationToken ct);
    Task SwitchAsync(MachineCatalogueEntry entry, CancellationToken ct);

    event MachineAttached? OnAttached;
    event MachineDetached? OnDetached;
}

public delegate void MachineAttached(MachineBase machine, MachineCatalogueEntry entry);
public delegate void MachineDetached(MachineBase machine, MachineCatalogueEntry entry);
```

### Detach semantics

Detach is an *orderly* shutdown, not a process kill:

1. Pause the CPU clock (`machine.Cpu.Stop()` or equivalent).
2. Flush peripherals (storage controllers, HDLC streams, audio
   mixer). Each capability interface that exposes a `FlushAsync()`
   is called; others get a synchronous best-effort.
3. Notify the DAP server (if running) via the **`terminated`
   event**. Default behaviour: keep the TCP listener open so a
   fresh `attach` can bind to the next machine. `dap.stop` remains
   available if the user wants to kill the listener explicitly.
4. Fire `OnDetached`, which deactivates machine-scoped
   `[CommandModule]`s via the normal `HostChanged` path.
5. Release the machine instance; the assembly stays loaded (no
   `AssemblyLoadContext.Unload` — reloading the same DLL is a
   `machine.rescan` concern, not a session concern).

### Switch = atomic detach + attach

`SwitchAsync` is the primitive the Avalonia "Machine" menu and the
`machine.switch` command both use. It's not just detach-then-attach
sequenced in user code: it's a framework primitive so observers
(Avalonia's menu rebuilder, the REPL's prompt, the DAP bridge) see
exactly one transition, not two. `OnAttached` fires with the new
machine; `OnDetached` fires for the old one; both happen under the
session's internal lock so no command can observe a null
`session.Current` mid-swap.

---

## Cli framework integration layer

Each runner grows the same wiring block at startup, after it has
loaded the machine DLL and before it enters its main loop:

```csharp
// 1. Build the service container (DI — minimal, no MEDI required)
var services = new RunnerServiceCollection();
services.Add<ICommandOutputSink>(new HostOutputSink());   // host-specific
services.Add<ICommandPrompter>(new HostPrompter());       // host-specific
services.Add<IInteractiveHelp>(new HostHelp());           // host-specific (optional)
services.Add<IDisplaySurface>(new HostDisplaySurface());  // host-specific
services.Add<ILogBridge>(new LoggerBridge());             // adapts Logger

// 2. Build the machine catalogue (reflection-scans --machines-path dirs)
var catalogue = new MachineCatalogue(discoveryPaths);
catalogue.Rescan();
services.Add<IMachineCatalogue>(catalogue);

// 3. Build the registry, discover every loaded assembly's [CommandModule]s
var registry = new CommandRegistry();
foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
    registry.DiscoverFromAssembly(asm);

// 4. Create the machine session — not attached yet; modules stay dormant
var session = new MachineSession();
services.Add<IMachineSession>(session);

// 5. Wire the dispatcher and scripting
var dispatcher = new CommandDispatcher(registry);
var scriptHost = new ScriptHost(dispatcher, services.Get<ICommandPrompter>());

// 6. Register built-ins (help/exit/echo/display/machine/script/debug)
registry.AddModule(new CoreCommandModule(registry, host: host, interactiveHelp: …));
registry.AddModule(new DisplayCommandModule(services.Get<IDisplaySurface>()));
registry.AddModule(new MachineCommandModule(session, catalogue));
registry.AddModule(new ScriptCommandModule(scriptHost));
registry.AddModule(new DiagnosticsCommandModule(registry));

// 7. Bind context (the registry now watches for HostChanged on session attach)
var ctx = new RunnerContext(session, services);
registry.BindContext(ctx);

// 8. Pre-launch selection:
//      --dll <path>   → machine.start --dll <path>      (direct entry)
//      --id  <id>     → machine.start <id>              (catalogue entry)
//      (neither)      → runner-specific selection UX    (console list / SDL picker / Avalonia menu)
await SelectAndAttachAsync(args, dispatcher, ctx);

// 9. Run the startup script if one was given (after machine attach)
string? script = args.StartupScript ?? session.CurrentEntry?.DefaultStartupScript;
if (!string.IsNullOrEmpty(script))
    await scriptHost.ExecuteFileAsync(script, ctx, CancellationToken.None);

// 10. Enter the runner's UI loop (console REPL / SDL event pump / Avalonia app)
host.Run();
```

Only step 1, step 8, and step 10 differ between runners. Steps 2–7
and step 9 are identical — they go in a shared helper
`CliIntegrationBootstrap` in the **`RetroCore.Hosting.Machines`**
runtime package (not `Hosts.Abstractions`, which must stay
zero-dep), called by each runner's `Program.cs`.

---

## Three output streams

Unchanged from the earlier design discussion. Conflating these
produces an unusable waterfall.

| Stream | Produced by | Example | `MachineRunner` | `GraphicsMachineRunner` | `AvaloniaMachineRunner` |
|---|---|---|---|---|---|
| **Command output** | `ICommandContext.Output.Write*` | `"pong"`, mount confirmation, disassembly | Spectre-styled stdout | Dropdown overlay text | Dockable Command Window |
| **App trace** | `Logger.Log/Dbg/Warn/Err` | IRQ diagnostics, bus error traces | stderr or file | File only (never on framebuffer) | Dockable Log Window with level filter |
| **Machine I/O** | `ICharacterDevice` / `IStreamDevice` | ND-100 console, CP/M BDOS chars | stdout (via `IConsoleMachine`) | Dedicated on-framebuffer region | Dockable Terminal Window (one per device) |

Command-adjacent async events (breakpoint-hit, machine pause/resume,
connection accepted) land in the **Command** stream tagged `[async]`
so users can distinguish them from their own typed commands.

### Interfaces

```csharp
// Already shipped:
public interface ICommandOutputSink { /* WriteLine, WriteTable, WriteTree, … */ }

// New in Hosts.Abstractions:
public interface ILogBridge
{
    event LogEntryReceived? OnEntry;
    void Subscribe(LogLevel minimum);
    void Unsubscribe();
}

public delegate void LogEntryReceived(LogLevel level, string category, string message, DateTimeOffset at);
```

`ILogBridge` wraps the existing purpose-built `Logger` so multiple
UI surfaces can subscribe without each hand-wiring `Logger.OnLogDebugger`.

---

## IDisplaySurface — per-runner graphics handoff

The answer to "how does a command open graphics?" — each runner
registers an `IDisplaySurface` service appropriate to itself:

```csharp
public interface IDisplaySurface
{
    bool IsAvailable { get; }
    bool IsOpen { get; }
    void Open(MachineBase machine);
    void Close();
    event SurfaceOpened? OnOpened;
    event SurfaceClosed? OnClosed;
}
```

| Runner | `IDisplaySurface` implementation |
|---|---|
| `MachineRunner` | `NullDisplaySurface` (default) — `IsAvailable = false`. `display.open` returns an error. |
| `MachineRunner` (optional) | `ProcessLaunchDisplaySurface` — `Open(machine)` spawns `graphicsmachinerun --dll <same-dll>` as a child process. |
| `GraphicsMachineRunner` | `Sdl2DisplaySurface` — directly controls the SDL window already owned by the runner. `Open()` brings window to front; `Close()` hides it. |
| `AvaloniaMachineRunner` | `AvaloniaDisplaySurface` — targets a `Control` in the main window that hosts the machine's framebuffer. |

Built-in `display.*` commands (shipped in
`RetroCore.Commands.BuiltIn`):

```csharp
[CommandModule(Name = "display")]
public sealed class DisplayCommandModule
{
    private readonly IDisplaySurface _surface;
    public DisplayCommandModule(IDisplaySurface surface) { _surface = surface; }

    [Command("display.open")]
    public void Open(ICommandContext ctx) { /* delegate to _surface */ }

    [Command("display.close")]
    public void Close() => _surface.Close();

    [Command("display.status")]
    public void Status(ICommandContext ctx)
    {
        var t = new TableModel("Property", "Value");
        t.AddRow("available", _surface.IsAvailable ? "yes" : "no");
        t.AddRow("open",      _surface.IsOpen ? "yes" : "no");
        ctx.Output.WriteTable(t);
    }
}
```

No callbacks. No global main-routine hooks. Each runner's
`Program.cs` registers its own surface; the module uses whatever
was registered.

---

## Module discovery

Reflection scan at startup, inside `CliIntegrationBootstrap`:

```csharp
public static void DiscoverAllAssemblies(CommandRegistry registry)
{
    // Every assembly loaded into the process — includes the machine DLL
    // loaded via Assembly.LoadFrom, the DAP package if referenced, the
    // runner itself, Cli.BuiltInCommands, and so on.
    Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
    for (int i = 0; i < all.Length; i++)
    {
        registry.DiscoverFromAssembly(all[i]);
    }
}
```

Any `[CommandModule]`-annotated class in any loaded assembly is
registered. Machine-specific modules activate via
`RequireContextType` against the attached machine; inactive modules
stay invisible to help, completion, and dispatch.

### Constructor injection for module dependencies

Machine-specific modules often need the machine instance:

```csharp
// In src/Machines/Tiki/RetroCore.Machines.Tiki100 (a machine package)
[CommandModule(Name = "tiki100", RequireContextType = typeof(Tiki100Machine))]
public sealed class Tiki100CommandModule
{
    private readonly Tiki100Machine _machine;
    public Tiki100CommandModule(Tiki100Machine m) { _machine = m; }

    [Command("tiki100.keyboard.matrix")]
    public void DumpMatrix(ICommandContext ctx) { /* ... */ }
}
```

Framework extension needed: when `ReflectionDiscoverer.BuildModule`
can't use a parameterless constructor, it pulls arguments from
`ICommandContext.Services`. For the `Tiki100Machine` parameter it
asks the service container for a `Tiki100Machine` instance — which
the runner registered when it attached the machine.

---

## SDL2 dropdown overlay

Lives in `RetroCore.UI.Sdl2`. Owned by
`GraphicsMachineRunner` at startup.

### Layout

```
┌── SDL window (entire app) ────────────────────────┐
│ ▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄▄ │
│ cli> mount scsi0 0 disk.img                       │  ← dropdown overlay
│ Mounted disk.img into scsi0:0                     │     (toggles on F12)
│ [async] Breakpoint hit at PC=0x014A20             │
│ cli> _                                            │
│ ▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀▀ │
│                                                   │
│          [ machine framebuffer ]                  │
│                                                   │
└───────────────────────────────────────────────────┘
```

### Toggle key — F12

F12 is the default. Chosen over backquote (`` ` ``) because
backquote sits under the Escape key on US layouts but is a
dead-key / shifted-key on Norwegian, German, and French layouts,
making it unpredictable to type and trivially hijacked by a
machine that wants that keycode (VIC-20/C64 definitely do).
F12 is unused by every retro machine the runners currently target
and is the same key chosen below for `machinerun`'s mode toggle,
keeping muscle memory consistent across runners.

The key is configurable via `--cli-toggle-key <name>` on the runner
command line. A future per-machine override can sit in
`[Machine]` if a machine ever claims F12 for itself.

### Key wiring

The existing GraphicsMachineRunner keyboard path
(`SDL_KEYDOWN → SdlKeyTranslation → IInputMachine.KeyDown`) keeps
going to the machine by default. When the overlay is **open**,
keyboard events divert to the overlay's line reader. This adds one
fork in the event loop:

```csharp
// inside GraphicsMachineRunner's SDL event pump
if (overlay.IsOpen)
    overlay.HandleKeyEvent(sdlEvent);            // CLI mode
else if (sdlEvent.Key.Keysym.Sym == ToggleKey)   // default: SDLK_F12
    overlay.Open();                              // enter CLI mode
else
    translator.Translate(sdlEvent, input);        // send to machine
```

### Components

```
Sdl2DisplaySurface           : IDisplaySurface         (wraps existing SDL window)
Sdl2CommandOutputSink        : ICommandOutputSink      (writes to overlay ring buffer)
Sdl2CommandPrompter          : ICommandPrompter        (numbered-menu overlay + key read)
Sdl2ConsoleOverlay                                     (input reader + renderer, ring buffer)
```

The overlay is a text renderer — not SDL_ttf-heavy, a bitmap font
bundled with `Hosts.Sdl2` for minimal dependencies. Scrolling
history, tab completion via `ICommandDispatcher.GetCompletions`,
and history navigation (↑/↓, `!!`) all reuse the same line-editor
behaviour as the Console REPL, ported to work on top of SDL key
events instead of `System.Console.ReadKey`.

---

## MachineRunner CLI/machine-IO coexistence

`MachineRunner` hits a conflict `graphicsmachinerun` doesn't: the
machine's `IConsoleMachine` reads from stdin and writes to stdout,
**and** the CLI REPL reads from stdin and writes to stdout. They
can't both claim it at once.

Resolution: **mode-toggled terminal**, same ergonomic shape as the
SDL2 overlay.

```
┌── Terminal (host stdin/stdout) ───────────────────────────┐
│ machine mode (default)                                    │
│ > LIST                                                    │
│ 10 PRINT "HELLO"                                          │
│ 20 GOTO 10                                                │
│ > [F12]                                                   │
│ cli> mount disk disk.img                                  │
│ Mounted disk.img                                          │
│ cli> [F12]                                                │
│ > RUN                                                     │
│ HELLO                                                     │
│ HELLO                                                     │
└───────────────────────────────────────────────────────────┘
```

### Mechanics

- **Machine mode (default).** stdin bytes feed the machine's
  `ICharacterDevice`. stdout bytes come from the machine. Prompt,
  echo, line editing — all the machine's job. The CLI is idle.
- **CLI mode.** Entered by pressing **F12** (same key as the SDL2
  overlay). stdin bytes feed the CLI line reader instead; tab
  completion and history work. Machine output still prints (tagged
  `[machine]` if it would interleave with command output) so the
  user sees what the CPU is doing without losing the CLI prompt.
- **Exit CLI mode.** F12 again, or Ctrl-D on an empty line, or the
  built-in `exit` / Ctrl-C which quits the runner entirely.

The toggle lives in `ConsoleCliHost`: it already owns the line
reader and the output sink. It gains a `MachineIoBridge` that
streams the machine's `ICharacterDevice` through a single
`ICommandOutputSink` channel tagged with a mode flag. The sink
decides how to render the mode (e.g., `[machine]` prefix in CLI
mode, raw passthrough in machine mode).

`--cli-on-start` is a convenience flag that starts in CLI mode,
useful for running a startup script and inspecting the result
before handing the terminal to the machine.

### Alternative not chosen

A prefix character (`:cmd` → CLI, anything else → machine) was
considered but rejected: it interferes with any machine that
legitimately wants a colon as input (ed-style editors, CP/M
command line). F12 mode-toggle is a clean dedicated hotkey that
no retro-era target binds to.

---

## Avalonia surfaces

> **HISTORICAL DESIGN — the `RetroCore.Hosting.Machines.Avalonia`
> package described here was never built.** The Avalonia desktop host
> was instead realized as **`RetroCore.Desktop`**
> (`src/Apps/RetroCore.Desktop/`, `AssemblyName=retrocore`),
> which took a different substrate: it sits on the UI-neutral
> `RetroCore.Hosting` engine (machine on a background
> thread + thread-safe display/audio/input) rather than being a thin
> `Cli.Hosts` runner. The dock-based panel design, F12 console model,
> and command-surfacing ideas below still informed `UI.RetroCore` and
> are retained here as the original design reference.

Originally planned to live in `RetroCore.Hosting.Machines.Avalonia`, used
by the (never-built) `AvaloniaMachineRunner`.

### Docking framework — Dock.Avalonia

The panels below are tool windows in a **Dock.Avalonia** layout
(the `Dock` community library, MIT-licensed, actively maintained).
Dock.Avalonia gives VS-Code-style tool windows — tabs, splitters,
float/dock/hide, persisted layout in user settings — without
writing a window manager. Native Avalonia has no built-in docking;
the alternatives considered were free-floating child windows
(ugly on multi-monitor) and hand-rolled splitters (weeks of work).
Dock.Avalonia wins on all three axes we care about: flexibility
for the user, minimal integration code for us, persistable layout.

### Panels

| Panel | Data source | Rebuilt when |
|---|---|---|
| Main menu — **Machine** submenu | `IMachineCatalogue.Entries` grouped by `Family`; each item fires `machine.start <id>` | `IMachineCatalogue.OnChanged` fires (rescan, manual add) |
| Main menu — other submenus | `ICommandRegistry.GetActiveCommands(ctx)` grouped by `Category` | `OnActiveCommandsChanged` fires (new framework event — triggered by session attach/detach/switch) |
| Command Window (REPL) | Subscribed to `ICommandOutputSink` + command-adjacent async events | Never — it's a scrolling log |
| Log Window | Subscribed to `ILogBridge` with level filter | Never — it's a scrolling log |
| Terminal Window (one per `ICharacterDevice`) | Subscribed to the character device | Created when device attaches |
| Emulator display | `IGraphicsMachine.Display.GetDisplayBuffer()` polled at ~60 Hz | Every frame |

### Machine selection at launch

`AvaloniaMachineRunner` has no "command line first" story — when
launched without `--dll` or `--id`, the main window opens with the
**Machine** submenu populated from the catalogue, no machine
attached. The user clicks an entry; `machine.start <id>` fires;
the emulator display pane activates. This is the Avalonia analogue
of today's machine-selection window, but it's auto-generated from
metadata rather than being a hand-maintained list.

The **Machine** submenu also contains:
- **Switch to…** — submenu that fires `machine.switch <id>` (only
  enabled when a machine is attached).
- **Detach** — fires `machine.stop`.
- **Rescan** — fires `machine.rescan`.

### Form dialog — auto-generated from `IParameterDescriptor`

Map from `ParameterType` → Avalonia control:

| `ParameterType` | Control |
|---|---|
| `String` | `TextBox` |
| `Int` / `Long` | `NumericUpDown` |
| `Double` | `NumericUpDown` with decimal places |
| `Bool` | `CheckBox` |
| `Enum` | `ComboBox` populated from CLR enum names |
| `File` | `TextBox` + Browse button (`OpenFileDialog`) |
| `Directory` | `TextBox` + Browse button (`OpenFolderDialog`) |
| `HexAddress` / `DecAddress` / `OctAddress` | `TextBox` with radix-prefix validator |
| `Custom` | `TextBox` with auto-complete fed by the descriptor's `CompletionProvider` |

Options section in the same dialog, collapsed under "Options" by
default. Submit button validates required parameters and constructs
an `ICommandInvocation` that goes through the normal dispatcher.

### Async per-field validation

The framework gains an optional async validator on
`IParameterDescriptor`:

```csharp
public interface IParameterDescriptor
{
    // existing members…
    ValidateParameterAsync? ValidateAsync { get; }
}

public delegate Task<ParameterValidationResult> ValidateParameterAsync(
    object? value, ICommandContext ctx, CancellationToken ct);

public readonly record struct ParameterValidationResult(bool IsValid, string? ErrorMessage);
```

The form dialog calls `ValidateAsync` on blur/change with a short
debounce, displaying the error inline under the control. Commands
that don't set a validator get the old submit-and-show-error
behaviour. Keeps simple commands simple and lets
expensive-to-check commands (file existence, device availability,
port conflict) give feedback immediately in the UI without pushing
the cost onto every non-UI invocation path.

### `[CommandUi]` — override the auto-generated form

For commands where the auto-generated form isn't good enough (e.g.,
a complex mount dialog with disk-image metadata preview, or a
breakpoint editor with source-map navigation), the command author
ships a custom `Control` and references it by attribute:

```csharp
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class CommandUiAttribute : Attribute
{
    public Type ViewType { get; }   // must implement ICommandFormView
    public CommandUiAttribute(Type viewType) { ViewType = viewType; }
}

public interface ICommandFormView
{
    Task<ICommandInvocation?> ShowAsync(ICommandDescriptor descriptor, ICommandContext ctx);
}
```

`AvaloniaCommandFormDialog.ShowAsync(descriptor)` checks for
`[CommandUi]`:
- If present → instantiate `ViewType`, call its `ShowAsync`.
- If absent → fall back to the auto-generated form from parameter
  metadata.

The attribute lives in `RetroCore.Commands.Abstractions` so
commands can declare a custom view without referencing
`Cli.Hosts.Avalonia`. The `ViewType` only needs to be loadable at
runtime; `Cli.Hosts.Avalonia`'s dialog host uses reflection to
instantiate and call `ShowAsync`. SDL2 and Console runners simply
ignore `[CommandUi]` — they use the text-form path.

### Components

```
AvaloniaDisplaySurface                  : IDisplaySurface
AvaloniaCommandOutputSink               : ICommandOutputSink     (writes to REPL pane)
AvaloniaCommandPrompter                 : ICommandPrompter       (ContentDialog for menus)
AvaloniaInteractiveHelp                 : IInteractiveHelp        (tree-navigation dialog)
AvaloniaMenuBarBuilder                                            (rebuilds main menu on events)
AvaloniaCommandFormDialog                                         (one dialog, any descriptor)
AvaloniaReplPane                                                  (dockable command window)
AvaloniaLogPane                                                   (dockable log window)
AvaloniaTerminalPane                                              (dockable per-device terminal)
```

Deferred / optional (listed so the architecture doesn't preclude
them, not scheduled in the phase list):

- Command palette (Ctrl+Shift+P fuzzy search).
- Pinned command toolbar.
- Per-command hotkey binding.

---

## DAP as a Cli module

Per scope: DAP is a command contributor, not a separate channel.
A new package `src/Debugger/RetroCore.Debugger.Dap.Cli`
ships:

```csharp
[CommandModule(Name = "dap", Description = "DAP server control")]
public sealed class DapCommandModule
{
    private readonly DapServer _server;
    public DapCommandModule(DapServer s) { _server = s; }

    [Command("dap.start")]
    public void Start([Opt(Name = "port", DefaultValue = 4711)] int port) => _server.Start(port);

    [Command("dap.stop")]
    public void Stop() => _server.Stop();

    [Command("dap.status")]
    public void Status(ICommandContext ctx) { /* render status table */ }
}
```

DAP is then controllable from any runner the user chose — console
REPL, SDL2 overlay, Avalonia command window — without any
runner-specific wiring beyond referencing the Dap.Cli package.

---

## Startup flow

Identical pattern across all three runners:

```
Program.Main(args)
  ├─ parse args        → { dllPath?, machineId?, machineArgs, startupScript?, machinesPaths[] }
  ├─ build service container with runner-specific sinks and surface
  ├─ build IMachineCatalogue; Rescan() across --machines-path / env / exe-dir / ~/Documents paths
  ├─ new CommandRegistry + DiscoverAllAssemblies → picks up:
  │       • Cli.BuiltInCommands's modules (core/machine/display/script/diagnostics)
  │       • DAP package's module (if referenced)
  │       • runner-provided modules (if any)
  │       (machine-package [CommandModule]s are picked up later, on attach)
  ├─ new MachineSession (not attached yet); register in service container
  ├─ bind a neutral context so machine.* commands work before any machine attaches
  │
  ├─ MACHINE SELECTION — decision tree:
  │    --dll <path>         → dispatcher.Invoke("machine.start --dll " + path + " -- " + machineArgs)
  │    --id  <id>           → dispatcher.Invoke("machine.start " + id + " -- " + machineArgs)
  │    (neither)            → runner-specific selection UX:
  │                             MachineRunner          → numbered list on stdout; prompt for pick
  │                             GraphicsMachineRunner  → SDL-rendered grid; arrows + Enter
  │                             AvaloniaMachineRunner  → skipped — window opens, user picks from Machine menu
  │
  │    machine.start internally:
  │       Assembly.LoadFrom → find MachineBase subclass → ctor → IConfigurableMachine?ConfigureFromArgs
  │       session.AttachAsync(entry)  → HostChanged fires → machine-scoped modules activate
  │       assembly is now loaded → ReflectionDiscoverer picks up new [CommandModule]s
  │
  ├─ startup script (AFTER attach):
  │       explicit --script  → scriptHost.ExecuteFileAsync(path)
  │       else if entry.DefaultStartupScript set → run that
  │       else → skip
  │
  └─ enter runner-specific UI loop:
         MachineRunner           → ConsoleCliHost.RunAsync() (mode-toggled machine ↔ cli)
         GraphicsMachineRunner   → SDL event pump with Sdl2ConsoleOverlay bolted on
         AvaloniaMachineRunner   → Avalonia Application.Run() (machine may still be null)
```

Machine default scripts: `[MachineDescriptor(DefaultStartupScript = …)]`
is what's picked up when no explicit `--script` was given. Keeps
today's "default script per machine" behaviour.

### Discovering machine-package command modules *after* attach

Machine-package `[CommandModule]` classes live inside the machine
DLL. That DLL isn't loaded into the process until `machine.start`
calls `Assembly.LoadFrom`. So reflection discovery runs again after
attach — incrementally, against just the newly-loaded assembly —
and adds any modules that declared
`RequireContextType = typeof(ThatMachine)`. The `HostChanged` event
then activates them against the attached context. Non-machine-DLL
modules (built-ins, DAP) were already discovered at startup and
aren't re-scanned.

---

## Build layout

```
src/Hosting/RetroCore.Hosting.Abstractions/
  src/
    IDisplaySurface.cs
    IMachineSession.cs
    IMachineCatalogue.cs
    MachineCatalogueEntry.cs
    ILogBridge.cs
    IRunnerServiceCollection.cs   — minimal DI shim interface (no MEDI dependency)
    Delegates.cs                  — SurfaceOpened / SurfaceClosed / LogEntryReceived / MachineAttached / MachineDetached / CatalogueChanged
  tests/

src/Hosting/RetroCore.Hosting.Machines/
  src/
    Catalogue/
      MachineCatalogue.cs         — 5-path scanner, reads [Machine] attributes
      MachineCatalogueScanner.cs  — per-DLL reflection scan helper
    Session/
      MachineSession.cs           — AttachAsync / DetachAsync / SwitchAsync under internal lock
    Display/
      NullDisplaySurface.cs       — IsAvailable = false fallback
    Services/
      RunnerServiceCollection.cs  — Dictionary-backed IRunnerServiceCollection
    Bootstrap/
      CliIntegrationBootstrap.cs  — shared steps 2-7 + step 9 helper
  tests/

src/UI/RetroCore.UI.Sdl2/
  src/
    Sdl2DisplaySurface.cs
    Sdl2CommandOutputSink.cs
    Sdl2CommandPrompter.cs
    Overlay/
      Sdl2ConsoleOverlay.cs
      OverlayInputReader.cs
      OverlayRenderer.cs
      BitmapFont.cs
  tests/

src/Hosting/RetroCore.Hosting.Machines.Avalonia/   ── NEVER BUILT (planned tree below); realized instead as src/Apps/RetroCore.Desktop/
  src/
    AvaloniaDisplaySurface.cs
    AvaloniaCommandOutputSink.cs
    AvaloniaCommandPrompter.cs
    AvaloniaInteractiveHelp.cs
    Surfaces/
      AvaloniaMenuBarBuilder.cs
      AvaloniaCommandFormDialog.axaml(.cs)
      AvaloniaReplPane.axaml(.cs)
      AvaloniaLogPane.axaml(.cs)
      AvaloniaTerminalPane.axaml(.cs)
  tests/

src/Debugger/RetroCore.Debugger.Dap.Cli/
  src/
    DapCommandModule.cs
  tests/

src/Apps/MachineRunner/            — existing, extended with Cli wiring
src/Apps/GraphicsMachineRunner/    — existing, extended with Cli wiring + overlay
Nuget/Tools/AvaloniaMachineRunner/    — new sibling
  Program.cs
  MainWindow.axaml(.cs)
  AvaloniaMachineRunner.csproj
```

---

## Phased implementation

Each phase is independently shippable and green at its boundary.

1. **Framework extensions** — add `IDisplaySurface` / `IMachineSession` /
   `IMachineCatalogue` / `MachineCatalogueEntry` / `ILogBridge` /
   `CliIntegrationBootstrap` / `ICommandFormView` /
   `ValidateParameterAsync` / `[CommandUi]` to new
   `Cli.Hosts.Abstractions` and `Cli.Abstractions` as appropriate;
   add `CommandRegistry.OnActiveCommandsChanged` event to `Cli.Core`;
   add incremental `DiscoverFromAssembly` support; extend
   `ReflectionDiscoverer` to pull constructor arguments from
   `ICommandContext.Services`.
2. **Machine catalogue + `MachineDescriptor` attribute** — add
   `[Machine]` to `Emulation.Abstractions`; implement
   `MachineCatalogue` with the five discovery paths; unit-test with
   synthetic DLLs in a temp dir.
3. **`machine.*` + `display.*` built-ins** — add `MachineCommandModule`
   and `DisplayCommandModule` to `Cli.BuiltInCommands` with
   `NullDisplaySurface` fallback. Integration tests against a stub
   surface and stub catalogue.
4. **Decorate existing machines with `[Machine]`** —
   additive; machines without the attribute still work via `--dll`
   direct entry but don't appear in the catalogue.
5. **MachineRunner Cli integration** — extend `src/Apps/MachineRunner`
   so its bootstrap calls `CliIntegrationBootstrap` and its main loop
   becomes `ConsoleCliHost.RunAsync()` with the mode-toggle between
   machine I/O and CLI. Numbered-list selection UX when `--dll` /
   `--id` omitted.
6. **Hosts.Sdl2 package** — `Sdl2DisplaySurface`,
   `Sdl2CommandOutputSink`, `Sdl2CommandPrompter` without the overlay
   yet. Unit tests.
7. **Sdl2 overlay + selection screen** — dropdown input/output,
   F12 toggle key, tab completion, menu rendering. SDL-rendered
   machine-selection screen when launched without `--dll` / `--id`.
   Unit tests for the ring buffer and the line reader.
8. **GraphicsMachineRunner Cli integration** — wire the overlay into
   the existing SDL event pump. Keyboard-divert logic. Machine I/O
   pinned region if applicable.
9. **Hosts.Avalonia package** — the full surface set: display
   surface, sinks, prompter, menu builder (incl. `Machine` submenu),
   REPL pane, log pane, terminal pane, form dialog (with
   `[CommandUi]` override + async validator). Dock.Avalonia layout.
   This is the largest single phase.
10. **AvaloniaMachineRunner** — new executable under `Nuget/Tools/`.
    Program.cs does the same DLL-loading dance as the other runners;
    wires Avalonia surfaces; `Application.Run()`. Machine may be
    null at launch — main menu's Machine submenu is the attach path.
11. **DAP.Cli package** — ship `DapCommandModule`, testable with a
    stubbed DapServer. Detach-time behaviour: `terminated` event,
    listener stays open.
12. **Per-machine command modules** — incremental. Each machine that
    adopts the new ecosystem gains a `[CommandModule]` class in its
    package. Doesn't block anything above.

Optional later phases:

- Avalonia command palette / toolbar / hotkey binding.
- MachineRunner's `ProcessLaunchDisplaySurface` so `display.open` in
  a console session can spawn `graphicsmachinerun` as a child.
- Machine snapshot / state-save commands (framework-agnostic; any
  of the three runners gains them).

---

## Answering the "no callback" requirement

The user stated: *"today the architecture for opening the SDL2
window is not the way I like it — with callback from CLI to some
main routine — so we need to design this better."*

That complaint was about the legacy `Emulated.UI.SDL2` + `RetroCore`
combo, which had a `_commandParser.SetEmuExecuteCallback(action)`
hook where the console exe registered a closure the CLI could fire.
The new architecture solves this in three layers:

1. **Process boundary.** In 95% of use cases the user picks
   `machinerun` or `graphicsmachinerun` at launch time. No
   mid-process transition, no callback, no main-routine hook.
2. **Service abstraction.** When a transition matters, it happens
   through `IDisplaySurface` resolved from
   `ICommandContext.Services`. The command asks the service; the
   service was registered by the runner at startup. Nobody calls
   back into a global.
3. **Explicit command.** `display.open` is a first-class command
   with metadata — it appears in help, tab-completes, shows up in
   Avalonia's menu, and is scriptable. Not a hidden callback.

---

## Resolved decisions

| Question | Decision | Notes |
|---|---|---|
| Overlay toggle key | **F12** in SDL2 overlay and MachineRunner mode-toggle | Configurable per-runner via `--cli-toggle-key`. Avoids backquote's dead-key status on Norwegian/German/French layouts. |
| MachineRunner stdin conflict | **F12 mode-toggle** between machine-IO and CLI modes | Mirrors SDL2 ergonomics. Rejected `:` prefix (retro CP/M-era software uses colons). |
| Avalonia dock framework | **Dock.Avalonia** | MIT, actively maintained, VS-Code-style tool-window model, persisted layout. Alternatives (free-floating windows, hand-rolled splitters) were worse on flexibility/effort. |
| DAP + machine lifecycle (detach) | Orderly shutdown: pause CPU → flush peripherals → **`terminated` event, listener stays open** → deactivate modules → release instance | `dap.stop` remains available for explicit listener kill. |
| Form-dialog validation | **`ValidateParameterAsync` delegate on `IParameterDescriptor`** + per-field inline errors with debounce | Opt-in: commands without a validator get submit-and-show-error. |
| Custom forms for complex commands | **`[CommandUi(typeof(CustomView))]`** attribute + `ICommandFormView` interface | Falls back to auto-generated form when attribute absent. SDL2/Console runners ignore the attribute. |
| Runtime machine swap | **`IMachineSession.SwitchAsync(entry, ct)`** as a framework primitive (atomic) | Observers see one transition, not two. Backs the `machine.switch` command and the Avalonia "Switch to…" menu. |
| Machine discovery | **`IMachineCatalogue`** scanning `--machines-path`, `RETROCORE_MACHINES`, `<exe>/Machines/`, `~/Documents/RetroCore/Machines/`, plus already-loaded assemblies | `--dll <path>` still works as direct-entry bypass. |

---

## What this architecture is not

- **Not a Phase-7 port of `Emulated.Debugger`.** That phase is
  cancelled; see memory `feedback_cli_framework_scope.md`.
- **Not a replacement for the existing runners.** It extends them.
  Existing `machinerun Machines.CPM80.dll -- ./zork ZORK1.COM`
  continues to work unchanged; the new commands are additive.
- **Not a unification into one executable.** Three separate
  executables, one per UI personality, each small and focused.
