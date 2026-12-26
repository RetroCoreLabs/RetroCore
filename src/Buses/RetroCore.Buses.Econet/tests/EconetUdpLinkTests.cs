//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// End-to-end integration over REAL UDP loopback: two <see cref="EconetUdpLink"/> instances
    /// (as two separate emulators would be), running a full AUN four-way transaction between them.
    /// One side initiates (scout + data, like a ROM transmitting); the other answers each frame
    /// with an ack — deferred to the next pump, exactly as a real ROM replies on a later
    /// instruction rather than inside the gateway's inject. Proves the AUN handshake synthesis
    /// composes with the live UDP transport.
    /// </summary>
    [TestFixture]
    public class EconetUdpLinkTests
    {
        [Test]
        [Timeout(20_000)]
        public void AunFourWay_OverRealUdp_BetweenTwoInstances()
        {
            EconetController a = new EconetController(1);
            EconetController b = new EconetController(2);

            using EconetUdpLink linkA = new EconetUdpLink(a, 0, EconetWireFormat.Aun);
            using EconetUdpLink linkB = new EconetUdpLink(b, 0, EconetWireFormat.Aun);
            linkA.MapStation(2, new AunEndpoint("127.0.0.1", linkB.LocalPort));
            linkB.MapStation(1, new AunEndpoint("127.0.0.1", linkA.LocalPort));

            List<byte[]> aReceived = new List<byte[]>();   // frames A's gateway injects (scout-ack, data-ack)
            List<byte[]> bReceived = new List<byte[]>();   // frames B's gateway injects (scout, data)
            Queue<byte[]> bResponses = new Queue<byte[]>();

            a.OnFrameForHost += f => aReceived.Add(f.ToArray());
            b.OnFrameForHost += f =>
            {
                bReceived.Add(f.ToArray());
                // Respond like a ROM: ack each frame back to station 1 — but on the NEXT pump,
                // outside the gateway's inject (so the loop guard doesn't swallow it).
                bResponses.Enqueue(new byte[] { 1, 0, 2, 0 });
            };

            // A initiates the transaction: scout, then the data frame, addressed to station 2.
            a.Transmit(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });   // scout — A's gateway auto-acks locally
            a.Transmit(new byte[] { 2, 0, 1, 0, 0x42, 0x43 });   // data — A's gateway sends it as AUN DATA

            bool done = false;
            for (int i = 0; i < 1000 && !done; i++)
            {
                linkA.Poll();
                linkB.Poll();
                while (bResponses.Count > 0) b.Transmit(bResponses.Dequeue());

                if (bReceived.Count >= 2 && aReceived.Count >= 2) done = true;
                else Thread.Sleep(2);
            }

            Assert.That(done, Is.True, "the AUN four-way completed over real UDP");

            // B saw the scout then the data, addressed to it (dst = 2) from A (src = 1).
            Assert.That(bReceived[0], Is.EqualTo(new byte[] { 2, 0, 1, 0, 0x80, 0x99 }), "scout reached B");
            Assert.That(bReceived[1], Is.EqualTo(new byte[] { 2, 0, 1, 0, 0x42, 0x43 }), "data reached B intact");

            // A saw the scout-ack then the final data-ack (both from B → A).
            Assert.That(aReceived.Count, Is.GreaterThanOrEqualTo(2), "A got its scout-ack and final data-ack");
            Assert.That(aReceived[0], Is.EqualTo(new byte[] { 1, 0, 2, 0 }), "scout-ack to A");
            Assert.That(aReceived[aReceived.Count - 1], Is.EqualTo(new byte[] { 1, 0, 2, 0 }), "final data-ack to A");
        }
    }
}
