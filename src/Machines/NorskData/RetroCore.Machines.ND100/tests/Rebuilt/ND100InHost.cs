//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Engine;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// An ND-100 in the host both programs use (retrocore-cli and the desktop program): its engine
    /// thread, its debugger and all its commands.
    /// </summary>
    internal sealed class ND100InHost : IDisposable
    {
        private readonly DapDebugSession _debugger = new DapDebugSession();
        private readonly EngineHost _host;

        public ND100InHost()
        {
            // The command stack takes the commands of every assembly that is loaded; this one also
            // gives the debugger the machine, and nothing else here would load it.
            System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof(RetroCore.Debugger.Dap.Cli.DapCommandModule).Module.ModuleHandle);

            _host = new EngineHost(
                new EmulationEngine(_debugger),
                new EngineHostOptions
                {
                    OutputSink = Screen,
                    Prompter = new Nobody(),
                    ExtraServices = new object[] { new ConsoleTransportRegistry() },
                    ExitRequested = () => ExitAsked = true,
                },
                _debugger,
                new ConsoleAutoAttach(),
                null);
            CliBootstrapResult cli = _host.Boot;
            cli.Session.Attach(cli.Catalogue.FindById("nd100") ?? throw new InvalidOperationException("no nd100 in the machine list"));
            Machine = (ND100Machine)cli.Session.Current!;
            _host.Start();
        }

        public ND100Machine Machine { get; }

        public ScreenText Screen { get; } = new ScreenText();

        public bool ExitAsked { get; private set; }

        public EmulationEngine Engine => _host.Engine;

        /// <summary>The machine the program has now, or null after machine.stop.</summary>
        public object? Current => _host.Boot.Session.Current;

        /// <summary>A command typed at the program.</summary>
        public void Command(string line) => _host.RunCommand(line);

        /// <summary>Runs the machine from an address.</summary>
        public void Run(uint address)
        {
            _host.RunCommand("cpu.continue " + Convert.ToString(address, 8));
        }

        public void Dispose()
        {
            _host.Dispose();
            _debugger.Dispose();
        }

        /// <summary>What the program shows on its own screen.</summary>
        internal sealed class ScreenText : ICommandOutputSink
        {
            private readonly System.Text.StringBuilder _text = new System.Text.StringBuilder();

            public void WriteText(string text) { lock (_text) _text.Append(text); }

            public void WriteLine(string line) => WriteText(line + "\n");

            public void WriteError(string message) => WriteLine("error: " + message);

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }

            public override string ToString() { lock (_text) return _text.ToString(); }
        }

        /// <summary>Nobody sits at the program: a question gets no answer.</summary>
        private sealed class Nobody : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;

            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;

            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
