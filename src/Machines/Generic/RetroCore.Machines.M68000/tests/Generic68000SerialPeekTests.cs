//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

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
    }
}
