//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// <c>console.auto-reply</c> through the command stack every host builds
    /// (<see cref="CliIntegrationBootstrap"/>, used by the desktop app and retrocore-cli): add,
    /// list, remove and clear; the lines of a machine's startup script; the help line; and the
    /// reply typed into the right console when the machine runs.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleAutoReplyCommandTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-autoreply-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void Both_hosts_command_stack_has_the_command_with_its_help_line()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out Sink sink));
            Assert.That(r.Registry.FindCommand("console.auto-reply"), Is.Not.Null);

            r.Dispatcher.InvokeText("help console.auto-reply", r.Context);
            string help = string.Join("\n", sink.Lines);
            Assert.That(help, Does.Contain("console.auto-reply add <console>"));
            Assert.That(help, Does.Contain("once|always"));
            Assert.That(help, Does.Contain("delay=<ms>"));
            Assert.That(help, Does.Contain("startup script"));
        }

        [Test]
        public void Without_a_machine_the_command_says_so()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out Sink sink));
            r.Dispatcher.InvokeText("console.auto-reply list", r.Context);
            Assert.That(string.Join(" | ", sink.Errors), Does.Contain("No machine attached"));
        }

        [Test]
        public void Add_list_remove_and_clear_through_the_dispatcher()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out Sink sink));
            AutoReplyTestMachine m = Attach(r);

            Run(r, sink, "console.auto-reply add con0 \"IEA101A\" \"R 00,CMD=02\"");
            Run(r, sink, "console.auto-reply add con1 \"ENTER USER NAME:\" \"SYSTEM\" always eol=crlf");
            Assert.That(m.AutoReplies.Count, Is.EqualTo(2));

            sink.Lines.Clear();
            Run(r, sink, "console.auto-reply list");
            string list = string.Join("\n", sink.Lines);
            Assert.That(list, Does.Contain("1. con0 \"IEA101A\" -> \"R 00,CMD=02\" once eol=cr  (waiting)"));
            Assert.That(list, Does.Contain("2. con1 \"ENTER USER NAME:\" -> \"SYSTEM\" always eol=crlf  (seen 0 time(s))"));

            Run(r, sink, "console.auto-reply remove 1");
            ConsoleAutoReplyRule[] left = m.AutoReplies.Snapshot();
            Assert.That(left.Length, Is.EqualTo(1));
            Assert.That(left[0].ConsoleName, Is.EqualTo("con1"));

            r.Dispatcher.InvokeText("console.auto-reply remove 7", r.Context);
            Assert.That(string.Join(" | ", sink.Errors), Does.Contain("No auto-reply rule 7"));
            sink.Errors.Clear();

            Run(r, sink, "console.auto-reply clear");
            Assert.That(m.AutoReplies.Count, Is.EqualTo(0));
        }

        [Test]
        public void Bad_lines_are_refused_with_a_reason()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out Sink sink));
            AutoReplyTestMachine m = Attach(r);

            r.Dispatcher.InvokeText("console.auto-reply add nosuch \"X\" \"Y\"", r.Context);
            r.Dispatcher.InvokeText("console.auto-reply add con0 \"X\" \"Y\" sometimes", r.Context);
            r.Dispatcher.InvokeText("console.auto-reply add con0 \"X\" \"Y\" eol=tab", r.Context);
            r.Dispatcher.InvokeText("console.auto-reply add con0 \"X\" \"Y\" delay=500", r.Context);
            r.Dispatcher.InvokeText("console.auto-reply add con0 \"\" \"Y\"", r.Context);
            r.Dispatcher.InvokeText("console.auto-reply frob", r.Context);

            string errors = string.Join(" | ", sink.Errors);
            Assert.That(errors, Does.Contain("No console named 'nosuch'"));
            Assert.That(errors, Does.Contain("'sometimes' is not once, always"));
            Assert.That(errors, Does.Contain("eol=tab is not cr, lf, crlf or none"));
            Assert.That(errors, Does.Contain("no machine-time clock"), "this test machine has no device scheduler");
            Assert.That(errors, Does.Contain("Usage: console.auto-reply add"));
            Assert.That(errors, Does.Contain("'frob' is not add, list, remove or clear"));
            Assert.That(m.AutoReplies.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// The desktop host runs <see cref="MachineBase.InitializeActivity"/>, which registers the
        /// machine's history-buffered ports as character devices; the rule binds to that port and
        /// the reply still reaches the machine's own console. (retrocore-cli does not, so the
        /// other tests here find the machine's own ports.)
        /// </summary>
        [Test]
        public void With_the_consoles_registered_as_character_devices_the_rule_uses_them()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out Sink sink));
            AutoReplyTestMachine m = Attach(r);
            m.InitializeActivity();
            IMachineConsole? device = m.CharacterDevices.FindDevice("con1");
            Assert.That(device, Is.Not.Null.And.Not.SameAs(m.Con1), "the registered port is the history-buffered one");

            Run(r, sink, "console.auto-reply add con1 \"Password:\" \"pw\"");
            Assert.That(m.AutoReplies.Snapshot()[0].Console, Is.SameAs(device));

            m.Con1.EmitBytesToHost(Encoding.ASCII.GetBytes("Password:"));
            m.DrainConsoleInput();
            Assert.That(Typed(m.Con1), Is.EqualTo("pw\r"));
        }

        /// <summary>
        /// The lines a machine's startup script holds, run the way both hosts run that script
        /// (<c>ScriptHost.ExecuteFile</c>), make the rules; the machine running then answers on
        /// the right console only.
        /// </summary>
        [Test]
        public void Startup_script_lines_make_the_rules_and_the_replies_reach_the_right_console()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out Sink sink));
            AutoReplyTestMachine m = Attach(r);

            string script = Path.Combine(_folder, "startup-autoreplytest.cli");
            File.WriteAllText(script,
                "# Answer the IPL prompt on con0 and the login on con1.\n"
                + "console.auto-reply add con0 \"IEA101A\" \"\"\n"
                + "console.auto-reply add con1 \"login:\" \"root\" always\n");
            bool ok = r.ScriptHost.ExecuteFile(script, r.Context);
            Assert.That(ok, Is.True, string.Join(" | ", sink.Errors));
            Assert.That(m.AutoReplies.Count, Is.EqualTo(2));

            m.Con1.EmitBytesToHost(Encoding.ASCII.GetBytes("login: "));
            m.Con0.EmitBytesToHost(Encoding.ASCII.GetBytes("IEA101A SPECIFY SYSTEM PARAMETERS"));
            m.DrainConsoleInput();

            Assert.That(Typed(m.Con0), Is.EqualTo("\r"), "the empty reply is the Enter key alone");
            Assert.That(Typed(m.Con1), Is.EqualTo("root\r"));
        }

        // Runs a line and fails the test on an error.
        private static void Run(CliBootstrapResult r, Sink sink, string line)
        {
            r.Dispatcher.InvokeText(line, r.Context);
            Assert.That(sink.Errors, Is.Empty, line + ": " + string.Join(" | ", sink.Errors));
        }

        // Attaches the test machine through the session, as machine.start does.
        private static AutoReplyTestMachine Attach(CliBootstrapResult r)
        {
            MachineCatalogueEntry? entry = r.Catalogue.FindById(AutoReplyTestMachine.MachineId);
            Assert.That(entry, Is.Not.Null, "the test machine is in the catalogue");
            r.Session.Attach(entry!);
            AutoReplyTestMachine? m = r.Session.Current as AutoReplyTestMachine;
            Assert.That(m, Is.Not.Null);
            return m!;
        }

        private static CliBootstrapOptions MakeOptions(out Sink sink)
        {
            sink = new Sink();
            return new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new Prompter(),
            };
        }

        // Everything typed into a console, read the way its chip reads it.
        private static string Typed(MachineConsole con)
        {
            StringBuilder sb = new StringBuilder();
            while (con.TryDequeueInput(out byte b))
            {
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        /// <summary>
        /// A machine with two consoles and no clock, found by the catalogue like a real one.
        /// </summary>
        [Machine(FolderName = "AutoReplyTest", WindowTitle = "Auto-reply test", Id = MachineId, DisplayName = "Auto-reply test machine", Description = "Used only by the console auto-reply tests.")]
        public sealed class AutoReplyTestMachine : MachineBase, IConsoleHost
        {
            /// <summary>
            /// The machine's catalogue id.
            /// </summary>
            public const string MachineId = "autoreplytest";

            private readonly IMachineConsole[] _ports;

            /// <summary>
            /// Initializes a new instance of the <see cref="AutoReplyTestMachine"/> class.
            /// </summary>
            public AutoReplyTestMachine()
                : base(new RetroCore.SystemBus.SystemBus(), new IdleCpu(new RetroCore.SystemBus.SystemBus()))
            {
                Con0 = new MachineConsole("con0", ConsoleKind.Teletype);
                Con1 = new MachineConsole("con1", ConsoleKind.Serial);
                _ports = new IMachineConsole[] { Con0, Con1 };
            }

            /// <summary>
            /// Gets the first console.
            /// </summary>
            public MachineConsole Con0 { get; }

            /// <summary>
            /// Gets the second console.
            /// </summary>
            public MachineConsole Con1 { get; }

            /// <inheritdoc/>
            public IMachineConsole PrimaryConsole => Con0;

            /// <inheritdoc/>
            public IReadOnlyList<IMachineConsole> Consoles => _ports;

            /// <inheritdoc/>
            public override void Reset()
            {
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>
        /// A CPU that never runs.
        /// </summary>
        public sealed class IdleCpu : RetroCore.CPU.Base.CpuBase
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="IdleCpu"/> class.
            /// </summary>
            /// <param name="bus">
            /// The bus.
            /// </param>
            public IdleCpu(RetroCore.Abstractions.ISystemBus bus)
                : base(bus)
            {
            }
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class Prompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
