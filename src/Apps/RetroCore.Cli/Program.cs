//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.HostControl;
using RetroCore.Hosting.Machines.Display;
using RetroCore.Hosting.Machines.Mcp;
using RetroCore.Hosting.Machines.Tips;
using RetroCore.UI.Sdl2;
using RetroCore.UI.TextOverlay;
using RetroCore.UI.TextOverlay.Selection;
using RetroCore.Cli;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Hosting.Gamepads;
using SDL3;

// ── Command-line flag parsing ───────────────────────────────────────────
// --dap[=PORT] — bind the DAP TCP listener at process startup. When set
//   together with --machine, also flips the DAP session into
//   wait-for-client mode: the auto-started machine is held at entry
//   until the connected IDE issues "continue", mirroring nd100x's
//   --debugger + stopAtEntry behaviour.
// --machine <id> — programmatically run `machine.create <id>` after
//   bootstrap so the host comes up with a machine already paused and
//   (when --dap is also set) ready for a debugger to attach.
// --full-speed — run the machine as fast as the host can instead of at its
//   rated clock. 'machine.speed full|normal' changes it live, and a machine's
//   startup-<id>.cli script can carry that line to make it that machine's setting.
// --memory-limit <MB> — pause the running machine when this program uses that much memory
//   (default 4096). 'memory.limit 8192' changes it live, also from a startup-<id>.cli script.
// --help / -h — print the flags and exit.
// --force-diagnostic — Mac IIci only: ground VIA1 PA0 before the CPU runs so
//   the ROM enters its serial diagnostic Test Manager instead of booting
//   normally. Requires --machine macIIci.
// --mcp[=PORT] — bind the MCP TCP server (default 46000, or the
//   RETROCORE_MCP_PORT environment variable when set) so an LLM can connect
//   and drive the CLI command surface (cli_run / cli_commands / cli_output)
//   via Model Context Protocol. Independent of --dap; the two listen on
//   different ports and serve different protocols. Port precedence:
//   --mcp=PORT  >  RETROCORE_MCP_PORT env  >  built-in default.
// Console output on a thread of its own, before anything is written: from here on Console.Write,
// Console.Error.Write, the log and the text console only queue their text, so no thread of this
// program (the machine thread, the window thread, the main loop of a run with no window) can be
// held by the console. A Windows console holds every write while text is selected in its window,
// and one mouse click starts a selection (QuickEdit). Measured 2026-12-10: after a click in the
// console window of a run with no window, the main thread stood inside its console write and the
// machine's screen with it. See ConsoleOutputQueue.
RetroCore.Hosting.Machines.Console.ConsoleOutputQueue.InstallOnConsole();

// Register the pcap Ethernet backend so a machine's net=pcap option (set via --args or a
// saved per-machine config) resolves to a real host adapter. The host owns the pcap
// dependency; machines reference only the abstraction.
RetroIO.Network.Pcap.PcapEthernetBackend.RegisterFactory();
// The built-in NAT (net=nat, the net.nat command): no native part, no admin rights.
RetroIO.Network.Nat.NatEthernetBackend.RegisterFactory();
// Links to other emulators (net=tcp:HOST:PORT, listen, hub, udp; the net.link command).
RetroIO.Network.Ethernet.EthernetLinks.RegisterFactories();
RetroCore.Network.DialUp.SlipDialUpService.RegisterFactory();

// Feed the generic config's "ethernet-adapters" dynamic option (and the `net devices`
// command) with the REAL host adapters present on this box.
RetroCore.Abstractions.Machines.MachineOptionValueProviders.Register(
    "ethernet-adapters",
    RetroIO.Network.Pcap.PcapEthernetBackend.ListDeviceLabels);

// The start options: one shared reader for both programs (StartOptions in Cli.Hosts), so every
// option means the same here and in the window app. A wrong or missing value stops the program
// with the message before anything starts (Ronny, 2026-12-04).
// The Mac IIci package adds its own small table of options (MacIIciStartOptions.Options).
RetroCore.Hosting.Machines.Config.StartOptions startOptions = RetroCore.Hosting.Machines.Config.StartOptions.Parse(
    args, RetroCore.Machines.MacIIci.MacIIciStartOptions.Options);
if (startOptions.Help)
{
    Console.Write(RetroCore.Hosting.Machines.Config.StartOptions.HelpText(
        RetroCore.Hosting.Machines.Config.StartHost.CommandLine, RetroCore.Machines.MacIIci.MacIIciStartOptions.Options));
    return 0;
}
if (startOptions.Problems.Count > 0)
{
    for (int pi = 0; pi < startOptions.Problems.Count; pi++)
    {
        Console.Error.WriteLine("[retrocore-cli] " + startOptions.Problems[pi]);
    }
    Console.Error.WriteLine("[retrocore-cli] Not started. 'retrocore-cli --help' lists the options.");
    return 1;
}

bool dapEnabled = startOptions.Dap;
// The DAP port: --dap=PORT, else the saved one (dap-port, read below once the home is known), else 4712.
int dapPort = RetroCore.Debugger.Dap.Server.DapAutoStartHelper.DefaultPort;
bool mcpEnabled = startOptions.Mcp;
const int McpDefaultPort = 46000;
int mcpPort = McpDefaultPort;
// The default port may come from the environment so the stdio bridge (which
// reads the same RETROCORE_MCP_PORT) and this host agree without editing the
// launch line. An explicit --mcp=PORT below still overrides it. Without either,
// the saved port (mcp-port, read below once the home is known) is used.
bool mcpPortFromEnvironment = false;
{
    string? mcpEnvPort = Environment.GetEnvironmentVariable("RETROCORE_MCP_PORT");
    if (!string.IsNullOrWhiteSpace(mcpEnvPort)
        && int.TryParse(mcpEnvPort, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int mcpEnvPortVal)
        && mcpEnvPortVal >= 0 && mcpEnvPortVal <= 65535)
    {
        mcpPort = mcpEnvPortVal;
        mcpPortFromEnvironment = true;
    }
}
string? autoMachineId = startOptions.MachineId;
string? machineArgs = startOptions.MachineArgs;   // --machine-args "<switches>": given to the machine at create.
bool fullSpeedArg = startOptions.FullSpeed;       // --full-speed: run as fast as the host can (machine.speed full)
int memoryLimitArg = startOptions.MemoryLimitMegabytes > 0 ? startOptions.MemoryLimitMegabytes : RetroCore.Common.Memory.MemoryLimitMonitor.DefaultLimitMegabytes; // --memory-limit <MB> (memory.limit <MB>)
string? logToArg = startOptions.LogTo;            // --log-to console,file,nats: where the emulator log goes (log.dest)
string? logFileArg = startOptions.LogFile;        // --log-file <path>: the file for the 'file' destination (log.file)
string? natsServerArg = startOptions.NatsServer;  // --nats-server <url>: the NATS server for the 'nats' destination (log.nats)
string? natsSubjectArg = startOptions.NatsSubject; // --nats-subject <topic>: the NATS topic (log.nats)
// --script <path> (or -f <path>): console script run at launch (paused, before the run, with
// --machine). Without it, <program name>.ini beside the program runs the same way when there is one
// (Ronny, 2026-12-09: -f wins, so the .ini is skipped when -f is given).
string? startupScriptArg = startOptions.Script ?? ProgramIniScript();
// --dap-cpu <name>[=<port>] (repeatable): a per-CPU DAP server for a NON-primary CPU (the C128's
// z80, an attached lle1571 drive's drive8, ...), applied after the machine is created.
System.Collections.Generic.IReadOnlyList<string> dapCpuSpecs = startOptions.DapCpuSpecs;

// Where RetroCore keeps its files (2026-12-04, house UI guide section 17), before any machine or
// log file is opened: the shared RetroCoreHome over RetroFrame's AppFolders, the same as the
// desktop app. The pointer file %USERPROFILE%\RetroCore\data-root.json names the data root; the
// first start with no pointer takes over the old Documents\RetroCore (writes its marker and the
// pointer, copies nothing).
// --home <folder> (Docker: a folder mounted from outside) is the data root for this run only: the
// pointer file is neither read nor written. The folder was checked when the command line was read.
// Without --home, the environment variable RETROCORE_HOME names the data root for this run in the
// same way when it is set (2026-12-26: one rule for every operating system, the programs and the
// tests alike; RetroCoreHome.OpenForThisProcess reads it). --home wins over the variable.
if (startOptions.Home != null)
{
    RetroCore.Hosting.Machines.Config.RetroCoreHome given = RetroCore.Hosting.Machines.Config.RetroCoreHome.OpenGivenForThisProcess(System.IO.Path.GetFullPath(startOptions.Home.Trim('"').Trim()));
    if (given.IsMissing)
    {
        Console.Error.WriteLine("[retrocore-cli] " + given.MissingMessage());
        return 1;
    }
}
else
{
    RetroCore.Hosting.Machines.Config.RetroCoreHome home;
    try
    {
        home = RetroCore.Hosting.Machines.Config.RetroCoreHome.OpenForThisProcess();
    }
    catch (InvalidOperationException ex) when (Environment.GetEnvironmentVariable(RetroCore.Abstractions.Paths.RetroCorePaths.HomeEnvironmentVariable) != null)
    {
        // RETROCORE_HOME is set to something that is not a full path: said in one line, not started.
        Console.Error.WriteLine("[retrocore-cli] " + ex.Message);
        return 1;
    }
    if (home.StartNote != null)
    {
        Console.WriteLine("[retrocore-cli] " + home.StartNote);
    }
    if (home.IsFromVariable)
    {
        // Said at every start, so nobody wonders why their own data folder is not the one in use.
        Console.WriteLine("[retrocore-cli] The data folder is " + home.Home + ": the environment variable "
            + RetroCore.Abstractions.Paths.RetroCorePaths.HomeEnvironmentVariable + " names it for this run. The pointer file is not read.");
    }
    if (home.IsMissing && home.IsGivenForRun)
    {
        // The folder the variable names is not there. As with --home nothing is made in its place,
        // and there is nothing to choose: the choices below would change the user's pointer file.
        Console.Error.WriteLine("[retrocore-cli] " + home.MissingMessage());
        return 1;
    }
    if (home.IsMissing)
    {
        // A missing data root (a drive unplugged): ask on the console, as the desktop app asks in a
        // window. Nothing is made in its place. Without a console to ask on, stop and say why.
        Console.Error.WriteLine("[retrocore-cli] " + home.MissingMessage());
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("[retrocore-cli] Not started. Plug the drive in, or start retrocore-cli in a console to choose.");
            return 1;
        }
        while (home.IsMissing)
        {
            Console.Write("[retrocore-cli] 1 = Try again, 2 = Pick the folder, 3 = Use the default, Enter = quit: ");
            string? choice = Console.ReadLine();
            string? problem;
            if (choice == "1")
            {
                problem = home.TryAgain();
            }
            else if (choice == "2")
            {
                Console.Write("[retrocore-cli] The folder where the data folder is now: ");
                problem = home.PickHome(Console.ReadLine() ?? string.Empty);
            }
            else if (choice == "3")
            {
                home.UseDefaultHome();
                problem = null;
            }
            else
            {
                return 1;
            }
            if (problem != null) Console.Error.WriteLine("[retrocore-cli] " + problem);
        }
        RetroCore.Hosting.Machines.Config.RetroCoreHome.UseForThisProcess(home);
        Console.WriteLine("[retrocore-cli] The data folder is " + home.Home + ".");
    }
}

// The settings shared with the window app (config.json and preferences.txt at the top of the data
// root), read now the data root is known: the saved DAP and MCP ports and log choices are used unless
// a start option gives its own (Ronny, 2026-12-04), and the saved speed further down.
RetroCore.Hosting.Machines.Config.AppSettings appSettings = new RetroCore.Hosting.Machines.Config.AppSettings();
dapPort = startOptions.DapPort ?? appSettings.SavedDapPort() ?? dapPort;
if (startOptions.McpPort.HasValue) mcpPort = startOptions.McpPort.Value;
else if (!mcpPortFromEnvironment && appSettings.SavedMcpPort() is int savedMcpPort) mcpPort = savedMcpPort;
logToArg ??= appSettings.SavedText(RetroCore.Hosting.Machines.Config.AppSettings.LogToKey);
logFileArg ??= appSettings.SavedText(RetroCore.Hosting.Machines.Config.AppSettings.LogFileKey);
natsServerArg ??= appSettings.SavedText(RetroCore.Hosting.Machines.Config.AppSettings.NatsServerKey);
natsSubjectArg ??= appSettings.SavedText(RetroCore.Hosting.Machines.Config.AppSettings.NatsSubjectKey);

// Where the emulator log goes: the same shared call the desktop app and 'log.dest' use. Any of
// the four flags (or saved choices) turns logging set-up on; --log-to defaults to the console then.
if (logToArg != null || logFileArg != null || natsServerArg != null || natsSubjectArg != null)
{
    if (!RetroCore.Common.Logger.TryParseDestinations(logToArg ?? "console", out RetroCore.Common.Logger.LogDestination logOutputs))
    {
        // --log-to was checked when the command line was read, so this is the saved choice:
        // say so and keep logging to the console rather than not starting.
        Console.Error.WriteLine("[retrocore-cli] The saved log-to in " + appSettings.PreferencesPath
            + " is not a list of console, trace, file, nats or off: '" + logToArg + "'. Logging to the console.");
        logOutputs = RetroCore.Common.Logger.LogDestination.Console;
    }
    RetroCore.Logging.Nats.LogOutputs.Apply(logOutputs, logFileArg, natsServerArg, natsSubjectArg);
}

// Window or not (Ronny, 2026-12-09: one program that starts SDL only when a picture is needed; the
// machine decides). With --console there is never a window, with --window always one; with neither,
// the machine is built first and asked (WindowNeeded, below): a window when it has a screen, the
// terminal when it has only a console (WindowNeeded says which counts). SDL is started only in
// OpenWindow, so a run with no window never loads SDL's video part (a container has no display).
bool noWindowForced = startOptions.NoWindow;
bool windowForced = startOptions.ForceWindow && !noWindowForced;
bool windowed = false;

// The window title: the program's name first, as the desktop app's window says "RetroCore", then
// the running machine's name, the key this window takes for itself, and the machine's own first
// key hint (MachineTitle, shared with the desktop app). Nothing about one particular machine is
// written here: until 2026-12-10 the title said "F11+A = abort (Sun L1-A)" for every machine; that
// text now comes from the Sun machines' own metadata. Also the title the mouse-capture note goes
// back to. It is built again in the window loop when the machine changes.
const string WindowProgramName = "RetroCore (retrocore-cli)";
const string WindowHostKeys = "F12 toggles CLI";
// What the title adds while the machine has the mouse, and while it waits for a click to get it.
const string MouseCapturedTitle = " — mouse captured, " + RetroCore.Hosting.Machines.Input.PointerCapture.ReleaseHint;
const string MouseFreeTitle = " — " + RetroCore.Hosting.Machines.Input.PointerCapture.ClickHint;
string baseWindowTitle = RetroCore.Hosting.Machines.Session.MachineTitle.Build(WindowProgramName, WindowHostKeys, null);

const int WindowWidth = 960;
const int WindowHeight = 600;

IntPtr window = IntPtr.Zero;
IntPtr renderer = IntPtr.Zero;
const int lineHeight = Sdl2TextPainter.CharHeight + 2;

// Why SDL's sound part did not start, or empty.
string soundProblem = string.Empty;

