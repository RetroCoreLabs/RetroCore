//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Generic8080;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Cli.Tests
{
    /// <summary>
    /// <c>cpu.info</c> tells why the CPU stands still and how many instructions it has run, as
    /// the older debugger's STATUS did.
    /// </summary>
    [TestFixture]
    public sealed class CpuInfoCommandTests
    {
        private Generic8080Machine _machine = null!;
        private DapDebugSession _session = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new Generic8080Machine();
            _session = new DapDebugSession();
            _session.Attach(_machine);
        }

        [TearDown]
        public void TearDown() => _session.Dispose();

        [Test]
        public void AStoppedCpu_ShowsTheReasonAndTheFaultAddress()
        {
            _machine.Cpu.EnterStopMode(StopMode.PAUSED, "looking around", 0x1234);

            Dictionary<string, string> shown = Show();

            Assert.That(shown["reason"], Is.EqualTo("looking around"));
            Assert.That(shown["faulting pc"], Is.EqualTo("0x1234"));
        }

        [Test]
        public void ARunningCpu_ShowsNoReason_AndTheInstructionCount()
        {
            _machine.Run(3);

            Dictionary<string, string> shown = Show();

            Assert.That(shown, Does.Not.ContainKey("reason"));
            Assert.That(shown["instructions"], Is.EqualTo("3"));
        }

        private Dictionary<string, string> Show()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new DapCpuCommandModule(new OneMachineSession(_machine), _session, new MultiCpuDapCoordinator()));
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            Assert.That(new CommandDispatcher(registry).InvokeText("cpu.info", ctx).Success, Is.True);

            Dictionary<string, string> rows = new Dictionary<string, string>();
            for (int i = 0; i < ctx.Table!.RowCount; i++) rows[ctx.Table.Cell(i, 0)] = ctx.Table.Cell(i, 1);
            return rows;
        }

        private sealed class OneMachineSession : IMachineSession
        {
            private readonly object _machine;
            public OneMachineSession(object machine) { _machine = machine; }
            public object? Current => _machine;
            public MachineCatalogueEntry? CurrentEntry => null;
            public bool IsAttached => true;
            public event MachineAttached? OnAttached { add { _ = value; } remove { _ = value; } }
            public event MachineDetached? OnDetached { add { _ = value; } remove { _ = value; } }
            public void Attach(MachineCatalogueEntry entry) { _ = entry; }
            public void Detach() { }
            public void Switch(MachineCatalogueEntry entry) { _ = entry; }
        }

        private sealed class RecordingContext : ICommandContext, ICommandOutputSink, IServiceProvider
        {
            public ITableModel? Table;
            public object? Host => null;
            public ICommandOutputSink Output => this;
            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
            public IServiceProvider Services => this;
            public bool IsOnMachineThread => true;
            public event ContextChanged? HostChanged { add { _ = value; } remove { _ = value; } }
            public void InvokeOnMachineThread(MachineThreadAction action) => action();
            public object? GetService(Type t) => null;
            public void WriteText(string text) { }
            public void WriteLine(string line) { }
            public void WriteError(string message) => Assert.Fail(message);
            public void WriteTable(ITableModel table) => Table = table;
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
