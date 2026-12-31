//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.NorskData.OBCON;

namespace RetroCore.Chips.NorskData.Tests
{
    /// <summary>
    /// The registers of the octobus controller as the chip tools show them.
    /// </summary>
    [TestFixture]
    public sealed class ObconRegisterLookTests
    {
        /// <summary>
        /// A look at the received frame shows it and leaves it in the FIFO.
        /// </summary>
        [Test]
        public void LookAtTheReceivedFrame_LeavesItInTheFifo()
        {
            NDOBCON obcon = new NDOBCON();
            obcon.QueueReceiveFrame(0x8142);

            for (int look = 0; look < 2; look++)
            {
                Assert.That(obcon.PeekIndirectRegister16(0, (int)NdObconRegister.ReceiveData), Is.EqualTo(0x8142));
                Assert.That(obcon.PeekIndirectRegister16(0, (int)NdObconRegister.ReceiveCount), Is.EqualTo(1));
                Assert.That(obcon.PeekIndirectRegister16(0, (int)NdObconRegister.ReceiverStatus) & (int)NdObconReceiverStatusBits.InputReady,
                    Is.Not.Zero);
            }

            IMemoryDevice port = obcon.CreateReceivePort(0x1000);
            Assert.That(port.PeekByte(0x1000), Is.EqualTo(0x81));
            Assert.That(obcon.ReceiveCount, Is.EqualTo(1));
            Assert.That(port.ReadByte(0x1000), Is.EqualTo(0x81), "the program still gets the frame");
            Assert.That(port.ReadByte(0x1001), Is.EqualTo(0x42));
            Assert.That(obcon.ReceiveCount, Is.Zero);
        }

        /// <summary>
        /// The transmit register shows the last frame that was sent.
        /// </summary>
        [Test]
        public void TransmitRegister_ShowsTheLastFrameSent()
        {
            NDOBCON obcon = new NDOBCON();
            Assert.That(obcon.PeekIndirectRegister16(0, (int)NdObconRegister.TransmitData), Is.Zero);

            IMemoryDevice port = obcon.CreateTransmitPort(0x2000);
            port.WriteByte(0x2000, 0x12);
            port.WriteByte(0x2001, 0x34);

            Assert.That(obcon.PeekIndirectRegister16(0, (int)NdObconRegister.TransmitData), Is.EqualTo(0x1234));
        }
    }
}