// Starts SDL and makes the (hidden) window and its renderer. True when it worked, else why not, for
// the user. No failure here ends the program: it goes on in the terminal.
bool OpenWindow(out string problem)
{
    problem = string.Empty;
    try
    {
        // Linux: X11 first, as this program always did, Wayland when there is no X server. Under
        // Wayland a program cannot place its own window. SDL_VIDEO_DRIVER still decides when it is set.
        if (OperatingSystem.IsLinux()) SDL.SetHint(SDL.Hints.VideoDriver, "x11,wayland");
        if (!SDL.Init(SDL.InitFlags.Video | SDL.InitFlags.Events))
        {
            problem = "SDL3 could not start its window part (" + SDL.GetError() + ")";
            return false;
        }
    }
    catch (DllNotFoundException ex)
    {
        // It is inside the published program; a computer SDL3 is not built for ends here.
        problem = "the library SDL3 could not be loaded (" + ex.Message + ")";
        return false;
    }

    // Sound by itself: a computer without a sound system still gets the window.
    if (!SDL.InitSubSystem(SDL.InitFlags.Audio)) soundProblem = SDL.GetError();

    window = SDL.CreateWindow(
        baseWindowTitle,
        WindowWidth, WindowHeight,
        // Made HIDDEN and shown just before the main loop, so it never stands on screen without its
        // messages being read: Windows greys out a shown window that answers nothing for 5 s ("Not
        // responding" on the first click). Measured 2026-12-09, when the window was still made at
        // the start: it gave no answer from 1.9 s to past 6 s, the thread inside
        // CliIntegrationBootstrap.PreloadReferencedAssemblies. Now the window is made only after
        // the machine is built, and only the picture, lamp row and sound setup lie between.
        SDL.WindowFlags.Hidden | SDL.WindowFlags.Resizable);
    if (window == IntPtr.Zero)
    {
        problem = "SDL3 could not make the window (" + SDL.GetError() + ")";
        SDL.Quit();
        return false;
    }

    renderer = SDL.CreateRenderer(
        window,
        // SetRenderVSync is never called: with it, SDL_RenderPresent waits for the screen refresh, and on
        // Windows Direct3D 9 (SDL2 then) did that wait through the desktop compositor (dwmapi). That wait was caught taking
        // over 5 s (2026-12-09, a hung-window dump of an S/370 run: the window thread inside
        // SDL_RenderPresent, then d3d9, the display driver and dwmapi), and the window answers no
        // messages while it waits, so Windows greyed it out. The main loop paces itself instead
        // (WindowFrameMs, at the end of the loop).
        // null: the first way to draw that works here, the graphics card or else the processor.
        null);
    if (renderer == IntPtr.Zero)
    {
        problem = "SDL3 could not draw in the window (" + SDL.GetError() + ")";
        SDL.DestroyWindow(window);
        window = IntPtr.Zero;
        SDL.Quit();
        return false;
    }

    SDL.SetRenderDrawBlendMode(renderer, SDL.BlendMode.Blend);
    SDL.SetWindowPosition(window, (int)SDL.WindowPosCentered(), (int)SDL.WindowPosCentered());
    SDL.StartTextInput(window);
    windowed = true;
    return true;
}

// ── Cli bootstrap ────────────────────────────────────────────────────────
CliBootstrapResult? bootRef = null;
OverlayCompleter completer = (text, caret) =>
{
    if (bootRef == null) return Array.Empty<string>();
    IReadOnlyList<CompletionItem> items = bootRef.Dispatcher.GetCompletions(text, caret, bootRef.Context);
    List<string> labels = new List<string>(items.Count);
    for (int i = 0; i < items.Count; i++) labels.Add(items[i].Label);
    return labels;
};

Sdl2OverlayState overlay = new Sdl2OverlayState(scrollbackCapacity: 1000, completer: completer);
Sdl2ScrollbackSink sink = new Sdl2ScrollbackSink(overlay.Scrollback);
// Script questions (SHOWMENU menus, yes/no, a missing value): asked on the terminal with no window,
// first on the console itself (a start script) and then through the no-window session.
HostPrompter prompter = new HostPrompter(Environment.CurrentManagedThreadId, overlay, sink);
// 'help' typed at cli> is a menu; from a script or the MCP port it is text, as 'help <command>' always is.
TypedHelp typedHelp = new TypedHelp(prompter.ShowHelp, alsoForOneCommand: false);
bool exitRequested = false;
InputModeState inputMode = new InputModeState();
BackgroundVisibilityState bgVisibility = new BackgroundVisibilityState();
// One DAP debug session shared by every debugger command module. The
// generic DebugCommandModule resolves it through IDapRequestSink; the
// transport-control DapCommandModule resolves it as DapDebugSession. Both
// see the SAME session — attaching twice to the same machine would fail,
// and running two sessions would mean a TCP client and a CLI command
// couldn't see each other's breakpoints. RunnerServiceCollection.AddByRuntimeType
// registers the instance under every non-system interface it implements,
// so a single ExtraServices entry makes it visible as both types.
RetroCore.Debugger.Dap.Server.DapDebugSession dapSession =
    new RetroCore.Debugger.Dap.Server.DapDebugSession();
// Owner of the PER-CPU DAP sessions (one TCP port per non-primary CPU). The
// primary CPU keeps `dapSession` on the default port; this coordinator serves
// the C128's Z80 / an attached LLE-1571 drive's 6502 on their own ports when
// enabled via `--dap-cpu` or the `dap.cpu.*` CLI commands. Registered in
// ExtraServices so DapCpuCommandModule resolves the SAME instance.
RetroCore.Debugger.Dap.Server.MultiCpuDapCoordinator dapCpuCoordinator =
    new RetroCore.Debugger.Dap.Server.MultiCpuDapCoordinator();

// The engine runs the machine on its own thread (Ronny, 2026-12-09). Before, this program ran the
// machine inside the window loop below, so a slow slice of the machine - the speed limiter
// sleeping, a busy timer chip - stopped the window answering and Windows greyed it out. Now the
// window thread only reads input and draws the frames the engine publishes; the engine drains the
// input queue, the paste queue, console bytes, printers and Ethernet on its own thread, the same
// engine the desktop app uses (RetroCore.Hosting.Machines.Engine.EngineHost holds the shared wiring).
RetroCore.Hosting.EmulationEngine engine = new RetroCore.Hosting.EmulationEngine(dapSession);
// The saved speed choice (appSettings, above) when --speed / --full-speed are not given, as the
// window app does.
engine.FullSpeed = fullSpeedArg || appSettings.SavedFullSpeed();
engine.MachineMayStartAtFullSpeed = startOptions.SpeedPercent <= 0; // --speed holds every machine
{
    int savedSpeed = appSettings.SavedSpeedPercent();
    engine.SpeedPercent = startOptions.SpeedPercent > 0 ? startOptions.SpeedPercent
        : (savedSpeed > 0 ? savedSpeed : RetroCore.Machines.Base.MachineBase.DefaultSpeedPercent);
}
// Drip-feed queue for clipboard paste into latch-based machines (Apple I / II): the engine's, which
// it ticks on the machine thread. kb.type / kb.paste reach it through the host's services.
PasteQueue pasteQueue = engine.PasteQueue;

// SDL clipboard source — registered as IClipboardSource so the
// cross-host KeyboardCommandModule (`kb.paste`) can resolve it. The
// host's right-click handler still calls SDL clipboard directly (it's
// inside SDL host code anyway).
// The window is decided only after the machine is built, so the clipboard is the desktop's once
// SDL is started and the program's own before that, or for a whole run with no window
// (HostClipboard, at the end of this file).
RetroCore.Hosting.Abstractions.IClipboardSource clipboardSource = new HostClipboard();

// Console auto-attach — when a machine implements IConsoleHost but not
// IGraphicsMachine (CPM80, future Apple I serial mode, ND-100 console-only
// boot, etc.), wire a Vt100 renderer to its primary console so the host
// window paints the VT100 framebuffer instead of falling back to "Press F12".
// IGraphicsMachine takes precedence — Sun-3 + Mac SE/30 keep their own
// native framebuffers; their serial ports become available via console.*
// commands in a later wave.
ConsoleAutoAttach consoleAttach = new ConsoleAutoAttach();

// Tracks transports the user has wired up via `console.attach`. The
// registry survives across machine attach/detach but is drained when
// a machine detaches so a stale TcpListener doesn't outlive its port.
ConsoleTransportRegistry consoleTransports = new ConsoleTransportRegistry();

// Game pads and the keyboard joystick, through the shared controller code (see
// src/docs/architecture/controller-input-design.md). The SDL3 pad reader fills the
// engine's inbox on this thread, once per frame; the engine's router maps the pads and the keyboard
// joystick keys onto the attached machine's controller ports on the machine thread. The reader
// starts SDL3's gamepad part itself.
GamepadInbox gamepads = engine.Gamepads;
ControllerRouter controllers = engine.Controllers;
// Game pads need SDL; they are started with the window (StartGamepads), so a run with no window has
// none (virtual pads still work).
SdlGamepadReader? gamepadReader = null;
// Virtual pads (controller.virtual.* commands, MCP too) write into the same inbox, so the
// router reads them like the SDL3 pads.
VirtualGamepads virtualPads = new VirtualGamepads(gamepads);
void StartGamepads()
{
    gamepadReader = new SdlGamepadReader(gamepads);
    gamepadReader.Log += msg => sink.WriteLine("[gamepad] " + msg);
    if (gamepadReader.Start(out _))
    {
        sink.WriteLine("[gamepad] " + gamepadReader.OpenCount + " game pad(s) connected at startup.");
    }
}
// The host keys sent to the router as keyboard joystick keys, so each goes up the same way it
// went down even if the switch changed in between.
bool[] controllerKeysDown = new bool[256];
// Character keys whose key-down went to the machine although text input is on (Alt held, see
// KEYDOWN): their key-up goes too, even when Alt is let go first, so the key is never left held.
bool[] charKeysDownPassed = new bool[256];
// Keeps the keys that released the mouse from the machine.
RetroCore.Hosting.Machines.Input.ReleaseKeyGuard releaseKeys = new RetroCore.Hosting.Machines.Input.ReleaseKeyGuard();

// MCP server objects, created unconditionally so `mcp.start` works even
// without the --mcp flag. The server's tools are registered after bootstrap
// (the bridge needs boot.Dispatcher / boot.Context); starting the TCP
// listener is what --mcp / mcp.start actually do. Each LLM-issued command runs
// under the engine lock (EngineHost.RegisterMcp), so it never races the machine
// thread. mcpControl is the service McpCommandModule resolves to drive
// mcp.status / mcp.start / mcp.stop.
RetroCore.Commands.Mcp.McpServer mcpServer = new RetroCore.Commands.Mcp.McpServer(
    new RetroCore.Commands.Mcp.McpServerOptions
    {
        ServerName = "retrocore-cli",
        ServerVersion = "1.0.0",
        Instructions = "Drive the RetroCore CLI. Use cli_commands to discover commands, "
            + "cli_run to execute one (e.g. 'machine.list', 'machine.start dragon32', 'cpu.pc'), "
            + "and cli_output to read recent screen/scrollback output.",
    });
RetroCore.Hosting.Machines.Mcp.McpServerControl mcpControl =
    new RetroCore.Hosting.Machines.Mcp.McpServerControl(mcpServer, mcpPort);

// Host-debug bridge — backs the `host.*` commands (HostDebugCommandModule).
// Screenshot capture is deferred onto this main-loop thread; keystroke
// injection goes straight through SDL_PushEvent in the command itself.
HostDebugBridge hostDebug = new HostDebugBridge();

// SDL3 implementation of the shared host-control contracts (key injection / overlay / capture).
// The host.* COMMANDS live in RetroCore.Hosting.Machines now; only these mechanics are SDL-specific.
// Its keys go into SDL's event queue, so with no window it refuses them (Sdl2HostControl.WindowReady).
Sdl2HostControl hostControl = new Sdl2HostControl(hostDebug, overlay);

// Made with no window; the window is handed over when it is opened (after the machine is built).
Sdl2DisplaySurface displaySurface = new Sdl2DisplaySurface();

// Which display of a multi-display machine (C128 VIC 40-col = 0, VDC 80-col = 1) the window paints.
// The display.* commands write this; the render loop reads it. Default 0 = primary.
DisplaySelectionState displaySel = new DisplaySelectionState();

// Saved settings and setups, the same files and the same start path as the desktop app: every
// machine the machine.* commands attach gets its board's setup in use (options, cards, printers,
// controllers, port connections, cartridge and disks) before its CPU runs, and keeps its BIOS
// settings in that setup's folder. Before 2026-11-18 this program started every machine with no
// saved settings at all. The root is the data folder opened above (RetroCoreHome): --home, else the
// environment variable RETROCORE_HOME, else the folder the pointer file names, else the user's
// RetroCore folder. (The RETROCORE_ROOT variable this comment once named went away on 2026-12-04.)
RetroCore.Hosting.Machines.Config.MachineStartSettings startSettings = new RetroCore.Hosting.Machines.Config.MachineStartSettings(
    new RetroCore.Abstractions.Printing.PrinterSettingsKeeper(),
    new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper())
{
    Store = new RetroCore.Hosting.Machines.Config.MachineConfigStore(RetroCore.Hosting.Machines.Config.MachineConfigStore.ResolveRoot(null)),
};
RetroCore.Machines.Base.MachineBase.NvramDirectoryForProgram = startSettings.NvramFolderFor;

// The shared host: the command stack around the engine, with the machine-thread hooks, and every
// machine the session attaches (by --machine, a typed command or MCP) attached to the engine.
// It adds the run control (machine.run / pause / speed), the engine itself, its paste queue, the
// debug session, the console rule and the saved settings to the services below.
RetroCore.Hosting.Machines.Engine.EngineHost engineHost = new RetroCore.Hosting.Machines.Engine.EngineHost(
    engine,
    new RetroCore.Hosting.Machines.Engine.EngineHostOptions
    {
        OutputSink = sink,
        Prompter = prompter,
        Help = typedHelp,
        DisplaySurface = displaySurface,
        ConsoleLogFile = startOptions.ConsoleLog,
        ExitRequested = () => exitRequested = true,
        // Host-scoped state for ctor-injected command modules: InputCommandModule (inputMode),
        // KeyboardCommandModule (clipboardSource), BackgroundCommandModule (bgVisibility),
        // McpCommandModule (mcpControl); HostDebugCommandModule resolves hostDebug + overlay for
        // the host.* commands. Sdl2AudioInputs gives the shared audio.input command SDL's recording
        // devices (nothing is opened until one is chosen).
        // With no window the SDL parts (key injection, recording devices) are left out.
        // The recording devices answer "not available" while SDL's audio part is not started.
        ExtraServices = new object[] { inputMode, bgVisibility, dapCpuCoordinator, clipboardSource, consoleTransports, mcpControl, hostDebug, hostControl, overlay, displaySel, virtualPads, new RetroCore.UI.Sdl2.Sdl2AudioInputs() },
        // The engine tells the machine which input mode the window is in, so a machine in text
        // mode drops the physical Shift key (it makes its own per character).
        TextInputModeSource = () => inputMode.TextInputEnabled,
    },
    dapSession,
    consoleAttach,
    startSettings);
CliBootstrapResult boot = engineHost.Boot;
RetroCore.Hosting.Abstractions.IMachineRunControl runControl = engineHost.RunControl;
bootRef = boot;

// settings / settings.favourite / settings.speed: the settings shared with the window app.
boot.Registry.AddModule(new RetroCore.Hosting.Machines.Config.AppSettingsCommandModule(appSettings));

// The memory limit (the guard shared with the desktop app). It checks on its own thread; the frame
// loop below carries out what is due (a warning, or pausing the machine), so the machine is only
// ever touched on this thread.
RetroCore.Hosting.Machines.Session.MemoryLimitGuard? memoryGuard = boot.Services.Get<RetroCore.Hosting.Machines.Session.MemoryLimitGuard>();
string memoryMessage = string.Empty;      // the last message, shown on the picture
ulong memoryMessageUntil = 0;             // until then (a warning), or while paused by the limit
if (memoryGuard != null)
{
    memoryGuard.Monitor.LimitMegabytes = memoryLimitArg;
    memoryGuard.Start();
}

