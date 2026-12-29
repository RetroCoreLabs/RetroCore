//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.M68000.Tests
{
    /// <summary>
    /// Looking at the serial port in the debugger's memory window takes no typed character away.
    /// </summary>
    [TestFixture]
    public class Generic68000SerialPeekTests
    {
        /// <summary>
        /// The receive register shows the character at the head to a look, and gives it to the program.
        /// </summary>
        [Test]
        public void ALookAtTheReceiveRegister_LeavesTheCharacter()
        {
            Generic68000Serial serial = new Generic68000Serial();
            serial.PushKey((byte)'A');
            IMemoryDevice port = serial;

            Assert.That(port.PeekByte(0x23), Is.EqualTo((byte)'A'));
            Assert.That(port.PeekByte(0x22), Is.EqualTo(0xFF), "the character is still ready");
            Assert.That(port.ReadByte(0x23), Is.EqualTo((byte)'A'));
            Assert.That(port.PeekByte(0x22), Is.Zero, "the program's read took it");
            Assert.That(port.PeekByte(0x23), Is.Zero);
        }

        /// <summary>
        /// The same through the machine, with the windows of the debugger: the memory and watch windows
        /// read through <see cref="CpuBase.ReadByteForDebugger"/>, the disassembly window decodes the
        /// registers as if they were code.
        /// </summary>
        /// <param name="disassembly">
        /// True for the disassembly window.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void TheDebuggersWindowsOnTheSerialPort_LeaveTheCharacter(bool disassembly)
        {
            Machine68000 machine = new Machine68000();
            machine.Serial.PushKey((byte)'A');

            if (disassembly) DisassemblyWindow.Build(machine.Cpu, 0x20, 2, 4, 0);
            else machine.Cpu.ReadByteForDebugger(0x23);

            Assert.That(machine.Bus.ReadMemory(0x23), Is.EqualTo((byte)'A'));
        }
    }
}
