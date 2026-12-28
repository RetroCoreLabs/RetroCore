//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// The IIci's chips move by the clocks of the 68030's instructions.
    /// </summary>
    [TestFixture]
    [Timeout(20000)]
    public sealed class MacIIciClockTests
    {
        /// <summary>
        /// A loop runs the clocks of its instructions on the scheduler, which counts the 25 MHz of the
        /// processor: a slow instruction moves the chips further than a quick one.
        /// </summary>
        /// <param name="instruction">The first instruction of the loop; BRA goes back to it.</param>
        /// <param name="clocks">
        /// The clocks of the instruction and of BRA (6, all of it head), from section 11.6 of the MC68030
        /// User's Manual.
        /// </param>
        [TestCase(0x4E71, 2 + 6)]     // NOP, page 11-49
        [TestCase(0xE991, 12 + 6)]    // ROXL.L #4,D1, page 11-45
        [TestCase(0xC2C2, 28 + 6)]    // MULU.W D2,D1, page 11-41
        public void The_scheduler_moves_by_the_clocks_of_the_instructions(int instruction, int clocks)
        {
            var machine = new MacIIciMachine();
            byte[] rom = new byte[512 * 1024];
            rom[4] = 0x40;            // the reset vector: PC = 40800100h, the ROM
            rom[5] = 0x80;
            rom[6] = 0x01;
            rom[0x100] = (byte)(instruction >> 8);
            rom[0x101] = (byte)instruction;
            rom[0x102] = 0x60;        // BRA to the instruction
            rom[0x103] = 0xFC;
            Assert.That(machine.LoadRom(rom), Is.True);
            machine.Reset();
            machine.Run(10);

            long before = machine.DeviceScheduler!.CurrentTick;
            machine.Run(2000);

            Assert.That(machine.DeviceScheduler.CpuClockSpeed, Is.EqualTo(25_000_000.0), "a tick is a clock of the processor");
            Assert.That(machine.DeviceScheduler.CurrentTick - before, Is.EqualTo(1000L * clocks));
            Assert.That(machine.Cpu68030.State.PC, Is.InRange(0x40800100u, 0x40800103u), "still in the loop");
        }
    }
}