// --dap: bind the TCP listener now so a debugger can connect before
// (or instead of) anyone typing `dap.start` interactively. When the
// user also passed --machine, flip the session into wait-for-client
// mode so the auto-attached machine is held at entry.
if (dapEnabled)
{
    bool wait = autoMachineId != null;
    try
    {
        RetroCore.Debugger.Dap.Server.DapAutoStartHelper.Start(dapSession, dapPort, wait);
        sink.WriteLine("DAP listening on localhost:" + dapSession.TcpPort
            + (wait ? "  (waiting for client — machine paused at entry)" : ""));
    }
    catch (Exception ex)
    {
        sink.WriteError("DAP autostart failed: " + ex.Message);
    }
}

// --machine: run `machine.create <id>` programmatically so the host
// boots straight into the requested machine. machine.create (not
// machine.start) is the deliberate choice — it leaves the auto-tick
// off so the DAP session can hold the CPU at entry when WaitForClient
// is set. Without --dap, the user can `machine.run` from the CLI when
// ready.

long linesBeforeStart = overlay.Scrollback.TotalAppended;
if (autoMachineId != null)
{
    // machine.create with the --setup the command line names (StartOptions.MachineCreateCommand,
    // the same text the window app uses).
    ICommandResult mr = boot.Dispatcher.InvokeText(startOptions.MachineCreateCommand()!, boot.Context);

    if (!mr.Success && !string.IsNullOrEmpty(mr.ErrorMessage))
    {
        sink.WriteError("Auto-start machine '" + autoMachineId + "' failed: " + mr.ErrorMessage);
    }
    else
    {
        // Mac IIci ships no embedded ROM — LoadRom must be called post-construction
        // (its parameterless ctor only wires the chip graph). The catalogue attaches
        // via Activator.CreateInstance (parameterless ctor), so the host loads the
        // firmware here from the player's media root:
        //   <RetroCore home>\Machines\Macintosh\ROMs\
        // The "Macintosh" leaf matches the machine's [Machine(FolderName)]; the
        // "ROMs" sub-directory is appended by the [MediaDirectory(Firmware)] walk
        // inside TryLoadRomFromDirectory. Without this the 68030 fetches a zeroed
        // reset vector and marches through empty RAM. (Self-loading machines like
        // Sun-3 resolve their PROM in-ctor; the Mac IIci can't because its tests
        // construct through the same parameterless ctor and LoadRom is not
        // idempotent — so the host owns the load instead.)
        if (boot.Session.Current is RetroCore.Machines.MacIIci.MacIIciMachine macForRom)
        {
            string romRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome("Macintosh");
            if (macForRom.TryLoadRomFromDirectory(romRoot))
            {
                // Re-latch the MC68030 reset vector now that the ROM bytes are
                // installed — it only resolves into the ROM mirror after LoadRom.
                macForRom.Reset();
                sink.WriteLine("[retrocore-cli] Mac IIci ROM loaded from " + romRoot + "\\ROMs.");
            }
            else
            {
                sink.WriteError("[retrocore-cli] No checksum-0x368CADFE Mac IIci ROM under "
                    + romRoot + "\\ROMs — the machine will not boot.");
            }

            // --mac-model / --mac-monitor / --force-diagnostic: checked before start, applied here
            // by the Mac IIci package (MacIIciStartOptions), the same code the window app calls.
            System.Collections.Generic.List<string> macNotes = RetroCore.Machines.MacIIci.MacIIciStartOptions.Apply(
                macForRom, startOptions.Result);
            for (int ni = 0; ni < macNotes.Count; ni++) sink.WriteLine("[retrocore-cli] " + macNotes[ni]);
        }
        else if (RetroCore.Machines.MacIIci.MacIIciStartOptions.AnyGiven(startOptions.Result))
        {
            sink.WriteError("[retrocore-cli] --force-diagnostic, --mac-model and --mac-monitor are for the Mac IIci (--machine macIIci); not applied.");
        }

        // The machine's own switches, before boot, for ANY machine that implements
        // IConfigurableMachine (Atari ST --monitor=/--rom=, BBC --econet-host=, C128 --column=80, ...):
        // the command line with the --machine-args switches last, in ONE call
        // (StartOptions.MachineSwitches, shared with the window app). The machine ignores tokens it
        // does not know; it only throws on a wrong value of one it knows.
        // With no switches the machine is not called, so it keeps the options saved for it.
        string[] machineSwitches = startOptions.MachineSwitches();
        if (machineSwitches.Length > 0
            && boot.Session.Current is RetroCore.Machines.Base.IConfigurableMachine configurableForBoot)
        {
            try
            {
                configurableForBoot.ConfigureFromArgs(machineSwitches);
                startSettings.RememberGivenArguments(configurableForBoot, machineSwitches);
                if (!string.IsNullOrEmpty(machineArgs)) sink.WriteLine("[retrocore-cli] Applied machine args: " + machineArgs);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                // InvalidOperationException: net=pcap on a computer without libpcap, or without the
                // right to use it. The machine runs on without its network card on a real network.
                sink.WriteError($"[retrocore-cli] {ex.Message}");
            }
            if (boot.Session.Current is RetroCore.Machines.Base.MachineBase { Ethernet.HostNetworkProblem: { } networkProblem })
            {
                sink.WriteError("[retrocore-cli] " + networkProblem);
            }
        }

        // --dap-cpu specs: now that the machine exists, spin up a per-CPU DAP
        // server for each requested non-primary CPU. Each spec is "<name>" or
        // "<name>=<port>". Errors (unknown CPU, single-CPU machine) are reported
        // but non-fatal — the primary DAP session is unaffected.
        if (mr.Success && dapCpuSpecs.Count > 0
            && boot.Session.Current is RetroCore.Machines.Base.MachineBase dapCpuMachine)
        {
            for (int si = 0; si < dapCpuSpecs.Count; si++)
            {
                string spec = dapCpuSpecs[si];
                // The spec was checked when the command line was read; port 0 => OS-assigned.
                RetroCore.Hosting.Machines.Config.StartOptions.SplitDapCpu(spec, out string cpuName, out int cpuPort);
                try
                {
                    int actual = dapCpuCoordinator.EnableCpu(dapCpuMachine, cpuName, cpuPort);
                    sink.WriteLine("DAP (CPU '" + cpuName + "') listening on localhost:" + actual + ".");
                }
                catch (Exception dcEx)
                {
                    sink.WriteError("[retrocore-cli] --dap-cpu '" + spec + "' failed: " + dcEx.Message);
                }
            }
        }
    }
}

// The command line's machine did not start (a --setup the board does not have, a board that is not
// there): said once the window is up, below.
bool startRefused = autoMachineId != null && boot.Session.Current == null;

// ── Window or terminal: the built machine decides ─────────────────────────
// Asked now, with the machine built and its switches applied but not yet run (machine.create leaves
// it paused), so taking a screen out still happens before its firmware looks for one.
object? builtMachine = boot.Session.Current;
bool windowWanted = !noWindowForced && (windowForced || builtMachine == null || WindowNeeded(builtMachine));
bool windowFailed = false;
if (windowWanted && !OpenWindow(out string windowProblem))
{
    windowFailed = true;
    Console.Error.WriteLine("[retrocore-cli] No window: " + windowProblem + ". The program goes on in this terminal, as with --console.");
}
if (noWindowForced || windowFailed)
{
    // --console on a machine that can run without its screen: take the screen and keyboard out,
    // as on a real one with neither plugged in, so it puts its console on the serial line itself.
    // The same when the window could not be opened.
    if (builtMachine is IScreenOptionalMachine screenOptional && screenOptional.HasScreen)
    {
        screenOptional.RemoveScreenAndKeyboard();
        engine.RefreshMachineDisplays();
        sink.WriteLine("[retrocore-cli] No window: the machine's screen and keyboard are taken out, so it uses its serial console.");
    }
}
else if (windowed)
{
    displaySurface.AttachWindow(window, open: true);
    StartGamepads();
    if (startRefused)
    {
        // The window has no picture to show and the reason is only in the closed cli> lines: open
        // them, and say it in the terminal too.
        RetroCore.UI.TextOverlay.ScrollbackLine[] startText = new RetroCore.UI.TextOverlay.ScrollbackLine[overlay.Scrollback.Capacity];
        int startTextCount = overlay.Scrollback.CopySince(linesBeforeStart, startText, out _);
        for (int li = 0; li < startTextCount; li++)
        {
            if (startText[li].Kind == RetroCore.UI.TextOverlay.ScrollbackLineKind.CommandError)
            {
                Console.Error.WriteLine("[retrocore-cli] " + autoMachineId + " was not started: " + startText[li].Text);
            }
        }
        overlay.Open();
    }
}
else
{
    sink.WriteLine("[retrocore-cli] The machine has no screen: its console is this terminal (--window opens a window).");
}
prompter.Windowed = windowed;

// With no window the machine's console is the terminal (console.show armed for the machine).
if (!windowed)
{
    consoleAttach.ShowConsole(null);
}

// The cli> command thread's work, in order: lines typed at cli> in the window, and before them the
// start scripts (see below). Started further down, with a window only.
System.Collections.Concurrent.BlockingCollection<CliWork> cliWork = new System.Collections.Concurrent.BlockingCollection<CliWork>();

// ── Startup scripts ───────────────────────────────────────────────────────
// Run while the machine is still PAUSED (machine.create), before it runs, so a `machine.mount …`
// script attaches media BEFORE the ROM scans for a startup disk: first the machine's own script,
// <MachineHome>/startup-<machine id>.cli (MachineStartupScript; the same file the desktop app
// runs), then --script <path>. The window app does the same in the same order (Ronny,
// 2026-12-04: --script runs in both programs while the machine is paused, before it starts).
// One per machine: a shared per-folder file put a System 7 floppy into a Macintosh 512K at every
// start. Without --machine, --script runs once start-up is done (further down).
// With a window they run on the cli> command thread once the window is up, so a SHOWMENU in them
// asks in the cli> overlay (on this thread, before the window loop, nothing could answer it); the
// machine stays paused until they are done and is started after them (StartMachineAfterScripts).
void RunMachineStartScripts()
{
    if (autoMachineId == null || boot.Session.Current == null) return;
    string? machineScript = null;
    try
    {
        machineScript = RetroCore.Hosting.Machines.Session.MachineStartupScript.Resolve(boot.Session.Current.GetType());
    }
    catch { /* folder-name resolution failed — no machine script */ }
    if (machineScript != null && System.IO.File.Exists(machineScript))
    {
        sink.WriteLine("[retrocore-cli] Running startup script: " + machineScript);
        boot.ScriptHost.ExecuteFile(machineScript, boot.Context);
    }
    if (startupScriptArg != null)
    {
        // The file was checked when the command line was read.
        string scriptToRun = System.IO.Path.GetFullPath(startupScriptArg);
        sink.WriteLine("[retrocore-cli] Running --script: " + scriptToRun);
        boot.ScriptHost.ExecuteFile(scriptToRun, boot.Context);
    }
}

if (!windowed)
{
    RunMachineStartScripts();
}

