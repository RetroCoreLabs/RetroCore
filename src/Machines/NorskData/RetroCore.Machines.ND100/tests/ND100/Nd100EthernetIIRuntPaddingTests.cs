//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100EthernetIIRuntPaddingTests.cs
// PURPOSE: The ND Ethernet II card's receive hook must pad a short frame to the
//          60-byte Ethernet minimum before the LANCE sees it.
//
//   Measured 2026-09-27 with the card bridged to a Microsoft KM-TEST Loopback
//   Adapter so the Windows host could reach the ND without a second NIC. The
//   host's ARP replies and ARP requests arrived as 42-byte frames (a software
//   adapter does not pad the way a real MAC does). The LANCE model accepted them
//   and the COSMOS TCP/IP firmware ignored every one: after each ping the ND
//   asked "who has 192.168.199.1" again and never learned the host's MAC. Every
//   frame the firmware did act on was 60 bytes or longer. A real wire never
//   delivers a runt, so the hook pads to 60 and the firmware sees what real
//   hardware would have given it.
//
//   These tests drive NDBusEthernetII.AttachNetwork with a fake backend (FakeEthernetBackend:
//   frames wait in its queue until PollNetwork, as with every RetroIO backend) and read
//   what reaches the LANCE through its OnPacketReceive event. The padding itself is done by the
//   shared host path (EthernetManager, through LanceHostLink), not by the card. No machine, no
//   firmware, no host network.
// ============================================================================

