//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// A test project takes it in with a Compile line in its project file. It needs a reference to
// RetroCore.Commands.BuiltIn.

#nullable enable

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Testing
{
    /// <summary>
    /// A command dispatcher with the <c>tape.*</c> commands and one machine, for a test that types the commands of
    /// the cassette deck as a user types them and reads what is written back.
    /// </summary>
    /// <remarks>
    /// The commands are found and called by the real registry and dispatcher, so the names, the options and the
    /// machine thread mark of each command are part of what is tested. The machine is any object: the commands
    /// find its deck the way the program does.
    /// </remarks>
    internal sealed class TapeCommandBench
    {
        private readonly Session _session = new Session();
        private readonly Context _context;
        private readonly CommandDispatcher _dispatcher;

        /// <summary>
        /// Makes the bench.
        /// </summary>
        /// <param name="machine">
        /// The machine the commands work on; null for "no machine attached".
        /// </param>
        public TapeCommandBench(object? machine)
        {
            _session.Machine = machine;
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new TapeCommandModule(_session));
            _dispatcher = new CommandDispatcher(registry);
            _context = new Context(_session);
            registry.BindContext(_context);
        }

        /// <summary>
        /// Gets every line the commands wrote, oldest first.
        /// </summary>
        public List<string> Lines => _context.Sink.Lines;

        /// <summary>
        /// Gets every error the commands wrote, oldest first.
        /// </summary>
        public List<string> Errors => _context.Sink.Errors;

        /// <summary>
        /// Gets the last line written; empty when there is none.
        /// </summary>
        public string LastLine => Lines.Count == 0 ? string.Empty : Lines[Lines.Count - 1];

        /// <summary>
        /// Gets the last error written; empty when there is none.
        /// </summary>
        public string LastError => Errors.Count == 0 ? string.Empty : Errors[Errors.Count - 1];

        /// <summary>
        /// Gets or sets whether the caller counts as the machine's thread. When false, a command that asks for the
        /// machine's thread is carried there, and <see cref="CarriedToMachineThread"/> counts it.
        /// </summary>
        public bool OnMachineThread
        {
            get => _context.OnMachineThread;
            set => _context.OnMachineThread = value;
        }

        /// <summary>
        /// Gets how many commands were carried to the machine's thread.
        /// </summary>
        public int CarriedToMachineThread => _context.Carried;

        /// <summary>
        /// Types one command line.
        /// </summary>
        /// <param name="line">
        /// The line, as a user types it.
        /// </param>
        /// <returns>
        /// True when the dispatcher found the command and ran it.
        /// </returns>
        public bool Run(string line)
        {
            return _dispatcher.InvokeText(line, _context).Success;
        }

        private sealed class Session : IMachineSession
        {
            public object? Machine;

            public event MachineAttached? OnAttached;

            public event MachineDetached? OnDetached;

            public object? Current => Machine;

            public MachineCatalogueEntry? CurrentEntry => null;

            public bool IsAttached => Machine != null;

            public void Attach(MachineCatalogueEntry entry)
            {
                _ = entry;
                _ = OnAttached;
            }

            public void Detach()
            {
                Machine = null;
                _ = OnDetached;
            }

            public void Switch(MachineCatalogueEntry entry)
            {
                _ = entry;
            }
        }

        private sealed class Context : ICommandContext
        {
            private readonly Session _session;

            public Context(Session session)
            {
                _session = session;
            }

            public event ContextChanged? HostChanged;

            public bool OnMachineThread = true;

            public int Carried;

            public object? Host => _session.Current;

            public Sink Sink { get; } = new Sink();

            public ICommandOutputSink Output => Sink;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NoServices();

            public bool IsOnMachineThread => OnMachineThread;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                Carried++;
                bool was = OnMachineThread;
                OnMachineThread = true;
                try
                {
                    action();
                }
                finally
                {
                    OnMachineThread = was;
                }
                _ = HostChanged;
            }

            private sealed class NoServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table)
            {
            }

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