// --console-tcp: the machine's primary console also on a TCP port (Docker: docker run -p). Before
// the machine runs, so a client that connects early misses nothing the history ring does not keep.
if (startOptions.ConsoleTcpPort is int consoleTcpPort && boot.Session.Current != null)
{
    engineHost.RunCommand("console.attach " + RetroCore.Hosting.Machines.Console.ConsoleCommandModule.PrimaryPortAlias
        + " tcp:server:" + consoleTcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

// Auto-run the machine for a normal launch. machine.create deliberately leaves the tick OFF so a
// DAP client can hold the CPU at entry (see the --machine block above) — but WITHOUT a debugger
// that just leaves the machine paused on a black screen until the user types `machine.run`. So
// when no DAP client is being awaited, start it now — AFTER any startup script has mounted media —
// so `--machine <id>` simply boots and runs. (--dap keeps it paused; the IDE's "continue" runs it.)
void StartMachineAfterScripts()
{
    if (autoMachineId == null || dapEnabled || boot.Session.Current == null) return;
    runControl.SetAutoRun(true);
    sink.WriteLine(windowed
        ? "[retrocore-cli] Machine started (it was paused only while the start scripts ran) — press F12 for the CLI."
        : "[retrocore-cli] Machine started (it was paused only while the start scripts ran) — F12 for the cli> command line, 'exit' there quits.");
}

if (windowed)
{
    cliWork.Add(RunMachineStartScripts);
    cliWork.Add(StartMachineAfterScripts);
}
else
{
    StartMachineAfterScripts();
}

// Persistent session (battery-backed laptops: Commodore LCD, ...): the shared host turns it on and
// resumes the saved session when the machine attaches (EngineHost), the same in both programs.

// Register the MCP bridge tools now that the dispatcher + context exist. The
// bridge exposes cli_run / cli_commands / cli_output over the same dispatcher
// the interactive overlay uses; it sits beside DAP, it does not replace it.
// Commands arrive on a background socket thread and run under the engine lock
// (EngineHost.RegisterMcp), so they never race the machine thread. The server is
// started only when --mcp was passed; otherwise it stays dormant until `mcp.start`.
{
    // Scrollback reader for cli_output: the trailing maxLines of the overlay buffer as plain
    // text, oldest first. Copied in one go under the buffer's lock, because the machine thread
    // and the window thread write to it at the same time.
    RetroCore.Commands.Mcp.McpOutputReader outputReader = maxLines =>
    {
        RetroCore.UI.TextOverlay.ScrollbackBuffer buf = overlay.Scrollback;
        int want = maxLines < buf.Capacity ? maxLines : buf.Capacity;
        if (want < 0) want = 0;
        RetroCore.UI.TextOverlay.ScrollbackLine[] lines = new RetroCore.UI.TextOverlay.ScrollbackLine[want];
        int got = buf.CopyTail(want, lines, 0);
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        for (int i = 0; i < got; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(lines[i].Text);
        }
        return sb.ToString();
    };

    engineHost.RegisterMcp(mcpServer, outputReader);

    if (mcpEnabled)
    {
        try
        {
            int bound = mcpServer.StartTcp(mcpPort, startOptions.McpAllAddresses);
            sink.WriteLine("MCP listening on " + mcpControl.Where + bound + "  (cli_run / cli_commands / cli_output).");
        }
        catch (Exception ex)
        {
            sink.WriteError("MCP autostart failed: " + ex.Message + "  (try `mcp.start` with a free port).");
        }
    }
}

// Lines typed at cli> in the window run in order on a thread of their own, as the commands of
// the MCP port do (Ronny, 2026-12-11), so the window keeps drawing and reading keys while a
// command or a script waits: a script's SHOWMENU asks in this overlay and the next line typed
// answers it (OverlayChooser). The machine runs on its own thread in either case; a command
// that needs it runs under the engine lock, and afterwards the engine reads the machine's
// displays again (machine.start with options can change which screen chip it shows).
if (windowed)
{
    Thread typedLineThread = new Thread(() =>
    {
        while (cliWork.TryTake(out CliWork? work, Timeout.Infinite))
        {
            work();
        }
    })
    {
        IsBackground = true,
        Name = "cli> commands",
    };
    typedLineThread.Start();
}

overlay.OnLineSubmitted += line =>
{
    sink.AppendUserEcho("cli> " + line);
    if (string.IsNullOrWhiteSpace(line)) return;
    cliWork.Add(() => typedHelp.RunTyped(line, typed => engineHost.RunCommand(typed)));
};

sink.WriteLine(windowed
    ? "RetroCore (retrocore-cli)  —  F12 toggles the CLI."
    : "RetroCore (retrocore-cli), no window  —  F12 switches between the machine and cli>.");
sink.WriteLine("Type 'help' for commands, 'tips' for keyboard / paste / debug hints, 'machine.list' to pick a machine.");
// The CLI overlay starts CLOSED, always; F12 opens it (Ronny, 2026-12-10: "make it default off, F12
// to open"). It used to open at start when no machine was given with --machine, and then stayed
// over the picture of a machine started afterwards (by a script, over MCP, or typed at cli>).
// With no machine and the overlay closed the window says "Press F12 to open the CLI." (Render).
// Keyboard AND mouse/touch (the Commodore LCD app picker) go straight to the machine instead of
// the CLI's text-selection path.

// ── Layout + selection + framebuffer state (owned by the main loop) ────
// The audio.stats setting (off unless asked for), read by the sound-figures line in the loop.
RetroCore.Hosting.Machines.Audio.HostAudioPorts? hostAudioStats = boot.Services.Get<RetroCore.Hosting.Machines.Audio.HostAudioPorts>();
LayoutState layout = new LayoutState();
SelectionState selection = new SelectionState();
Sdl2FramebufferBlitter framebuffer = new Sdl2FramebufferBlitter(renderer);
// The machine's operator panel lamps along the bottom of the window (every machine with a panel,
// as the desktop app's toolbar strip; the machine's toolbar-panel option hides them).
Sdl2LampStrip lampStrip = new Sdl2LampStrip();
Sdl2TextPainter textPainter = new Sdl2TextPainter(renderer);
const int charWidth = Sdl2TextPainter.CharWidth;

// ── Audio — generic for any IAudioMachine. SDL's audio thread calls
//     the callback at the hardware's request rate, pulling samples
//     from the attached machine's mixer. When no machine is attached
//     (or the machine doesn't implement IAudioMachine) the callback
//     fills silence. Pacing: the audio callback drains samples at the
//     device rate, which — combined with the machine's per-instruction
//     sample emission — naturally throttles the CPU to real time for
//     machines whose sound chip is wired into the mixer.
const int AudioSampleRate = 44100;
const int AudioFrames = 512;
float[] audioRenderBuf = new float[AudioFrames * 2];

// The engine paces the machine to the sound device on the machine thread (its own back-pressure
// against the mixer's backlog), so this program no longer sleeps in its window loop for that.

// Audio pacing diagnostics: periodically log the mixer's real-time-pacing health so a garbled /
// silent chord can be diagnosed as UNDER-run (emulation slower than 44.1 kHz → gaps/silence) vs
// OVER-run (faster → ring drops → buzz). Logged at most ~every 2 s and only while something is
// worth reporting, so it never spams an idle machine. Only reads the mixer's counters.
int audioStatsFrameCounter = 0;
const int AudioStatsLogEveryFrames = 120;     // ~2 s at 60 FPS
long audioStatsLastUnderrun = 0;
long audioStatsLastOverrun = 0;

SDL.AudioSpec wantSpec = new SDL.AudioSpec
{
    Freq = AudioSampleRate,
    Format = SDL.AudioFormat.AudioF32LE,
    Channels = 2
};
// Kept until the stream is closed (GC.KeepAlive there): SDL calls it from its own thread.
SDL.AudioStreamCallback audioCallback = AudioCallback;
// No sound device with no window (SDL is not started): the engine paces the machine by the clock.
IntPtr audioStream = IntPtr.Zero;
if (windowed && soundProblem.Length == 0)
{
    SDL.SetHint(SDL.Hints.AudioDeviceSampleFrames, AudioFrames.ToString(System.Globalization.CultureInfo.InvariantCulture));
    audioStream = SDL.OpenAudioDeviceStream(SDL.AudioDeviceDefaultPlayback, in wantSpec, audioCallback, IntPtr.Zero);
    if (audioStream == IntPtr.Zero) soundProblem = SDL.GetError();
}
if (windowed && audioStream == IntPtr.Zero)
{
    sink.WriteError("The sound device could not be opened: " + soundProblem + " — running without sound.");
}
else if (windowed)
{
    SDL.GetAudioDeviceFormat(SDL.GetAudioStreamDevice(audioStream), out SDL.AudioSpec deviceSpec, out int deviceFrames);
    SDL.ResumeAudioStreamDevice(audioStream);
    sink.WriteLine("Audio: " + AudioSampleRate + " Hz, 2ch; the device runs at " + deviceSpec.Freq + " Hz, " + deviceSpec.Channels + "ch, buffer " + deviceFrames + " frames.");
}

// SDL asks for as many bytes as the device needs next (after changing the rate, when the device
// runs at another one).
void AudioCallback(IntPtr userdata, IntPtr stream, int additionalBytes, int totalBytes)
{
    const int FrameBytes = sizeof(float) * 2;
    int framesLeft = (additionalBytes + FrameBytes - 1) / FrameBytes;
    while (framesLeft > 0)
    {
        int frameCount = Math.Min(framesLeft, AudioFrames);
        framesLeft -= frameCount;
        // The engine's pump: the attached machine's mixer (set at attach), silence with none, and the
        // master volume / mute the audio.* commands set. It also records when the device last pulled,
        // which the engine's audio pacing reads.
        engine.Audio.Fill(audioRenderBuf, frameCount);
        ReadOnlySpan<byte> bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(audioRenderBuf.AsSpan(0, frameCount * 2));
        SDL.PutAudioStreamData(stream, bytes, bytes.Length);
    }
}

// Work the window thread must do itself (SDL is not safe from other threads): a machine can be
// attached or detached from the MCP thread or the engine thread now, so the handlers below queue
// their SDL calls here and the main loop runs them at the top of each pass.
System.Collections.Concurrent.ConcurrentQueue<WindowWork> windowWork = new System.Collections.Concurrent.ConcurrentQueue<WindowWork>();

// The help menu in the window: how much text fits, and where a command chosen in it goes. The line
// editor belongs to the window thread.
prompter.Layout = layout;
prompter.FillLine = text => windowWork.Enqueue(() => overlay.Editor.ReplaceLine(text));

// A machine left the engine (the shared host has saved its battery memory, let its printer and
// controller ports go and closed its port transports): free the picture texture so the next
// machine gets one at its own size, and drop what was queued for the old machine.
engineHost.OnMachineDetached += detachedMachine =>
{
    windowWork.Enqueue(() =>
    {
        framebuffer.Release();
        System.Array.Clear(controllerKeysDown);
    });
    engine.Invoke(() => pasteQueue.Clear());
};

// On attach: auto-size the SDL window so the machine's framebuffer
// fits at its natural aspect (native × XFactor × YFactor). The floor
// keeps the window usable when overlay is open — Dragon's native
// 512×384 window would be cramped with a 20-line scrollback.
//
// The handler is named so it can also run for a machine that is already attached when it is
// hooked up: `--machine <id>` creates its machine further up, before this point, and without that
// call the window kept its 960x600 start size, so a 1280x800 guest screen (the RISC-V desktop)
// showed only its middle, and the console screen, the joystick and the Mac ROM load were skipped.
RetroCore.Hosting.Machines.Engine.EngineHost.MachineAttachedToEngine onMachineAttached = (m, entry) =>
{
    // A fresh machine starts on its primary display; drop any display index left over
    // from a previous (possibly multi-display) machine so the window never shows a stale head.
    displaySel.ActiveIndex = 0;

    // With no window the terminal shows the machine's console: the console rule picks it from the
    // machine (IConsoleHost, its primary console), also for a machine that has a picture too. A
    // machine with no console has nothing to show here: said plainly, never a silent dead run.
    if (!windowed && consoleAttach.ShowConsole(null) == null)
    {
        sink.WriteError(NoConsoleMessage(entry?.Id ?? m.GetType().Name, windowFailed));
    }

    // The machine used last and the recent list, in the same config.json as the window app, which
    // records them when a machine starts there too.
    if (entry != null) appSettings.RecordMachineStarted(entry.Id);

    // One line about the help at the first start of a machine that has written help. The script the
    // program found itself (startupScriptArg from the .ini file) counts as --script.
    if (entry != null && startupScriptArg == null
        && RetroCore.Hosting.Machines.Config.MachineHelpAtStart.IsAllowed(startOptions)
        && RetroCore.Machines.Base.Help.MachineHelpText.Has(m.GetType())
        && appSettings.TakeHelpLine(entry.Id))
    {
        sink.WriteLine(RetroCore.Hosting.Machines.Config.MachineHelpAtStart.Line);
    }

    // The shared host has already attached the machine to the engine, which registers its console
    // ports as character devices and its activity lights (without that console.list is empty and
    // no transport can be put on a port), and has put the terminal renderer on its primary console
    // when it has no picture of its own.

    // Mac IIci ships NO embedded ROM — it must be loaded post-construction. The
    // --machine startup path (above) loads it explicitly BEFORE this handler is
    // subscribed, but an INTERACTIVE `machine.create macIIci` (typed at the CLI
    // or driven over MCP) attaches here with an empty ROM region — the 68030
    // then resets onto a zeroed bus and storms through garbage at PC=0xFFFFFFFF,
    // which hangs the host. Load the ROM (+ ADB firmware) here too, guarded by
    // IsRomLoaded so we never double-install (LoadRom is not idempotent).
    // Under the engine lock: the machine thread may already be running.
    if (m is RetroCore.Machines.MacIIci.MacIIciMachine macAttach && !macAttach.IsRomLoaded)
    {
        engine.Invoke(() =>
        {
            string macRomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome("Macintosh");
            if (macAttach.TryLoadRomFromDirectory(macRomRoot))
            {
                // Re-latch the MC68030 reset vector now the ROM bytes are installed —
                // it only resolves into the ROM mirror after LoadRom.
                macAttach.Reset();
                sink.WriteLine("[retrocore-cli] Mac IIci ROM loaded from " + macRomRoot + "\\ROMs.");
            }
            else
            {
                sink.WriteError("[retrocore-cli] No checksum-0x368CADFE Mac IIci ROM under "
                    + macRomRoot + "\\ROMs — the machine will not boot.");
            }
        });
    }

    // Surface machine lifecycle transitions in the Cli overlay. The most
    // important case: a CP/M program calls BDOS function 0 (P_TERMCPM)
    // and the machine moves to Halted — without this hook the user just
    // sees the screen freeze with no feedback. Also catches HLT, bus
    // faults, debugger pauses, and clean reset-vector exits. We only
    // surface transitions to Halted / Paused — the per-frame Stopped ↔
    // Running churn would spam the scrollback.
    if (m is RetroCore.Machines.Base.MachineBase mbAttached)
    {
        mbAttached.OnRunStateChanged += (prev, curr, reason) =>
        {
            if (curr != RetroCore.Machines.Base.MachineRunState.Halted
                && curr != RetroCore.Machines.Base.MachineRunState.Paused) return;
            string label = curr.ToString().ToLowerInvariant();
            string suffix = string.IsNullOrEmpty(reason) ? "." : ": " + reason + ".";
            sink.WriteLine("[machine] " + (entry?.Id ?? "machine") + " " + label + suffix);
        };
    }

    // The window is sized from the picture the machine really draws (see pictureSizedFor in the
    // main loop), not from the machine list's screen size: the list can differ from the chip
    // (TDV 2200: list 640x350, picture 720x350), and a window sized from it squeezed the picture
    // by a fraction and blurred the text (2026-12-09).
    // The engine gives the machine's controller ports the game pads and the keyboard joystick.
};
engineHost.OnMachineAttached += onMachineAttached;
// --machine created its machine further up, before this handler was hooked: run it for that one
// too, or the window keeps its 960x600 start size and a 1280x800 guest shows only its middle.
if (boot.Session.Current is RetroCore.Machines.Base.MachineBase alreadyAttached)
{
    onMachineAttached(alreadyAttached, boot.Session.CurrentEntry);
}

// --console --machine: a machine with no console is not run at all (it only has a picture, and there
// is no window to show it in). Plan step 3, 2026-12-09.
int exitCode = 0;
if (!windowed && autoMachineId != null && boot.Session.Current != null && consoleAttach.CurrentConsole == null)
{
    Console.Error.WriteLine("[retrocore-cli] " + NoConsoleMessage(autoMachineId, windowFailed));
    mcpServer.Stop();
    engineHost.Dispose();
    return 1;
}

// --script without --machine: run it now that start-up is done (the window app does the same once
// its window is up). With --machine it ran above, while the machine was paused.
// With a window it runs on the cli> command thread, so its menus ask in the overlay.
void RunLateScript()
{
    string scriptToRun = System.IO.Path.GetFullPath(startupScriptArg!);
    sink.WriteLine("[retrocore-cli] Running --script: " + scriptToRun);
    boot.ScriptHost.ExecuteFile(scriptToRun, boot.Context);
}

if (autoMachineId == null && startupScriptArg != null)
{
    if (windowed) cliWork.Add(RunLateScript);
    else RunLateScript();
}

// The machine thread starts here, after the startup scripts and the attach handlers are in place.
// From now on the machine is only touched on that thread or under the engine lock.
engineHost.Start();

// ── Main loop ────────────────────────────────────────────────────────────
// This thread reads window events, queues input for the engine, and draws the frames the engine
// publishes. It never runs the machine, so the window keeps answering however long a slice of the
// machine takes.
bool running = true;
// Host mouse button state, forwarded to the attached IPointerInputMachine (e.g. the Mac
// IIci ADB mouse) while the CLI overlay is closed. SDL fires motion and button events
// separately, so we keep the held-button state here and pass it with every MovePointer.
bool hostMouseBtn1 = false;
bool hostMouseBtn2 = false;
// Sub-pixel remainder carried between mouse-motion events when converting
// host-window pixel deltas into emulated guest-screen pixels (see the blitter's
// MapHostDeltaToGuest — mirrors Hatari's window-scale correction). Without the
// conversion the guest cursor races ahead of the host pointer, the OS cursor
// then leaves the window on one side, and the emulated cursor sticks in a corner.
double mouseRemX = 0;
double mouseRemY = 0;
// Latches the first per-frame machine Run() exception so a throwing machine surfaces ONE
// diagnostic line instead of a silent black screen (see the tick loop below).
// The console last handed to the engine as the place typed keys go.
IMachineConsole? inputConsoleSet = null;
// The console renderer last handed to the engine as a terminal display (console.show on a machine
// with a picture of its own), and the frames the window drew last pass.
IDisplayChip? terminalSurfaceSet = null;
RetroCore.Hosting.FrameBufferExchange? framesShown = null;
// The picture size (times its pixel-aspect factors) the window was last sized for; 0 = not yet.
// The window is sized once per new picture size, so a size the user drags to stays.
int pictureSizedForW = 0;
int pictureSizedForH = 0;
// The guest switching its machine off (IGuestPowerOff), taken after each frame's run below.
RetroCore.Hosting.Machines.Session.GuestPowerOffWatcher? guestPowerOff = boot.Services.Get<RetroCore.Hosting.Machines.Session.GuestPowerOffWatcher>();
// Mouse capture (TODO item 16), shared with the desktop app: a click in the picture (or moving into
// it, or never: the choice saved in Settings) captures the mouse
// (SDL relative mouse mode: pointer hidden and held, motion still reported); Ctrl+Alt+G or
// losing focus releases it. The title says how to get it back, and the picture shows it for 3 s.
RetroCore.Hosting.Machines.Input.PointerCapture? pointerCapture = boot.Services.Get<RetroCore.Hosting.Machines.Input.PointerCapture>();
ulong mouseHintUntil = 0;
// For the window title: its mouse part now, and the machine the title was last built for (the
// window loop builds it again when another machine, or none, is there).
string mouseTitle = string.Empty;
object? titledMachine = null;
// With no window there is no pointer to capture: the capture has no lock and never happens.
if (pointerCapture != null && windowed)
{
    pointerCapture.HostLock = new SdlPointerLock(window);
    pointerCapture.Take = appSettings.SavedMouseTake();
    pointerCapture.OnCaptureChanged += captured =>
    {
        sink.WriteLine(captured
            ? "Mouse captured by the machine. " + RetroCore.Hosting.Machines.Input.PointerCapture.ReleaseHint + "."
            : pointerCapture.ReleasedText());
        if (!captured && (hostMouseBtn1 || hostMouseBtn2))
        {
            // The machine saw a button go down; what the free mouse does may not reach it any more.
            hostMouseBtn1 = false;
            hostMouseBtn2 = false;
            engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.Pointer(0, 0, false, false, button3: false));
        }
        mouseHintUntil = captured ? SDL.GetTicks() + 3000 : 0;
    };
}
// ── No window: the terminal is the machine's console ─────────────────────
// This thread reads nothing but the queued keys; a reader thread waits for keys. The machine runs
// on the engine thread as with a window.
if (!windowed)
{
    RunWithoutWindow();
}

// One window frame in milliseconds (about 60 a second) and when the current one started: the
// loop paces itself with these, since the renderer does not wait for the screen refresh.
const ulong WindowFrameMs = 16;
// Only with a window: with none (--console) SDL may not be there at all - the Docker image has no
// SDL library, and this call after 'exit' stopped the program with DllNotFoundException before its
// teardown (measured 2026-12-22).
ulong windowFrameStart = windowed ? SDL.GetTicks() : 0;
bool windowFirstDraw = true;   // the first pass always draws
bool messagesShown = false;    // a message was over the picture at the last draw

// Says which step of the window loop below is stuck, when one lasts a second or more: Windows calls
// the window "Not responding" once this thread has read no window messages for 5 s, and shows it at
// the next click, with nothing to say where the thread was (Ronny, 2026-12-10: at random times,
// after three earlier causes had each been found by taking a dump by hand). The line goes to the
// log and to the CLI scrollback (F12), with what the machine thread was doing at that moment. It
// only reports; see LoopStallRecorder.
const int StepQueued = 0;
const int StepConsole = 1;
const int StepMessages = 2;
const int StepHandle = 3;
const int StepPads = 4;
const int StepHost = 5;
const int StepPick = 6;
const int StepDraw = 7;
const int StepSize = 8;
const int StepShot = 9;
const int StepPresent = 10;
const int StepStats = 11;
const int StepPace = 12;
string[] windowStepNames =
{
    "work queued for the window by other threads",
    "choosing the console the keys go to",
    "reading window messages (SDL_PollEvent; it also lasts as long as the window is being moved or resized with the mouse)",
    "handling one window message, SDL event type",
    "reading the game pads",
    "console paste, guest power-off and the memory limit",
    "choosing the frames and the lamp row to show",
    "drawing the frame (Render)",
    "sizing the window to the picture",
    "the screenshot and the messages on the picture",
    "showing the frame (SDL_RenderPresent)",
    "the sound figures",
    "the wait between two passes (16 ms at most, so this thread itself was held: the whole program paused, or the computer had no processor time or memory to give)",
};
RetroCore.Hosting.Machines.Session.LoopStallRecorder windowStalls = new RetroCore.Hosting.Machines.Session.LoopStallRecorder(
    windowStepNames,
    message =>
    {
        // On the recorder's thread while the step still runs: only lock-free reads of the engine,
        // the log (queued, see ConsoleOutputQueue) and the scrollback (its own short lock).
        // The garbage collector's pauses so far go in too: a pause holds every thread of the
        // program, so a jump in that figure between two lines says the collector was the cause.
        string line = "[window] " + message + " Machine thread: " + engine.CurrentTickPhase + " for " + engine.CurrentTickPhaseMs
            + " ms. Garbage collection pauses since start: " + (long)GC.GetTotalPauseDuration().TotalMilliseconds + " ms.";
        RetroCore.Common.Logger.Log(line, RetroCore.Common.Logger.LogLevel.Error);
        sink.WriteError(line);
    });
if (windowed) windowStalls.Start();

// The window was made hidden (see SDL_CreateWindow): shown now, when the loop below reads its
// messages from the first frame on.
if (windowed)
{
    SDL.ShowWindow(window);
    SDL.RaiseWindow(window);
}
while (windowed && running && !exitRequested)
{
    // The window draws only when something on it may have changed (see windowRedraw below): an
    // idle machine then costs no drawing at all. Drawing and presenting a whole frame 60 times a
    // second with nothing changed was half of an idle TK5's CPU (measured 2026-12-09: 6.1 % of a
    // core against 3.7 % for the same TK5 on the reference mainframe emulator, which draws nothing
    // while it waits).
    bool windowEvent = false;

    // The title follows the machine: its name and its own first key hint (MachineTitle). Looked at
    // here, on the window thread, once per pass; a machine can be started from another thread
    // (MCP), and the window's title is this thread's to set.
    object? machineForTitle = boot.Session.Current;
    string mouseTitleNow = string.Empty;
    if (pointerCapture != null && pointerCapture.IsCaptured) mouseTitleNow = MouseCapturedTitle;
    else if (pointerCapture != null && pointerCapture.WaitsForClick(machineForTitle)) mouseTitleNow = MouseFreeTitle;
    if (!ReferenceEquals(machineForTitle, titledMachine) || !ReferenceEquals(mouseTitleNow, mouseTitle))
    {
        bool sameMachine = ReferenceEquals(machineForTitle, titledMachine);
        mouseTitle = mouseTitleNow;
        titledMachine = machineForTitle;
        baseWindowTitle = RetroCore.Hosting.Machines.Session.MachineTitle.Build(WindowProgramName, WindowHostKeys, machineForTitle);
        SDL.SetWindowTitle(window, baseWindowTitle + mouseTitle);
        // Every key hint of the machine, in the cli> text (the title has room for the first only).
        string? keyHintLine = sameMachine ? null : RetroCore.Hosting.Machines.Session.MachineTitle.KeyHintLine(machineForTitle);
        if (keyHintLine != null) sink.WriteLine(keyHintLine);
    }

    // SDL work queued by attach / detach handlers that ran on another thread.
    windowStalls.Enter(StepQueued);
    while (windowWork.TryDequeue(out WindowWork? work))
    {
        work();
        windowEvent = true;
    }

    // The console the keys go to: the one console.show put on screen (also on a machine with a
    // picture of its own), else the engine's stand-in for a machine with no picture.
    windowStalls.Enter(StepConsole);
    IMachineConsole? shownConsole = consoleAttach.CurrentConsole;
    if (!ReferenceEquals(shownConsole, inputConsoleSet))
    {
        engine.SetInputConsole(shownConsole);
        inputConsoleSet = shownConsole;
    }

    // An emulated terminal in front (console.terminal) has a screen and a keyboard of its own, on an
    // engine of its own: the keys go there as to any machine with a keyboard, and its screen is drawn.
    RetroCore.Hosting.EmulationEngine? terminalEngine = engineHost.Terminal.InFront ? engineHost.Terminal.Engine : null;
    if (terminalEngine != null) shownConsole = null;
    RetroCore.Hosting.EmulationEngine keyEngine = terminalEngine ?? engine;

    windowStalls.Enter(StepMessages);
    while (SDL.PollEvent(out SDL.Event e))
    {
        SDL.EventType eventType = (SDL.EventType)e.Type;
        windowStalls.Enter(StepHandle, (int)eventType);
        // Any event (a key, the mouse, the window shown again, resized or uncovered) draws again.
        // Not those of the game pads: they are read by the pad reader and change no picture here.
        windowEvent |= eventType < SDL.EventType.JoystickFirst || eventType > SDL.EventType.GamepadLast;
        switch (eventType)
        {
            case SDL.EventType.Quit:
                running = false;
                break;

            case SDL.EventType.WindowFocusLost:
            case SDL.EventType.WindowMouseLeave:
                // Another window came forward: the mouse is given back; the pointer left the
                // window: the next move in may capture again.
                if (pointerCapture != null)
                {
                    if (eventType == SDL.EventType.WindowFocusLost)
                    {
                        pointerCapture.FocusLost();
                        releaseKeys.Clear();
                    }
                    else pointerCapture.PointerLeftPicture();
                }
                break;

            case SDL.EventType.KeyDown:
            {
                SDL.Keycode sym = e.Key.Key;
                SDL.Keymod mod = e.Key.Mod;
                bool ctrl = (mod & (SDL.Keymod.LCtrl | SDL.Keymod.RCtrl)) != 0;

                // End key (overlay open only) — toggle whether the
                // attached machine's framebuffer renders half-visible
                // behind the overlay, or is hidden entirely. No-op when
                // overlay is closed (the display always renders fully
                // in that mode). Intercepted before overlay.HandleKey so
                // the line editor's End-of-line behavior falls away
                // while the overlay is open — users navigate with
                // arrow keys instead. The Sdl2OverlayState library still
                // exposes an End handler for runners that want it.
                if (sym == SDL.Keycode.End && overlay.IsOpen)
                {
                    bgVisibility.Visible = !bgVisibility.Visible;
                    sink.WriteLine("Machine display behind overlay: "
                        + (bgVisibility.Visible ? "half-visible" : "hidden") + ".");
                    break;
                }

                // Ctrl+Alt+J — the machine's keyboard joystick switch. A host key: it never
                // reaches the machine. Same chord as the window program.
                bool altDown = (mod & (SDL.Keymod.LAlt | SDL.Keymod.RAlt)) != 0;

                // Ctrl+Alt+G gives the captured mouse back (the same key as the desktop app). A
                // host key while the mouse is captured: it never reaches the machine then, and the
                // machine lets go of the Ctrl and Alt it saw go down.
                HostKey keyDown = Sdl2KeyTranslation.Translate(sym);
                if (releaseKeys.KeepsDown(keyDown)) break;
                if (pointerCapture != null && pointerCapture.IsCaptured
                    && RetroCore.Hosting.Machines.Input.PointerCapture.IsReleaseKey(
                        keyDown, e.Key.Scancode == SDL.Scancode.G, ctrl, altDown))
                {
                    releaseKeys.MouseReleased(keyDown, key => keyEngine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.KeyUp(key)));
                    pointerCapture.ReleaseKeyPressed();
                    break;
                }
                if (ctrl && altDown && sym == SDL.Keycode.J)
                {
                    // The router belongs to the machine thread: switch it under the engine lock.
                    engine.Invoke(() =>
                    {
                        ControllerPortList? controllerPorts = controllers.Ports;
                        if (controllerPorts == null || controllerPorts.Ports.Count == 0)
                        {
                            sink.WriteLine("[gamepad] " + ControllerPortSettings.NoPortsHelp);
                        }
                        else
                        {
                            controllerPorts.KeyboardJoystick = !controllerPorts.KeyboardJoystick;
                            sink.WriteLine("[gamepad] Keyboard joystick " + (controllerPorts.KeyboardJoystick ? "on." : "off."));
                        }
                    });
                    break;
                }

                // Ctrl+V — paste clipboard into the overlay editor.
                if (ctrl && sym == SDL.Keycode.V && overlay.IsOpen)
                {
                    TryPasteClipboard(overlay);
                    break;
                }

                // Ctrl+C — copy mouse selection if any; otherwise copy editor line.
                if (ctrl && sym == SDL.Keycode.C && overlay.IsOpen)
                {
                    string? selText = selection.GetText(overlay.Scrollback);
                    if (selText != null)
                    {
                        SDL.SetClipboardText(selText);
                        selection.Clear();
                    }
                    else if (!string.IsNullOrEmpty(overlay.Editor.Text))
                    {
                        SDL.SetClipboardText(overlay.Editor.Text);
                    }
                    break;
                }

                // Shift+PageUp / Shift+PageDown / Shift+End — serial-console
                // scrollback. Intercepted BEFORE the HostKey translation so the
                // chord is never forwarded to the guest. Shift-qualified on
                // purpose: plain PageUp/PageDown stay available to the guest
                // (SINTRAN / NOTIS use them as ROLL UP / ROLL DOWN), and this
                // matches the xterm convention users already know.
                bool shiftDown = (mod & (SDL.Keymod.LShift | SDL.Keymod.RShift)) != 0;
                if (shiftDown && !overlay.IsOpen && consoleAttach.HasConsole && terminalEngine == null)
                {
                    if (sym == SDL.Keycode.Pageup)
                    {
                        consoleAttach.ScrollPageUp();
                        break;
                    }
                    if (sym == SDL.Keycode.Pagedown)
                    {
                        consoleAttach.ScrollPageDown();
                        break;
                    }
                    if (sym == SDL.Keycode.End)
                    {
                        consoleAttach.ScrollToLive();
                        break;
                    }
                }

                // Translate SDL → HostKey at the boundary; everything
                // downstream sees the generic enum.
                HostKey hkDown = keyDown;

                // A script menu waiting in the cli> overlay takes every key: the arrows, Enter, Esc
                // and Backspace here, the characters typed as text input below (OverlayChooser).
                if (prompter.Overlay.TryKey(hkDown)) break;

                // A key of the keyboard joystick drives the joystick only: it reaches neither the
                // overlay nor the machine's keyboard.
                if (!overlay.IsOpen && controllers.ClaimsKey(hkDown))
                {
                    engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.ControllerKeyDown(hkDown));
                    controllerKeysDown[(int)hkDown & 0xFF] = true;
                    break;
                }

                OverlayKeyResult rOverlay = overlay.HandleKey(hkDown);

                // Routing is EXCLUSIVE: console XOR keyboard, never both.
                //   * console.show active (CurrentConsole != null)  → bytes go to ttya/ttyb only
                //   * console.hide (default, dual-surface machines) → keys go to IInputMachine only
                // Real hardware never has the same fingers typing at the Sun
                // keyboard AND a serial terminal at the same instant; the host
                // must pick one. The default tty is machine-supplied via
                // IConsoleHost.PrimaryConsole (see ConsoleAutoAttach.ResolvePort)
                // so this routing is machine-agnostic. (2026-05-24)
                // Routing is EXCLUSIVE: console XOR keyboard, never both. The engine does it on the
                // machine thread: with a console set (console.show, or a machine with no picture)
                // keys become bytes on that port (Enter, Tab, Backspace, Esc as their byte, Ctrl
                // chords as control bytes, printable characters through text input); otherwise they
                // reach the machine's keyboard (IInputMachine). Real hardware never has the same
                // fingers typing at the Sun keyboard AND a serial terminal at the same instant.
                // (2026-05-24; moved to the engine queue 2026-12-09.)
                if (rOverlay == OverlayKeyResult.PassToMachine && hkDown != HostKey.None)
                {
                    // In text-input mode a character key also raises a text event, which carries
                    // the layout-correct character; its key-down is dropped here so the same key is
                    // not delivered twice. Control, navigation and modifier keys still go through
                    // (arrows, function keys, the keypad, and Ctrl for the console's chords).
                    // EXCEPTION, as in the desktop app (KeyboardRouter): with Alt held (and no Ctrl,
                    // which with Alt is AltGr typing a character) there is no text event for the key,
                    // so the key-down goes to the machine. The TDV 2200 takes Alt + letter for the
                    // 4580 keys a PC lacks (Alt+P = SKRIV); dropping it lost every one of them.
                    bool altOnly = altDown && !ctrl;
                    bool suppress = shownConsole == null
                        && inputMode.TextInputEnabled
                        && !altOnly
                        && HostKeyClassification.IsCharProducing(hkDown);
                    if (!suppress)
                    {
                        if (inputMode.TextInputEnabled && HostKeyClassification.IsCharProducing(hkDown))
                        {
                            charKeysDownPassed[(int)hkDown & 0xFF] = true;
                        }
                        keyEngine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.KeyDown(hkDown));
                        releaseKeys.SentToMachine(hkDown, down: true);
                    }
                }
                break;
            }

            case SDL.EventType.KeyUp:
            {
                // A key that went down as a keyboard joystick key comes up the same way.
                HostKey hkUp = Sdl2KeyTranslation.Translate(e.Key.Key);
                if (releaseKeys.KeepsUp(hkUp)) break;
                if (controllerKeysDown[(int)hkUp & 0xFF])
                {
                    controllerKeysDown[(int)hkUp & 0xFF] = false;
                    engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.ControllerKeyUp(hkUp));
                    break;
                }

                // KEYUP is only interesting when it reaches the machine — the overlay doesn't care
                // about key-up events for its own editing. A console port swallows it in the engine
                // (a byte stream has no key release); Ctrl's release still matters there, for the
                // engine's Ctrl-chord tracking. Symmetric to KEYDOWN: a character key's release is
                // dropped in text-input mode, its make/break went through the text event.
                if (!overlay.IsOpen && hkUp != HostKey.None && boot.Session.IsAttached)
                {
                    bool passedDown = charKeysDownPassed[(int)hkUp & 0xFF];
                    charKeysDownPassed[(int)hkUp & 0xFF] = false;
                    bool suppress = shownConsole == null
                        && inputMode.TextInputEnabled
                        && !passedDown
                        && HostKeyClassification.IsCharProducing(hkUp);
                    if (!suppress)
                    {
                        keyEngine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.KeyUp(hkUp));
                        releaseKeys.SentToMachine(hkUp, down: false);
                    }
                }
                break;
            }

            case SDL.EventType.TextInput:
            {
                string textInput = Sdl2HostControl.TextOf(in e);
                if (string.IsNullOrEmpty(textInput) || releaseKeys.KeepsText) break;

                // Overlay gets first dibs when open. When closed + text mode
                // is on, route each char to the machine's layout-correct
                // input path:
                //   * Matrix machines → IMatrixKeyboardMachine.QueueChar.
                //     The matrix's char-to-cell map + Shift-synth handles
                //     Nordic/AltGr chars correctly (Shift+2 = " on Nordic
                //     → QueueChar('"') → Dragon's D2 cell + Shift cell).
                //     KEYDOWN for char-producing keys is suppressed above
                //     to avoid pressing the wrong cell from the raw
                //     physical key.
                //   * Latch machines (Apple I/II) → IInputMachine.TextInput.
                //     The override writes the char directly to the keyboard
                //     latch, last-wins over whatever KEYDOWN put there.
                if (prompter.Overlay.TryText(textInput)) break;
                OverlayKeyResult rText = overlay.HandleTextInput(textInput);

                // Routing is EXCLUSIVE: console XOR keyboard, never both — the engine decides, as
                // for KEYDOWN. Into a console every printable ASCII character becomes a byte; into
                // the keyboard (text-input mode only) each character goes the layout-correct way:
                // matrix machines QueueChar, latch machines (Apple I/II) the latch, the PC/XT/AT
                // its scan-code synthesis. That is what makes a NON-US host layout work: SDL hands
                // us the already-composed character (Nordic ':' '$' 'æ' …).
                if (rText == OverlayKeyResult.PassToMachine
                    && boot.Session.IsAttached
                    && (shownConsole != null || inputMode.TextInputEnabled))
                {
                    for (int i = 0; i < textInput.Length; i++)
                    {
                        keyEngine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.Text(textInput[i]));
                    }
                }
                break;
            }

            case SDL.EventType.MouseButtonDown:
            {
                if (overlay.IsOpen)
                {
                    if (e.Button.Button == SDL.ButtonLeft)
                    {
                        TextPosition? pos = layout.PositionAtXY((int)e.Button.X, (int)e.Button.Y, overlay.Scrollback, charWidth);
                        if (pos.HasValue) selection.Start(pos.Value);
                        else selection.Clear();
                    }
                    else if (e.Button.Button == SDL.ButtonRight)
                    {
                        string? selText = selection.GetText(overlay.Scrollback);
                        if (selText != null)
                        {
                            SDL.SetClipboardText(selText);
                            selection.Clear();
                        }
                        else
                        {
                            TryPasteClipboard(overlay);
                        }
                    }
                }
                else if (boot.Session.IsAttached
                         && boot.Session.Current is RetroCore.Machines.Base.IPointerInputMachine pmDown)
                {
                    // Free, and the machine gets the mouse on a click: that click is not the machine's.
                    if (pointerCapture != null && pointerCapture.WaitsForClick(pmDown))
                    {
                        pointerCapture.ButtonPressed(framebuffer.MapWindowPixelToGuest((int)e.Button.X, (int)e.Button.Y, out _, out _));
                        break;
                    }
                    // Overlay closed + the machine takes pointer input: mouse buttons go to the
                    // emulated mouse (NOT the clipboard-paste path). Left = button1, right = button2.
                    if (e.Button.Button == SDL.ButtonLeft) hostMouseBtn1 = true;
                    else if (e.Button.Button == SDL.ButtonRight) hostMouseBtn2 = true;
                    // Delivered on the machine thread, in order with the keys.
                    engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.Pointer(0, 0, hostMouseBtn1, hostMouseBtn2, button3: false));
                }
                else if (boot.Session.IsAttached
                         && e.Button.Button == SDL.ButtonLeft
                         && boot.Session.Current is RetroCore.Machines.Base.IAbsolutePointerMachine absoluteDown
                         && absoluteDown.AbsolutePointerSupported
                         && absoluteDown.AbsolutePointerEnabled)
                {
                    // Overlay closed + the machine places its pointer ABSOLUTELY (the Commodore LCD's
                    // touch-style app picker, a Macintosh in absolute mode): map the window pixel to a
                    // guest-display pixel via the blitter's last-frame geometry and deliver a
                    // left-button press there. Queued for the engine, which delivers it on the machine
                    // thread (right-clicks fall through to the routing below).
                    if (framebuffer.MapWindowPixelToGuest((int)e.Button.X, (int)e.Button.Y, out int clickGuestX, out int clickGuestY))
                    {
                        hostMouseBtn1 = true;
                        engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.PointerAbsolute(clickGuestX, clickGuestY, 0, 0, hostMouseBtn1, hostMouseBtn2));
                    }
                }
                else
                {
                    // Right-click routing when the overlay is CLOSED — the
                    // four-way decision tree (overlay-open routes are above):
                    //
                    //   Overlay closed + console renderer attached:
                    //     → `consoleAttach.EnqueuePaste(clip)`
                    //       Drip-fed via IMachineConsole.TryWriteByte into the
                    //       chip's RX FIFO. The active surface is the VT100
                    //       so the user expects the bytes to go to the
                    //       chip, not the matrix/latch keyboard that isn't
                    //       even visible.
                    //
                    //   Overlay closed + no console renderer + machine attached:
                    //     → `MachineInputHelper.InjectBatch(machine, norm, pasteQueue)`
                    //       The machine's native framebuffer is the active
                    //       surface — paste should reach the guest via the
                    //       same path keys do (matrix scan for Dragon/C64,
                    //       single-byte latch for Apple I/II, BDOS console
                    //       for CPM80 if no console is shown).
                    //       Matrix machines pace internally via scan-rate;
                    //       latch machines pace via the wall-clock
                    //       PasteQueue so chars don't overwrite each other.
                    //       Line normalisation: CRLF → CR, lone LF → CR
                    //       (matches the Return-cell / latch CR convention).
                    if (e.Button.Button == SDL.ButtonRight
                        && boot.Session.IsAttached
                        && boot.Session.Current != null
                        && SDL.HasClipboardText())
                    {
                        string clip = SDL.GetClipboardText();
                        if (!string.IsNullOrEmpty(clip))
                        {
                            if (consoleAttach.CurrentConsole != null && terminalEngine == null)
                            {
                                // Drip-fed from this thread (TickPaste below): each byte only queues
                                // on the console port, and the engine hands it to the chip.
                                consoleAttach.EnqueuePaste(clip);
                            }
                            else
                            {
                                string norm = clip.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
                                // Under the engine lock: it presses keys on the machine.
                                // With an emulated terminal in front the text is typed at its keyboard.
                                object pasteTarget = (object?)terminalEngine?.CurrentMachine ?? boot.Session.Current;
                                PasteQueue pasteInto = terminalEngine != null ? terminalEngine.PasteQueue : pasteQueue;
                                keyEngine.Invoke(() => MachineInputHelper.InjectBatch(pasteTarget, norm, pasteInto));
                            }
                        }
                    }
                }
                break;
            }

            case SDL.EventType.MouseMotion:
            {
                if (pointerCapture != null && !pointerCapture.IsCaptured)
                {
                    // Free: into the picture captures, outside it the next move in may capture.
                    if (!overlay.IsOpen && boot.Session.IsAttached
                        && framebuffer.MapWindowPixelToGuest((int)e.Motion.X, (int)e.Motion.Y, out _, out _))
                    {
                        pointerCapture.PointerInPicture(boot.Session.Current);
                    }
                    else
                    {
                        pointerCapture.PointerLeftPicture();
                    }
                }
                if (overlay.IsOpen)
                {
                    if (selection.Dragging)
                    {
                        TextPosition? pos = layout.PositionAtXY((int)e.Motion.X, (int)e.Motion.Y, overlay.Scrollback, charWidth);
                        if (pos.HasValue) selection.Drag(pos.Value);
                    }
                }
                else if (boot.Session.IsAttached
                         && boot.Session.Current is RetroCore.Machines.Base.IPointerInputMachine pmMove
                         && (pointerCapture == null || !pointerCapture.WaitsForClick(pmMove))
                         && (e.Motion.XRel != 0 || e.Motion.YRel != 0))
                {
                    // Overlay closed → the machine surface is active: forward relative
                    // motion to the emulated pointer (Atari IKBD / Apple ADB mouse).
                    // Convert host-window pixels → guest-screen pixels first, so the
                    // emulated cursor tracks the host pointer 1:1 regardless of how far
                    // the framebuffer is upscaled in the window (otherwise the guest
                    // cursor races off-screen and sticks in a corner).
                    framebuffer.MapHostDeltaToGuest(
                        e.Motion.XRel, e.Motion.YRel,
                        ref mouseRemX, ref mouseRemY,
                        out int guestDx, out int guestDy);
                    if (guestDx != 0 || guestDy != 0)
                        engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.Pointer(guestDx, guestDy, hostMouseBtn1, hostMouseBtn2, button3: false));
                }
                break;
            }

            case SDL.EventType.MouseButtonUp:
            {
                if (e.Button.Button == SDL.ButtonLeft) selection.EndDrag();
                if (!overlay.IsOpen && pointerCapture != null && pointerCapture.WaitsForClick(boot.Session.Current)
                    && pointerCapture.ButtonReleased(
                        framebuffer.MapWindowPixelToGuest((int)e.Button.X, (int)e.Button.Y, out _, out _),
                        SDL.GetMouseState(out _, out _) != 0))
                {
                    pointerCapture.ClickInPicture(boot.Session.Current);
                    break;
                }
                // Always clear + deliver button release so the emulated mouse never sticks,
                // even if the overlay was toggled while a button was held.
                bool changed = (e.Button.Button == SDL.ButtonLeft && hostMouseBtn1)
                            || (e.Button.Button == SDL.ButtonRight && hostMouseBtn2);
                if (e.Button.Button == SDL.ButtonLeft) hostMouseBtn1 = false;
                else if (e.Button.Button == SDL.ButtonRight) hostMouseBtn2 = false;
                // A machine that places its pointer absolutely needs the RELEASE too, or the
                // button stays latched down and the next press produces no edge — its second
                // click would silently do nothing.
                if (changed && boot.Session.IsAttached
                    && boot.Session.Current is RetroCore.Machines.Base.IAbsolutePointerMachine absoluteUp
                    && absoluteUp.AbsolutePointerSupported
                    && absoluteUp.AbsolutePointerEnabled)
                {
                    if (framebuffer.MapWindowPixelToGuest((int)e.Button.X, (int)e.Button.Y, out int upGuestX, out int upGuestY))
                    {
                        engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.PointerAbsolute(upGuestX, upGuestY, 0, 0, hostMouseBtn1, hostMouseBtn2));
                    }
                }
                else if (changed && boot.Session.IsAttached
                    && boot.Session.Current is RetroCore.Machines.Base.IPointerInputMachine)
                {
                    engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.Pointer(0, 0, hostMouseBtn1, hostMouseBtn2, button3: false));
                }
                break;
            }

            case SDL.EventType.DropFile:
            {
                // User dragged a file onto the window. machine.load first,
                // then kb.load: the machine's virtual MachineBase.TryLoadFile
                // gets first dibs (default returns false — concrete machines
                // override for their known formats). If it declines, fall
                // back to reading the file as text and typing through the
                // keyboard queue, after a binary-detection check so a ROM
                // dropped on the wrong machine doesn't flood garbage.
                string dropPath = System.Runtime.InteropServices.Marshal.PtrToStringUTF8(e.Drop.Data) ?? string.Empty;
                if (!string.IsNullOrEmpty(dropPath) && File.Exists(dropPath)
                    && boot.Session.IsAttached && boot.Session.Current is MachineBase mbDrop)
                {
                    // Under the engine lock: loading a file changes the machine's memory.
                    engine.Invoke(() =>
                    {
                        bool handled = false;
                        try { handled = mbDrop.TryLoadFile(dropPath); }
                        catch (Exception ex) { sink.WriteError("Machine's TryLoadFile threw: " + ex.Message); handled = true; }

                        if (handled)
                        {
                            sink.WriteLine("Loaded " + Path.GetFileName(dropPath) + ".");
                        }
                        else if (KeyboardCommandModule.FileLooksBinary(dropPath))
                        {
                            sink.WriteError("'" + Path.GetFileName(dropPath) + "' looks binary — the attached machine doesn't know how to load this file type. Ignoring.");
                        }
                        else
                        {
                            string fileText;
                            try { fileText = File.ReadAllText(dropPath); }
                            catch (Exception ex) { sink.WriteError("Could not read " + dropPath + ": " + ex.Message); return; }
                            string norm = fileText.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
                            int sent = MachineInputHelper.InjectBatch(mbDrop, norm, pasteQueue);
                            sink.WriteLine("Queued " + sent + " char(s) from " + Path.GetFileName(dropPath) + ".");
                        }
                    });
                }
                break;
            }

            case SDL.EventType.MouseWheel:
            {
                const int WheelLinesPerNotch = 3;

                // Overlay owns the wheel while it is open — that is the CLI
                // scrollback the user is looking at. Otherwise, if a serial
                // console is on screen, the wheel scrolls ITS scrollback.
                if (overlay.IsOpen)
                {
                    if (e.Wheel.IntegerY > 0) overlay.ScrollUp(e.Wheel.IntegerY * WheelLinesPerNotch);
                    else if (e.Wheel.IntegerY < 0) overlay.ScrollDown(-e.Wheel.IntegerY * WheelLinesPerNotch);
                }
                else if (consoleAttach.HasConsole && terminalEngine == null)
                {
                    if (e.Wheel.IntegerY > 0) consoleAttach.ScrollUp(e.Wheel.IntegerY * WheelLinesPerNotch);
                    else if (e.Wheel.IntegerY < 0) consoleAttach.ScrollDown(-e.Wheel.IntegerY * WheelLinesPerNotch);
                }
                break;
            }
        }
        windowStalls.Enter(StepMessages);
    }

    // Read the game pads into the engine's inbox; the engine maps them, with the held keyboard
    // joystick keys, onto the machine's controller ports on the machine thread.
    windowStalls.Enter(StepPads);
    gamepadReader?.Poll();

    windowStalls.Enter(StepHost);
    // Drip-feed the console renderer's paste queue (console.paste + right-click-into-console): a few
    // bytes per pass. Each byte only queues on the console port; the engine hands it to the chip on
    // the machine thread, so this is safe here, as in the desktop app's display control.
    consoleAttach.TickPaste();

    // The machine is NOT run here. The engine thread runs it at its rated clock (or full speed, or
    // the machine's own real time), drains the input and paste queues, console bytes, printers and
    // Ethernet, paces it to the sound device, and publishes each finished frame for Render below.

    // The guest switched its machine off (IGuestPowerOff), told on the machine thread: carried out
    // here, outside the machine's run, the same as machine.poweroff - switched off, still selected.
    guestPowerOff?.PowerOffIfDue(boot.Dispatcher, boot.Context);

    // The memory limit: give the warning, or pause the machine, now that its slice is over.
    string? memoryDue = memoryGuard?.DeliverIfDue();
    if (memoryDue != null)
    {
        memoryMessage = memoryDue;
        memoryMessageUntil = SDL.GetTicks() + 10000;
    }

    // Which published frames the window shows. All of them are written by the engine on the machine
    // thread; this thread only takes finished copies (never reads a display chip itself).
    //   * console.show on a machine with a picture of its own (Sun-3, Mac SE/30): the console
    //     renderer is handed to the engine as a terminal display and its frames are shown;
    //   * a machine with no picture (CP/M, a Sun on ttya): the engine's stand-in is the console
    //     renderer, published on the main frames;
    //   * otherwise the machine's screen, or the head display.show picked on a multi-display
    //     machine (the C128 VDC 80-col is index 1), found by the chip itself.
    windowStalls.Enter(StepPick);
    RetroCore.Hosting.FrameBufferExchange? frames = engine.Frames;
    IDisplayChip? consoleSurfaceNow = consoleAttach.CurrentSurface;
    object? shownMachine = boot.Session.Current;
    if (consoleSurfaceNow != null && shownMachine is IGraphicsMachine)
    {
        if (!ReferenceEquals(consoleSurfaceNow, terminalSurfaceSet))
        {
            engine.SetTerminalDisplays(new IDisplayChip[] { consoleSurfaceNow });
            terminalSurfaceSet = consoleSurfaceNow;
        }
        frames = engine.TerminalFrames(0);
    }
    else
    {
        if (terminalSurfaceSet != null)
        {
            engine.SetTerminalDisplays(System.Array.Empty<IDisplayChip>());
            terminalSurfaceSet = null;
        }
        int wantedHead = displaySel.ActiveIndex;
        if (consoleSurfaceNow == null && wantedHead > 0 && shownMachine is IMultiDisplayMachine multiHead
            && wantedHead < multiHead.Displays.Count && multiHead.Displays[wantedHead] != null)
        {
            IDisplayChip head = multiHead.Displays[wantedHead];
            int secondaryCount = engine.SecondaryDisplayCount;
            for (int k = 0; k < secondaryCount; k++)
            {
                if (ReferenceEquals(engine.SecondaryDisplay(k), head))
                {
                    frames = engine.SecondaryFrames(k);
                    break;
                }
            }
        }
    }
    if (terminalEngine != null) frames = terminalEngine.Frames;
    if (!boot.Session.IsAttached) frames = null;
    bool sourceChanged = !ReferenceEquals(frames, framesShown);
    framesShown = frames;

    // The lamp row: read again when the machine changes; a row that appears or goes away sizes the
    // window again, so the picture keeps its whole-number scale above it.
    object? stripMachine = boot.Session.Current;
    string stripChoice = stripMachine is MachineBase stripBase
        ? stripBase.ToolbarPanelName
        : RetroCore.Abstractions.Machines.OperatorPanel.ToolbarPanelOption.Auto;
    if (lampStrip.Update(stripMachine, stripChoice))
    {
        pictureSizedForW = 0;
        pictureSizedForH = 0;
        windowEvent = true;
    }

    // Draw only when the picture would differ from the one on screen. The messages drawn over the
    // picture are shown for a time; the frame after one goes is drawn too, so it is wiped.
    ulong ticksNow = SDL.GetTicks();
    bool messagesNow = (mouseHintUntil != 0 && ticksNow < mouseHintUntil)
        || (memoryMessage.Length > 0
            && (ticksNow < memoryMessageUntil || (memoryGuard != null && memoryGuard.PausedMessage.Length > 0)));
    bool windowRedraw = windowFirstDraw
        || windowEvent
        || sourceChanged
        || overlay.IsOpen
        || (frames != null && frames.HasNewFrame)
        || lampStrip.LampsChanged()
        || hostDebug.HasPending
        || messagesNow
        || messagesShown;
    messagesShown = messagesNow;
    windowFirstDraw = false;
    if (!windowRedraw) goto windowPace;

    windowStalls.Enter(StepDraw);
    Render(renderer, textPainter, lineHeight, overlay, layout, selection, framebuffer, bgVisibility, frames, sourceChanged, lampStrip);

    windowStalls.Enter(StepSize);
    // Open the window at a whole-number scale of the picture, so each picture pixel is the same
    // number of window pixels across and down and the machine's font is shown as drawn.
    if (frames != null && framebuffer.PictureWidth > 0 && framebuffer.PictureHeight > 0)
    {
        int naturalW = framebuffer.PictureWidth * System.Math.Max(1, frames.FrontXFactor);
        int naturalH = framebuffer.PictureHeight * System.Math.Max(1, frames.FrontYFactor);
        if (naturalW != pictureSizedForW || naturalH != pictureSizedForH)
        {
            pictureSizedForW = naturalW;
            pictureSizedForH = naturalH;
            int spaceW = naturalW;
            int spaceH = naturalH;
            int stripH = lampStrip.Height;
            uint display = SDL.GetDisplayForWindow(window);
            if (display != 0 && SDL.GetDisplayUsableBounds(display, out SDL.Rect usable))
            {
                // Leave room for the window's title bar and frame, which the usable area includes.
                spaceW = usable.W - 16;
                spaceH = usable.H - 48;
            }
            // The picture gets the space above the lamp row; the row is added below it.
            Sdl2FramebufferBlitter.ComputeWindowSize(naturalW, naturalH, spaceW, spaceH - stripH, out int sizeW, out int sizeH);
            SDL.SetWindowSize(window, sizeW, sizeH + stripH);
            SDL.SetWindowPosition(window, (int)SDL.WindowPosCentered(), (int)SDL.WindowPosCentered());
        }
    }

    // Fulfil any pending host.screenshot request against the freshly-drawn back
    // buffer — SDL_RenderReadPixels must run on this render thread and before
    // the buffers are swapped. No-op when nothing is queued.
    windowStalls.Enter(StepShot);
    hostDebug.ServicePending(renderer);

    // "Ctrl+Alt+G releases the mouse" on the picture for 3 s after a capture.
    if (mouseHintUntil != 0 && SDL.GetTicks() < mouseHintUntil)
    {
        textPainter.Draw(RetroCore.Hosting.Machines.Input.PointerCapture.ReleaseHint, Color(255, 255, 255, 255), 16, 16);
    }
    // The memory limit's message on the picture: a warning for 10 s, a pause until the user
    // carries on.
    if (memoryMessage.Length > 0
        && (SDL.GetTicks() < memoryMessageUntil || (memoryGuard != null && memoryGuard.PausedMessage.Length > 0)))
    {
        textPainter.Draw(memoryMessage, Color(255, 255, 255, 255), 16, 16 + lineHeight);
    }
    // Shows the frame at once (the renderer has no vsync, see SDL_CreateRenderer). The machine runs
    // on the engine thread meanwhile, at full speed too.
    windowStalls.Enter(StepPresent);
    SDL.RenderPresent(renderer);

