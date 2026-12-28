//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.CommandLine;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Which program is reading the start options: the help text and the notes on options that do
    /// nothing in one of them depend on it.
    /// </summary>
    public enum StartHost
    {
        /// <summary>The RetroCore window app (<c>retrocore</c>).</summary>
        WindowApp,

        /// <summary>retrocore-cli: one SDL2 window with the command line over the picture.</summary>
        CommandLine,
    }

    /// <summary>
    /// The start options of both RetroCore programs, the window app and retrocore-cli, read by one
    /// piece of code so every option means the same in both (Ronny, 2026-12-04: retrocore-cli must
    /// behave like the window app, just on the command line).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The options are RetroCore's table (<see cref="Specs"/>) on the general reader in
    /// <see cref="OptionTable"/>: each option is declared once with its kind of value, its help
    /// line, its .ini line and the programs that use it, and the reader and the help text both come
    /// from that. A machine package adds its own small table (the Mac IIci's
    /// <c>MacIIciStartOptions.Options</c>) by passing it to <see cref="Parse"/> and
    /// <see cref="HelpText"/>.
    /// </para>
    /// <para>
    /// A known option with a wrong or missing value is a problem (<see cref="Problems"/>): both
    /// programs then stop with the message before anything starts, so nothing runs with a value
    /// that was not asked for. An option that does nothing in one program is still accepted there,
    /// and the help text says so.
    /// </para>
    /// <para>
    /// Arguments that are not start options are left alone and are not problems: a machine reads
    /// its own switches (<c>--column=80</c>, <c>--monitor=...</c>) from the same command line
    /// (<see cref="MachineSwitches"/>), and the window app hands the line to Avalonia too.
    /// </para>
    /// <para>
    /// Start options are for one run. What is kept between runs is in the home's settings folder
    /// (<see cref="AppSettings"/>) and in each machine's <c>startup-&lt;id&gt;.cli</c> script, the
    /// .ini-style file of console commands (<c>machine.speed 150</c>, <c>log.dest file</c>, ...).
    /// </para>
    /// </remarks>
    public sealed class StartOptions
    {
        /// <summary>The window app's name in <see cref="OptionSpec.Hosts"/>.</summary>
        public const string WindowAppName = "retrocore";

        /// <summary>retrocore-cli's name in <see cref="OptionSpec.Hosts"/>.</summary>
        public const string CommandLineName = "retrocore-cli";

        /// <summary>The <c>--machine</c> option's name, for a machine package's options that need it.</summary>
        public const string MachineOption = "--machine";

        /// <summary>The window app only.</summary>
        private static readonly string[] WindowAppOnly = { WindowAppName };

        /// <summary>retrocore-cli only.</summary>
        private static readonly string[] CommandLineOnly = { CommandLineName };

        /// <summary>
        /// RetroCore's start options, in the order the help text lists them. Each is declared once
        /// here; the reader and the help of both programs come from this table.
        /// </summary>
        private static readonly OptionSpec[] Table =
        {
            new OptionSpec
            {
                Name = MachineOption, Kind = OptionKind.Text, ValueHint = "<id>",
                ValueWhat = "a machine id such as c64 ('machine.list' shows them)",
                Help = "Start this machine at launch (ids: 'machine.list' in the console, or the Machine Gallery). Without it no machine starts.",
                IniLine = "machine.create <id>",
                HostNotes = new Dictionary<string, string> { { CommandLineName, "With --dap the machine waits before its first instruction for a debugger." } },
            },
            new OptionSpec
            {
                Name = "--setup", Kind = OptionKind.Text, ValueHint = "<name>",
                ValueWhat = "the name of a saved setup of the --machine board",
                Check = CheckSetup,
                Requires = MachineOption, RequiresWhy = "the setup belongs to a machine board",
                Help = "Start the --machine board with this saved setup (its settings, disks, BIOS settings).",
                IniLine = "machine.start <board> --setup=\"<name>\"",
            },
            new OptionSpec
            {
                Name = "--machine-args", Kind = OptionKind.Text, ValueHint = "\"<switches>\"",
                ValueWhat = "the machine's switches in quotes, such as \"--column=80\"",
                ValueMayStartWithDashes = true,
                Requires = MachineOption, RequiresWhy = "the switches are for that machine",
                Help = "Switches given to the --machine machine when it is made, for example \"--column=80\" for the C128. The machine also reads its own switches from the rest of the command line; these win.",
            },
            new OptionSpec
            {
                Name = "--script", Aliases = new[] { "-f" }, Kind = OptionKind.ExistingFile, ValueHint = "<path>",
                ValueWhat = "the path of a console script file",
                Help = "Run a console script at launch (mount media, set breakpoints, ...). The file must exist; -f is the short form. With --machine it runs while the machine is still paused, after the machine's own startup-<id>.cli, so media is in before the boot; without --machine it runs once the program is up.",
                IniLine = "script.run <path>",
                HostNotes = new Dictionary<string, string> { { CommandLineName, "Without --script, a retrocore-cli.ini beside the program is run the same way when there is one; with --script it is not." } },
            },
            new OptionSpec
            {
                Name = "--speed", Kind = OptionKind.Percent, ValueHint = "<percent>",
                Min = MachineBase.MinSpeedPercent, Max = MachineBase.MaxSpeedPercent,
                Help = "Run machines at this percentage of their rated clock, 10-1000, for this run. Without it the saved choice is used (key speed-percent in preferences.txt at the top of the data folder, the same file for both programs; 'settings.speed 150' saves it).",
                IniLine = "machine.speed 150",
                HostNotes = new Dictionary<string, string> { { WindowAppName, "Machine > Speed saves the choice too." } },
            },
            new OptionSpec
            {
                Name = "--full-speed", Kind = OptionKind.Flag,
                Help = "Run machines as fast as the PC can, not at their rated clock, for this run. Without it the saved choice is used (key full-speed in preferences.txt; 'settings.speed full' saves it).",
                IniLine = "machine.speed full",
                HostNotes = new Dictionary<string, string> { { WindowAppName, "Machine > Full speed saves the choice too." } },
            },
            new OptionSpec
            {
                Name = "--memory-limit", Kind = OptionKind.Text, ValueHint = "<MB>",
                ValueWhat = "a whole number of megabytes such as 8192",
                Check = CheckMemoryLimit,
                Help = "Pause the running machine when the program uses this many megabytes, for this run (default 4096; a warning comes at 75 %). Nothing is lost; running the machine again carries on.",
                IniLine = "memory.limit 8192",
                HostNotes = new Dictionary<string, string>
                {
                    { WindowAppName, "Preferences > Machines saves it (key memory-limit-mb in preferences.txt)." },
                    { CommandLineName, "A machine's startup-<id>.cli script can carry the 'memory.limit' line." },
                },
            },
            new OptionSpec
            {
                Name = "--dap", Kind = OptionKind.FlagOrPort,
                Help = "Turn the debugger (DAP) listener on for this run, on <port> (1-65535). With --machine the machine is held before its first instruction until a debugger continues it ('cpu.continue' in the console). Without a port: the saved port (key dap-port in preferences.txt, default 4712).",
                HostNotes = new Dictionary<string, string> { { WindowAppName, "Preferences > DAP keeps it on for every run." } },
            },
            new OptionSpec
            {
                Name = "--dap-cpu", Kind = OptionKind.Text, ValueHint = "<name>[=<port>]",
                ValueWhat = "a CPU name, with =<port> if you want one, such as z80=4712",
                Check = CheckDapCpu, Repeatable = true,
                Requires = MachineOption, RequiresWhy = "the CPU belongs to that machine",
                Help = "Also a debugger listener for a second CPU of the --machine machine (the C128's z80, a drive's CPU), on <port> or one the system picks. Can be given more than once.",
            },
            new OptionSpec
            {
                Name = "--mcp", Kind = OptionKind.FlagOrPort,
                Help = "Turn the command server (MCP: cli_run, cli_commands, cli_output) on for this run, on <port> (1-65535). Without a port: the saved port (key mcp-port in preferences.txt, default 46000).",
                IniLine = "mcp.start <port>",
                HostNotes = new Dictionary<string, string>
                {
                    { WindowAppName, "Preferences > MCP keeps it on for every run (key mcp-enabled)." },
                    { CommandLineName, "The RETROCORE_MCP_PORT environment variable, when it is set, comes before the saved port." },
                },
            },
            new OptionSpec
            {
                Name = "--console", Kind = OptionKind.Flag,
                Help = "Never open a window: the machine's console is this terminal (keys to the machine, its output here). F12 opens the cli> command line and goes back; 'exit' at cli> quits. A machine that can run without its screen (Sun) is started with no screen and no keyboard, so it finds its console on serial port A itself, as the real one does; a machine with only a picture is not started. Without --console or --window the machine decides: a window when it has a screen, this terminal when it has only a console. Chosen at start, so there is no script line for it.",
                Hosts = CommandLineOnly,
                IgnoredNote = "accepted and has no effect: the window app always has its window.",
            },
            new OptionSpec
            {
                Name = "--window", Kind = OptionKind.Flag,
                Help = "Always open a window, also for a machine with only a console (it is shown in the window as a terminal). Without --console or --window the machine decides. Chosen at start, so there is no script line for it.",
                Hosts = CommandLineOnly,
                IgnoredNote = "accepted and has no effect: the window app always has its window.",
            },
            new OptionSpec
            {
                Name = "--home", Kind = OptionKind.Text, ValueHint = "<folder>",
                ValueWhat = "the full path of a RetroCore data folder",
                Check = CheckHome,
                Help = "Use this folder as RetroCore's data folder (Machines, ROMs, disks, settings), for this run only: the folder chosen in the settings is not read or changed. An existing RetroCore data folder can be given as it is; logs go in its Logs folder. Made for Docker, where it is a folder mounted from outside (docker run -v ~/retrocore:/data ... --home /data). Chosen at start, so there is no script line for it.",
                Hosts = CommandLineOnly,
                IgnoredNote = "accepted and has no effect: the window app uses the data folder chosen in its settings.",
            },
            new OptionSpec
            {
                Name = "--mcp-all-addresses", Kind = OptionKind.Flag,
                Requires = "--mcp", RequiresWhy = "it says where the command server listens",
                Help = "Let the command server (--mcp) listen on every address of the computer, not only 127.0.0.1: for a container (Docker: docker run -p 46000:46000). Anyone who reaches the port controls the emulator and can read and write files in its data folder; there is no password.",
                IniLine = "mcp.start <port> all",
                Hosts = CommandLineOnly,
                IgnoredNote = "accepted and has no effect in the window app: its command server stays on 127.0.0.1.",
            },
            new OptionSpec
            {
                Name = "--console-tcp", Kind = OptionKind.Port, ValueHint = "<port>",
                ValueWhat = "a TCP port such as 2323",
                Requires = MachineOption, RequiresWhy = "the console belongs to the machine",
                Help = "Also put the machine's primary console (the one the machine names) on this TCP port, for a telnet client; every address may connect (Docker: docker run -p 2323:2323). Works with or without a window and next to --console; the line format of the port (7E1 on a Sun) is applied.",
                IniLine = "console.attach primary tcp:server:<port>",
                Hosts = CommandLineOnly,
                IgnoredNote = "accepted and has no effect in the window app: put the line 'console.attach primary tcp:server:<port>' in the machine's startup script there.",
            },
            new OptionSpec
            {
                Name = "--font", Kind = OptionKind.ExistingFile, ValueHint = "<path.ttf>",
                ValueWhat = "the path of a .ttf font file",
                Help = "The font of retrocore-cli's command line. The file must exist. Without it: the first .ttf in a fonts folder beside the program, else Consolas or Lucida Console.",
                Hosts = CommandLineOnly,
                IgnoredNote = "accepted and has no effect: the window app uses its own fonts.",
            },
            new OptionSpec
            {
                Name = "--demozoo-key", Kind = OptionKind.Text, ValueHint = "<key>",
                ValueWhat = "your Demozoo API key",
                Help = "Your own Demozoo API key, for this run (Demozoo needs one from 1 November 2026; make it under your Demozoo account). Preferences > Machines keeps it for every run (key demozoo-key). An apikey in an entry of Media\\online-sources.json wins over both, for that entry.",
                Hosts = WindowAppOnly,
                IgnoredNote = "accepted; retrocore-cli has no online media catalogue yet, so it is not used.",
            },
            new OptionSpec
            {
                Name = "--log-to", Kind = OptionKind.Text, ValueHint = "<list>",
                ValueWhat = "any of console, trace, file, nats separated by commas, or off",
                Check = CheckLogTo,
                Help = "Where the emulator log goes, for this run: any of console, trace, file, nats, separated by commas (or off). Without it the saved choice is used (key log-to in preferences.txt).",
                IniLine = "log.dest <list>",
                HostNotes = new Dictionary<string, string> { { WindowAppName, "The Log Messages window gets the lines too." } },
            },
            new OptionSpec
            {
                Name = "--log-file", Kind = OptionKind.Text, ValueHint = "<path>",
                ValueWhat = "the path of the log file",
                Help = "The file the 'file' destination writes to (default file-trace.txt in %LOCALAPPDATA%\\RetroCore\\Logs; saved: key log-file).",
                IniLine = "log.file <path>",
            },
            new OptionSpec
            {
                Name = "--console-log", Kind = OptionKind.Text, ValueHint = "<path>",
                ValueWhat = "the path of the file for the console's text",
                Help = "Copy what the machine's main console prints to this file, each line with the PC's time, from the moment the machine is made. Text is added at the end of a file that exists.",
                IniLine = "console.log <path>",
            },
            new OptionSpec
            {
                Name = "--nats-server", Kind = OptionKind.Text, ValueHint = "<url>",
                ValueWhat = "a NATS server address such as nats://localhost:4222",
                Help = "The NATS server for the 'nats' destination (default nats://localhost:4222; saved: key nats-server).",
            },
            new OptionSpec
            {
                Name = "--nats-subject", Kind = OptionKind.Text, ValueHint = "<topic>",
                ValueWhat = "a NATS topic such as LOG",
                Help = "The NATS topic each log line is published on (default LOG; saved: key nats-subject).",
            },
            new OptionSpec
            {
                Name = "--help", Aliases = new[] { "-h", "/?" }, Kind = OptionKind.Flag,
                Help = "Show this text.",
            },
        };

        /// <summary>
        /// Creates the options from what the reader found.
        /// </summary>
        /// <param name="result">What the reader found.</param>
        private StartOptions(OptionResult result)
        {
            Result = result;
        }

        /// <summary>
        /// Gets what the reader found: every option given (a machine package's too) and the
        /// arguments that are not options.
        /// </summary>
        public OptionResult Result { get; }

        /// <summary>Gets the catalogue id of the machine to start at launch (<c>--machine</c>), or null.</summary>
        public string? MachineId
        {
            get { return Result.Value(MachineOption); }
        }

        /// <summary>Gets the saved setup to start the machine with (<c>--setup</c>), or null.</summary>
        public string? Setup
        {
            get { return Result.Value("--setup")?.Trim('"'); }
        }

        /// <summary>Gets the switches for the machine (<c>--machine-args</c>), as one text, or null.</summary>
        public string? MachineArgs
        {
            get { return Result.Value("--machine-args"); }
        }

        /// <summary>Gets the console script to run (<c>--script</c>), or null.</summary>
        public string? Script
        {
            get { return Result.Value("--script"); }
        }

        /// <summary>Gets the speed in percent of the rated clock (<c>--speed</c>), held to 10-1000, or 0 when not given.</summary>
        public int SpeedPercent
        {
            get { return Result.Integer("--speed") ?? 0; }
        }

        /// <summary>Gets a value indicating whether <c>--full-speed</c> was given.</summary>
        public bool FullSpeed
        {
            get { return Result.Has("--full-speed"); }
        }

        /// <summary>
        /// Gets the memory limit in megabytes (<c>--memory-limit</c>), or 0 when not given.
        /// </summary>
        public int MemoryLimitMegabytes
        {
            get
            {
                string? text = Result.Value("--memory-limit");
                return text != null && RetroCore.Common.Memory.MemoryLimitMonitor.TryParseLimit(text, out int limit) ? limit : 0;
            }
        }

        /// <summary>Gets a value indicating whether <c>--dap</c> or <c>--dap=&lt;port&gt;</c> was given.</summary>
        public bool Dap
        {
            get { return Result.Has("--dap"); }
        }

        /// <summary>Gets the port from <c>--dap=&lt;port&gt;</c>, or null to use the saved or default port.</summary>
        public int? DapPort
        {
            get { return Result.Integer("--dap"); }
        }

        /// <summary>Gets the <c>--dap-cpu</c> specs as given ("z80" or "z80=4712"), in order.</summary>
        public IReadOnlyList<string> DapCpuSpecs
        {
            get { return Result.Values("--dap-cpu"); }
        }

        /// <summary>Gets a value indicating whether <c>--mcp</c> or <c>--mcp=&lt;port&gt;</c> was given.</summary>
        public bool Mcp
        {
            get { return Result.Has("--mcp"); }
        }

        /// <summary>Gets the port from <c>--mcp=&lt;port&gt;</c>, or null to use the saved or default port.</summary>
        public int? McpPort
        {
            get { return Result.Integer("--mcp"); }
        }

        /// <summary>
        /// Gets a value indicating whether <c>--console</c> was given: start with no window, the
        /// machine's console on the terminal.
        /// </summary>
        public bool NoWindow
        {
            get { return Result.Has("--console"); }
        }

        /// <summary>
        /// Gets a value indicating whether <c>--window</c> was given: always open a window, also for a
        /// machine with only a console.
        /// </summary>
        public bool ForceWindow
        {
            get { return Result.Has("--window"); }
        }

        /// <summary>
        /// Gets the data folder of <c>--home</c>, or null when it was not given.
        /// </summary>
        public string? Home
        {
            get { return Result.Value("--home"); }
        }

        /// <summary>
        /// Gets the TCP port of <c>--console-tcp</c>, or null when it was not given.
        /// </summary>
        public int? ConsoleTcpPort
        {
            get { return Result.Integer("--console-tcp"); }
        }

        /// <summary>
        /// Gets a value indicating whether <c>--mcp-all-addresses</c> was given: the command server listens on every address.
        /// </summary>
        public bool McpAllAddresses
        {
            get { return Result.Has("--mcp-all-addresses"); }
        }

        /// <summary>Gets the font file (<c>--font</c>), or null.</summary>
        public string? Font
        {
            get { return Result.Value("--font"); }
        }

        /// <summary>Gets the Demozoo key (<c>--demozoo-key</c>), or null.</summary>
        public string? DemozooKey
        {
            get { return Result.Value("--demozoo-key"); }
        }

        /// <summary>Gets where the log goes (<c>--log-to</c>), or null.</summary>
        public string? LogTo
        {
            get { return Result.Value("--log-to"); }
        }

        /// <summary>Gets the log file (<c>--log-file</c>), or null.</summary>
        public string? LogFile
        {
            get { return Result.Value("--log-file"); }
        }

        /// <summary>Gets the file for the main console's text (<c>--console-log</c>), or null.</summary>
        public string? ConsoleLog
        {
            get { return Result.Value("--console-log"); }
        }

        /// <summary>Gets the NATS server (<c>--nats-server</c>), or null.</summary>
        public string? NatsServer
        {
            get { return Result.Value("--nats-server"); }
        }

        /// <summary>Gets the NATS topic (<c>--nats-subject</c>), or null.</summary>
        public string? NatsSubject
        {
            get { return Result.Value("--nats-subject"); }
        }

        /// <summary>Gets a value indicating whether the help text was asked for.</summary>
        public bool Help
        {
            get { return Result.Has("--help"); }
        }

        /// <summary>
        /// Gets what is wrong with the command line, one plain sentence each, naming the option and
        /// what it takes. Empty when nothing is. Both programs stop when it is not empty.
        /// </summary>
        public IReadOnlyList<string> Problems
        {
            get { return Result.Problems; }
        }

        /// <summary>
        /// Gets every problem in one text, or null when there is none.
        /// </summary>
        public string? Problem
        {
            get { return Result.Problem; }
        }

        /// <summary>
        /// Gets RetroCore's own start options (without any machine package's), in the order the
        /// help text lists them.
        /// </summary>
        public static IReadOnlyList<OptionSpec> Specs
        {
            get { return Table; }
        }

        /// <summary>
        /// Reads the start options out of a command line.
        /// </summary>
        /// <param name="args">The command line, as <c>Main</c> receives it.</param>
        /// <param name="extra">Options a machine package adds (for example the Mac IIci's).</param>
        /// <returns>What the command line asks for, with any problems.</returns>
        public static StartOptions Parse(string[]? args, params OptionSpec[] extra)
        {
            return new StartOptions(BuildTable(extra).Parse(args));
        }

        /// <summary>
        /// The help text of one program: every start option, with what is different in that
        /// program, and where the files and the saved settings live.
        /// </summary>
        /// <param name="host">The program.</param>
        /// <param name="extra">Options a machine package adds (for example the Mac IIci's).</param>
        /// <returns>The text, lines ended by new-line characters.</returns>
        public static string HelpText(StartHost host, params OptionSpec[] extra)
        {
            string name = HostName(host);
            string text = BuildTable(extra).HelpText(
                name + " [options]\nThe window app (retrocore) and retrocore-cli take the same options and keep the same settings.\n",
                name, name);
            return text
                + "\n"
                + "Anything else on the command line is not a start option: the --machine machine reads the\n"
                + "switches it knows from it (for example --column=80) and ignores the rest. A start option with\n"
                + "a wrong or missing value stops the program with a message; nothing starts. Every option with a\n"
                + "value can be written '--option value' or '--option=value'.\n\n"
                + "Saved settings, the same file for both programs, at the top of the data folder: config.json\n"
                + "(the machine used last, the favourites and the recent list) and preferences.txt (the speed\n"
                + "choice, the DAP and MCP ports, the log choices and the other program-wide choices). In the\n"
                + "console of either program: 'settings' shows them, 'settings.speed' and 'settings.favourite'\n"
                + "change them.\n\n"
                + "Where files live: the pointer file %USERPROFILE%\\RetroCore\\data-root.json names the data\n"
                + "folder, which holds everything: config.json, preferences.txt, Machines (one folder per machine\n"
                + "with all of its files), Themes, Exports, Cache, Downloads and Screenshots. With no pointer file\n"
                + "%USERPROFILE%\\RetroCore itself is the data folder. The first start with no pointer file takes\n"
                + "over the old Documents\\RetroCore as the data folder: its marker file and the pointer file are\n"
                + "written, nothing is copied or moved. The logs and crash.log are in the hidden folder\n"
                + "%LOCALAPPDATA%\\RetroCore. Console commands: 'storage', 'storage.move <folder>', and when the\n"
                + "data folder is missing 'storage.home retry|default|<folder>'. There is no .ini line for the\n"
                + "data folder: the pointer file is read before anything else starts.\n";
        }

        /// <summary>
        /// Gets the name a program has in <see cref="OptionSpec.Hosts"/>.
        /// </summary>
        /// <param name="host">The program.</param>
        /// <returns><see cref="WindowAppName"/> or <see cref="CommandLineName"/>.</returns>
        public static string HostName(StartHost host)
        {
            return host == StartHost.WindowApp ? WindowAppName : CommandLineName;
        }

        /// <summary>
        /// Splits a <c>--dap-cpu</c> spec into the CPU's name and its port (0 when none was given,
        /// so the system picks one). The spec was checked when it was read.
        /// </summary>
        /// <param name="spec">"z80" or "z80=4712".</param>
        /// <param name="name">The CPU's name.</param>
        /// <param name="port">The port, or 0.</param>
        public static void SplitDapCpu(string spec, out string name, out int port)
        {
            int eq = spec.IndexOf('=');
            if (eq < 0)
            {
                name = spec;
                port = 0;
                return;
            }
            name = spec.Substring(0, eq);
            int.TryParse(spec.Substring(eq + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port);
        }

        /// <summary>
        /// Adds a problem found outside the table (a check only the program can make), so the
        /// program stops with it like with the others.
        /// </summary>
        /// <param name="problem">One plain sentence naming the option and what it takes.</param>
        public void AddProblem(string problem)
        {
            Result.AddProblem(problem);
        }

        /// <summary>
        /// The console command that makes the <c>--machine</c> machine, with its <c>--setup</c>:
        /// <c>machine.create &lt;id&gt; [--setup="&lt;name&gt;"]</c>. It leaves the machine paused.
        /// </summary>
        /// <returns>The command, or null when no machine was asked for.</returns>
        public string? MachineCreateCommand()
        {
            if (string.IsNullOrEmpty(MachineId)) return null;
            return "machine.create " + MachineId
                + (string.IsNullOrWhiteSpace(Setup) ? string.Empty : " --setup=\"" + Setup + "\"");
        }

        /// <summary>
        /// The switches to give the <c>--machine</c> machine (<c>IConfigurableMachine.ConfigureFromArgs</c>)
        /// once it is made: the arguments that are not start options (<c>--column=80</c>,
        /// <c>--monitor=...</c>), then the <c>--machine-args</c> text split into its switches, so the
        /// switches given with <c>--machine-args</c> win.
        /// </summary>
        /// <remarks>
        /// One call with everything: two calls let the second one put back the defaults of switches
        /// the first one set. Empty when there are none; then the host does not call the machine at
        /// all, so the machine keeps the options saved for it (a machine sets every switch it knows
        /// on each call, the missing ones to their defaults). Start options are left out: no machine
        /// knows them.
        /// </remarks>
        /// <returns>The switches; empty when there are none.</returns>
        public string[] MachineSwitches()
        {
            IReadOnlyList<string> others = Result.Others;
            List<string> list = new List<string>(others.Count + 4);
            for (int i = 0; i < others.Count; i++) list.Add(others[i]);
            string? machineArgs = MachineArgs;
            if (!string.IsNullOrWhiteSpace(machineArgs))
            {
                string[] parts = machineArgs.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++) list.Add(parts[i]);
            }
            return list.ToArray();
        }

        /// <summary>RetroCore's table with a machine package's options after it.</summary>
        private static OptionTable BuildTable(OptionSpec[]? extra)
        {
            OptionTable table = new OptionTable().Add(Table);
            if (extra != null && extra.Length > 0) table.Add(extra);
            return table;
        }

        /// <summary>
        /// Checks a <c>--home</c> folder: a full path to a folder that is there.
        /// </summary>
        /// <param name="value">
        /// The value as given on the command line.
        /// </param>
        /// <returns>
        /// Null when it names an existing folder by its full path; otherwise what is wrong.
        /// </returns>
        /// <remarks>
        /// A missing folder is refused rather than made: in Docker a missing folder means the outside folder
        /// was not mounted, and data written inside the container would be lost when it stops.
        /// </remarks>
        private static string? CheckHome(string value)
        {
            string folder = value.Trim('"').Trim();
            if (!System.IO.Path.IsPathFullyQualified(folder)) return "'" + value + "' is not a full path.";
            if (!System.IO.Directory.Exists(folder)) return "the folder " + folder + " is not there (in Docker: is it mounted with -v?).";
            return null;
        }

        /// <summary>Checks a <c>--setup</c> name: quotes alone are no name.</summary>
        private static string? CheckSetup(string value)
        {
            return value.Trim('"').Trim().Length == 0 ? "a setup needs a name." : null;
        }

        /// <summary>
        /// Checks a <c>--memory-limit</c> value.
        /// </summary>
        /// <param name="value">
        /// The value as given on the command line.
        /// </param>
        /// <returns>
        /// Null when <paramref name="value"/> is a whole number of megabytes; otherwise the message that says what it takes.
        /// </returns>
        private static string? CheckMemoryLimit(string value)
        {
            return RetroCore.Common.Memory.MemoryLimitMonitor.TryParseLimit(value, out _)
                ? null
                : "'" + value + "' is not a whole number of megabytes such as 8192.";
        }

        /// <summary>Checks a <c>--log-to</c> list.</summary>
        private static string? CheckLogTo(string value)
        {
            return RetroCore.Common.Logger.TryParseDestinations(value, out _)
                ? null
                : "'" + value + "' is not a list of console, trace, file, nats or off.";
        }

        /// <summary>Checks a <c>--dap-cpu</c> spec: "name" or "name=port".</summary>
        private static string? CheckDapCpu(string spec)
        {
            int eq = spec.IndexOf('=');
            string name = eq < 0 ? spec : spec.Substring(0, eq);
            if (name.Length == 0) return "there is no CPU name; write it as z80 or z80=4712.";
            if (eq >= 0 && !OptionValues.TryPort(spec.Substring(eq + 1), out _, out string? error)) return error;
            return null;
        }
    }
}
