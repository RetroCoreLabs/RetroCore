//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus.Network;
using RetroCore.Chips.Amd;

using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// The network chip of the Ethernet II cards runs at its own 10 MHz.
    /// </summary>
    [TestFixture]
    public sealed class LanceClockTests
    {
        /// <summary>
        /// The cable carries 10 megabits per second: after a frame of 1514 bytes the next one comes
        /// 1.2304 ms later (8 bytes of preamble, the frame, 4 check bytes, 9.6 us of space; data sheet 17881B,
        /// "Interframe Spacing"). The card is called 507,500 times a second, so 624.4 calls later.
        /// </summary>
        [Test]
        public void TwoFramesInOneGo_ComeAsFarApartAsOnTheCable()
        {
            const int FrameBytes = 1514;
            Am7990Lance lance = new Am7990Lance(0, 8, "LANCE");
            LanceClock clock = new LanceClock(lance);
            // The receiver is off, so the chip counts each frame as it passes and drops it.
            lance.EnqueueReceivedPacket(new byte[FrameBytes], FrameBytes);
            lance.EnqueueReceivedPacket(new byte[FrameBytes], FrameBytes);

            clock.Clock();
            Assert.That(lance.RxDroppedRxOff, Is.EqualTo(1), "the cable is free: the first one comes at once");

            int calls = 0;
            while (lance.RxDroppedRxOff < 2 && calls < 100_000)
            {
                clock.Clock();
                calls++;
            }
            Assert.That(calls, Is.EqualTo(624).Within(1));
        }
    }
}