windowPace:
    // The wait between two passes is a step too (2026-12-10: a window that Windows called "Not
    // responding" had no slow step at all, and this wait was the one place the recorder did not
    // look). It is 16 ms at most, so when it lasts a second the thread itself was held.
    windowStalls.Enter(StepPace);
    // Pace the window to about 60 frames a second. The wait is at most one frame (16 ms), so the
    // window always reads its messages again well inside the 5 s after which Windows calls it
    // "Not responding".
    {
        ulong frameNow = SDL.GetTicks();
        ulong frameDue = windowFrameStart + WindowFrameMs;
        if (frameNow < frameDue)
        {
            // Wait for window messages, not a plain sleep (WindowWait, at the end of this file):
            // Windows calls a window "Not responding" when its thread is not waiting for input and
            // has, by Windows' own count, read no messages for 5 s. With SDL_Delay here the window
            // was flagged about a minute after start and stayed flagged, although it handled every
            // message within milliseconds, and the next click showed "Not responding" at once
            // (measured 2026-12-10 with IsHungAppWindow on an untouched window).
            WindowWait.UntilTicks(frameDue);
            windowFrameStart = frameDue;
        }
        else
        {
            windowFrameStart = frameNow;
        }
    }

    // The sound diagnostic summary (see audioStatsFrameCounter above).
    // Only when asked for with audio.stats on (Ronny, 2026-12-09: not by default).
    windowStalls.Enter(StepStats);
    if (audioStream != IntPtr.Zero
        && hostAudioStats != null && hostAudioStats.StatsLog
        && boot.Session.Current is IAudioMachine statsMachine
        && statsMachine.Mixer is RetroCore.Abstractions.Chips.IAudioStatistics audioStats
        && ++audioStatsFrameCounter >= AudioStatsLogEveryFrames)
    {
        long ur = audioStats.UnderrunCount;
        long orr = audioStats.OverrunCount;
        long dU = ur - audioStatsLastUnderrun;
        long dO = orr - audioStatsLastOverrun;
        if (dU > 0 || dO > 0 || audioStats.PeakLevel > 0.02f)
        {
            sink.WriteLine(
                $"[audio] buffered={audioStats.BufferedSamples}/{audioStats.BufferCapacity} " +
                $"drift={audioStats.DriftSamples:F0} peak={audioStats.PeakLevel:F2} " +
                $"underruns+={dU} overruns+={dO} (total U={ur} O={orr})");
        }
        audioStatsFrameCounter = 0;
        audioStatsLastUnderrun = ur;
        audioStatsLastOverrun = orr;
    }
}
windowStalls.Leave();
windowStalls.Stop();

