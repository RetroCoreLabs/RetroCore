//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The board of the Amiga 1200: what answers where, and at which rate. Where the Commodore documents give
    /// a fact the test names it; the rest is not in them.
    /// </summary>
    [TestFixture]
    public class Amiga1200BoardTests
    {
        // Crystal of 28.37516 MHz divided by 2.
        private const long ClocksPerSecond = 14_187_580;

        private const uint CiaADirection = 0xBFE201;
        private const uint CiaBPortB = 0xBFD100;
        private const uint CiaBDirection = 0xBFD300;

        private static Amiga1200Machine Machine() => new Amiga1200Machine(TestRom.With(0x60FE));

        private static Amiga1200Machine WithMemoryAtZero()
        {
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory(CiaADirection, 0x03);
            return machine;
        }

        [Test]
        public void AfterReset_TheRomLiesAtZero_UntilTheFirstWriteToCiaA()
        {
            Amiga1200Machine machine = Machine();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code));

            machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code), "a write to CIA-B changes nothing");

            // On an Amiga 500 this byte would keep the ROM there.
            machine.Bus.WriteMemory(0xBFE001, 0x03);
            machine.Bus.WriteMemory32(4, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(0x12345678u));

            machine.Bus.WriteMemory(CiaADirection, 0x03);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(0x12345678u), "port A does not bring the ROM back");

            machine.Reset();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code), "a reset does");
        }

        [Test]
        public void ChipMemory_Is2Megabytes_WithNoRepeat()
        {
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory32(0x000100, 0x11111111);
            machine.Bus.WriteMemory32(0x080100, 0x22222222);
            machine.Bus.WriteMemory32(0x100100, 0x44444444);
            machine.Bus.WriteMemory32(0x1FFFFC, 0x33333333);
            Assert.That(machine.Bus.ReadMemory32(0x000100), Is.EqualTo(0x11111111u));
            Assert.That(machine.Bus.ReadMemory32(0x080100), Is.EqualTo(0x22222222u));
            Assert.That(machine.Bus.ReadMemory32(0x1FFFFC), Is.EqualTo(0x33333333u));
        }

        [TestCase(0xF80004u)]
        [TestCase(0xE00004u)]
        [TestCase(0xA80004u)]
        [TestCase(0xB00004u)]
        public void TheRom_IsSeenInFourPlaces(uint address)
        {
            Assert.That(Machine().Bus.ReadMemory32(address), Is.EqualTo(TestRom.Code));
        }

        [Test]
        public void TheChipRegisters_AnswerOnlyFromDf0000()
        {
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory16(0xDFF180, 0x0123);
            machine.Bus.WriteMemory16(0xDFF09A, 0x8020);
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(0x0020));
            Assert.That(machine.Bus.ReadMemory16(0xC0001C), Is.Not.EqualTo(0x0020));
            machine.Bus.WriteMemory16(0xC0009A, 0x8010);
            machine.Bus.WriteMemory16(0xDEF09A, 0x8010);
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(0x0020));
        }

        [Test]
        public void TheCias_AnswerOnlyFromBf0000()
        {
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE301, 0xFF);
            machine.Bus.WriteMemory(0xBFE101, 0xA5);
            Assert.That(machine.Bus.ReadMemory(0xBFE101), Is.EqualTo(0xA5));
            Assert.That(machine.Bus.ReadMemory(0xBEE101), Is.Not.EqualTo(0xA5));
            machine.Bus.WriteMemory(0xA0E101, 0x5A);
            Assert.That(machine.Bus.ReadMemory(0xBFE101), Is.EqualTo(0xA5));
        }

        [Test]
        public void GayleTellsItsNumber_AndAliceAndLisaTellTheirs()
        {
            Amiga1200Machine machine = Machine();
            // One bit at a time in bit 7: $D1.
            int number = 0;
            machine.Bus.WriteMemory(0xDE1000, 0);
            for (int i = 0; i < 8; i++) number = (number << 1) | (machine.Bus.ReadMemory(0xDE1000) >> 7);
            Assert.That(number, Is.EqualTo(0xD1));
            Assert.That((machine.Bus.ReadMemory16(0xDFF004) >> 8) & 0x7F, Is.EqualTo(0x23), "Alice, PAL");
            Assert.That(machine.Bus.ReadMemory16(0xDFF07C) & 0xFF, Is.EqualTo(0xF8), "Lisa");
        }

        [TestCase(0xD80000)]
        [TestCase(0xD90000)]
        [TestCase(0xDC0000)]
        [TestCase(0xDD2000)]
        public void WhereGayleHasNothing_ItGivesZero(int address)
        {
            // MOVE.W (address).L,D0 in chip memory. The clock place at $DC0000 is empty on this model.
            Amiga1200Machine machine = WithMemoryAtZero();
            int[] program = { 0x3039, address >> 16, address & 0xFFFF, 0x4E75 };
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory16(0x1000 + (uint)(i * 2), (ushort)program[i]);
            machine.Processor.State.PC = 0x1000;
            machine.Processor.State.D0 = 0xFFFFFFFF;
            machine.Run(1);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(0xFFFF0000u));
        }

        [Test]
        public void TheInsideDrive_GivesTheIdentityOfA35InchDrive()
        {
            // Turn the motor on and off, then select once for each bit. A low ready line on all 32 is the 3.5 inch
            // drive (Amiga Hardware Reference Manual, appendix E, "Identification Mode").
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory(CiaBDirection, 0xFF);
            machine.Bus.WriteMemory(CiaBPortB, 0x7F);
            machine.Bus.WriteMemory(CiaBPortB, 0x77);
            machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            machine.Bus.WriteMemory(CiaBPortB, 0xF7);
            machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            TestRom.RunClocks(machine, 1000);
            for (int i = 0; i < 32; i++)
            {
                machine.Bus.WriteMemory(CiaBPortB, 0xF7);
                Assert.That(machine.Bus.ReadMemory(0xBFE001) & 0x20, Is.Zero, "bit " + i);
                machine.Bus.WriteMemory(CiaBPortB, 0xFF);
            }
        }

        [Test]
        public void VerticalBlank_Comes49Point9TimesASecond()
        {
            // 28,375,160 / 8 / 227 / 313 (Hardware Reference Manual, chapter 2).
            Amiga1200Machine machine = Machine();
            int blanks = 0;
            machine.Agnus.OnVerticalSync += () => blanks++;
            TestRom.RunClocks(machine, ClocksPerSecond * 10);
            Assert.That(blanks, Is.EqualTo(499));
        }

        [Test]
        public void TicksAndProcessorClocks_AreTheSame()
        {
            Amiga1200Machine machine = new Amiga1200Machine(TestRom.With(0x2039, 0x0000, 0x1000, 0x1039, 0x00BF, 0xE001, 0x60F2));
            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;
            TestRom.RunClocks(machine, ClocksPerSecond);
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(machine.Cpu.TotalCycles - clocks));
        }

        [Test]
        public void CiaTimer_CountsTheEClockOfThe68000()
        {
            // 709,379 a second, as on the Amiga 500; a timer loaded with 7092 runs out every 7093 of them.
            Amiga1200Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE401, 7092 & 0xFF);
            machine.Bus.WriteMemory(0xBFE501, 7092 >> 8);
            machine.Bus.WriteMemory(0xBFEE01, 0x11);
            int ends = 0;
            for (int i = 0; i < 1000; i++)
            {
                TestRom.RunClocks(machine, ClocksPerSecond / 1000);
                if ((machine.Bus.ReadMemory(0xBFED01) & 1) != 0) ends++;
            }
            Assert.That(ends, Is.EqualTo(100).Within(1));
        }

        [Test]
        public void LongsFromChipMemory_FollowEachOtherEvery8Clocks()
        {
            // MOVEM.L (A0),D0-D7/A1-A6 reads 14 longs; with nothing on the screen each takes two colour clocks.
            Amiga1200Machine machine = WithMemoryAtZero();
            machine.Bus.WriteMemory16(0x1000, 0x4CD0);
            machine.Bus.WriteMemory16(0x1002, 0x7EFF);
            machine.Bus.WriteMemory16(0x1004, 0x4CD0);
            machine.Bus.WriteMemory16(0x1006, 0x0001);
            long all = ClocksAt(machine, 0x1000);
            long one = ClocksAt(machine, 0x1004);
            Assert.That(all - one, Is.EqualTo(13 * 8).Within(8));
        }

        private static long ClocksAt(Amiga1200Machine machine, uint address)
        {
            machine.Processor.State.PC = address;
            machine.Processor.State.A0 = 0x2000;
            long before = machine.Cpu.TotalCycles;
            machine.Run(1);
            return machine.Cpu.TotalCycles - before;
        }
    }
}