using System;
using RetroIO.Network.Ethernet;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100EthernetIIRuntPaddingTests
    {
        private NDBusEthernetII _card = null!;
        private FakeEthernetBackend _backend = null!;
        private byte[]? _seen;
        private int _seenLength;
        private int _seenCount;

        [SetUp]
        public void Setup()
        {
            _card = new NDBusEthernetII(0);
            _backend = new FakeEthernetBackend();
            _seen = null;
            _seenLength = 0;
            _seenCount = 0;
            _card.Lance.OnPacketReceive += (data, length) =>
            {
                _seen = new byte[length];
                Array.Copy(data, 0, _seen, 0, length);
                _seenLength = length;
                _seenCount++;
            };
            Assert.That(_card.AttachNetwork(_backend, "fake"), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            _card.DetachNetwork();
            _card.Dispose();
        }

        /// <summary>The exact frame the host sent on 2026-09-27: an ARP reply
        /// "192.168.199.1 is at 02:00:4c:4f:4f:50" to the card's MAC, 42 bytes on the wire.</summary>
        private static byte[] HostArpReply()
        {
            return new byte[]
            {
                0x08, 0x00, 0x26, 0xD2, 0x00, 0x00,             // dst: the ND card
                0x02, 0x00, 0x4C, 0x4F, 0x4F, 0x50,             // src: KM-TEST loopback adapter
                0x08, 0x06,                                     // ARP
                0x00, 0x01, 0x08, 0x00, 0x06, 0x04, 0x00, 0x02, // Ethernet/IPv4, reply
                0x02, 0x00, 0x4C, 0x4F, 0x4F, 0x50,             // sender MAC
                0xC0, 0xA8, 0xC7, 0x01,                         // sender IP 192.168.199.1
                0x08, 0x00, 0x26, 0xD2, 0x00, 0x00,             // target MAC
                0xC0, 0xA8, 0xC7, 0x28,                         // target IP 192.168.199.40
            };
        }

        [Test]
        public void A42ByteArpReplyReachesTheLanceAs60Bytes()
        {
            byte[] frame = HostArpReply();
            Assert.That(frame.Length, Is.EqualTo(42), "test frame must be the measured 42-byte runt");

            _backend.Inject(frame, frame.Length);
            _card.PollNetwork();

            Assert.That(_seenCount, Is.EqualTo(1), "exactly one frame must reach the LANCE");
            Assert.That(_seenLength, Is.EqualTo(NDBusEthernetII.MinEthernetFrameBytes));
            Assert.That(_seen, Is.Not.Null);
            for (int i = 0; i < frame.Length; i++)
            {
                Assert.That(_seen![i], Is.EqualTo(frame[i]), $"byte {i} of the frame must be unchanged");
            }
            for (int i = frame.Length; i < NDBusEthernetII.MinEthernetFrameBytes; i++)
            {
                Assert.That(_seen![i], Is.EqualTo(0), $"pad byte {i} must be zero");
            }
            Assert.That(_card.RuntFramesPadded, Is.EqualTo(1));
        }

        [Test]
        public void AFullSizeFramePassesThroughUnchanged()
        {
            // 74 bytes: the ICMP echo request the host sent in the same capture. Content is
            // not decoded here; only that length and bytes are untouched.
            byte[] frame = new byte[74];
            for (int i = 0; i < frame.Length; i++)
            {
                frame[i] = (byte)(i * 7 + 3);
            }
            // A source that is not all zero, as a real sender has.
            frame[6] = 0x02;

            _backend.Inject(frame, frame.Length);
            _card.PollNetwork();

            Assert.That(_seenCount, Is.EqualTo(1));
            Assert.That(_seenLength, Is.EqualTo(74));
            for (int i = 0; i < frame.Length; i++)
            {
                Assert.That(_seen![i], Is.EqualTo(frame[i]), $"byte {i} must be unchanged");
            }
            Assert.That(_card.RuntFramesPadded, Is.EqualTo(0));
        }

        [Test]
        public void ExactlySixtyBytesIsNotPadded()
        {
            byte[] frame = new byte[60];
            frame[6] = 0x02;
            frame[12] = 0x08;
            frame[13] = 0x06;

            _backend.Inject(frame, frame.Length);
            _card.PollNetwork();

            Assert.That(_seenLength, Is.EqualTo(60));
            Assert.That(_card.RuntFramesPadded, Is.EqualTo(0));
        }

        [Test]
        public void AFrameShorterThanAHeaderIsNotPaddedIntoAFrame()
        {
            // 13 bytes is not even an Ethernet header. The LANCE model rejects it on its own
            // (length < 14); padding must not turn garbage into an apparently valid frame.
            byte[] frame = new byte[13];
            frame[6] = 0x02;

            _backend.Inject(frame, frame.Length);
            _card.PollNetwork();

            Assert.That(_seenLength, Is.EqualTo(13));
            Assert.That(_card.RuntFramesPadded, Is.EqualTo(0));
        }

        /// <summary>Reads a classic little-endian pcap file (24-byte global header, 16-byte record
        /// headers) and returns each frame's bytes. Enough for the test asset; not a general reader.</summary>
        private static System.Collections.Generic.List<byte[]> ReadPcap(string path)
        {
            byte[] all = System.IO.File.ReadAllBytes(path);
            Assert.That(all.Length, Is.GreaterThan(24), "pcap file too short");
            uint magic = BitConverter.ToUInt32(all, 0);
            Assert.That(magic, Is.EqualTo(0xA1B2C3D4u).Or.EqualTo(0xA1B23C4Du), "not a little-endian classic pcap");
            var frames = new System.Collections.Generic.List<byte[]>();
            int pos = 24;
            while (pos + 16 <= all.Length)
            {
                int inclLen = BitConverter.ToInt32(all, pos + 8);
                pos += 16;
                if (inclLen <= 0 || pos + inclLen > all.Length) break;
                byte[] f = new byte[inclLen];
                Array.Copy(all, pos, f, 0, inclLen);
                frames.Add(f);
                pos += inclLen;
            }
            return frames;
        }

        /// <summary>
        /// Every frame the Windows host really sent on the KM-TEST loopback segment (captured with
        /// tshark on 2026-09-27, before RetroCore touched it) must reach the LANCE byte for byte:
        /// unchanged where 60 bytes or longer, padded with zeros to 60 where shorter. The frames
        /// carry valid checksums, so the checksum repair must leave all of them alone. This pins
        /// the whole receive path against real traffic, not hand-built frames.
        /// </summary>
        [Test]
        public void EveryCapturedHostFrameReachesTheLanceIntactAndPaddedOnlyWhenShort()
        {
            string path = RetroCore.Testing.TestDataFiles.Require("Nd100", "km-test-loopback-host-frames.pcap");
            Assert.That(System.IO.File.Exists(path), Is.True, "test asset missing: " + path);
            var frames = ReadPcap(path);
            Assert.That(frames.Count, Is.GreaterThan(300), "expected the full capture, got " + frames.Count);

            int shortFrames = 0;
            for (int n = 0; n < frames.Count; n++)
            {
                byte[] frame = frames[n];

                // 1) The repair must not change a frame whose checksums verify.
                byte[] repaired = (byte[])frame.Clone();
                IpChecksumRepair.RepairInPlace(new Span<byte>(repaired, 0, repaired.Length));
                for (int i = 0; i < frame.Length; i++)
                {
                    Assert.That(repaired[i], Is.EqualTo(frame[i]),
                        $"frame {n} ({frame.Length} bytes): the checksum repair changed byte {i}");
                }

                // 2) Through the card's receive hook.
                _seen = null;
                _seenCount = 0;
                _backend.Inject((byte[])frame.Clone(), frame.Length);
                _card.PollNetwork();
                // The LANCE queues 16 inbound frames and drops the 17th until its Clock drains
                // them. Nothing clocks the chip in this test, so drain after every frame; with the
                // receiver off, ReceivePacket discards the frame and touches no descriptor.
                // The next frame comes when this one has passed on the cable: at most 1518 bytes with 8
                // of preamble at 8 clocks each, and 96 clocks of space.
                for (int i = 0; i < ((8 + 1518) * 8) + 96; i++) _card.Lance.Tick();
                Assert.That(_seenCount, Is.EqualTo(1), $"frame {n} ({frame.Length} bytes) did not reach the LANCE exactly once");
                int expected = Math.Max(frame.Length, NDBusEthernetII.MinEthernetFrameBytes);
                Assert.That(_seenLength, Is.EqualTo(expected), $"frame {n}: wrong length at the LANCE");
                for (int i = 0; i < frame.Length; i++)
                {
                    Assert.That(_seen![i], Is.EqualTo(frame[i]), $"frame {n}: byte {i} changed on the way to the LANCE");
                }
                for (int i = frame.Length; i < expected; i++)
                {
                    Assert.That(_seen![i], Is.EqualTo(0), $"frame {n}: pad byte {i} is not zero");
                }
                if (frame.Length < NDBusEthernetII.MinEthernetFrameBytes) shortFrames++;
            }

            Assert.That(shortFrames, Is.GreaterThan(100), "the capture is known to be mostly short TCP frames");
            Assert.That(_card.RuntFramesPadded, Is.EqualTo(shortFrames));
        }

        [Test]
        public void TheCardDoesNotDropFramesBySourceAddressItself()
        {
            // The card used to drop every frame whose source was its own MAC, for every backend.
            // Since 2026-11-22 the one host network path drops echoed own frames in the backends
            // that can echo (the pcap backend learns the guest's address from what it sends; UDP
            // multicast drops its own), and the TCP link, hub, NAT and TAP never echo
            // (Nuget/_shared/docs/architecture/host-networking-design.md, "One host network path
            // for every controller"). A frame a backend does hand over is a frame from the wire,
            // and a LANCE on a wire receives it; dropping it again here would be the same filter
            // twice. The card's MAC is all zero until SINTRAN programs the LANCE.
            byte[] frame = HostArpReply();
            for (int i = 6; i < 12; i++)
            {
                frame[i] = 0;
            }

            _backend.Inject(frame, frame.Length);
            _card.PollNetwork();

            Assert.That(_seenCount, Is.EqualTo(1));
            Assert.That(_seenLength, Is.EqualTo(NDBusEthernetII.MinEthernetFrameBytes));
            Assert.That(_card.RuntFramesPadded, Is.EqualTo(1));
        }
    }
}
