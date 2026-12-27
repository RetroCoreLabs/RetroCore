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
    /// Rates and waits in emulated time. The expected numbers come from the manuals' clock values, not
    /// from the machine's constants.
    /// </summary>
    [TestFixture]
    public class Amiga500TimingTests
    {
        // PAL processor clock (A500/A2000 Technical Reference Manual, section 3.1).
        private const long ClocksPerSecond = 7_093_790;

        [Test]
        public void TicksAndProcessorClocks_AreTheSame()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x2039, 0x0000, 0x1000, 0x1039, 0x00BF, 0xE001, 0x60F2));
            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;
            TestRom.RunClocks(machine, ClocksPerSecond);
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(machine.Cpu.TotalCycles - clocks));
        }

        [Test]
        public void VerticalBlank_Comes49Point9TimesASecond()
        {
            // 7,093,790 / 2 / 227 / 313 = 49.92 for long pictures (Hardware Reference Manual, chapter 2).
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            int blanks = 0;
            machine.Agnus.OnVerticalSync += () => blanks++;
            TestRom.RunClocks(machine, ClocksPerSecond * 10);
            Assert.That(blanks, Is.EqualTo(499));
        }

        [Test]
        public void CiaTimer_CountsTheEClock()
        {
            // 709,379 E clocks a second; a timer loaded with 7092 runs out every 7093 of them.
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            machine.Bus.WriteMemory(0xBFE401, 7092 & 0xFF);
            machine.Bus.WriteMemory(0xBFE501, 7092 >> 8);
            machine.Bus.WriteMemory(0xBFED01, 0x81);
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
        public void CiaReads_FallInStepWithTheEClock()
        {
            // MOVE.B (A0),D0 is a 4 clock fetch and a CIA read. A read ends at step 2 of the E clock, so
            // the next one, 4 clocks later, waits for the next step 2: 20 clocks for each instruction.
            int[] program = new int[103];
            program[0] = 0x41F9;
            program[1] = 0x00BF;
            program[2] = 0xE001;
            for (int i = 3; i < program.Length; i++) program[i] = 0x1010;
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(program));
            machine.Run(3);
            long before = machine.Cpu.TotalCycles;
            machine.Run(50);
            Assert.That(machine.Cpu.TotalCycles - before, Is.EqualTo(50 * 20));
        }

        [Test]
        public void EventCounters_CountPicturesAndLines()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            // A write of the low byte starts each counter from zero.
            machine.Bus.WriteMemory(0xBFEA01, 0);
            machine.Bus.WriteMemory(0xBFE901, 0);
            machine.Bus.WriteMemory(0xBFE801, 0);
            machine.Bus.WriteMemory(0xBFDA00, 0);
            machine.Bus.WriteMemory(0xBFD900, 0);
            machine.Bus.WriteMemory(0xBFD800, 0);
            TestRom.RunClocks(machine, ClocksPerSecond);
            // 49.92 long pictures, and the first ends one whole picture after the reset.
            Assert.That(Counter(machine, 0xBFE801), Is.EqualTo(49));
            // One line is 227 colour clocks of two processor clocks.
            Assert.That(Counter(machine, 0xBFD800), Is.EqualTo(ClocksPerSecond / 454).Within(1));
        }

        [Test]
        public void VerticalBlankInterrupt_ReachesTheProcessor_EachPicture()
        {
            // Copies the handler's address to vector 27 (level 3), turns the interrupt on, waits in STOP.
            // The handler counts in D7 and clears the request.
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(
                0x13FC, 0x0003, 0x00BF, 0xE201,
                0x13FC, 0x0002, 0x00BF, 0xE001,
                0x21FC, 0x00F8, 0x0130, 0x006C,
                0x33FC, 0xC020, 0x00DF, 0xF09A,
                0x7E00,
                0x4E72, 0x2000,
                0x60FA,
                0x4E71, 0x4E71, 0x4E71, 0x4E71,
                0x5287,
                0x33FC, 0x0020, 0x00DF, 0xF09C,
                0x4E73));
            TestRom.RunClocks(machine, ClocksPerSecond);
            Assert.That(machine.Processor.State.D7, Is.EqualTo(50u).Within(1u));
        }

        [Test]
        public void ChipMemory_CostsMoreWhenTheDisplayTakesTheSlots()
        {
            long free = ClocksForChipMemoryLoop(0);
            long busy = ClocksForChipMemoryLoop(0xC200);
            // Four high resolution planes leave the processor nothing inside the fetch: 160 of 227
            // slots on 256 of 313 lines (Hardware Reference Manual, chapter 6).
            Assert.That(busy, Is.GreaterThan(free * 3 / 2));
        }

        private static long ClocksForChipMemoryLoop(int displayControl)
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            for (uint i = 0; i < 0x1000; i += 2) machine.Bus.WriteMemory16(0x1000 + i, 0x4E71);
            machine.Bus.WriteMemory16(0x2000, 0x6000);
            machine.Bus.WriteMemory16(0x2002, 0xEFFE);
            machine.Bus.WriteMemory16(0xDFF08E, 0x2C81);
            machine.Bus.WriteMemory16(0xDFF090, 0x2CC1);
            machine.Bus.WriteMemory16(0xDFF092, 0x003C);
            machine.Bus.WriteMemory16(0xDFF094, 0x00D4);
            machine.Bus.WriteMemory16(0xDFF100, (ushort)displayControl);
            machine.Bus.WriteMemory16(0xDFF096, 0x8300);
            machine.Processor.State.PC = 0x1000;
            long before = machine.Cpu.TotalCycles;
            machine.Run(200_000);
            return machine.Cpu.TotalCycles - before;
        }

        private static int Counter(Amiga500Machine machine, uint low)
        {
            // Reading the high byte holds the value until the low byte is read.
            int high = machine.Bus.ReadMemory(low + 0x200);
            int middle = machine.Bus.ReadMemory(low + 0x100);
            return (high << 16) | (middle << 8) | machine.Bus.ReadMemory(low);
        }
    }
}
