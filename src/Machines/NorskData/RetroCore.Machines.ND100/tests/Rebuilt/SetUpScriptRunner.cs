//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Engine;
using RetroCore.Commands.Scripting.Interpreter;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// Runs a set-up script against an ND-100 machine the way a host program does: the machine's
    /// own commands in a dispatcher, and the script reader handing each line of the file to it.
    /// </summary>
    /// <remarks>
    /// This stands where the old debugger's command parser stood in the tests of the set-up
    /// files. A menu in the script is answered by <see cref="MenuKey"/>, as a person pressing
    /// that key would; nothing is read from the keyboard.
    /// </remarks>
    internal sealed class SetUpScriptRunner
    {
        private readonly Context _context;
        private readonly Prompter _prompter;

        /// <summary>Makes a runner for one machine.</summary>
        /// <param name="machine">The machine the commands of the script work on.</param>
        /// <param name="debugger">The debugger session of the machine: with one, the debug commands every machine has are there too, as in the program.</param>
        public SetUpScriptRunner(ND100Machine machine, RetroCore.Debugger.Dap.Protocol.Transport.IDapRequestSink? debugger = null)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new ND100CommandModule());
            registry.AddModule(new RetroCore.Machines.ND500.ND500CommandModule());
            registry.AddModule(new RetroCore.Commands.BuiltIn.Modules.SymbolCommandModule());
            registry.AddModule(new RetroCore.Commands.BuiltIn.Modules.MachineCommandModule(new OneMachineSession(machine), new NoCatalogue()));
            if (debugger != null) registry.AddModule(new RetroCore.Commands.BuiltIn.Modules.DebugCommandModule(debugger));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            _context = new Context(machine);
            registry.BindContext(_context);
            _prompter = new Prompter();
            Host = new ScriptHost(dispatcher, _prompter);
        }

        /// <summary>
        /// Builds the command stack as a host program does when it is started with these options.
        /// No machine is made yet.
        /// </summary>
        /// <param name="options">The start options, as on the command line.</param>
        /// <returns>The command stack; its session makes and takes away machines.</returns>
        public static CliBootstrapResult ProgramStartedWith(params string[] options)
        {
            DapDebugSession debugger = new DapDebugSession();
            EngineHost host = new EngineHost(
                new EmulationEngine(debugger),
                new EngineHostOptions
                {
                    OutputSink = new Sink(),
                    Prompter = new Prompter(),
                    ConsoleLogFile = StartOptions.Parse(options).ConsoleLog,
                },
                debugger,
                new ConsoleAutoAttach(),
                null);

            // The engine is not started, so it has no threads to end.
            return host.Boot;
        }

        /// <summary>Empties the lines and the errors the commands wrote.</summary>
        public void Clear()
        {
            Lines.Clear();
            Errors.Clear();
            Tables.Clear();
        }

        /// <summary>The script reader; its menus and variables can be read after a run.</summary>
        public ScriptHost Host { get; }

        /// <summary>
        /// The key pressed in every menu the script shows ("2" takes the line with key 2). When it
        /// is <see langword="null"/>, the menu's own default line is taken.
        /// </summary>
        public string? MenuKey
        {
            get => _prompter.Key;
            set => _prompter.Key = value;
        }

        /// <summary>How many times a script has shown a menu and asked for a line.</summary>
        public int MenusAsked => _prompter.Asked;

        /// <summary>The lines the commands wrote.</summary>
        public List<string> Lines => _context.Sink.Lines;

        /// <summary>The error lines the commands and the script reader wrote.</summary>
        public List<string> Errors => _context.Sink.Errors;

        /// <summary>The tables the commands wrote.</summary>
        public List<ITableModel> Tables => _context.Sink.Tables;

        /// <summary>Whether a command has told the host to run the machine. Nothing here runs it.</summary>
        public bool HostToldToRun => _context.Hosting.IsAutoRunning;

        /// <summary>Runs a script file.</summary>
        /// <param name="path">The file.</param>
        /// <returns>What the script reader answers: <see langword="true"/> when the script ran to its end.</returns>
        public bool RunFile(string path) => Host.ExecuteFile(path, _context);

        /// <summary>Runs script text.</summary>
        /// <param name="text">The lines of the script.</param>
        /// <returns>What the script reader answers: <see langword="true"/> when the script ran to its end.</returns>
        public bool RunText(string text) => Host.ExecuteText(text, _context);

        /// <summary>Gives the label a menu jumps to for a key, or an empty text when no line has that key.</summary>
        /// <param name="menu">The menu.</param>
        /// <param name="key">The key.</param>
        /// <returns>The label, or an empty text.</returns>
        public static string LabelOf(Menu menu, string key)
        {
            for (int i = 0; i < menu.Choices.Count; i++)
            {
                if (string.Equals(menu.Choices[i].Key, key, StringComparison.OrdinalIgnoreCase)) return menu.Choices[i].Label;
            }

            return string.Empty;
        }

        /// <summary>Answers the script reader's menus with one key.</summary>
        private sealed class Prompter : ICommandPrompter
        {
            public string? Key { get; set; }

            public int Asked { get; private set; }

            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;

            // The script reader writes each line as "<key>. <text>".
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
            {
                Asked++;
                if (Key == null) return defaultIndex;
                string start = Key + ". ";
                for (int i = 0; i < options.Count; i++)
                {
                    if (options[i].StartsWith(start, StringComparison.OrdinalIgnoreCase)) return i;
                }

                // No line has that key: as Esc, nothing is taken.
                return null;
            }

            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        /// <summary>A session that has the one machine attached, as the program has after <c>machine.create</c>.</summary>
        private sealed class OneMachineSession : IMachineSession
        {
            public OneMachineSession(object machine) => Current = machine;

            public event MachineAttached? OnAttached;

            public event MachineDetached? OnDetached;

            public object? Current { get; }

            public MachineCatalogueEntry? CurrentEntry { get; } = new MachineCatalogueEntry { Id = "nd100", DisplayName = "ND-100", FilesPresent = true };

            public bool IsAttached => true;

            public void Attach(MachineCatalogueEntry entry) => throw new NotSupportedException("the test attaches its machine itself");

            public void Detach() => throw new NotSupportedException("the test keeps its machine attached");

            public void Switch(MachineCatalogueEntry entry)
            {
                _ = OnAttached;
                _ = OnDetached;
                throw new NotSupportedException("the test keeps its machine attached");
            }
        }

        /// <summary>A machine list with nothing in it: the test makes its own machine.</summary>
        private sealed class NoCatalogue : IMachineCatalogue
        {
            public event CatalogueChanged? OnChanged;

            public IReadOnlyList<MachineCatalogueEntry> Entries { get; } = new List<MachineCatalogueEntry>();

            public void Rescan() => _ = OnChanged;

            public MachineCatalogueEntry? FindById(string id) => null;

            public MachineCatalogueEntry? FindByDisplayName(string name) => null;
        }

        /// <summary>The context the commands run in: the machine, and a place for their lines.</summary>
        private sealed class Context : ICommandContext
        {
            public Context(object host) => Host = host;

            public event ContextChanged? HostChanged;

            public object? Host { get; }

            public Sink Sink { get; } = new Sink();

            public ICommandOutputSink Output => Sink;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public HostServices Hosting { get; } = new HostServices();

            public IServiceProvider Services => Hosting;

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            internal sealed class HostServices : IServiceProvider, IMachineRunControl
            {
                public object? GetService(Type serviceType) => serviceType == typeof(IMachineRunControl) ? this : null;

                public bool IsAutoRunning { get; private set; }

                public void SetAutoRun(bool enabled) => IsAutoRunning = enabled;
            }
        }

        /// <summary>Keeps the lines and errors the commands write.</summary>
        private sealed class Sink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public List<ITableModel> Tables { get; } = new List<ITableModel>();

            public void WriteTable(ITableModel table) => Tables.Add(table);

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
