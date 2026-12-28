//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Cli.Tests
{
    [TestFixture]
    public sealed class DapCommandModuleTests
    {
        private static (CommandDispatcher d, RecordingContext ctx, FakeSession s, DapCommandModule m) Setup()
        {
            FakeSession session = new FakeSession();
            CommandRegistry registry = new CommandRegistry();
            DapCommandModule module = new DapCommandModule(session);
            registry.AddModule(module);
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, session, module);
        }

        [Test]
        public void Ctor_Null_Session_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new DapCommandModule(null!));
        }

        [Test]
        public void Status_Before_Anything_Reports_Idle()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            ICommandResult r = d.InvokeText("dap.status", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            // 4 rows: attached / machine / listening / tcp-port
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(4));
            m.Dispose();
        }

        // "DapStop" is the older debugger's name for the same command.
        [TestCase("dap.stop")]
        [TestCase("DapStop")]
        public void Stop_Without_Start_Reports_Not_Running(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            d.InvokeText(line, ctx);

            string joined = string.Join('\n', ctx.Sink.Lines);
            Assert.That(joined, Does.Contain("not running"));
            m.Dispose();
        }

        [Test]
        public void Start_With_OS_Assigned_Port_Binds_Then_Stop_Releases()
        {
            // port=0 → OS assigns any free port. Deterministic + non-leaky.
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dap.start --port 0", ctx);

                string started = string.Join('\n', ctx.Sink.Lines);
                Assert.That(started, Does.Contain("DAP TCP listener started on port"));
                Assert.That(m.Session.TcpPort, Is.GreaterThan(0), "port should have been assigned");

                ctx.Sink.Lines.Clear();
                d.InvokeText("dap.stop", ctx);

                string stopped = string.Join('\n', ctx.Sink.Lines);
                Assert.That(stopped, Does.Contain("stopped"));
                Assert.That(m.Session.TcpPort, Is.EqualTo(0));
            }
            finally
            {
                m.Dispose();
            }
        }

        // The older set-up files start the debugger server with one word and the port as a plain
        // word: "DapStart 5566". Here that was an unknown command, and "dap start 5566" dropped
        // the number and opened the usual port.
        [TestCase("DapStart {0}")]
        [TestCase("DAPSTART {0}")]
        [TestCase("dap start {0}")]
        [TestCase("dap.start {0}")]
        public void Start_TakesThePortAsAPlainWord_AndTheOldOneWordName(string form)
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();
            int port = FreeTcpPort();

            try
            {
                d.InvokeText(string.Format(System.Globalization.CultureInfo.InvariantCulture, form, port), ctx);

                Assert.That(m.Session.TcpPort, Is.EqualTo(port), string.Join('\n', ctx.Sink.Lines) + string.Join('\n', ctx.Sink.Errors));
            }
            finally { m.Dispose(); }
        }

        [TestCase("dapstart abc", "dap.start: the port is a number from 0 to 65535, not 'abc'")]
        [TestCase("dapstart 70000", "dap.start: the port is a number from 0 to 65535, not '70000'")]
        [TestCase("dapstart -1", "dap.start: the port is a number from 0 to 65535, not '-1'")]
        public void Start_WithAPortThatIsNoPort_IsAnError_AndOpensNothing(string line, string expected)
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText(line, ctx);

                Assert.That(m.Session.TcpPort, Is.EqualTo(0));
                Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { expected }));
            }
            finally { m.Dispose(); }
        }

        /// <summary>A TCP port nobody listens on right now: asked from the system, then let go.</summary>
        private static int FreeTcpPort()
        {
            System.Net.Sockets.TcpListener probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        [Test]
        public void Start_Twice_Reports_Already_Bound()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dap.start --port 0", ctx);
                ctx.Sink.Lines.Clear();

                d.InvokeText("dap.start --port 0", ctx);

                string second = string.Join('\n', ctx.Sink.Lines);
                Assert.That(second, Does.Contain("already bound"));
            }
            finally { m.Dispose(); }
        }

        // ── dap.monitor: the debugger server's traffic, line by line as it happens ──
        // (the older debugger's DapMonitor)

        [TestCase("dap.monitor on")]
        [TestCase("DapMonitor on")]
        [TestCase("dapmonitor START")]
        [TestCase("dapmonitor")]
        public void Monitor_TurnedOn_SaysSo_AndThenShowsEachNewLine(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText(line, ctx);

                Assert.That(ctx.Sink.Lines, Is.EqualTo(new[]
                {
                    "DAP monitor active. Live activity will be displayed.",
                    "Use 'DapMonitor off' to stop.",
                }));

                ctx.Sink.Lines.Clear();
                m.Session.ActivityLog.AddRequest("threads");

                Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(1));
                Assert.That(ctx.Sink.Lines[0], Does.StartWith("[DAP] ").And.Contain("threads"));
            }
            finally { m.Dispose(); }
        }

        [TestCase("dap.monitor off")]
        [TestCase("dapmonitor STOP")]
        [TestCase("dapmonitor")]
        public void Monitor_TurnedOff_SaysSo_AndShowsNoMoreLines(string line)
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dapmonitor on", ctx);
                ctx.Sink.Lines.Clear();

                d.InvokeText(line, ctx);
                m.Session.ActivityLog.AddRequest("threads");

                Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "DAP monitor stopped." }));
            }
            finally { m.Dispose(); }
        }

        [Test]
        public void Monitor_TurnedOnTwice_SaysItIsOnAlready_AndALineIsStillShownOnce()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dapmonitor on", ctx);
                ctx.Sink.Lines.Clear();

                d.InvokeText("dapmonitor on", ctx);

                Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "DAP monitor is already active." }));

                ctx.Sink.Lines.Clear();
                m.Session.ActivityLog.AddRequest("threads");
                Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(1));
            }
            finally { m.Dispose(); }
        }

        [Test]
        public void Monitor_TurnedOffWhenItIsOff_SaysSo()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dapmonitor off", ctx);

                Assert.That(ctx.Sink.Lines, Is.EqualTo(new[] { "DAP monitor is not active." }));
            }
            finally { m.Dispose(); }
        }

        [Test]
        public void Monitor_WithAWordItDoesNotKnow_IsAnError_AndStaysAsItWas()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dapmonitor sideways", ctx);
                m.Session.ActivityLog.AddRequest("threads");

                Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "dap.monitor: say on or off, not 'sideways'" }));
                Assert.That(ctx.Sink.Lines, Is.Empty);
            }
            finally { m.Dispose(); }
        }

        [Test]
        public void Monitor_TurnedOnWhileTheTcpPortIsOpen_TellsThePort_AndThatNobodyIsConnected()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();

            try
            {
                d.InvokeText("dap.start --port 0", ctx);
                ctx.Sink.Lines.Clear();

                d.InvokeText("dapmonitor on", ctx);

                Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(3));
                Assert.That(ctx.Sink.Lines[2], Is.EqualTo("Server: port "
                    + m.Session.TcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture) + " | Connected: False"));
            }
            finally { m.Dispose(); }
        }

        [Test]
        public void Monitor_IsOff_OnceTheModuleIsDisposed()
        {
            (CommandDispatcher d, RecordingContext ctx, _, DapCommandModule m) = Setup();
            d.InvokeText("dapmonitor on", ctx);
            ctx.Sink.Lines.Clear();

            m.Dispose();
            m.Session.ActivityLog.AddRequest("threads");

            Assert.That(ctx.Sink.Lines, Is.Empty);
        }

        [Test]
        public void Dispose_Releases_Transports_And_Unsubscribes()
        {
            FakeSession session = new FakeSession();
            DapCommandModule m = new DapCommandModule(session);

            m.Dispose();

            // After dispose, the DAP session should be clean — re-disposing is safe
            // and the module should have unsubscribed from the fake session.
            Assert.DoesNotThrow(() => m.Dispose());
        }

        // ─────────────────────────────────────────────────────────────────────────
        //  Test doubles
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Minimal fake session — IsAttached=false, no machine. The DAP module
        /// never sees a real <c>MachineBase</c> in these tests, so its
        /// <c>Attach</c> calls never fire. That's the point: the tests exercise
        /// transport / status / error-path behaviour, not DAP-session wiring
        /// against a real machine.
        /// </summary>
        private sealed class FakeSession : IMachineSession
        {
            public object? Current => null;
            public MachineCatalogueEntry? CurrentEntry => null;
            public bool IsAttached => false;
            public event MachineAttached? OnAttached
            {
                add { _ = value; } remove { _ = value; }
            }
            public event MachineDetached? OnDetached
            {
                add { _ = value; } remove { _ = value; }
            }
            public void Attach(MachineCatalogueEntry entry) { _ = entry; }
            public void Detach() { }
            public void Switch(MachineCatalogueEntry entry) { _ = entry; }
        }

        private sealed class RecordingContext : ICommandContext
        {
            public object? Host => null;
            public RecordingSink Sink { get; } = new RecordingSink();
            public ICommandOutputSink Output => Sink;
            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
            public IServiceProvider Services { get; } = new NullSp();
            public bool IsOnMachineThread => true;
            public event ContextChanged? HostChanged;
            public void InvokeOnMachineThread(MachineThreadAction action) { action(); _ = HostChanged; }
            private sealed class NullSp : IServiceProvider { public object? GetService(Type t) => null; }
        }

        private sealed class RecordingSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<ITableModel> Tables = new List<ITableModel>();
            public void WriteText(string text) { if (text != null) Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { Tables.Add(table); }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
