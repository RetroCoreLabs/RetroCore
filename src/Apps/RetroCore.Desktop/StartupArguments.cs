//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Hosting.Machines.Config;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The command-line arguments the RetroCore app understands.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Kept apart from <see cref="Program"/> so a unit test can read what a command line means
    /// without starting the app. Anything that is not a start option is left alone: Avalonia
    /// receives the same arguments, and the <c>--machine</c> machine reads its own switches.
    /// </para>
    /// <para>
    /// The reading itself is the shared <see cref="StartOptions"/> (RetroCore.Hosting.Machines), the
    /// same code retrocore-cli uses, so every option means the same in both programs (2026-12-04;
    /// asked for first on 2026-10-30: labs name the program to start, one command line for both).
    /// This class only adds the window app's names for what it reads.
    /// </para>
    /// </remarks>
    public sealed class StartupArguments
    {
        /// <summary>
        /// Creates the arguments over what the shared reader found.
        /// </summary>
        /// <param name="options">The start options.</param>
        private StartupArguments(StartOptions options)
        {
            Options = options;
        }

        /// <summary>
        /// Creates empty arguments (no command line).
        /// </summary>
        public StartupArguments()
            : this(StartOptions.Parse(null))
        {
        }

        /// <summary>
        /// Gets everything the shared reader found, for the options this class has no name for
        /// (<c>--setup</c>, <c>--machine-args</c>, <c>--dap-cpu</c>, the Mac IIci options, ...).
        /// </summary>
        public StartOptions Options { get; }

        /// <summary>
        /// Gets the CLI script to run once the machine has started (<c>--script &lt;path&gt;</c>),
        /// or <c>null</c>.
        /// </summary>
        public string? Script => Options.Script;

        /// <summary>
        /// Gets the catalogue id of the machine to start at launch
        /// (<c>--machine &lt;id&gt;</c>), or <c>null</c>.
        /// </summary>
        public string? MachineId => Options.MachineId;

        /// <summary>
        /// Gets a value indicating whether <c>--full-speed</c> was given.
        /// </summary>
        public bool FullSpeed => Options.FullSpeed;

        /// <summary>
        /// Gets the speed given with <c>--speed</c>, in percent of the rated clock, or 0 when none was given.
        /// </summary>
        public int SpeedPercent => Options.SpeedPercent;

        /// <summary>
        /// Gets the memory limit given with <c>--memory-limit</c>, in megabytes, or 0 when none was given.
        /// </summary>
        public int MemoryLimitMegabytes => Options.MemoryLimitMegabytes;

        /// <summary>
        /// Gets a value indicating whether <c>--dap</c> or <c>--dap=&lt;port&gt;</c> was given: turn
        /// the debugger listener on for this run and, with <c>--machine</c>, hold the machine
        /// before its first instruction until a debugger continues it. retrocore-cli's flag means
        /// the same.
        /// </summary>
        public bool Dap => Options.Dap;

        /// <summary>
        /// Gets the TCP port from <c>--dap=&lt;port&gt;</c>, or <c>null</c> to use the one saved in
        /// Preferences.
        /// </summary>
        public int? DapPort => Options.DapPort;

        /// <summary>
        /// Gets a value indicating whether <c>--mcp</c> or <c>--mcp=&lt;port&gt;</c> was given: turn
        /// the command server (the cli_run, cli_commands and cli_output tools) on for this run. The
        /// mcp-enabled line of preferences.txt keeps it on for every run.
        /// </summary>
        public bool Mcp => Options.Mcp;

        /// <summary>
        /// Gets the TCP port from <c>--mcp=&lt;port&gt;</c>, for this run, or <c>null</c> to use the
        /// one saved in Preferences (key mcp-port, default 46000).
        /// </summary>
        public int? McpPort => Options.McpPort;

        /// <summary>
        /// Gets the Demozoo key given after <c>--demozoo-key</c>, for this run, or <c>null</c> to
        /// use the <c>demozoo-key</c> line of preferences.txt.
        /// </summary>
        /// <remarks>
        /// Demozoo's API needs a key from 1 November 2026; each user makes their own under their
        /// Demozoo account, and none is shipped (Ronny, 2026-10-31).
        /// </remarks>
        public string? DemozooKey => Options.DemozooKey;

        /// <summary>
        /// Gets where the emulator log goes for this run (<c>--log-to console,file,nats</c>), or
        /// <c>null</c> to use the <c>log-to</c> line of preferences.txt.
        /// </summary>
        public string? LogTo => Options.LogTo;

        /// <summary>
        /// Gets the file the file log destination writes to (<c>--log-file path</c>), or <c>null</c>.
        /// </summary>
        public string? LogFile => Options.LogFile;

        /// <summary>
        /// Gets the NATS server log lines go to (<c>--nats-server url</c>), or <c>null</c>.
        /// </summary>
        public string? NatsServer => Options.NatsServer;

        /// <summary>
        /// Gets the NATS topic log lines are published on (<c>--nats-subject topic</c>), or <c>null</c>.
        /// </summary>
        public string? NatsSubject => Options.NatsSubject;

        /// <summary>
        /// Gets what is wrong with the command line, one sentence per problem naming the option and
        /// what it takes, or <c>null</c>. The app does not start then: it shows the message and stops.
        /// </summary>
        public string? Problem => Options.Problem;

        /// <summary>
        /// Gets every problem, one plain sentence each; empty when there is none.
        /// </summary>
        public IReadOnlyList<string> Problems => Options.Problems;

        /// <summary>
        /// Gets a value indicating whether the app must stop before it opens its window, because the
        /// command line has a problem.
        /// </summary>
        public bool MustStop => Options.Problems.Count > 0;

        /// <summary>
        /// Gets a value indicating whether the help text was asked for (<c>--help</c>, <c>-h</c>,
        /// <c>/?</c>).
        /// </summary>
        public bool Help => Options.Help;

        /// <summary>
        /// Reads the app's own flags out of a command line, with the shared reader, and checks the
        /// Mac IIci values only that machine's package can check.
        /// </summary>
        /// <param name="args">The command line, as <c>Main</c> receives it.</param>
        /// <returns>What the command line asks for.</returns>
        public static StartupArguments Parse(string[] args)
        {
            // The Mac IIci package adds its own small table of options, checked with the rest.
            return new StartupArguments(StartOptions.Parse(args, RetroCore.Machines.MacIIci.MacIIciStartOptions.Options));
        }
    }
}
