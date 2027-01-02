//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Chips.Intel.DMA;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Buses.Isa.Tests
{
    using SystemBus = RetroCore.SystemBus.SystemBus;
    /// <summary>
    /// The ISA slots on their own: jumpers, resources, slot widths, what a card puts on the
    /// machine and takes off again, shared interrupt lines, the clash check and the card
    /// catalogue. The board is a small stand-in around a real <see cref="SystemBus"/>, so a
    /// card's ports land on the machine's normal bus.
    /// </summary>
    [TestFixture]
    public class IsaBusTests
    {
        /// <summary>
        /// A fresh set of settings holds each jumper's declared default, and a numeric jumper
        /// reads as a number in the base it is declared in.
        /// </summary>
        [Test]
        public void Jumpers_StartAtTheirDefaults_AndReadAsNumbers()
        {
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(TestCard8));

            Assert.That(settings.Count, Is.EqualTo(2));
            Assert.That(settings.Get("base"), Is.EqualTo("300"));
            Assert.That(settings.GetNumber("base"), Is.EqualTo(0x300), "hex jumper");
            Assert.That(settings.GetNumber("irq"), Is.EqualTo(5), "decimal jumper");
            Assert.That(settings.IsDefault("base"), Is.True);
        }

        /// <summary>
        /// A jumper can only be set to one of its choices.
        /// </summary>
        [Test]
        public void Jumpers_RefuseAValueThatIsNotAChoice()
        {
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(TestCard8));

            settings.Set("base", "310");
            Assert.That(settings.Get("base"), Is.EqualTo("310"));
            Assert.That(settings.IsDefault("base"), Is.False);
            Assert.Throws<ArgumentException>(() => settings.Set("base", "320"));
            Assert.That(settings.Get("base"), Is.EqualTo("310"), "a refused value changes nothing");
        }

        /// <summary>
        /// The resources a card claims follow its jumpers, and are known before it is installed.
        /// </summary>
        [Test]
        public void Resources_FollowTheJumpers()
        {
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(TestCard8));
            settings.Set("base", "310");
            IsaResources resources = new TestCard8("latch").GetResources(settings);

            Assert.That(resources.CoversPorts(0x310, 0x313), Is.True);
            Assert.That(resources.CoversPorts(0x300, 0x303), Is.False);
            Assert.That(resources.HasIrq(5), Is.True);
            Assert.That(resources.Describe(), Does.Contain("I/O ports 310h-313h"));
            Assert.That(resources.Describe(), Does.Contain("IRQ 5"));
        }

        /// <summary>
        /// A 16-bit card does not fit an 8-bit slot and is refused with a reason; it fits a
        /// 16-bit slot.
        /// </summary>
        [Test]
        public void SixteenBitCard_IsRefusedInAnEightBitSlot()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits16 });
            TestCard16 card = new TestCard16();
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(TestCard16));

            InvalidOperationException? refused = Assert.Throws<InvalidOperationException>(
                () => bus.Insert(1, card, settings, IsaCardRoms.Empty));
            Assert.That(refused!.Message, Does.Contain("16-bit card").And.Contain("8-bit slot"));
            Assert.That(bus.CardIn(1), Is.Null);

            bus.Insert(2, card, settings, IsaCardRoms.Empty);
            Assert.That(bus.SlotOf(card), Is.EqualTo(2));
        }

        /// <summary>
        /// An 8-bit card whose jumper asks for IRQ 10, a line only the 16-bit connector carries,
        /// is refused.
        /// </summary>
        [Test]
        public void EightBitCard_AskingForA16BitLine_IsRefused()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits16 });
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(TestCard8));
            settings.Set("irq", "10");

            InvalidOperationException? refused = Assert.Throws<InvalidOperationException>(
                () => bus.Insert(1, new TestCard8("latch"), settings, IsaCardRoms.Empty));
            Assert.That(refused!.Message, Does.Contain("IRQ 10"));
            Assert.That(bus.CardIn(1), Is.Null);
        }

        /// <summary>
        /// A fitted card's ports answer on the machine's bus and its clock is registered; taken
        /// out, the ports read FFh again (nothing drives the data lines) and the clock is gone.
        /// </summary>
        [Test]
        public void Insert_PutsTheCardOnTheBus_AndRemoveTakesItOff()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            TestCard8 card = new TestCard8("latch");

            bus.Insert(1, card, IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            board.Bus.WriteIO(0x302, 0x42);
            Assert.That(board.Bus.ReadIO(0x302), Is.EqualTo(0x42), "the card's port");
            Assert.That(board.Clocks.Count, Is.EqualTo(1), "the card's clock");

            Assert.That(bus.Remove(1), Is.SameAs(card));
            Assert.That(board.Bus.ReadIO(0x302), Is.EqualTo(0xFF), "no card, nothing answers");
            Assert.That(board.Clocks.Count, Is.EqualTo(0), "clock taken off");
            Assert.That(card.Installed, Is.False, "the card was told");
        }

        /// <summary>
        /// A card's option ROM goes to the board through the slot and comes off with the card; a
        /// ROM outside the window the card claimed is refused.
        /// </summary>
        [Test]
        public void OptionRom_GoesToTheBoard_AndComesOffWithTheCard()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            TestRomCard card = new TestRomCard();

            bus.Insert(1, card, IsaJumperSettings.Defaults(typeof(TestRomCard)), IsaCardRoms.Empty);
            Assert.That(board.OptionRoms.ContainsKey(0xC8000), Is.True, "the ROM is on the board");
            Assert.That(board.OptionRoms[0xC8000].Length, Is.EqualTo(TestRomCard.RomSize));

            bus.Remove(1);
            Assert.That(board.OptionRoms.Count, Is.EqualTo(0), "the ROM left with the card");

            card.RomTooLong = true;
            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(
                () => bus.Insert(1, card, IsaJumperSettings.Defaults(typeof(TestRomCard)), IsaCardRoms.Empty));
            Assert.That(ex!.Message, Does.Contain("option ROM at C8000h-C8FFFh, which it did not claim"));
            Assert.That(board.OptionRoms.Count, Is.EqualTo(0), "nothing left behind");
        }

        /// <summary>
        /// Two cards on one interrupt line: the line is active while either drives it, and
        /// taking a card out drops what it drove.
        /// </summary>
        [Test]
        public void TwoCardsOnOneLine_TheLineIsActiveWhileEitherDrivesIt()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits8 });
            TestCard8 first = new TestCard8("first");
            TestCard8 second = new TestCard8("second");
            IsaJumperSettings other = IsaJumperSettings.Defaults(typeof(TestCard8));
            other.Set("base", "310");
            bus.Insert(1, first, IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            bus.Insert(2, second, other, IsaCardRoms.Empty);

            first.Drive(true);
            second.Drive(true);
            first.Drive(false);
            Assert.That(board.Lines[5], Is.True, "second still drives it");
            second.Drive(false);
            Assert.That(board.Lines[5], Is.False, "neither drives it");

            second.Drive(true);
            bus.Remove(2);
            Assert.That(board.Lines[5], Is.False, "the card driving it was taken out");
        }

        /// <summary>
        /// A card that maps a port it did not claim is refused, and what it had already put on
        /// the bus is taken off again.
        /// </summary>
        [Test]
        public void MapOutsideTheClaim_IsRefused_AndLeavesNothingBehind()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8 });
            TestCard8 card = new TestCard8("latch") { MapOutside = true };

            Assert.Throws<InvalidOperationException>(
                () => bus.Insert(1, card, IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty));
            Assert.That(bus.CardIn(1), Is.Null);
            Assert.That(board.Bus.ReadIO(0x300), Is.EqualTo(0xFF), "the port it mapped first is off the bus");
            Assert.That(board.Clocks.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// Two cards on the same ports and line are both allowed in, and the clash check names
        /// both in plain words.
        /// </summary>
        [Test]
        public void TwoCardsOnTheSamePorts_AreAllowed_AndTheClashNamesBoth()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits8 });
            bus.Insert(1, new TestCard8("first"), IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            bus.Insert(2, new TestCard8("second"), IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);

            List<IsaClash> clashes = bus.FindClashes();

            Assert.That(clashes.Count, Is.EqualTo(2), "the ports and the interrupt line");
            Assert.That(clashes[0].Description,
                Is.EqualTo("Slot 1 (Test 8-bit card) and slot 2 (Test 8-bit card) both use I/O ports 300h-303h."));
            Assert.That(clashes[1].Description,
                Is.EqualTo("Slot 1 (Test 8-bit card) and slot 2 (Test 8-bit card) both use IRQ 5."));
        }

        /// <summary>
        /// Ranges that overlap without being the same are a clash too, and the text gives both.
        /// </summary>
        [Test]
        public void OverlappingPortRanges_AreAClash()
        {
            List<IsaCardPlan> plans = new List<IsaCardPlan>
            {
                new IsaCardPlan(3, "Wide card", new IsaResources().AddPorts(0x300, 0x30F)),
                new IsaCardPlan(5, "Narrow card", new IsaResources().AddPorts(0x308, 0x30B)),
                new IsaCardPlan(6, "Elsewhere", new IsaResources().AddPorts(0x310, 0x31F)),
            };

            List<IsaClash> clashes = IsaClash.Find(plans);

            Assert.That(clashes.Count, Is.EqualTo(1));
            Assert.That(clashes[0].Description, Is.EqualTo(
                "Slot 3 (Wide card) uses I/O ports 300h-30Fh and slot 5 (Narrow card) uses I/O ports 308h-30Bh, which overlap."));
        }

        /// <summary>
        /// An 8-bit card takes an 8-bit slot when one is free, so the 16-bit slots stay free for
        /// cards that need them.
        /// </summary>
        [Test]
        public void FindFreeSlot_PrefersASlotOfTheCardsOwnWidth()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits16, IsaSlotWidth.Bits8, IsaSlotWidth.Bits16 });

            Assert.That(bus.FindFreeSlot(IsaSlotWidth.Bits8), Is.EqualTo(2));
            Assert.That(bus.FindFreeSlot(IsaSlotWidth.Bits16), Is.EqualTo(1));
            bus.Insert(2, new TestCard8("latch"), IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            Assert.That(bus.FindFreeSlot(IsaSlotWidth.Bits8), Is.EqualTo(1), "then a wider slot");
        }

        /// <summary>
        /// The catalogue finds the cards in an assembly by their attribute, and lists for a slot
        /// only the cards that fit it.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheCards_AndKnowsWhichFitASlot()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(TestCard8).Assembly);

            IsaCardInfo? eight = catalogue.Find("test8");
            IsaCardInfo? sixteen = catalogue.Find("test16");
            Assert.That(eight, Is.Not.Null);
            Assert.That(sixteen, Is.Not.Null);
            Assert.That(eight!.CardType, Is.EqualTo(typeof(TestCard8)));
            Assert.That(eight.Jumpers.Length, Is.EqualTo(2));

            Assert.That(Ids(catalogue.CardsForSlot(IsaSlotWidth.Bits8)), Does.Contain("test8").And.Not.Contain("test16"));
            Assert.That(Ids(catalogue.CardsForSlot(IsaSlotWidth.Bits16)), Does.Contain("test8").And.Contain("test16"));
        }

        /// <summary>
        /// The bus reset reaches every fitted card.
        /// </summary>
        [Test]
        public void Reset_ReachesEveryCard()
        {
            TestBoard board = new TestBoard();
            IsaBus bus = new IsaBus(board, new[] { IsaSlotWidth.Bits8, IsaSlotWidth.Bits16 });
            TestCard8 eight = new TestCard8("latch");
            TestCard16 sixteen = new TestCard16();
            bus.Insert(1, eight, IsaJumperSettings.Defaults(typeof(TestCard8)), IsaCardRoms.Empty);
            bus.Insert(2, sixteen, IsaJumperSettings.Defaults(typeof(TestCard16)), IsaCardRoms.Empty);

            bus.Reset();

            Assert.That(eight.Resets, Is.EqualTo(1));
            Assert.That(sixteen.Resets, Is.EqualTo(1));
        }

        // The ids of a list of catalogue entries.
        private static List<string> Ids(List<IsaCardInfo> cards)
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < cards.Count; i++)
            {
                ids.Add(cards[i].Identity.Id);
            }
            return ids;
        }

        /// <summary>
        /// A stand-in motherboard: a real system bus, the interrupt lines as levels, and the
        /// clocks that are registered.
        /// </summary>
        internal sealed class TestBoard : IIsaBoard
        {
            private readonly SystemBus _bus = new SystemBus();

            public bool[] Lines { get; } = new bool[16];

            // The DREQ level of each DMA channel, as the board last saw it.
            public bool[] DmaRequests { get; } = new bool[8];

            // The real system bus, for tests that look at its I/O hook.
            public SystemBus RealBus => _bus;

            public List<ISchedulableDevice> Clocks { get; } = new List<ISchedulableDevice>();

            public ISystemBus Bus => _bus;

            // The option ROMs on the board now, by first address.
            public Dictionary<uint, byte[]> OptionRoms { get; } = new Dictionary<uint, byte[]>();

            public void SetIrqLine(int line, bool level) => Lines[line] = level;

            public void AttachMemory(IMemoryDevice device) => _bus.AttachMemoryDevice(device);

            public void DetachMemory(IMemoryDevice device) => _bus.DetachDevice(device.Name);

            public void InstallOptionRom(uint address, byte[] image, string name) => OptionRoms[address] = image;

            public void RemoveOptionRom(uint address) => OptionRoms.Remove(address);

            public void AttachDma(int channel, IDmaPeripheral device)
            {
            }

            public void DetachDma(int channel)
            {
            }

            public void SetDmaRequest(int channel, bool level) => DmaRequests[channel] = level;

            public void RegisterClock(ISchedulableDevice device, double hz, string name) => Clocks.Add(device);

            public void UnregisterClock(ISchedulableDevice device) => Clocks.Remove(device);

            public void AddSound(ISoundChip chip)
            {
            }

            public void RemoveSound(ISoundChip chip)
            {
            }

            // The stand-in board has no CPU, so its machine time is what a test sets.
            public long Now { get; set; }

            public long Nanoseconds() => Now;
        }
    }

    /// <summary>
    /// A latch of four bytes on an I/O port range: the test cards' one chip.
    /// </summary>
    public sealed class TestLatch : ChipBase, IIODevice
    {
        private readonly byte[] _bytes = new byte[4];
        private readonly uint _base;

        /// <summary>
        /// Builds a latch.
        /// </summary>
        /// <param name="basePort">
        /// The first of its four ports.
        /// </param>
        /// <param name="name">
        /// The name on the bus.
        /// </param>
        public TestLatch(uint basePort, string name)
        {
            _base = basePort;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + 3;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < 4;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => _bytes[port - _base];

        public override byte PeekPort(uint port) => ReadPort(port);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => _bytes[port - _base] = value;

        /// <inheritdoc/>
        public override void Reset()
        {
            Array.Clear(_bytes);
        }
    }

    /// <summary>
    /// An 8-bit test card: a latch at 300h or 310h, an interrupt on IRQ 5 or IRQ 10, and a
    /// clock.
    /// </summary>
    [IsaCard(Id = "test8", Name = "Test 8-bit card", Width = IsaSlotWidth.Bits8)]
    [IsaJumper("base", "I/O base", Choices = "300|310", Default = "300", Hex = true)]
    [IsaJumper("irq", "Interrupt", Choices = "5|10", Default = "5")]
    public sealed class TestCard8 : IIsaCard, ISchedulableDevice
    {
        private readonly string _name;
        private IIsaSlot? _slot;
        private int _irq;

        /// <summary>
        /// Builds the card.
        /// </summary>
        /// <param name="name">
        /// Its latch's name on the bus.
        /// </param>
        public TestCard8(string name)
        {
            _name = name;
        }

        /// <summary>
        /// Gets or sets whether the card also maps a port it did not claim.
        /// </summary>
        public bool MapOutside { get; set; }

        /// <summary>
        /// Gets whether the card is installed.
        /// </summary>
        public bool Installed => _slot != null;

        /// <summary>
        /// Gets how many times the card was reset.
        /// </summary>
        public int Resets { get; private set; }

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint basePort = (uint)settings.GetNumber("base");
            return new IsaResources().AddPorts(basePort, basePort + 3).AddIrq(settings.GetNumber("irq"));
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings) => Array.Empty<IsaSerialPort>();

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            _slot = slot;
            _irq = settings.GetNumber("irq");
            uint basePort = (uint)settings.GetNumber("base");
            slot.MapIo(new TestLatch(basePort, _name));
            slot.Clock(this, 1000, _name + " clock");
            if (MapOutside)
            {
                slot.MapIo(new TestLatch(basePort + 4, _name + " outside"));
            }
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            Resets++;
        }

        /// <summary>
        /// Drives the card's interrupt line.
        /// </summary>
        /// <param name="level">
        /// True for active.
        /// </param>
        public void Drive(bool level)
        {
            _slot!.SetIrq(_irq, level);
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
        }
    }

    /// <summary>
    /// A 16-bit test card on IRQ 10, with nothing on the bus.
    /// </summary>
    [IsaCard(Id = "test16", Name = "Test 16-bit card", Width = IsaSlotWidth.Bits16)]
    public sealed class TestCard16 : IIsaCard
    {
        /// <summary>
        /// Gets how many times the card was reset.
        /// </summary>
        public int Resets { get; private set; }

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings) => new IsaResources().AddIrq(10);

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings) => Array.Empty<IsaSerialPort>();

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
            Resets++;
        }
    }

    /// <summary>
    /// A test card with a 2 KB option ROM at C8000h and no ports.
    /// </summary>
    [IsaCard(Id = "testrom", Name = "Test ROM card", Width = IsaSlotWidth.Bits8)]
    public sealed class TestRomCard : IIsaCard
    {
        /// <summary>
        /// The size of the ROM the card claims.
        /// </summary>
        public const int RomSize = 2048;

        /// <summary>
        /// Gets or sets whether the card maps a ROM twice the size it claimed.
        /// </summary>
        public bool RomTooLong { get; set; }

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings) => new IsaResources().AddOptionRom(0xC8000, RomSize);

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings) => Array.Empty<IsaSerialPort>();

        /// <inheritdoc/>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            byte[] image = new byte[RomTooLong ? 2 * RomSize : RomSize];
            image[0] = 0x55;
            image[1] = 0xAA;
            slot.MapOptionRom(0xC8000, image, "Test ROM");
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
