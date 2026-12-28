//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The address decoding of the 1541: the 74LS42 that selects RAM and VIAs does not see A13 and A14, and
    /// the ROMs are selected with A15 and A13 (1541 service manual 314002-01, "Microprocessor Control of RAM
    /// and ROM").
    /// </summary>
    [TestFixture]
    public sealed class Lle1541MemoryMapTests
    {
        private const uint Program = 0x0300;
        private const uint Result = 0x0010;

        /// <summary>RAM and both VIAs are the same at every $2000 below $8000.</summary>
        /// <param name="repeat">Distance from the first.</param>
        [TestCase(0x2000u)]
        [TestCase(0x4000u)]
        [TestCase(0x6000u)]
        public void RamAndVias_RepeatBelow8000(uint repeat)
        {
            Lle1541Drive drive = new Lle1541Drive(new byte[0x4000]);
            drive.Poke(0x0456 + repeat, 0x5A);
            Assert.That(drive.Peek(0x0456), Is.EqualTo((byte)0x5A), "RAM");

            drive.Poke(0x1803 + repeat, 0x11);
            drive.Poke(0x1C03 + repeat, 0x22);
            Assert.That(drive.Peek(0x1803), Is.EqualTo((byte)0x11), "VIA1");
            Assert.That(drive.Peek(0x1C03), Is.EqualTo((byte)0x22), "VIA2");
        }

        /// <summary>The ROM shows at $8000 too, and cannot be written there.</summary>
        [Test]
        public void Rom_RepeatsAt8000()
        {
            byte[] rom = new byte[0x4000];
            rom[0x1234] = 0x77;
            Lle1541Drive drive = new Lle1541Drive(rom);
            drive.Poke(0x9234, 0x00);

            Assert.That(drive.Peek(0x9234), Is.EqualTo((byte)0x77));
            Assert.That(drive.Peek(0xD234), Is.EqualTo((byte)0x77));
        }

        /// <summary>
        /// Where no chip answers, LDA absolute reads the last byte of its own instruction, the high byte of
        /// the address (openbus2 program of the C64 test collection, right on a real 1541).
        /// </summary>
        /// <param name="address">An empty address.</param>
        [TestCase(0x0800)]
        [TestCase(0x17FF)]
        [TestCase(0x2823)]
        [TestCase(0x7723)]
        public void NoChip_ReadsTheLastByteOnTheBus(int address)
        {
            Lle1541Drive drive = Running(0xAD, (byte)address, (byte)(address >> 8), 0x85, (byte)Result);
            drive.Step();
            drive.Step();

            Assert.That(drive.Peek(Result), Is.EqualTo((byte)(address >> 8)));
        }

        /// <summary>
        /// A register is read in the clock in which the instruction reads it: LDA ($20),Y
        /// reads $1804 five clocks after STA $1805 and finds N-4, because the counter shows N for one clock after the write.
        /// </summary>
        [Test]
        public void Timer_IsReadInTheLastClockOfTheInstruction()
        {
            Lle1541Drive drive = Running(0xA9, 0x20, 0x8D, 0x04, 0x18, 0xA9, 0x00, 0x8D, 0x05, 0x18, 0xB1, 0x20, 0x85, (byte)Result);
            drive.Poke(0x20, 0x04);
            drive.Poke(0x21, 0x18);
            drive.Cpu.Registers.State.Y = 0;
            for (int i = 0; i < 6; i++) drive.Step();

            Assert.That(drive.Peek(Result), Is.EqualTo((byte)(0x20 - 4)));
        }

        // A drive about to run this program from RAM, with the interrupts off.
        private static Lle1541Drive Running(params byte[] program)
        {
            Lle1541Drive drive = new Lle1541Drive(new byte[0x4000]);
            drive.Step();   // the reset
            for (int i = 0; i < program.Length; i++) drive.Poke(Program + (uint)i, program[i]);
            drive.Cpu.Registers.State.PC = (ushort)Program;
            return drive;
        }
    }
}
