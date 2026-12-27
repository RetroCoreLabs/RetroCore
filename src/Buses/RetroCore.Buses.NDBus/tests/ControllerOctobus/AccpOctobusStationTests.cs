//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// The real ACCP on the octobus fabric, answering with its own firmware.
    /// </summary>
    /// <remarks>
    /// Every ACCP fact so far has been inferred against our C# model of the command layer, and
    /// inference there has already produced claims that had to be retracted. These tests are
    /// about the other option: hand a frame to the actual card and see what it does.
    /// </remarks>
    [TestFixture]
    public sealed class AccpOctobusStationTests
    {
        private const ushort C = 0x8000;   // control bit
        private const ushort K = 0x0040;   // kick bit

        private static ushort Frame(ushort flags, byte station, byte info)
        {
            return (ushort)(flags | ((station & 0x3F) << 8) | info);
        }

        private static AccpOctobusStation NewCard(byte stationNumber = 0x10)
        {
            OctobusND5000Station cpuStation = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(cpuStation, accpStationNumber: stationNumber);
            return new AccpOctobusStation(accp.Machine, stationNumber);
        }

        [Test]
        public void CardAdoptsTheStationNumberItIsGiven()
        {
            // The card rejects frames addressed to somebody else, so its own idea of its
            // station number has to match the one the fabric routes to.
            AccpOctobusStation card = NewCard(0x12);

            Assert.That(card.StationNumber, Is.EqualTo((byte)0x12));
            Assert.That(card.Machine.Obcon.StationNumber, Is.EqualTo((byte)0x12),
                "the firmware would reject frames the fabric considers correctly addressed");
        }

        [Test]
        public void IncomingFrameReachesTheCardsReceiveFifo()
        {
            AccpOctobusStation card = NewCard();

            ushort[]? immediate = card.HandleFrame(Frame(C | K, 0x10, 1), 1);

            Assert.Multiple(() =>
            {
                Assert.That(immediate, Is.Null,
                    "a real card answers by transmitting later, not by returning a reply here");
                Assert.That(card.FramesIn, Is.EqualTo(1L), "the frame never reached the card");
                Assert.That(card.Machine.Obcon.ReceiveAvailable, Is.True,
                    "the card's receive FIFO should be holding the frame");
                Assert.That(card.FramesDropped, Is.EqualTo(0L));
            });
        }

        [Test]
        public void FifoOverrunIsCountedRatherThanSilent()
        {
            // A full FIFO looks exactly like a card ignoring commands, so it must be visible.
            // The card is never run here, so nothing drains it.
            AccpOctobusStation card = NewCard();

            for (int i = 0; i < 64; i++)
            {
                card.HandleFrame(Frame(C | K, 0x10, (byte)(i & 0x0F)), 1);
            }

            Assert.That(card.FramesDropped, Is.GreaterThan(0L),
                "a receive FIFO is finite; overrun must be counted, not swallowed");
            Assert.That(card.FramesIn, Is.LessThanOrEqualTo(64L - card.FramesDropped + 1));
        }

        [Test]
        public void RunningTheCardExecutesItsFirmware()
        {
            // Frames only get processed if something advances the CPU. This pins that
            // contract: the station is inert until Run is called.
            AccpOctobusStation card = NewCard();

            long ran = card.Run(1024 * 1024);

            Assert.That(ran, Is.GreaterThan(0L), "the card did not execute any instructions");
        }

        [Test]
        public void AttachingTheCardIsOptIn_AndTheEmulatedStationSurvivesIt()
        {
            // Ronny's decision, 2026-08-04: the emulated command layer stays the default and
            // the real card is added beside it. If attaching the card unregistered or replaced
            // the emulated station, everything relying on the emulated ALIVE/CMSYSPAR replies
            // would change behaviour silently - which is exactly what was NOT chosen.
            NDBusOctobus octobus = new NDBusOctobus(0);

            Assert.That(octobus.AccpStation, Is.Null, "a fresh card must not have a real ACCP on it");
            Assert.That(octobus.AccpInstructionsPerClock, Is.EqualTo(0),
                "a card with no ACCP must not be spending host cycles on one");

            OctobusND5000Station cpuStation = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(cpuStation, accpStationNumber: 0x10);
            AccpOctobusStation card = octobus.AttachAccpCard(accp.Machine, 0x10, 4096);

            Assert.Multiple(() =>
            {
                Assert.That(octobus.AccpStation, Is.SameAs(card));
                Assert.That(octobus.AccpInstructionsPerClock, Is.EqualTo(4096));

                // The two stations must both be reachable, at different numbers. Same-number
                // registration would evict one and the eviction would be invisible.
                Assert.That(octobus.Fabric.GetStation(0x10), Is.SameAs(card),
                    "the real card is not on the fabric - it would answer nothing");
                Assert.That(card.StationNumber, Is.Not.EqualTo(OctobusND5000Station.DefaultStationNumber),
                    "the real card must not sit on the emulated station's number");
            });
        }

        [Test]
        public void ClockAdvancesAnAttachedCard()
        {
            // The card only lives while something runs it. Proving Clock does that is the whole
            // point of the wiring - without it the card takes frames and answers none, which is
            // indistinguishable from a broken card.
            NDBusOctobus octobus = new NDBusOctobus(0);
            OctobusND5000Station cpuStation = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(cpuStation, accpStationNumber: 0x10);
            AccpOctobusStation card = octobus.AttachAccpCard(accp.Machine, 0x10, 64 * 1024);

            long before = card.InstructionsRun;
            for (int i = 0; i < 16; i++)
            {
                octobus.Clock();
            }
            long afterRunning = card.InstructionsRun;

            // NOT vacuous: with the budget at zero the very same Clock must leave it alone.
            octobus.AccpInstructionsPerClock = 0;
            for (int i = 0; i < 16; i++)
            {
                octobus.Clock();
            }
            long afterParked = card.InstructionsRun;

            Assert.Multiple(() =>
            {
                Assert.That(afterRunning, Is.GreaterThan(before), "Clock did not advance the card");
                Assert.That(afterParked, Is.EqualTo(afterRunning),
                    "a zero budget must park the card, not quietly keep running it");
            });
        }
    }
}
