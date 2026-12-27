//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Sends a real ACCP command library message over the octobus to the REAL card, and
    /// reports what the firmware does with it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// The wiring that puts the real ND-324716 card on the fabric compiles and its unit tests
    /// pass, but "the card is registered and being advanced" is a much weaker claim than "the
    /// firmware answered a command". This fixture is the difference between the two.
    /// <para><b>It REPORTS, it does not pin the answer</b></para>
    /// What the card replies to an ALIVE before its microprogram runs is not independently
    /// known, so nothing here asserts a reply value. Asserting an expected reply before
    /// measuring one is what produced three wrong answers about the CSA message. What IS
    /// asserted is only what is known without the firmware's cooperation: that the frames
    /// reached the card, that the card ran, and that nothing was dropped.
    /// </remarks>
    [TestFixture]
    [Category("Slow")]
    public sealed class AccpAliveOverFabricTests
    {
        /// <summary>
        /// The ACCP command library's OMD.
        /// </summary>
        private const int AccpCommandOmd = 3;

        /// <summary>
        /// ALIVE (037B) - the alive check, and the milestone command for bring-up.
        /// </summary>
        private const byte CommandAlive = 0x1F;

        /// <summary>
        /// The real card's station number in this fixture.
        /// </summary>
        private const byte AccpStation = 0x10;

        /// <summary>
        /// A station that only sends ACCP commands and records whatever comes back.
        /// </summary>
        /// <remarks>
        /// Deliberately does no decoding. The point is to see the raw frames the firmware
        /// transmits, not to run them through the same model whose correctness is the open
        /// question - that would only prove the model agrees with itself.
        /// </remarks>
        private sealed class ProbeStation : OctobusStationBase
        {
            private readonly List<ushort> _received = new List<ushort>();

            public ProbeStation(byte stationNumber)
                : base(stationNumber, OctobusStationType.ND120_CPU)
            {
            }

            /// <summary>
            /// Raw frames this probe received, in arrival order.
            /// </summary>
            public IReadOnlyList<ushort> Received => _received;

            /// <summary>
            /// Send an ACCP command library message to a station.
            /// </summary>
            /// <param name="destStation">
            /// The card to command.
            /// </param>
            /// <param name="payload">
            /// Command byte followed by its arguments.
            /// </param>
            public void SendAccpCommand(byte destStation, byte[] payload)
            {
                SendMultibyteMessage(Fabric!, destStation, AccpCommandOmd, AccpCommandOmd, payload);
            }

            /// <inheritdoc/>
            public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
            {
                _received.Add(frame);
                return null;
            }
        }

        [Test]
        public void AliveSentToTheRealCard_ReportWhatComesBack()
        {
            NDBusOctobus octobus = new NDBusOctobus(0);

            OctobusND5000Station cpuStation = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(cpuStation, accpStationNumber: AccpStation);
            AccpOctobusStation card = octobus.AttachAccpCard(accp.Machine, AccpStation, 1024 * 1024);

            ProbeStation probe = new ProbeStation(0x20);
            octobus.RegisterStation(probe);

            // Let the card finish booting first. A card still in its selftest is not a card
            // refusing a command, and the two are indistinguishable from the reply alone.
            for (int i = 0; i < 120; i++)
            {
                octobus.Clock();
            }
            long bootInstructions = card.InstructionsRun;
            int framesOutAfterBoot = (int)card.FramesOut;

            probe.SendAccpCommand(AccpStation, new byte[] { CommandAlive });

            // Then give the firmware room to answer. Its reply comes some instructions after
            // the frame lands, not inside the send.
            for (int i = 0; i < 120; i++)
            {
                octobus.Clock();
            }

            TestContext.Out.WriteLine($"card instructions (boot)  : {bootInstructions}");
            TestContext.Out.WriteLine($"card instructions (total) : {card.InstructionsRun}");
            TestContext.Out.WriteLine($"frames in / out / dropped : {card.FramesIn} / {card.FramesOut} / {card.FramesDropped}");
            TestContext.Out.WriteLine($"frames out before ALIVE   : {framesOutAfterBoot}");
            TestContext.Out.WriteLine($"probe received {probe.Received.Count} frame(s):");
            for (int i = 0; i < probe.Received.Count; i++)
            {
                TestContext.Out.WriteLine($"  [{i}] 0x{probe.Received[i]:X4}");
            }
            TestContext.Out.WriteLine("--- ACCP console ---");
            TestContext.Out.WriteLine(accp.Machine.ConsoleText);

            Assert.Multiple(() =>
            {
                // Known without the firmware's cooperation: the message reached the card.
                // SOMB + source OMD + count + 1 payload byte + EOMB = 5 frames.
                Assert.That(card.FramesIn, Is.EqualTo(5L),
                    "the ALIVE message did not reach the card - the fabric wiring carries nothing");
                Assert.That(card.FramesDropped, Is.EqualTo(0L),
                    "frames were dropped; the card is not being run often enough to keep up");
                Assert.That(card.InstructionsRun, Is.GreaterThan(bootInstructions),
                    "the card was not advanced after the command was sent");
            });
        }

        [Test]
        public void ControlRun_NoCommandSent_ShowsWhatTheCardDoesUnprompted()
        {
            // THE CONTROL for the test above. That one sends an ALIVE and sees frames come
            // back, which reads like an answer - but only if the card is silent when nothing
            // is asked. This run is identical except that no command is ever sent. If frames
            // still pour out, they are the card talking to itself and attributing them to
            // ALIVE would be a fabricated result.
            NDBusOctobus octobus = new NDBusOctobus(0);

            OctobusND5000Station cpuStation = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(cpuStation, accpStationNumber: AccpStation);
            AccpOctobusStation card = octobus.AttachAccpCard(accp.Machine, AccpStation, 1024 * 1024);

            ProbeStation probe = new ProbeStation(0x20);
            octobus.RegisterStation(probe);

            for (int i = 0; i < 120; i++)
            {
                octobus.Clock();
            }
            long bootFramesOut = card.FramesOut;

            for (int i = 0; i < 120; i++)
            {
                octobus.Clock();
            }

            TestContext.Out.WriteLine($"frames out after boot phase : {bootFramesOut}");
            TestContext.Out.WriteLine($"frames out after idle phase : {card.FramesOut}");
            TestContext.Out.WriteLine($"probe received (no command) : {probe.Received.Count}");
            for (int i = 0; i < probe.Received.Count && i < 16; i++)
            {
                TestContext.Out.WriteLine($"  [{i}] 0x{probe.Received[i]:X4}");
            }

            // Reported, not pinned: what the card does unprompted is exactly what is not yet
            // known. The number here is what makes the ALIVE run interpretable.
            Assert.That(card.FramesIn, Is.EqualTo(0L), "nothing was sent to the card in this run");
        }
    }
}
