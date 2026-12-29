//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using NUnit.Framework;

// A fixed build date and time in this test assembly, as a program's project file writes them:
// CoreCommandModule.DescribeProgram reads them back (the DescribeProgram tests below).
[assembly: System.Reflection.AssemblyMetadata("BuildDate", "2026-01-02")]
[assembly: System.Reflection.AssemblyMetadata("BuildTime", "03:04:05")]

namespace RetroCore.Commands.BuiltIn.Tests
{
    [TestFixture]
    public sealed class BuiltInCommandsTests
    {
        [Test]
        public void Help_Command_Produces_Output()
        {
            CommandRegistry registry = new CommandRegistry();
            CoreCommandModule core = new CoreCommandModule(registry);
            registry.AddModule(core);
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            ICommandResult r = dispatcher.InvokeText("help", ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Text), Does.Contain("Available commands"));
        }

        [Test]
        public void Help_OfAShortName_AlsoListsTheCommandsStartingWithIt()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new CoreCommandModule(registry));
            registry.AddModule(new ShortNameModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            Assert.That(dispatcher.InvokeText("help line", ctx).Success, Is.True);

            Assert.That(string.Join('\n', ctx.Sink.Text), Does.Contain("Command: other.line"));
            Assert.That(ctx.Sink.Tables.Count, Is.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("line.list"));
        }

        [CommandModule(Name = "shortname")]
        private sealed class ShortNameModule
        {
            [Command("other.line", Aliases = new[] { "line" })] public void Line() { }

            [Command("line.list")] public void List() { }
        }

        [Test]
        public void Help_WithPrefix_FiltersCommandsByPrefix()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new CoreCommandModule(registry));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            // "help e" filters to commands whose path starts with "e" (echo, exit).
            ICommandResult r = dispatcher.InvokeText("help e", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Commands starting with 'e'"));
            Assert.That(ctx.Sink.Tables.Count, Is.GreaterThan(0));

            ITableModel table = ctx.Sink.Tables[0];
            List<string> paths = new List<string>();
            for (int i = 0; i < table.RowCount; i++)
            {
                paths.Add(table.Cell(i, 0));
            }

            Assert.That(paths, Does.Contain("echo"));
            Assert.That(paths, Does.Contain("exit"));
            // A non-prefix command must NOT be listed.
            Assert.That(paths, Does.Not.Contain("version"));
        }

        [Test]
        public void Version_Command_Emits_Framework_Identifier()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new CoreCommandModule(registry));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            ICommandResult r = dispatcher.InvokeText("version", ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("RetroCore.Cli"));
        }

        /// <summary>
        /// The build date and time are the pair the program's project wrote into it (this test
        /// assembly carries a fixed pair, see the assembly attributes in this file).
        /// </summary>
        [Test]
        public void BuildStamp_Is_The_Date_And_Time_Written_Into_The_Program()
        {
            Assert.That(CoreCommandModule.BuildStamp(typeof(BuiltInCommandsTests).Assembly), Is.EqualTo("2026-01-02 03:04:05"));
        }

        /// <summary>
        /// A program with no build date written into it has none; no other date is used instead.
        /// </summary>
        [Test]
        public void BuildStamp_Is_Null_When_No_Build_Date_Is_Recorded()
        {
            Assert.That(CoreCommandModule.BuildStamp(typeof(object).Assembly), Is.Null);
        }

        /// <summary>
        /// The version command writes exactly one line.
        /// </summary>
        [Test]
        public void Version_Command_Writes_One_Line()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new CoreCommandModule(registry));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            ICommandResult r = dispatcher.InvokeText("version", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Lines.Count, Is.EqualTo(1));
            Assert.That(ctx.Sink.Lines[0], Does.StartWith("RetroCore.Cli "));
        }

        [Test]
        public void Exit_Command_Raises_Callback()
        {
            bool exited = false;
            CommandRegistry registry = new CommandRegistry();
            CoreCommandModule core = new CoreCommandModule(registry, exitRequested: () => exited = true);
            registry.AddModule(core);
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            ICommandResult r = dispatcher.InvokeText("exit", ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(exited, Is.True);
        }

        [Test]
        public void Diagnostics_Commands_List_All_Active()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new CoreCommandModule(registry));
            registry.AddModule(new DiagnosticsCommandModule(registry));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            CapturingContext ctx = new CapturingContext();
            registry.BindContext(ctx);

            ICommandResult r = dispatcher.InvokeText("debug.modules", ctx);
            Assert.That(r.Success, Is.True);
            // Table output writes to sink as WriteTable — TableModel count = 1
            Assert.That(ctx.Sink.TablesReceived, Is.EqualTo(1));
        }

        private sealed class CapturingContext : ICommandContext
        {
            public object? Host => null;
            public CapturingSink Sink { get; } = new CapturingSink();
            public ICommandOutputSink Output => Sink;
            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
            public IServiceProvider Services { get; } = new NullServices();
            public bool IsOnMachineThread => true;
            public event ContextChanged? HostChanged;
            public void InvokeOnMachineThread(MachineThreadAction action) => action();
            public void NoopWarn() { HostChanged?.Invoke(null, this); }
            private sealed class NullServices : IServiceProvider { public object? GetService(Type serviceType) => null; }
        }

        private sealed class CapturingSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Text = new List<string>();
            public readonly List<ITableModel> Tables = new List<ITableModel>();
            public int TablesReceived;
            public void WriteText(string text) { if (text != null) Text.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Lines.Add("E:" + message); }
            public void WriteTable(ITableModel table) { TablesReceived++; Tables.Add(table); }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
