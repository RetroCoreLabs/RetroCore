//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Tests.Samples;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    [TestFixture]
    public sealed class CliIntegrationBootstrapTests
    {
        private static CliBootstrapOptions MakeOptions(out TestSink sink, out TestPrompter prompter)
        {
            sink = new TestSink();
            prompter = new TestPrompter();
            return new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = prompter,
            };
        }

        [Test]
        public void Create_Requires_OutputSink_And_Prompter()
        {
            Assert.Throws<ArgumentNullException>(() => CliIntegrationBootstrap.Create(null!));
            Assert.Throws<ArgumentException>(() => CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = null!,
                Prompter = new TestPrompter(),
            }));
            Assert.Throws<ArgumentException>(() => CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = new TestSink(),
                Prompter = null!,
            }));
        }

        [Test]
        public void Create_Returns_Fully_Wired_Stack()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out _, out _));

            Assert.That(r.Services, Is.Not.Null);
            Assert.That(r.Catalogue, Is.Not.Null);
            Assert.That(r.Session, Is.Not.Null);
            Assert.That(r.Registry, Is.Not.Null);
            Assert.That(r.Dispatcher, Is.Not.Null);
            Assert.That(r.ScriptHost, Is.Not.Null);
            Assert.That(r.Context, Is.Not.Null);
        }

        [Test]
        public void Create_Registers_Core_Services_In_Container()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out _, out _));

            Assert.That(r.Services.Get<ICommandOutputSink>(), Is.Not.Null);
            Assert.That(r.Services.Get<ICommandPrompter>(), Is.Not.Null);
            Assert.That(r.Services.Get<IDisplaySurface>(), Is.Not.Null,
                "Even without a user-supplied surface, NullDisplaySurface is registered");
            Assert.That(r.Services.Get<IMachineCatalogue>(), Is.SameAs(r.Catalogue));
            Assert.That(r.Services.Get<IMachineSession>(), Is.SameAs(r.Session));
        }

        [Test]
        public void Create_Scans_Already_Loaded_Assemblies_For_Machines()
        {
            // The test assembly carries [Machine]-decorated classes (FakeZ80Machine,
            // Fake6502Machine). The catalogue should pick them up via the
            // already-loaded scan path.
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out _, out _));

            Assert.That(r.Catalogue.FindById("fakez80"), Is.Not.Null);
            Assert.That(r.Catalogue.FindById("fake6502"), Is.Not.Null);
        }

        /// <summary>
        /// 'exit' inside a script ends the script at that line and calls the host's exit (Ronny,
        /// 2026-12-11); before, the lines after it ran first. A later script runs normally, and a
        /// host with no exit (the desktop app) gets its script stopped all the same.
        /// </summary>
        [Test]
        public void Exit_in_a_script_stops_the_script_there_and_tells_the_host()
        {
            int exits = 0;
            TestSink sink = new TestSink();
            CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new TestPrompter(),
                ExitRequested = () => exits++,
            });

            r.ScriptHost.ExecuteText("@before\nexit\n@after-exit", r.Context);
            Assert.That(sink.Lines, Does.Contain("before"));
            Assert.That(sink.Lines, Does.Not.Contain("after-exit"));
            Assert.That(exits, Is.EqualTo(1));

            r.ScriptHost.ExecuteText("@next-script", r.Context);
            Assert.That(sink.Lines, Does.Contain("next-script"), "a stop does not carry over to the next script");

            CliBootstrapResult noExit = CliIntegrationBootstrap.Create(MakeOptions(out TestSink sink2, out _));
            noExit.ScriptHost.ExecuteText("exit\n@after-exit", noExit.Context);
            Assert.That(sink2.Lines, Does.Not.Contain("after-exit"));
        }

        [Test]
        public void Create_Registers_BuiltIn_Commands()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out _, out _));

            // Sample the canonical set of built-ins.
            Assert.That(r.Registry.FindCommand("help"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("exit"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("version"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("display.status"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("machine.list"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("machine.start"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("script.run"), Is.Not.Null);
            Assert.That(r.Registry.FindCommand("debug.modules"), Is.Not.Null);
        }

        /// <summary>
        /// Every host gets the bus.* trace commands, wired to the session: with no machine
        /// attached, bus.list says so instead of failing to find the command.
        /// </summary>
        [Test]
        public void Create_Registers_The_Bus_Trace_Commands_On_The_Session()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out TestSink sink, out _));

            string[] commands = { "bus.list", "bus.trace", "bus.filter", "bus.dump", "bus.clear" };
            for (int i = 0; i < commands.Length; i++)
            {
                Assert.That(r.Registry.FindCommand(commands[i]), Is.Not.Null, commands[i]);
            }

            r.Dispatcher.InvokeText("bus.list", r.Context);
            Assert.That(string.Join(" | ", sink.Errors), Does.Contain("No machine attached"));
        }

        /// <summary>
        /// Every host gets the disk.* file commands (the desktop app and retrocore-cli both build
        /// their command set here), and they answer without a machine: disk.parts on a missing
        /// file says there is no such image.
        /// </summary>
        [Test]
        public void Create_Registers_The_Disk_File_Commands()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out TestSink sink, out _));

            string[] commands = { "disk.parts", "disk.dir", "disk.put", "disk.get", "disk.del", "disk.mkdir" };
            for (int i = 0; i < commands.Length; i++)
            {
                Assert.That(r.Registry.FindCommand(commands[i]), Is.Not.Null, commands[i]);
            }

            r.Dispatcher.InvokeText("disk.parts no-such-image.img", r.Context);
            Assert.That(string.Join(" | ", sink.Errors), Does.Contain("there is no image file"));
        }

        [Test]
        public void Dispatcher_Can_Invoke_machine_list_End_To_End()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out TestSink sink, out _));

            ICommandResult result = r.Dispatcher.InvokeText("machine.list", r.Context);

            Assert.That(result.Success, Is.True);
            Assert.That(sink.Tables.Count, Is.EqualTo(1),
                "machine.list emits a table when the catalogue has entries");
        }

        [Test]
        public void ExitRequested_Callback_Fires_When_Exit_Command_Dispatched()
        {
            TestSink sink = new TestSink();
            TestPrompter prompter = new TestPrompter();
            bool exited = false;
            CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = prompter,
                ExitRequested = () => exited = true,
            });

            r.Dispatcher.InvokeText("exit", r.Context);

            Assert.That(exited, Is.True);
        }

        [Test]
        public void Session_Attach_Triggers_Context_HostChanged()
        {
            CliBootstrapResult r = CliIntegrationBootstrap.Create(MakeOptions(out _, out _));
            MachineCatalogueEntry entry = r.Catalogue.FindById("fakez80")!;

            int hostChanges = 0;
            r.Context.HostChanged += (_, _) => hostChanges++;

            r.Session.Attach(entry);

            Assert.That(hostChanges, Is.EqualTo(1));
            Assert.That(r.Context.Host, Is.Not.Null);
        }

        private sealed class TestSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<ITableModel> Tables = new List<ITableModel>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { Tables.Add(table); }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class TestPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }

        // Ensure the sample machine types are reachable so the assembly is fully
        // loaded by the time the catalogue scans AppDomain.CurrentDomain.
        private static readonly Type _pinZ80 = typeof(FakeZ80Machine);
        private static readonly Type _pin6502 = typeof(Fake6502Machine);
    }
}
