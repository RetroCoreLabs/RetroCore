//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests
{
    /// <summary>
    /// The registers and ports against General Instrument's data manual of February 1979 (page numbers are its own) and
    /// the data sheet that has the AY-3-8913.
    /// </summary>
    [TestFixture]
    public sealed class AY38910RegisterTests
    {
        private const int EnablePortA = 0x40;
        private const int EnablePortB = 0x80;

        /// <summary>
        /// Each register reads back (page 7) with the bits it has (page 8, Fig. 2), and no write reaches another one.
        /// </summary>
        [Test]
        public void Registers_ReadBackTheBitsTheyHave()
        {
            byte[] bits = [0xFF, 0x0F, 0xFF, 0x0F, 0xFF, 0x0F, 0x1F, 0xFF, 0x1F, 0x1F, 0x1F, 0xFF, 0xFF, 0x0F, 0xFF, 0xFF];
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, EnablePortA | EnablePortB);
            for (int register = 0; register < 16; register++)
            {
                if (register != 7) bench.Write(register, 0xFF);
            }

            bench.Write(7, 0xFF);
            for (int register = 0; register < 16; register++)
            {
                Assert.That(bench.Read(register), Is.EqualTo(bits[register]), $"register {register}");
                Assert.That(bench.Chip.PeekIndirectRegister(0, register), Is.EqualTo(bits[register]), $"peek {register}");
            }

            for (int register = 0; register < 14; register++)
            {
                bench.Write(register, 0x05);
                for (int other = 0; other < 14; other++)
                {
                    if (other != register) bench.Write(other, 0x0A);
                }

                Assert.That(bench.Read(register), Is.EqualTo(0x05), $"register {register}");
            }
        }

        /// <summary>
        /// "A latched address will remain valid until the receipt of a new address" (page 7).
        /// </summary>
        [Test]
        public void Latch_StaysForManyReadsAndWrites()
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Chip.Write(0, 2);
            bench.Chip.Write(1, 0x11);
            bench.Chip.Write(1, 0x22);
            Assert.That(bench.Chip.Read(1), Is.EqualTo(0x22));
            Assert.That(bench.Chip.Read(1), Is.EqualTo(0x22));
            Assert.That(bench.Chip.Read(2), Is.EqualTo(0x22), "the third address reads it too");
            Assert.That(bench.Chip.Peek(0), Is.EqualTo(2), "the latch");
        }

        /// <summary>
        /// The chip answers to the upper address bits 0000 only; with others its data lines float (page 7).
        /// </summary>
        [TestCase(0x10)]
        [TestCase(0x80)]
        [TestCase(0xF2)]
        public void Latch_AnotherUpperAddressIsAnotherChip(int address)
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(address & 15, 0x03);
            bench.Chip.Write(0, (byte)address);
            bench.Chip.Write(1, 0x0C);
            Assert.That(bench.Chip.Read(1), Is.EqualTo(0xFF), "nothing drives the bus");

            Assert.That(bench.Read(address & 15), Is.EqualTo(0x03), "the register was not written");
        }

        /// <summary>
        /// The reset pin makes all registers 0 (page 13).
        /// </summary>
        [Test]
        public void Reset_ClearsAllRegisters()
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, 0xFF);
            for (int register = 0; register < 16; register++) bench.Write(register, 0xFF);
            bench.Chip.Reset();
            for (int register = 0; register < 14; register++) Assert.That(bench.Read(register), Is.Zero, $"register {register}");

            bench.Write(7, EnablePortA | EnablePortB);
            Assert.That(bench.Read(14), Is.Zero);
            Assert.That(bench.Read(15), Is.Zero);
        }

        /// <summary>
        /// Two ports on the AY-3-8910, port A alone on the AY-3-8912, none on the AY-3-8913 (data sheet page 5-18).
        /// </summary>
        [TestCase(AY38910ChipType.AY38910, 2)]
        [TestCase(AY38910ChipType.AY38912, 1)]
        [TestCase(AY38910ChipType.AY38913, 0)]
        public void Ports_ThePackageHasThem(AY38910ChipType type, int ports)
        {
            AY38910Bench bench = new AY38910Bench(type: type);
            bench.Write(7, EnablePortA | EnablePortB);
            List<(byte Port, byte Value)> written = new List<(byte, byte)>();
            List<byte> asked = new List<byte>();
            bench.Chip.OnPortWrite = (port, value) => written.Add((port, value));
            bench.Chip.OnPortRead = port =>
            {
                asked.Add(port);
                return (byte)(0x30 + port);
            };

            bench.Write(14, 0x5A);
            bench.Write(15, 0xA5);
            bench.Write(7, 0);
            Assert.That(bench.Read(14), Is.EqualTo(ports > 0 ? 0x30 : 0xFF));
            Assert.That(bench.Read(15), Is.EqualTo(ports > 1 ? 0x31 : 0xFF));

            (byte, byte)[] allWritten = [(AY38910Constants.PortA, 0x5A), (AY38910Constants.PortB, 0xA5)];
            byte[] allAsked = [AY38910Constants.PortA, AY38910Constants.PortB];
            Assert.That(written, Is.EqualTo(allWritten[..ports]));
            Assert.That(asked, Is.EqualTo(allAsked[..ports]));
        }

        /// <summary>
        /// Register 7 turns each port for itself (page 21). Nothing comes out of an input.
        /// </summary>
        [Test]
        public void Ports_NothingComesOutOfAnInput()
        {
            AY38910Bench bench = new AY38910Bench();
            List<(byte Port, byte Value)> written = new List<(byte, byte)>();
            bench.Write(7, EnablePortB);
            bench.Chip.OnPortWrite = (port, value) => written.Add((port, value));
            bench.Write(14, 0x11);
            bench.Write(15, 0x22);

            Assert.That(written, Is.EqualTo(new[] { ((byte)1, (byte)0x22) }));
        }

        /// <summary>
        /// The byte in the register comes onto the pins when the port becomes an output, and only then.
        /// </summary>
        [Test]
        public void Ports_TurningOneIntoAnOutputPutsItsByteOnThePins()
        {
            AY38910Bench bench = new AY38910Bench();
            List<(byte Port, byte Value)> written = new List<(byte, byte)>();
            bench.Write(7, 0);
            bench.Write(14, 0x3C);
            bench.Chip.OnPortWrite = (port, value) => written.Add((port, value));
            bench.Write(7, EnablePortA);
            bench.Write(7, EnablePortA | AY38910Bench.AllOff);

            Assert.That(written, Is.EqualTo(new[] { ((byte)0, (byte)0x3C) }));
        }

        /// <summary>
        /// "Each pin is provided with an on-chip pull-up resistor, so that when in the input mode, all pins will read
        /// normally high" (page 14).
        /// </summary>
        [Test]
        public void Ports_AnInputWithNothingOnItReadsHigh()
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, 0);
            bench.Write(14, 0x00);
            bench.Write(15, 0x00);
            Assert.That(bench.Read(14), Is.EqualTo(0xFF));
            Assert.That(bench.Read(15), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// "Using registers R16 and R17 for the transfer of I/O data has no effect at all on sound generation" (page 28).
        /// </summary>
        [Test]
        public void Ports_DoNotChangeTheSound()
        {
            AY38910Bench with = new AY38910Bench();
            AY38910Bench without = new AY38910Bench();
            SetUp(with);
            SetUp(without);
            for (int i = 0; i < 2000; i++)
            {
                with.Write(14, i & 0xFF);
                with.Write(15, i & 0xFF);
                with.Read(14);
                with.Chip.Tick();
                without.Chip.Tick();
            }

            Assert.That(with.Pushed, Is.EqualTo(without.Pushed));
            Assert.That(with.Pushed, Has.Some.EqualTo(1f));

            static void SetUp(AY38910Bench bench)
            {
                bench.Write(7, 0xFE);
                bench.Write(8, 15);
                bench.Tone(0, 3);
            }
        }
    }
}
