//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.Intel8080;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using NUnit.Framework;

namespace RetroCore.Machines.Generic8080.Tests
{
    /// <summary>
    /// End-to-end coverage for <see cref="Generic8080CommandModule"/> wired
    /// through a real <see cref="CommandRegistry"/> + <see cref="CommandDispatcher"/>,
    /// so the <c>RequireContextType</c> activation gate is exercised too.
    /// </summary>
    [TestFixture]
    public sealed class Generic8080CommandModuleTests
    {
        [Test]
        public void Module_Is_Inactive_When_Machine_Not_Attached()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(attached: false);

            IReadOnlyList<ICommandDescriptor> active = d.GetActiveCommands(ctx);
            bool saw = ContainsByPath(active, "generic8080.info");
            Assert.That(saw, Is.False, "generic8080.* commands must be inactive when no machine attached");
        }

        [Test]
        public void Module_Activates_When_Generic8080_Is_Attached()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(attached: true);

            IReadOnlyList<ICommandDescriptor> active = d.GetActiveCommands(ctx);
            bool saw = ContainsByPath(active, "generic8080.info");
            Assert.That(saw, Is.True);
        }

        [Test]
        public void Info_Emits_Table_With_Registers()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(attached: true);

            ICommandResult r = d.InvokeText("generic8080.info", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            // 8 rows: RunState, PC, SP, A, BC, DE, HL, Flags
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(8));
        }

        /// <summary>
        /// The Flags row shows the five flags of the 8080 with the auxiliary carry, as the processor names them.
        /// </summary>
        [Test]
        public void Info_FlagsRow_ShowsTheFiveFlagsOfThe8080()
        {
            (CommandDispatcher d, RecordingContext ctx, Generic8080Machine machine) = Setup(attached: true);
            Intel8080Registers regs = (Intel8080Registers)machine.Intel8080.Registers;
            regs.SF = true;
            regs.ZF = false;
            regs.AC = true;
            regs.PF = false;
            regs.CF = true;

            d.InvokeText("generic8080.info", ctx);

            ITableModel table = ctx.Sink.Tables[0];
            Assert.That(table.Cell(7, 0), Is.EqualTo("Flags"));
            Assert.That(table.Cell(7, 1), Is.EqualTo("SzApC"));
        }

        [Test]
        public void Info_Without_Attached_Machine_Reports_Error()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(attached: false);

            // When inactive, dispatch returns Inactive — the handler never runs.
            ICommandResult r = d.InvokeText("generic8080.info", ctx);

            Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive).Or.EqualTo(CommandResultKind.BadInvocation),
                "Inactive module: dispatcher either refuses or reports command not found");
            Assert.That(ctx.Sink.Tables, Is.Empty);
        }

        [Test]
        public void Reset_Clears_Machine_State()
        {
            (CommandDispatcher d, RecordingContext ctx, Generic8080Machine m) = Setup(attached: true);
            // Dirty the machine a bit so reset has something to clear.
            m.Ram.Memory[0] = 0x3E;   // MVI A, 0x42 ; HLT
            m.Ram.Memory[1] = 0x42;
            m.Ram.Memory[2] = 0x76;
            m.Run(3);
            Assert.That(m.Intel8080.Registers.A, Is.EqualTo(0x42), "sanity: pre-reset A should be 0x42");

            ICommandResult r = d.InvokeText("generic8080.reset", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(m.Intel8080.Registers.A, Is.EqualTo(0x00), "CPU A cleared by reset");
            Assert.That(m.RunState, Is.EqualTo(RetroCore.Machines.Base.MachineRunState.Stopped));
        }

        [Test]
        public void Step_Runs_Count_Instructions()
        {
            (CommandDispatcher d, RecordingContext ctx, Generic8080Machine m) = Setup(attached: true);
            // NOP sled so Run retires instructions without halting early.
            for (int i = 0; i < 8; i++) m.Ram.Memory[i] = 0x00;

            ICommandResult r = d.InvokeText("generic8080.step 5", ctx);

            Assert.That(r.Success, Is.True);
            string joined = string.Join('\n', ctx.Sink.Lines);
            Assert.That(joined, Does.Contain("retired"));
            Assert.That(m.Intel8080.Registers.PC, Is.EqualTo(5), "PC advances one per NOP");
        }

        [Test]
        public void Step_Rejects_Non_Positive_Count()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(attached: true);

            ICommandResult r = d.InvokeText("generic8080.step 0", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Errors[0], Does.Contain("must be positive"));
        }

        // ─────────────────────────────────────────────────────────────────────────
        //  Harness
        // ─────────────────────────────────────────────────────────────────────────

        private static (CommandDispatcher, RecordingContext, Generic8080Machine) Setup(bool attached)
        {
            Generic8080Machine machine = new Generic8080Machine();
            FakeSession session = new FakeSession();
            if (attached) session.AttachForTest(machine);

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new Generic8080CommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext(() => session.Current);
            registry.BindContext(ctx);
            return (dispatcher, ctx, machine);
        }

        private static bool ContainsByPath(IReadOnlyList<ICommandDescriptor> list, string path)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Path, path, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private sealed class FakeSession : IMachineSession
        {
            private object? _current;
            public object? Current => _current;
            public MachineCatalogueEntry? CurrentEntry => null;
            public bool IsAttached => _current != null;
            public event MachineAttached? OnAttached;
            public event MachineDetached? OnDetached;
            public void AttachForTest(object machine) { _current = machine; OnAttached?.Invoke(machine, null); }
            public void Attach(MachineCatalogueEntry entry) { _ = entry; }
            public void Detach()
            {
                if (_current != null) { OnDetached?.Invoke(_current, null); _current = null; }
            }
            public void Switch(MachineCatalogueEntry entry) { _ = entry; }
        }

        private sealed class RecordingContext : ICommandContext
        {
            private readonly Func<object?> _hostProvider;

            public RecordingContext(Func<object?> hostProvider)
            {
                _hostProvider = hostProvider;
            }

            public object? Host => _hostProvider();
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
            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { Tables.Add(table); }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
