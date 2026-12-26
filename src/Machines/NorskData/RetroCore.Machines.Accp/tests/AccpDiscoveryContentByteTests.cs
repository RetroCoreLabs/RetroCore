//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The experiment on the outbound MFbus discovery request's first content byte,
    /// <c>0x03</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The question.</b> The ACCP's discovery request carries content
    /// <c>[0x03][station]</c>. The standing hypothesis is that <c>0x03</c> is the card
    /// <b>announcing its own Access Processor OMD/CMD number</b> — <c>OMDAC = 000003</c>
    /// in <c>N500-SYMBOLS.SYMB:6016</c>, and the card connects a receive buffer on CMD 3.
    /// It is recorded as <i>substantially corroborated, NOT proven</i>.
    /// </para>
    /// <para><b>The experiment, and what each outcome means — written before running it</b></para>
    /// <para>
    /// Three readings of the byte are live. The card's own station number is the one
    /// thing about its identity that is genuinely configurable
    /// (<see cref="AccpMachineConfig.StationNumber"/>, standing in for the MFbus
    /// controller's WOI setup write), so varying it separates them:
    /// </para>
    /// <list type="table">
    ///   <listheader>
    ///     <term>Reading</term><description>What this experiment must show if it is right</description>
    ///   </listheader>
    ///   <item>
    ///     <term>(a) own OMD/CMD number</term>
    ///     <description>byte 0 stays <c>0x03</c> for every station; byte 1 tracks the station</description>
    ///   </item>
    ///   <item>
    ///     <term>(b) station-derived</term>
    ///     <description>byte 0 CHANGES with the station — kills (a) outright</description>
    ///   </item>
    ///   <item>
    ///     <term>(c) a per-message opcode</term>
    ///     <description>byte 0 differs BETWEEN the six requests of one scan</description>
    ///   </item>
    /// </list>
    /// <para>
    /// <b>What this can and cannot settle.</b> It can <i>eliminate</i> (b) and (c) —
    /// those make concrete, checkable predictions that this fixture tests directly. It
    /// <b>cannot prove (a)</b>: showing a byte is a fixed property of the card does not
    /// show which fixed property it is. Proving (a) needs something that observes an
    /// MFbus controller <i>parsing</i> the byte — the Octobus Driver Programming Guide
    /// (DVT, 15 Oct 1986) or a second card's ROM. <b>Neither is in this repository</b>
    /// (<c>OctobusAccp\eprom\51200J.bin</c> / <c>51201J.bin</c> are the two halves of
    /// <c>octo.bin</c> itself, not another card).
    /// </para>
    /// <para>
    /// So a clean run here narrows the field to (a) and leaves it there. That is the
    /// honest ceiling of what this side can reach, and the result must not be written up
    /// as more.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpDiscoveryContentByteTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        /// <summary>
        /// Station numbers to sweep. The firmware masks the byte at 0x1260 with
        /// <c>0x1F</c>, and local nodes are 20-37 octal, so these are the extremes and a
        /// middle value of the expressible range.
        /// </summary>
        /// <remarks>
        /// Deliberately excludes 2-7: the card scans that range looking for an MFbus
        /// controller, so a card sitting there would collide with the test peer.
        /// </remarks>
        private static readonly byte[] StationsToSweep = { 0x10, 0x15, 0x1F };

        /// <summary>
        /// Byte 0 must not change with the card's station, and byte 1 must.
        /// </summary>
        /// <remarks>
        /// Kills reading (b). If byte 0 tracked the station, the "own OMD number"
        /// hypothesis would be dead on the spot.
        /// </remarks>
        [Test]
        public void FirstContentByteIsIndependentOfTheCardsStationNumber()
        {
            for (int s = 0; s < StationsToSweep.Length; s++)
            {
                byte station = StationsToSweep[s];

                AccpMachineConfig config = new AccpMachineConfig();
                config.StationNumber = station;

                AccpMachine machine = new AccpMachine(config);
                AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
                peer.StationNumber = 2;
                peer.ReplyContent = new byte[] { 0x00, 0x09 };
                peer.Attach(machine);

                RunToPrompt(machine);

                List<byte[]> requests = DiscoveryRequests(peer);
                Assert.That(requests.Count, Is.GreaterThan(0),
                            $"station 0x{station:X2}: the card must have sent a discovery scan");

                for (int i = 0; i < requests.Count; i++)
                {
                    byte[] content = requests[i];
                    Assert.That(content.Length, Is.GreaterThanOrEqualTo(2),
                                $"station 0x{station:X2}, request {i}: content is [cmd][station]");

                    TestContext.Out.WriteLine(
                        $"station 0x{station:X2}  request {i}  content=[ {Hex(content)}]");

                    Assert.That(content[0], Is.EqualTo(0x03),
                                $"station 0x{station:X2}: byte 0 must NOT track the station. "
                                + $"Got [ {Hex(content)}] - that would kill the own-OMD reading");

                    // And byte 1 must, or we are not looking at the field we think we are.
                    Assert.That(content[1], Is.EqualTo(station & 0x1F),
                                $"station 0x{station:X2}: byte 1 is the announced station "
                                + $"(masked with 0x1F at firmware 0x1260). Got [ {Hex(content)}]");
                }
            }
        }

        /// <summary>
        /// Byte 0 must be the same in every request of a single scan.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Kills reading (c). The scan sends the same request to a range of stations; if
        /// byte 0 were a per-message opcode there would be no reason for it to be
        /// constant across them, and the ROM would need a vocabulary of immediates to
        /// draw from.
        /// </para>
        /// <para>
        /// This corroborates a static fact already recorded: <c>move.b #imm,(0x16,A6)</c>
        /// has exactly <b>one</b> site in the whole ROM. One site with one immediate is
        /// not a vocabulary. The test checks the running card agrees with the byte scan.
        /// </para>
        /// <para>
        /// <b>The peer must NOT answer.</b> Measured 2026-08-02: with a peer replying at
        /// station 2, the card sends exactly <i>one</i> request and stops — the scan
        /// short-circuits as soon as a controller answers. An earlier version of this
        /// test assumed six requests would always be on the wire and failed for that
        /// reason, not because the byte varied. Silencing the peer makes the card walk
        /// the whole range while the peer still decodes and records every frame.
        /// </para>
        /// </remarks>
        [Test]
        public void FirstContentByteIsConstantAcrossOneScan()
        {
            AccpMachine machine = new AccpMachine();
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x09 };
            peer.RespondToDiscovery = false;   // see the remarks - or the scan stops at one
            peer.Attach(machine);

            RunToPrompt(machine);

            List<byte[]> requests = DiscoveryRequests(peer);
            Assert.That(requests.Count, Is.GreaterThan(1),
                        "the scan must produce more than one request or this proves nothing");

            TestContext.Out.WriteLine($"discovery requests seen: {requests.Count}");
            for (int i = 0; i < requests.Count; i++)
            {
                TestContext.Out.WriteLine($"  request {i}: [ {Hex(requests[i])}]");
            }

            for (int i = 0; i < requests.Count; i++)
            {
                Assert.That(requests[i][0], Is.EqualTo(requests[0][0]),
                            $"request {i} carries a different first byte than request 0 - "
                            + "that would make it a per-message opcode, not an identity");
            }
        }

        /// <summary>Collects the content of every request the peer decoded.</summary>
        /// <param name="peer">Peer that observed the scan.</param>
        /// <returns>Contents in arrival order.</returns>
        private static List<byte[]> DiscoveryRequests(AccpMfBusControllerPeer peer)
        {
            List<byte[]> found = new List<byte[]>();
            for (int i = 0; i < peer.Requests.Count; i++)
            {
                byte[] content = peer.Requests[i].Content;
                if (content != null && content.Length >= 2) found.Add(content);
            }
            return found;
        }

        /// <summary>Formats bytes as space-separated hex.</summary>
        /// <param name="data">Bytes to format.</param>
        /// <returns>The formatted string.</returns>
        private static string Hex(byte[] data)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < data.Length; i++) sb.Append($"{data[i]:X2} ");
            return sb.ToString();
        }

        /// <summary>Runs until the ACCP prompt appears.</summary>
        /// <param name="machine">Machine to run.</param>
        private static void RunToPrompt(AccpMachine machine)
        {
            long total = 0;
            while (total < 200_000_000L)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains("ACCP:")) break;
            }

            Assert.That(machine.ConsoleText, Does.Contain("ACCP:"),
                        "never reached the ACCP prompt - the scan cannot be trusted");
            machine.Run(4_000_000);
        }
    }
}