// The text console of a no-window start (--console): runs until 'exit' (or the guest switches the
// machine off and the program is told to stop).
void RunWithoutWindow()
{
    long scrollbackSeen = 0;
    RetroCore.UI.TextOverlay.ScrollbackLine[] newLines = new RetroCore.UI.TextOverlay.ScrollbackLine[overlay.Scrollback.Capacity];
    System.Threading.AutoResetEvent wake = new System.Threading.AutoResetEvent(false);
    TextConsoleSession? session = null;
    session = prompter.Session = new TextConsoleSession(
        Console.Out,
        () => consoleAttach.CurrentConsole,
        (console, character) =>
        {
            // The same way the window sends a key: the engine delivers it on the machine thread.
            if (!ReferenceEquals(console, inputConsoleSet))
            {
                engine.SetInputConsole(console);
                inputConsoleSet = console;
            }
            engine.Input.TryEnqueue(RetroCore.Hosting.HostInputEvent.Text(character));
        },
        line =>
        {
            typedHelp.RunTyped(line, typed => engineHost.RunCommand(typed));
            if (exitRequested) session!.Stopped = true;
        },
        lines =>
        {
            int got = overlay.Scrollback.CopySince(scrollbackSeen, newLines, out scrollbackSeen);
            for (int i = 0; i < got; i++) lines.Add(newLines[i].Text);
        });

    // The start-up messages (attached, started, the greeting) stay in the log for 'cli>' but are not
    // printed: the terminal shows the machine and nothing else (Ronny, 2026-12-10: "all this insane
    // chattery text is UNNEEDED"). Only a start-up error is printed, on the error stream.
    int startLines = overlay.Scrollback.CopySince(0, newLines, out scrollbackSeen);
    for (int i = 0; i < startLines; i++)
    {
        if (newLines[i].Kind == RetroCore.UI.TextOverlay.ScrollbackLineKind.CommandError) Console.Error.WriteLine(newLines[i].Text);
    }

    TextConsoleKeys.Start(session, wake);
    // No machine yet (or one with no console): the command line first, to pick one.
    if (consoleAttach.CurrentConsole == null) session.OpenCommandLine();
    while (!exitRequested)
    {
        session.Pump();
        consoleAttach.TickPaste();
        guestPowerOff?.PowerOffIfDue(boot.Dispatcher, boot.Context);
        string? due = memoryGuard?.DeliverIfDue();
        if (due != null) sink.WriteLine(due);
        // Woken by a key; otherwise 10 ms, so machine output reaches the terminal without delay.
        wake.WaitOne(10);
    }
    session.Pump();
    session.Close();
    TextConsoleKeys.Stop();
}

