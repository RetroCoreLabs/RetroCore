//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The bus between the system VIA and the clock chip of the BBC Master, pin by pin.
    /// </summary>
    /// <remarks>
    /// Sources: Advanced Reference Manual for the BBC Master, page 32 (the lines) and page 35 (a program that
    /// writes a register); Motorola MC146818A data sheet, page 8 (AS, DS, R/W, CS).
    /// </remarks>
    [TestFixture]
    public sealed class BbcMasterClockChipBusTests
    {
        private const uint PortB = 0xFE40, PortA = 0xFE41, DirectionB = 0xFE42, DirectionA = 0xFE43;
        private const byte Select = 0x40, AddressStrobe = 0x80;

        // Writes to the addressable latch: output number in bits 0-2, its new level in bit 3.
        private const byte WriteCycle = 0x01, ReadCycle = 0x09, DataStrobeLow = 0x02, DataStrobeHigh = 0x0A;

        private BbcMaster128Machine _machine = null!;
        private BbcMasterCmosRtc _clock = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new BbcMaster128Machine();
            _machine.Reset();
            _clock = _machine.Rtc!;
            Write(DirectionB, 0x0F | Select | AddressStrobe);
            Write(DirectionA, 0xFF);
            Write(PortB, DataStrobeLow);
        }

        private void Write(uint address, byte value) => _machine.Bus.WriteMemory(address, value);

        private byte ReadPortA() => _machine.Bus.ReadMemory(PortA);

        private void Latch(byte address)
        {
            Write(DirectionA, 0xFF);
            Write(PortA, address);
            Write(PortB, DataStrobeLow | AddressStrobe | Select);
            Write(PortB, DataStrobeLow | Select);
        }

        private void StartRead(byte address)
        {
            Latch(address);
            Write(DirectionA, 0x00);
            Write(PortB, ReadCycle | Select);
            Write(PortB, DataStrobeHigh | Select);
        }

        /// <summary>
        /// The bytes of the program on page 35, with address 30h and the value 5Ah.
        /// </summary>
        [Test]
        public void ProgramOfTheManual_WritesARegister()
        {
            Write(PortB, 0x02);
            Write(PortB, 0x82);
            Write(DirectionA, 0xFF);
            Write(PortA, 0x30);
            Write(PortB, 0xC2);
            Write(PortB, 0x42);
            Write(PortB, 0x41);
            Write(DirectionA, 0xFF);
            Write(PortB, 0x4A);
            Write(PortA, 0x5A);
            Write(PortB, 0x42);
            Write(PortB, 0x02);
            Write(DirectionA, 0x00);
            Assert.That(_clock.PeekRegister(0x30), Is.EqualTo(0x5A));
            Assert.That(_clock.ChipEnabled, Is.False);
        }

        /// <summary>
        /// "The falling edge of AS or ALE causes the address to be latched": the byte at the fall counts, none after it.
        /// </summary>
        [Test]
        public void Address_IsTheByteAtTheFallOfAs()
        {
            Write(PortA, 0x10);
            Write(PortB, DataStrobeLow | AddressStrobe | Select);
            Write(PortA, 0x31);
            Write(PortB, DataStrobeLow | Select);
            Assert.That(_clock.Address, Is.EqualTo(0x31));
            Write(PortA, 0x12);
            Write(PortB, DataStrobeLow | Select);
            Assert.That(_clock.Address, Is.EqualTo(0x31));
        }

        /// <summary>
        /// "Bus cycles which take place without asserting CS cause no actions to take place."
        /// </summary>
        [Test]
        public void WithoutChipSelect_NothingHappens()
        {
            Latch(0x30);
            byte before = _clock.PeekRegister(0x30);
            Write(PortA, 0x31);
            Write(PortB, DataStrobeLow | AddressStrobe);
            Write(PortB, DataStrobeLow);
            Assert.That(_clock.Address, Is.EqualTo(0x30), "the address");

            Write(PortA, (byte)~before);
            Write(PortB, WriteCycle);
            Write(PortB, DataStrobeHigh);
            Write(PortB, DataStrobeLow);
            Assert.That(_clock.PeekRegister(0x30), Is.EqualTo(before), "a write");

            int reads = _clock.ReadCount;
            Write(DirectionA, 0x00);
            Write(PortB, ReadCycle);
            Write(PortB, DataStrobeHigh);
            Assert.That(_clock.ReadCount, Is.EqualTo(reads), "a read");
            Assert.That(ReadPortA(), Is.EqualTo(0x7F), "no key is down, so the keyboard pulls PA7 low; the other pins have pull-ups");
        }

        /// <summary>
        /// "In write cycles, the trailing edge of DS causes the Real-Time Clock plus RAM to latch the written data."
        /// </summary>
        [Test]
        public void Write_TakesTheByteAtTheFallOfDs()
        {
            Latch(0x30);
            Write(PortB, WriteCycle | Select);
            Write(PortA, 0x11);
            Write(PortB, DataStrobeHigh | Select);
            Assert.That(_clock.PeekRegister(0x30), Is.Not.EqualTo(0x11), "not at the rise");
            Write(PortA, 0x22);
            Write(PortB, DataStrobeLow | Select);
            Assert.That(_clock.PeekRegister(0x30), Is.EqualTo(0x22));
            Write(PortA, 0x33);
            Write(PortB, DataStrobeLow | Select);
            Assert.That(_clock.PeekRegister(0x30), Is.EqualTo(0x22), "a second write of the same level is no edge");
        }

        /// <summary>
        /// The chip drives the bus while DS is high, and lets go of it "when DS falls".
        /// </summary>
        [Test]
        public void Read_StandsOnTheBusWhileDsIsHigh()
        {
            StartRead(0x13);
            byte expected = _clock.PeekRegister(0x13);
            Assert.That(expected, Is.Not.Zero);
            Assert.That(ReadPortA(), Is.EqualTo(expected));

            // The register behind port A changes, but its pins are inputs: the byte of the chip stays.
            Write(PortA, 0x05);
            Assert.That(ReadPortA(), Is.EqualTo(expected));

            Write(PortB, DataStrobeLow | Select);
            Assert.That(ReadPortA(), Is.EqualTo(0x7F), "no key is down, so the keyboard pulls PA7 low; the other pins have pull-ups");
            Assert.That(_clock.PeekRegister(0x13), Is.EqualTo(expected), "a read writes nothing");
        }

        /// <summary>
        /// The chip lets go of the bus when its chip select goes away, too.
        /// </summary>
        [Test]
        public void Read_EndsWithTheChipSelect()
        {
            StartRead(0x13);
            Write(PortB, DataStrobeHigh);
            Assert.That(ReadPortA(), Is.EqualTo(0x7F), "no key is down, so the keyboard pulls PA7 low; the other pins have pull-ups");
        }

        /// <summary>
        /// One read cycle reads the register once: reading register C clears its flags.
        /// </summary>
        [Test]
        public void Read_IsOneReadOfTheRegister()
        {
            int before = _clock.ReadCount;
            StartRead(0x0C);
            Write(PortB, DataStrobeHigh | Select);
            ReadPortA();
            ReadPortA();
            Write(PortB, DataStrobeLow | Select);
            Assert.That(_clock.ReadCount, Is.EqualTo(before + 1));
        }
    }
}
