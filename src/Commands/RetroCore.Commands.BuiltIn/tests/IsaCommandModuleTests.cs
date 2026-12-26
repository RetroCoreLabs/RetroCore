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
using RetroCore.Buses.Isa;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>isa.*</c> commands, typed through the real dispatcher at a machine with a card
    /// list: the slot table, the serial ports, the clash warnings in plain words, what the machine
    /// could not fit, the .ini line, and the card list with its jumper choices.
    /// </summary>
    [TestFixture]
    public sealed class IsaCommandModuleTests
    {
        /// <summary>
        /// isa.slots shows every slot with its card, jumpers and what it uses, the serial port with
        /// what it is connected to, the clash between the two cards on 300h as a warning, the
        /// machine's own problem, and the .ini line.
        /// </summary>
        [Test]
        public void Slots_ShowTheCards_TheirPorts_TheClash_AndTheIniLine()
        {
            Harness h = Setup();
            h.Run("isa.slots");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(2));
            ITableModel slots = h.Ctx.Sink.Tables[0];
            Assert.That(slots.RowCount, Is.EqualTo(3));
            Assert.That(slots.Cell(0, 2), Is.EqualTo("Command test card (cmdtest)"));
            Assert.That(slots.Cell(0, 3), Is.EqualTo("base=300"));
            Assert.That(slots.Cell(0, 4), Is.EqualTo("I/O ports 300h-307h, IRQ 4"));
            Assert.That(slots.Cell(1, 1), Is.EqualTo("16-bit"));
            Assert.That(slots.Cell(1, 2), Is.EqualTo("(empty)"));
            Assert.That(slots.Cell(2, 3), Is.EqualTo("base=300"));

            ITableModel ports = h.Ctx.Sink.Tables[1];
            Assert.That(ports.RowCount, Is.EqualTo(2));
            Assert.That(ports.Cell(0, 3), Is.EqualTo("port at 300h"));
            Assert.That(ports.Cell(0, 4), Is.EqualTo("tcp-server:2323"));
            Assert.That(ports.Cell(1, 4), Is.EqualTo("terminal"), "a port with nothing set shows the machine's default");

            Assert.That(h.Ctx.Sink.Lines, Does.Contain("Warning: Slot 1 (Command test card) and slot 3 (Command test card) both use I/O ports 300h-307h."));
            Assert.That(h.Ctx.Sink.Lines, Does.Contain("Not fitted: Slot 2 was left empty for this test."));
            Assert.That(h.Ctx.Sink.Lines, Does.Contain(
                "machine.start fake --args \"--isa-list=4 --isa1=cmdtest --isa1.port1=tcp-server:2323 --isa2=empty --isa3=cmdtest\""));
        }

        /// <summary>
        /// When the machine's default card list sets a jumper other than the card's factory
        /// setting, isa.slots writes both next to the value, so the two are never mixed up; and
        /// what the machine says about a card beyond its jumpers is listed under the table.
        /// </summary>
        [Test]
        public void Slots_ShowTheFactorySettingAndTheMachineDefault_AndTheCardDetails()
        {
            FakeCardMachine machine = new FakeCardMachine();
            machine.Defaults.SetCard(3, "cmdtest");
            machine.Defaults.SetJumper(3, "base", "2A0");
            machine.Details = "Test details.";
            FakeSession session = new FakeSession { MachineToAttach = machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            Harness h = Setup(session);
            h.Run("isa.slots");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            ITableModel slots = h.Ctx.Sink.Tables[0];
            Assert.That(slots.Cell(2, 3), Is.EqualTo("base=300 (factory 300, machine default 2A0)"));
            Assert.That(slots.Cell(0, 3), Is.EqualTo("base=300 (factory 300, machine default 2A0)"),
                "a slot the default list leaves empty takes the machine default of the first slot that has the card");
            Assert.That(h.Ctx.Sink.Lines, Does.Contain("Card details:"));
            Assert.That(h.Ctx.Sink.Lines, Does.Contain("Slot 3: Test details."));
            Assert.That(h.Ctx.Sink.Lines, Does.Not.Contain("Slot 1: Test details."), "only slot 3 has details");
        }

        /// <summary>
        /// isa.cards lists each card with its width and its jumpers' choices, factory setting in
        /// brackets, then how to write a card in a slot.
        /// </summary>
        [Test]
        public void Cards_ListEachCardWithItsJumperChoices_AndTheSyntax()
        {
            Harness h = Setup();
            h.Run("isa.cards");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            ITableModel cards = h.Ctx.Sink.Tables[0];
            Assert.That(cards.RowCount, Is.EqualTo(1));
            Assert.That(cards.Cell(0, 0), Is.EqualTo("cmdtest"));
            Assert.That(cards.Cell(0, 2), Is.EqualTo("8-bit"));
            Assert.That(cards.Cell(0, 3), Is.EqualTo("base: 300|2A0 (300)"));
            Assert.That(h.Ctx.Sink.Lines, Does.Contain(IsaCardSetup.ArgsHelp));
        }

        /// <summary>
        /// A machine without ISA slots, and no machine at all, are said in plain words.
        /// </summary>
        [Test]
        public void Slots_OnAMachineWithoutSlots_SaySo()
        {
            FakeSession session = new FakeSession { MachineToAttach = new object() };
            session.Attach(new MachineCatalogueEntry { Id = "plain", DisplayName = "plain", FilesPresent = true });
            Harness h = Setup(session);
            h.Run("isa.slots");
            Assert.That(h.Ctx.Sink.Errors, Is.EqualTo(new[] { "This machine has no ISA slots." }));

            Harness none = Setup(new FakeSession());
            none.Run("isa.cards");
            Assert.That(none.Ctx.Sink.Errors, Is.EqualTo(new[] { "No machine attached." }));
        }

        private static Harness Setup()
        {
            FakeSession session = new FakeSession { MachineToAttach = new FakeCardMachine() };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            return Setup(session);
        }

        private static Harness Setup(FakeSession session)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new IsaCommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return new Harness(dispatcher, ctx);
        }

        // The dispatcher and its context.
        private sealed class Harness
        {
            public Harness(CommandDispatcher dispatcher, RecordingContext ctx)
            {
                Dispatcher = dispatcher;
                Ctx = ctx;
            }

            public CommandDispatcher Dispatcher { get; }

            public RecordingContext Ctx { get; }

            public void Run(string line) => Dispatcher.InvokeText(line, Ctx);
        }

        // A machine of three slots (8, 16, 8 bits) with a test card in slots 1 and 3, both at 300h.
        private sealed class FakeCardMachine : IIsaCardMachine
        {
            private readonly IsaCardCatalogue _catalogue = new IsaCardCatalogue();
            private readonly CommandTestCard _card = new CommandTestCard();

            public FakeCardMachine()
            {
                _catalogue.Scan(typeof(CommandTestCard).Assembly);
            }

            public IsaCardCatalogue CardCatalogue => _catalogue;

            public IReadOnlyList<string> OptionsCoveredByCards => Array.Empty<string>();

            public string SerialConnectionOptionName => "tty0";

            public string DefaultSerialConnection => "terminal";

            // The machine's default card list (empty unless a test fills it) and the details it
            // gives for slot 3.
            public IsaCardSetup Defaults { get; } = new IsaCardSetup(new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits16, IsaSlotWidth.Bits8 });

            public string Details { get; set; } = "";

            public IsaCardSetup DefaultCardSetup() => Defaults.Clone();

            // No older settings: OptionsCoveredByCards is empty.
            public List<string> ApplyOldSettings(IsaCardSetup setup, IReadOnlyDictionary<string, string> settings) => new List<string>();

            public IsaCardSetup CurrentCardSetup()
            {
                IsaCardSetup setup = new IsaCardSetup(new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits16, IsaSlotWidth.Bits8 });
                setup.SetCard(1, "cmdtest");
                setup.SetPortConnection(1, 1, "tcp-server:2323");
                setup.SetCard(3, "cmdtest");
                return setup;
            }

            public IIsaCard? GetCardForPlanning(string cardId) => cardId == "cmdtest" ? _card : null;

            public IReadOnlyList<string> CardSetupProblems() => new[] { "Slot 2 was left empty for this test." };

            public string CardDetails(IsaCardSetup setup, int slot) => slot == 3 ? Details : "";
        }
    }

    /// <summary>
    /// A card with one serial port on eight ports at 300h or 2A0h, IRQ 4, for the command tests.
    /// </summary>
    [IsaCard(Id = "cmdtest", Name = "Command test card", Width = IsaSlotWidth.Bits8)]
    [IsaJumper("base", "I/O base", Choices = "300|2A0", Default = "300", Hex = true)]
    public sealed class CommandTestCard : IIsaCard
    {
        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint basePort = (uint)settings.GetNumber("base");
            return new IsaResources().AddPorts(basePort, basePort + 7).AddIrq(4);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return new IsaSerialPort[] { new IsaSerialPort(1, "port at " + settings.Get("base") + "h", null!, null!) };
        }

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            throw new NotSupportedException("The command test card is only listed, never fitted.");
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
        }
    }
}