// ── Teardown ─────────────────────────────────────────────────────────────
// Stop accepting MCP clients first, so no command arrives while the machine goes away.
mcpServer.Stop();
gamepadReader?.Stop();
if (audioStream != IntPtr.Zero) SDL.DestroyAudioStream(audioStream);   // closes the device too
GC.KeepAlive(audioCallback);

// The shared host flushes battery-backed memory (PRAM / NVRAM / CMOS) so the guest's settings
// survive the next launch, stops the machine thread, then takes the machine out of the session as
// on machine.stop: disposed, its media closed (a compressed volume left open could not be read at
// the next start). After the audio callback is closed and before the renderer its picture uses goes.
engineHost.Dispose();
if (windowed)
{
    framebuffer.Release();
    SDL.StopTextInput(window);
    textPainter.Release();
    SDL.DestroyRenderer(renderer);
    SDL.DestroyWindow(window);
    SDL.Quit();
}
return exitCode;


// ── Helpers ──────────────────────────────────────────────────────────────

// The plain message for a machine that has no console to show with no window (plan step 3).
// windowFailed: a window was wanted and could not be opened, so leaving out --console does not help.
static string NoConsoleMessage(string machineName, bool windowFailed)
{
    return machineName + " has no console to show as text, only a picture. "
        + (windowFailed ? "It needs the window that could not be opened." : "Start it without --console to see it in a window.");
}

// Whether a built machine needs a window (no --console and no --window given). Yes for a picture:
// a screen it can run without but has fitted (Sun-3 bwtwo), a framebuffer, or a drawn operator panel
// that is its main display (S/370). No for a machine with only a console. A machine with neither
// gets the window too, which shows the host's notice rather than nothing.
static bool WindowNeeded(object machine)
{
    if (machine is IScreenOptionalMachine screenOptional) return screenOptional.HasScreen;
    if (machine is IGraphicsMachine graphics && graphics.Display != null) return true;
    if (RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay(machine)) return true;
    return !(machine is IConsoleHost) && !(machine is MachineBase withPort && withPort.PrimaryConsolePort != null);
}

// The script file with the program's own name beside the program (retrocore-cli.ini), or null when
// there is none. Run at start when --script / -f is not given.
static string? ProgramIniScript()
{
    string? programPath = Environment.ProcessPath;
    if (string.IsNullOrEmpty(programPath)) return null;
    string ini = Path.Combine(
        Path.GetDirectoryName(programPath) ?? string.Empty,
        Path.GetFileNameWithoutExtension(programPath) + ".ini");
    return File.Exists(ini) ? ini : null;
}

static void TryPasteClipboard(Sdl2OverlayState overlay)
{
    if (!overlay.IsOpen) return;
    if (!SDL.HasClipboardText()) return;
    string text = SDL.GetClipboardText();
    if (string.IsNullOrEmpty(text)) return;
    // Normalise newlines — SDL returns \r\n on Windows. We want single-line
    // paste in the editor; multi-line paste turns into a submit-per-line
    // behaviour, which isn't what the editor expects.
    string single = text.Replace("\r\n", " ", StringComparison.Ordinal)
                        .Replace("\n", " ", StringComparison.Ordinal)
                        .Replace("\r", " ", StringComparison.Ordinal);
    overlay.HandleTextInput(single);
}

