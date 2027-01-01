//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Mouse Systems M2/M3 Mouse Technical Reference Manual, P/N 300771-001, 1985, pages 4 and 5
//   SunOS 4.1 manual page ms(4M): no movement byte is 80H to 87H
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The five-byte block of the Sun mouse, read by a program that knows only the protocol.
    /// </summary>
    [TestFixture]
    public class SunSerialMouseProtocolTests
    {
        private const uint ChannelBControl = 0;
        private const uint ChannelBData = 2;

        private Z8530SCC _scc = null!;
        private SunSerialMouse _mouse = null!;

        [SetUp]
        public void SetUp()
        {
            _scc = new Z8530SCC();
            _scc.SetAddressRange(0, 3);
            _mouse = new SunSerialMouse(_scc);
        }

        [TestCase(0)]
        [TestCase(127)]
        [TestCase(128)]
        [TestCase(-113)]
        [TestCase(-120)]
        [TestCase(-121)]
        [TestCase(-128)]
        [TestCase(-136)]
        [TestCase(-240)]
        [TestCase(-241)]
        [TestCase(1000)]
        [TestCase(-1000)]
        public void EveryMovement_ArrivesWhole(int movement)
        {
            _mouse.AccumulateDeltas(movement, -2 * movement);
            _mouse.UpdateButtons(true, false, false);
            (int right, int up) = ReadAll();
            Assert.That(right, Is.EqualTo(movement));
            Assert.That(up, Is.EqualTo(2 * movement), "the mouse counts up, the screen down");
        }

        [Test]
        public void NoMovementByte_LooksLikeAButtonByte()
        {
            for (int delta = -300; delta <= 300; delta++)
            {
                byte encoded = SunSerialMouse.EncodeDelta(delta);
                Assert.That(encoded is >= 0x80 and <= 0x87, Is.False, $"movement {delta}");
                Assert.That((sbyte)encoded, Is.EqualTo(Math.Clamp(delta, -120, 127)), $"movement {delta}");
            }
        }

        [Test]
        public void ABlock_IsFiveBytes_AndNothingFollowsWithoutAChange()
        {
            _mouse.AccumulateDeltas(3, 0);
            _mouse.Tick();
            Assert.That(CountWaiting(), Is.EqualTo(5));
            _mouse.Tick();
            _mouse.UpdateButtons(false, false, false);
            _mouse.Tick();
            Assert.That(CountWaiting(), Is.Zero);
        }

        [Test]
        public void TheSecondPair_IsWhatTheFirstDidNotSay()
        {
            _mouse.AccumulateDeltas(-125, -130);
            _mouse.Tick();
            byte[] expected = [0x87, 0x88, 0x7F, 0xFB, 0x03];
            for (int i = 0; i < expected.Length; i++) Assert.That(_scc.ReadByte(ChannelBData), Is.EqualTo(expected[i]), $"byte {i + 1}");
        }

        private (int Right, int Up) ReadAll()
        {
            int right = 0;
            int up = 0;
            for (int block = 0; _mouse.HasPendingState; block++)
            {
                Assert.That(block, Is.LessThan(20), "the movement does not end");
                _mouse.Tick();
                Assert.That(_scc.ReadByte(ChannelBData) & 0xF8, Is.EqualTo(0x80), "the sync bits");
                for (int i = 0; i < 2; i++)
                {
                    right += (sbyte)_scc.ReadByte(ChannelBData);
                    up += (sbyte)_scc.ReadByte(ChannelBData);
                }
            }

            return (right, up);
        }

        private int CountWaiting()
        {
            int count = 0;
            // Bit 0 of read register 0: a character is waiting.
            while ((_scc.ReadByte(ChannelBControl) & 1) != 0)
            {
                _scc.ReadByte(ChannelBData);
                count++;
            }

            return count;
        }
    }
}
