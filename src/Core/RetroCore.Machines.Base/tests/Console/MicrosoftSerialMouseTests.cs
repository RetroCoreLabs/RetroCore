//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// The Microsoft serial mouse against the protocol in the Linux mouse(4) manual page
    /// (man-pages 6.19, 2025-05-17, "Microsoft protocol").
    /// </summary>
    /// <remarks>
    /// The page's packet table:
    /// <code>
    /// byte   d6   d5    d4    d3    d2    d1    d0
    ///    1   1    lb    rb    dy7   dy6   dx7   dx6
    ///    2   0    dx5   dx4   dx3   dx2   dx1   dx0
    ///    3   0    dy5   dy4   dy3   dy2   dy1   dy0
    /// </code>
    /// dx positive means right, dy positive means down, both two's complement; RTS dropped and
    /// raised makes the mouse send 0x4D ('M').
    /// </remarks>
    [TestFixture]
    public class MicrosoftSerialMouseTests
    {
        /// <summary>
        /// Raising RTS starts the mouse; once the line says the 14 ms have passed it sends 'M',
        /// and nothing before that.
        /// </summary>
        [Test]
        public void RtsRising_SendsM_WhenTheLineSaysTheDelayHasPassed()
        {
            MicrosoftSerialMouse mouse = new MicrosoftSerialMouse();
            mouse.SetRts(true);
            Assert.That(mouse.IdentifyPending, Is.True);
            Assert.That(mouse.TryTakeByte(out _), Is.False, "nothing before the 14 ms");

            mouse.Identify();
            Assert.That(Take(mouse), Is.EqualTo(new byte[] { 0x4D }));
        }

        /// <summary>
        /// Right 5, up 3, left button held: dx = 0x05, dy = 0xFD. Byte 1 = 0x40 | lb (0x20) |
        /// dy7..6 (11, bits 3..2 = 0x0C) | dx7..6 (00) = 0x6C; byte 2 = dx5..0 = 0x05; byte 3 =
        /// dy5..0 = 0x3D.
        /// </summary>
        [Test]
        public void Packet_FollowsTheTable_RightFiveUpThree_LeftButton()
        {
            MicrosoftSerialMouse mouse = Started();
            mouse.Move(5, -3, left: true, right: false);

            Assert.That(Take(mouse), Is.EqualTo(new byte[] { 0x6C, 0x05, 0x3D }));
        }

        /// <summary>
        /// Left 100, down 70, right button: dx = 0x9C, dy = 0x46. Byte 1 = 0x40 | rb (0x10) |
        /// dy7..6 (01, 0x04) | dx7..6 (10, 0x02) = 0x56; byte 2 = 0x1C; byte 3 = 0x06.
        /// </summary>
        [Test]
        public void Packet_CarriesTheTopTwoBitsInTheFirstByte()
        {
            MicrosoftSerialMouse mouse = Started();
            mouse.Move(-100, 70, left: false, right: true);

            Assert.That(Take(mouse), Is.EqualTo(new byte[] { 0x56, 0x1C, 0x06 }));
        }

        /// <summary>
        /// Only the first byte of a packet has bit 6 set, the sync bit a driver looks for; every
        /// byte fits in 7 data bits.
        /// </summary>
        [Test]
        public void Packet_SyncBitOnlyInTheFirstByte_SevenBitBytes()
        {
            MicrosoftSerialMouse mouse = Started();
            mouse.Move(-1, -1, left: true, right: true);
            byte[] packet = Take(mouse);

            Assert.That(packet.Length, Is.EqualTo(3));
            Assert.That(packet[0] & 0x40, Is.EqualTo(0x40));
            Assert.That(packet[1] & 0x40, Is.Zero);
            Assert.That(packet[2] & 0x40, Is.Zero);
            for (int i = 0; i < 3; i++)
            {
                Assert.That(packet[i] & 0x80, Is.Zero, "7 data bits");
            }
        }

        /// <summary>
        /// A button press with no movement is a packet; with nothing changed the mouse sends
        /// nothing.
        /// </summary>
        [Test]
        public void ButtonAlone_IsAPacket_NoChange_IsNone()
        {
            MicrosoftSerialMouse mouse = Started();
            mouse.Move(0, 0, left: true, right: false);
            Assert.That(Take(mouse), Is.EqualTo(new byte[] { 0x60, 0x00, 0x00 }));

            mouse.Move(0, 0, left: true, right: false);
            Assert.That(mouse.TryTakeByte(out _), Is.False, "same buttons, no movement: no packet");

            mouse.Move(0, 0, left: false, right: false);
            Assert.That(Take(mouse), Is.EqualTo(new byte[] { 0x40, 0x00, 0x00 }), "the release is a packet too");
        }

        /// <summary>
        /// One packet carries at most 127 right; 300 to the right goes out as 127, 127 and 46.
        /// </summary>
        [Test]
        public void LargeMovement_GoesOutOverSeveralPackets()
        {
            MicrosoftSerialMouse mouse = Started();
            mouse.Move(300, 0, left: false, right: false);

            byte[] all = Take(mouse);
            Assert.That(all, Is.EqualTo(new byte[] { 0x41, 0x3F, 0x00, 0x41, 0x3F, 0x00, 0x40, 0x2E, 0x00 }));
        }

        /// <summary>
        /// With RTS low the mouse has no power: it sends nothing and movement is lost.
        /// </summary>
        [Test]
        public void RtsLow_NoPower_NothingSent()
        {
            MicrosoftSerialMouse mouse = new MicrosoftSerialMouse();
            mouse.Move(10, 10, left: false, right: false);
            Assert.That(mouse.TryTakeByte(out _), Is.False);

            mouse = Started();
            mouse.Move(10, 10, left: false, right: false);
            mouse.SetRts(false);
            Assert.That(mouse.TryTakeByte(out _), Is.False, "dropping RTS loses what was not sent");
        }

        // A mouse that has been started and has sent its 'M'.
        private static MicrosoftSerialMouse Started()
        {
            MicrosoftSerialMouse mouse = new MicrosoftSerialMouse();
            mouse.SetRts(true);
            mouse.Identify();
            Assert.That(mouse.TryTakeByte(out byte m), Is.True);
            Assert.That(m, Is.EqualTo(0x4D));
            return mouse;
        }

        // Every byte the mouse has to send now.
        private static byte[] Take(MicrosoftSerialMouse mouse)
        {
            List<byte> bytes = new List<byte>();
            while (mouse.TryTakeByte(out byte b))
            {
                bytes.Add(b);
            }
            return bytes.ToArray();
        }
    }
}