static void Render(IntPtr renderer, Sdl2TextPainter textPainter, int lineHeight, Sdl2OverlayState overlay, LayoutState layout, SelectionState selection, Sdl2FramebufferBlitter framebuffer, BackgroundVisibilityState bgVisibility, RetroCore.Hosting.FrameBufferExchange? frames, bool sourceChanged, Sdl2LampStrip lampStrip)
{
    const int TextLeftX = 8;

    SDL.SetRenderDrawColor(renderer, 18, 20, 26, 255);
    SDL.RenderClear(renderer);

    // Paint the attached machine's framebuffer first — everything else
    // draws on top. Visibility rules:
    //   * Overlay closed: always draw fully (the machine screen is the
    //     primary UI; bgVisibility has no effect here).
    //   * Overlay open + bgVisibility.Visible = true (default): draw,
    //     then dim to ~50% so the overlay text stays readable.
    //   * Overlay open + bgVisibility.Visible = false (End-key toggle):
    //     skip the framebuffer entirely, overlay runs on dark surface.
    int windowW0, windowH0;
    SDL.GetCurrentRenderOutputSize(renderer, out windowW0, out windowH0);
    bool framebufferShown = false;
    // The frames to show were picked by the caller (machine screen, a console renderer, or another
    // head). Visibility rules:
    //   * Overlay closed: always draw fully (the machine screen is the primary UI).
    //   * Overlay open + bgVisibility.Visible = true (default): draw, then dim to ~50% so the
    //     overlay text stays readable.
    //   * Overlay open + bgVisibility.Visible = false (End-key toggle): skip it entirely.
    if (frames != null)
    {
        // A new source: drop the old picture, so its last frame is not shown as this one's.
        if (sourceChanged) framebuffer.Release();

        // Take the newest frame when there is one. The engine publishes a display only when it
        // changed, so after a switch the last frame taken from this source is drawn again.
        if (frames.TryConsume(out uint[]? pixels, out int frameW, out int frameH) && pixels != null)
        {
            framebuffer.Upload(pixels, frameW, frameH, frameW);
        }
        else if (sourceChanged && frames.TryGetFront(out pixels, out frameW, out frameH) && pixels != null)
        {
            framebuffer.Upload(pixels, frameW, frameH, frameW);
        }

        if (!overlay.IsOpen || bgVisibility.Visible)
        {
            // The picture keeps clear of the lamp row at the bottom (mouse clicks map through the
            // same rectangle, so they stay right).
            framebufferShown = framebuffer.DrawLast(windowW0, windowH0 - lampStrip.Height, frames.FrontXFactor, frames.FrontYFactor);
        }
    }

    // The lamp row, under the CLI overlay so the overlay's own lines stay on top.
    lampStrip.Draw(renderer, textPainter, windowW0, windowH0);

    if (!overlay.IsOpen)
    {
        if (!framebufferShown)
        {
            textPainter.Draw("Press F12 to open the CLI.", Color(140, 140, 160, 255), 20, 20);
        }
        layout.Reset();
        return;
    }

    int windowW, windowH;
    SDL.GetCurrentRenderOutputSize(renderer, out windowW, out windowH);

    int editorAreaHeight = lineHeight * 2 + 8;
    int scrollbackBottom = windowH - editorAreaHeight - 4;
    int visibleLines = System.Math.Max(1, (scrollbackBottom - 8) / lineHeight);
    int count = overlay.Scrollback.Count;

    // Apply the overlay's ScrollOffset: the viewport ends at
    // (count - ScrollOffset), not at count. ScrollUp increments the offset
    // so older lines become visible.
    int endIndex = count - overlay.ScrollOffset;
    if (endIndex < 0) endIndex = 0;
    if (endIndex > count) endIndex = count;
    int firstIndex = System.Math.Max(0, endIndex - visibleLines);
    int shownRows = endIndex - firstIndex;
    int topY = scrollbackBottom - (shownRows * lineHeight);
    if (topY < 4) topY = 4;

    layout.Update(firstIndex, endIndex, topY, scrollbackBottom, lineHeight, windowW, TextLeftX);

    // When the overlay is open on top of a machine framebuffer, dim the
    // framebuffer behind the overlay so scrollback text stays readable
    // while the machine screen remains half-visible underneath. α=128 is
    // the "half visible" setting — user can hide the framebuffer entirely
    // with End (in overlay) or bg.off.
    if (framebufferShown)
    {
        SDL.SetRenderDrawColor(renderer, 18, 20, 26, 128);
        SDL.FRect dim = new SDL.FRect { X = 0, Y = 0, W = windowW, H = windowH };
        SDL.RenderFillRect(renderer, in dim);
    }

    // Paint character-level selection highlights BEHIND the text.
    if (selection.TryNormalised(out TextPosition selStart, out TextPosition selEnd))
    {
        SDL.SetRenderDrawColor(renderer, 70, 90, 150, 140);
        const int cw = Sdl2TextPainter.CharWidth;
        for (int i = selStart.Row; i <= selEnd.Row; i++)
        {
            if (i < firstIndex || i >= endIndex) continue;
            int rowY = topY + (i - firstIndex) * lineHeight;
            string lineText = overlay.Scrollback[i].Text;
            int colStart = (i == selStart.Row) ? selStart.Col : 0;
            int colEnd = (i == selEnd.Row) ? selEnd.Col : lineText.Length;
            int x0 = TextLeftX + colStart * cw;
            int x1 = TextLeftX + colEnd * cw;
            if (x1 > x0)
            {
                SDL.FRect hr = new SDL.FRect { X = x0, Y = rowY, W = x1 - x0, H = lineHeight };
                SDL.RenderFillRect(renderer, in hr);
            }
        }
    }

    // Scrollback text (honour ScrollOffset via endIndex)
    int y = topY;
    for (int i = firstIndex; i < endIndex; i++)
    {
        ScrollbackLine sl = overlay.Scrollback[i];
        SDL.Color color = ColorForKind(sl.Kind);
        if (sl.Kind == ScrollbackLineKind.Highlighted)
        {
            // A script menu's highlighted line, in reverse as the old RetroCore menu drew it: a
            // light bar the width of the text, the text dark on it.
            int barWidth = Sdl2TextPainter.Measure(sl.Text);
            SDL.FRect bar = new SDL.FRect { X = 8, Y = y, W = barWidth, H = lineHeight };
            SDL.SetRenderDrawColor(renderer, 220, 220, 220, 255);
            SDL.RenderFillRect(renderer, in bar);
        }

        textPainter.Draw(sl.Text, color, 8, y);
        y += lineHeight;
    }

    // Separator
    SDL.SetRenderDrawColor(renderer, 60, 60, 80, 255);
    SDL.FRect sep = new SDL.FRect { X = 0, Y = scrollbackBottom, W = windowW, H = 1 };
    SDL.RenderFillRect(renderer, in sep);

    // Editor line
    int editorY = scrollbackBottom + 4;
    string prompt = "cli> ";
    SDL.Color promptColor = Color(120, 220, 120, 255);
    int promptW = Sdl2TextPainter.Measure(prompt);
    textPainter.Draw(prompt, promptColor, 8, editorY);

    string text = overlay.Editor.Text;
    SDL.Color textColor = Color(230, 230, 230, 255);
    textPainter.Draw(text, textColor, 8 + promptW, editorY);

    // Caret
    // Every character is as wide as every other, so the caret's column gives its place.
    int caretX = 8 + promptW + overlay.Editor.Caret * Sdl2TextPainter.CharWidth;
    SDL.SetRenderDrawColor(renderer, 230, 230, 230, 255);
    SDL.FRect caretRect = new SDL.FRect { X = caretX, Y = editorY, W = 2, H = lineHeight - 2 };
    SDL.RenderFillRect(renderer, in caretRect);

    if (overlay.LastCompletion.Kind == CompletionActionKind.ShowList)
    {
        IReadOnlyList<string> cands = overlay.LastCompletion.Candidates;
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.Append("  ");
        for (int i = 0; i < cands.Count; i++)
        {
            if (i > 0) sb.Append("   ");
            sb.Append(cands[i]);
            if (sb.Length > 200) { sb.Append(" …"); break; }
        }
        textPainter.Draw(sb.ToString(), Color(180, 180, 120, 255), 8, editorY + lineHeight);
    }
}

static SDL.Color Color(byte r, byte g, byte b, byte a) => new SDL.Color { R = r, G = g, B = b, A = a };

static SDL.Color ColorForKind(ScrollbackLineKind kind) => kind switch
{
    ScrollbackLineKind.CommandError => Color(240, 110, 110, 255),
    ScrollbackLineKind.UserEcho => Color(140, 180, 240, 255),
    ScrollbackLineKind.MachineIo => Color(200, 200, 140, 255),
    ScrollbackLineKind.Trace => Color(130, 130, 130, 255),
    ScrollbackLineKind.Async => Color(230, 180, 80, 255),
    ScrollbackLineKind.Highlighted => Color(20, 20, 20, 255),
    _ => Color(220, 220, 220, 255),
};

// ── Support classes used only by retrocore-cli ─────────────────────────
// What used to live below — TextPosition / LayoutState / SelectionState,
// PasteQueue / MachineInputHelper, and FramebufferBlitter — has moved
// into the right NuGet packages:
//   * Selection types  → RetroCore.UI.TextOverlay.Selection
//   * Paste / inject   → RetroCore.Machines.Base
//   * Framebuffer blit → RetroCore.UI.Sdl2 (Sdl2FramebufferBlitter)
// What stays here is used only by retrocore-cli.

/// <summary>
/// How retrocore-cli holds the mouse for the machine (TODO item 16): SDL's relative mouse mode
/// hides the pointer, keeps it in the window and still reports every move as xrel/yrel.
/// </summary>
/// <summary>
/// The clipboard retrocore-cli hands its commands: the desktop's while SDL's video part is started
/// (there is a window), the program's own before that and for a run with no window.
/// </summary>
internal sealed class HostClipboard : RetroCore.Hosting.Abstractions.IClipboardSource
{
    private readonly Sdl2ClipboardSource _desktop = new Sdl2ClipboardSource();
    private readonly RetroCore.Hosting.Machines.Console.ProgramClipboard _program = new RetroCore.Hosting.Machines.Console.ProgramClipboard();

    /// <summary>
    /// Gets a value indicating whether the clipboard in use holds text.
    /// </summary>
    public bool HasText => Current().HasText;

    /// <summary>
    /// Reads the text on the clipboard in use.
    /// </summary>
    /// <returns>
    /// The text, empty when there is none.
    /// </returns>
    public string GetText() => Current().GetText();

    /// <summary>
    /// Puts text on the clipboard in use.
    /// </summary>
    /// <param name="text">
    /// The text to put there.
    /// </param>
    public void SetText(string text) => Current().SetText(text);

    private RetroCore.Hosting.Abstractions.IClipboardSource Current()
    {
        bool sdlVideo = SDL.WasInit(SDL.InitFlags.Video) != 0;
        return sdlVideo ? _desktop : _program;
    }
}

/// <summary>
/// The window thread's wait between two passes of the window loop.
/// </summary>
/// <remarks>
/// On Windows the thread waits in MsgWaitForMultipleObjectsEx, which is a wait for window messages
/// with a time limit, so Windows sees a thread that waits for input. A new message ends one wait
/// and the next one runs for the time that is left, so the loop still makes one pass per frame and
/// its messages are read at the start of the next pass, as before. Elsewhere it is SDL's sleep.
/// </remarks>
internal static class WindowWait
{
    private const uint QsAllInput = 0x04FF;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr handles, uint milliseconds, uint wakeMask, uint flags);

    /// <summary>
    /// Waits until SDL's millisecond clock reaches <paramref name="dueTicks"/>.
    /// </summary>
    /// <param name="dueTicks">
    /// The time to wait for, as SDL_GetTicks counts it.
    /// </param>
    public static void UntilTicks(ulong dueTicks)
    {
        while (true)
        {
            ulong now = SDL.GetTicks();
            if (now >= dueTicks) return;
            uint left = (uint)(dueTicks - now);
            if (OperatingSystem.IsWindows())
            {
                MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, left, QsAllInput, 0);
            }
            else
            {
                SDL.Delay(left);
            }
        }
    }
}

internal sealed class SdlPointerLock : RetroCore.Hosting.Machines.Input.IHostPointerLock
{
    private readonly IntPtr _window;

    public SdlPointerLock(IntPtr window)
    {
        _window = window;
    }

    public void Lock() { SDL.SetWindowRelativeMouseMode(_window, true); }

    public void Unlock() { SDL.SetWindowRelativeMouseMode(_window, false); }
}

/// <summary>
/// SDL work that must run on the window thread, queued by a handler that may run on another one
/// (a machine attached or detached from the MCP thread or the engine thread).
/// </summary>
internal delegate void WindowWork();

// A piece of work for the cli> command thread (a typed line, the start scripts).
internal delegate void CliWork();


/// <summary>
/// retrocore-cli's chooser for script questions. With no window it asks on the terminal: through
/// the no-window session once it runs, before that on the console itself (a start script). In the
/// window it asks in the cli> overlay (<see cref="OverlayChooser"/>) when the question comes from
/// another thread than the window's (a typed command, a script, the MCP port); a question on the
/// window thread itself (a start script, run before the window loop) takes the default, since
/// nothing could read the answer there.
/// </summary>
internal sealed class HostPrompter : ICommandPrompter
{
    private readonly TextConsolePrompter _console = new TextConsolePrompter(TextConsolePrompter.WaitForConsoleKey, Console.Out.Write);
    private readonly int _windowThreadId;
    private TextConsolePrompter? _session;
    private TextConsoleSession? _sessionUsed;

    public HostPrompter(int windowThreadId, Sdl2OverlayState overlay, Sdl2ScrollbackSink sink)
    {
        _windowThreadId = windowThreadId;
        Overlay = new OverlayChooser(
            overlay.Open,
            (line, highlighted) => sink.Buffer.Append(line, highlighted ? ScrollbackLineKind.Highlighted : ScrollbackLineKind.CommandOutput),
            (linesFromEnd, line, highlighted) => sink.Buffer.ReplaceFromEnd(linesFromEnd, new ScrollbackLine(line, highlighted ? ScrollbackLineKind.Highlighted : ScrollbackLineKind.CommandOutput)));
    }

    public OverlayChooser Overlay { get; }

    public bool Windowed { get; set; }

    /// <summary>Puts a text on the window's command line.</summary>
    /// <param name="text">The text.</param>
    public delegate void LineFiller(string text);

    // The size of the window's text, once the window draws.
    public LayoutState? Layout { get; set; }

    public LineFiller? FillLine { get; set; }

    // Shows the help menu where the line was typed, and puts the command chosen on the next command line.
    public ICommandDescriptor? ShowHelp(RetroCore.Commands.Help.HelpMenu menu)
    {
        ICommandDescriptor? wanted;
        if (Windowed)
        {
            LayoutState? size = Layout;
            bool known = size != null && size.LineHeight > 0;
            wanted = Overlay.ShowHelp(
                menu,
                known ? (size!.WindowW - (2 * size.TextLeftX)) / Sdl2TextPainter.CharWidth : 80,
                known ? size!.ScrollbackBottom / size.LineHeight : 24);
            if (wanted != null) FillLine?.Invoke(wanted.Path + " ");
            return wanted;
        }

        TextConsoleSession? session = Session;
        if (session == null) return null;
        wanted = new TextHelpMenu(session.WaitForKey, session.WriteText, TerminalSize(true), TerminalSize(false)).Run(menu);
        if (wanted != null) session.FillNextLine(wanted.Path + " ");
        return wanted;
    }

    // The terminal's width or height; 80 by 24 when it has none (output sent to a file).
    private static int TerminalSize(bool width)
    {
        try
        {
            int size = width ? Console.WindowWidth : Console.WindowHeight;
            if (size > 0) return size;
        }
        catch (IOException)
        {
            // No terminal: the size of a VT100 is used.
        }

        return width ? 80 : 24;
    }

    public TextConsoleSession? Session { get; set; }

    public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
    {
        ICommandPrompter? asker = Asker();
        return asker == null ? parameter.DefaultValue : asker.Prompt(parameter, ctx);
    }

    public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
    {
        ICommandPrompter? asker = Asker();
        return asker == null ? defaultIndex : asker.Choose(title, options, defaultIndex, timeout);
    }

    public int? ChooseWithValueLines(string title, IReadOnlyList<string> options, IReadOnlyList<bool> cycling, int defaultIndex, TimeSpan? timeout)
    {
        ICommandPrompter? asker = Asker();
        return asker == null ? defaultIndex : asker.ChooseWithValueLines(title, options, cycling, defaultIndex, timeout);
    }

    public bool Confirm(string question, bool defaultAnswer)
    {
        ICommandPrompter? asker = Asker();
        return asker == null ? defaultAnswer : asker.Confirm(question, defaultAnswer);
    }

    // The chooser to use now, or null on the window thread in the window (no answer could come).
    private ICommandPrompter? Asker()
    {
        if (Windowed) return Environment.CurrentManagedThreadId == _windowThreadId ? null : Overlay.Prompter;
        TextConsoleSession? session = Session;
        if (session == null) return _console;
        if (!ReferenceEquals(session, _sessionUsed))
        {
            _session = new TextConsolePrompter(session.WaitForKey, session.WriteText);
            _sessionUsed = session;
        }

        return _session;
    }
}
