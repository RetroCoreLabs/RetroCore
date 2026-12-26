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
using RetroCore.Hosting.Abstractions;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The <c>isa.slots</c> command of retrocore-cli (and the front end's command line) on the
    /// PC/XT (machine pcxt): the real command module, typed through the
    /// real dispatcher, at the real machine, with its output recorded instead of drawn in a window.
    /// </summary>
    [TestFixture]
    public sealed class XtIsaSlotsCommandTests
    {
        /// <summary>
        /// The XT's default cards: eight 8-bit slots, the NE1000 in slot 1 at 320h and IRQ 3 (the
        /// machine's default, written next to the card's factory 300h), the other seven empty, the
        /// card's station address under the table, and the .ini line that starts the same setup.
        /// </summary>
        [Test]
        public void IsaSlots_ShowsEight8BitSlots_TheDefaultCards_AndTheIniLine()
        {
            PcXtMachine machine = new PcXtMachine();
            try
            {
                RecordingContext ctx = Run(machine, "isa.slots");

                Assert.That(ctx.Errors, Is.Empty);
                Assert.That(ctx.Tables.Count, Is.EqualTo(1), "the slot table; the XT's serial ports are on the board, not on cards");
                ITableModel slots = ctx.Tables[0];
                Assert.That(slots.Columns, Is.EqualTo(new[] { "Slot", "Width", "Card", "Jumpers", "Uses" }));
                Assert.That(slots.RowCount, Is.EqualTo(8));
                for (int row = 0; row < 8; row++)
                {
                    Assert.That(slots.Cell(row, 0), Is.EqualTo((row + 1).ToString()), "slot number, row " + row);
                    Assert.That(slots.Cell(row, 1), Is.EqualTo("8-bit"), "slot " + (row + 1));
                }
                // The default cards (since 2026-11-20): the CGA card in slot 1, the parallel
                // printer card in slot 5, the NE1000 in slot 6.
                Assert.That(slots.Cell(0, 2), Is.EqualTo("IBM Color/Graphics Monitor Adapter (CGA) (cga)"));
                Assert.That(slots.Cell(4, 2), Does.Contain("(parallel)"));
                Assert.That(slots.Cell(5, 2), Is.EqualTo("NE1000 network card (DP8390) (ne1000)"));
                Assert.That(slots.Cell(5, 3), Is.EqualTo("io=320 (factory 300, machine default 320), irq=3"));
                Assert.That(slots.Cell(5, 4), Is.EqualTo("I/O ports 320h-33Fh, IRQ 3"));
                int[] emptyRows = { 1, 2, 3, 6, 7 };
                for (int i = 0; i < emptyRows.Length; i++)
                {
                    Assert.That(slots.Cell(emptyRows[i], 2), Is.EqualTo("(empty)"), "slot " + (emptyRows[i] + 1));
                }

                Assert.That(Joined(ctx.Lines), Does.Contain("Slot 6: Station address 00:00:1B:"),
                    "the NE1000's address, Novell's prefix and three random bytes");
                Assert.That(Joined(ctx.Lines), Does.Contain("machine.start pcxt --args \"--isa-list=4 --isa1=cga "));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A card list given at the XT the way retrocore-cli passes machine arguments shows up in
        /// isa.slots: a game port in slot 2, and the refused 16-bit NE2000 as a problem in plain
        /// words instead of a card.
        /// </summary>
        [Test]
        public void IsaSlots_ShowsACardListGivenAsArguments_AndWhatTheXtCouldNotFit()
        {
            PcXtMachine machine = new PcXtMachine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa2=gameport", "--isa3=ne2000" });
                RecordingContext ctx = Run(machine, "isa.slots");

                Assert.That(ctx.Errors, Is.Empty);
                ITableModel slots = ctx.Tables[0];
                Assert.That(slots.Cell(0, 2), Does.Contain("(cga)"), "the default display card stays in slot 1");
                Assert.That(slots.Cell(1, 2), Does.Contain("(gameport)"));
                Assert.That(slots.Cell(2, 2), Is.EqualTo("(empty)"), "a 16-bit card has no 8-bit slot to go in");
                Assert.That(slots.Cell(5, 2), Does.Contain("(ne1000)"), "the default network card stays in slot 6");
                Assert.That(Joined(ctx.Lines), Does.Contain("Not fitted: "), "the refused NE2000 is reported");
                Assert.That(Joined(ctx.Lines), Does.Contain("ne2000").IgnoreCase);
            }
            finally
            {
                machine.Dispose();
            }
        }

        // Every line the command wrote, one per line, for a search across them.
        private static string Joined(List<string> lines)
        {
            return string.Join("\n", lines);
        }

        // Types one command line at the machine through the isa command module and the dispatcher.
        private static RecordingContext Run(PcXtMachine machine, string line)
        {
            OneMachineSession session = new OneMachineSession(machine);
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new IsaCommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            dispatcher.InvokeText(line, ctx);
            return ctx;
        }

        // A session that has the one machine attached, as retrocore-cli has after machine.start.
        private sealed class OneMachineSession : IMachineSession
        {
            private readonly MachineCatalogueEntry _entry = new MachineCatalogueEntry { Id = "pcxt", DisplayName = "PC/XT", FilesPresent = true };

            public OneMachineSession(object machine) => Current = machine;

            public event MachineAttached? OnAttached;

            public event MachineDetached? OnDetached;

            public object? Current { get; }

            public MachineCatalogueEntry? CurrentEntry => _entry;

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

        // A command context that records what a command writes: lines, errors and tables.
        private sealed class RecordingContext : ICommandContext, ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<ITableModel> Tables = new List<ITableModel>();

            public event ContextChanged? HostChanged;

            public object? Host => null;

            public ICommandOutputSink Output => this;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NoServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                _ = HostChanged;
                action();
            }

            public void WriteText(string text)
            {
                if (text != null)
                {
                    Lines.Add(text);
                }
            }

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table) => Tables.Add(table);

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }

            private sealed class NoServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }
    }
}
