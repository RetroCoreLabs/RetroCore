//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's A20 gate: the OR of the 8042 output-port bit 1 and port 92h bit 1 drives the
    /// CPU's A20 line, so with both low an instruction that addresses 100010 reaches 000010.
    /// </summary>
    /// <remarks>
    /// The 8042 opens the gate at power-on (output port CF); the command D1 followed by a data
    /// byte writes its output port (IBM PC AT Technical Reference, keyboard controller
    /// commands). Every test runs one real instruction, <c>MOV AL, ES:[0020]</c> with ES = FFFF
    /// (address 100010), on the 286 machine, with 0x11 at 000010 and 0x22 at 100010.
    /// </remarks>
    [TestFixture]
    public class PcAtA20LineTests
    {
        private const uint Low = 0x000010u;
        private const uint High = 0x100010u;
        private const uint CodeAt = 0x00002000u;

        /// <summary>
        /// After power-on the gate is open: the read reaches 100010.
        /// </summary>
        [Test]
        public void AfterReset_TheGateIsOpen_TheReadReachesAbove1MB()
        {
            PcAt286Machine machine = MachineWithCode();

            Assert.That(machine.A20Enabled, Is.True);
            Assert.That(RunTheRead(machine), Is.EqualTo((byte)0x22));
        }

        /// <summary>
        /// The 8042 closes the gate (output port 01: bit 1 low): the read reaches 000010.
        /// </summary>
        [Test]
        public void The8042ClosesTheGate_TheReadWrapsBelow1MB()
        {
            PcAt286Machine machine = MachineWithCode();
            Close8042Gate(machine);

            Assert.That(machine.A20Enabled, Is.False);
            Assert.That(RunTheRead(machine), Is.EqualTo((byte)0x11));
        }

        /// <summary>
        /// With the 8042 gate closed, port 92h bit 1 opens it again, and clearing that bit closes it.
        /// </summary>
        [Test]
        public void Port92OpensAndClosesTheGate()
        {
            PcAt286Machine machine = MachineWithCode();
            Close8042Gate(machine);

            machine.Bus.WriteIO(0x92, 0x02);
            Assert.That(RunTheRead(machine), Is.EqualTo((byte)0x22), "port 92h bit 1 opens the gate");

            machine.Bus.WriteIO(0x92, 0x00);
            Assert.That(RunTheRead(machine), Is.EqualTo((byte)0x11), "both sources low: the gate is closed");
        }

        private static PcAt286Machine MachineWithCode()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.Bus.WriteMemory(Low, 0x11);
            machine.Bus.WriteMemory(High, 0x22);
            // MOV AL, ES:[0020]
            machine.Bus.WriteMemory(CodeAt, 0x26);
            machine.Bus.WriteMemory(CodeAt + 1, 0xA0);
            machine.Bus.WriteMemory(CodeAt + 2, 0x20);
            machine.Bus.WriteMemory(CodeAt + 3, 0x00);
            return machine;
        }

        // Run the read once from 0000:2000 and give back AL.
        private static byte RunTheRead(PcAt286Machine machine)
        {
            machine.Cpu80x86.Registers.State.ES = 0xFFFF;
            machine.Cpu80x86.Registers.State.CS = 0x0000;
            machine.Cpu80x86.Registers.State.EIP = CodeAt;
            machine.Cpu80x86.Registers.State.EAX = 0;
            machine.Cpu80x86.ExecuteOne();
            return (byte)machine.Cpu80x86.Registers.State.EAX;
        }

        private static void Close8042Gate(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x64, 0xD1);
            machine.Bus.WriteIO(0x60, 0x01);
        }
    }
}
