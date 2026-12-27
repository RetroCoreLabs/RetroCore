//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Phase S1 bring-up tests for the DOMINO SCSI DIOC octobus station
    /// (OctobusScsiDiocStation). S1 is pure bring-up: the station registers on
    /// the fabric, hooks to the ND-100 octobus controller, answers the shared
    /// OMD-0 Octobus Test Protocol (identify / get-module-type), and emits
    /// NOTHING unsolicited. NUCLEUS/BDIO (S2/S3) are not exercised here.
    ///
    /// Frame format (software format, ND-05.020.01 App. 2 section 2.5):
    ///   bit 15 = C, bit 14 = B, bits 13-8 = dest/source station,
    ///   bit 7 = E, bit 6 = K, bit 5 = M, bit 4 = S, bits 3-0 = number/data
    /// </summary>
    [TestFixture]
    public class OctobusScsiDiocS1Tests
    {
        private const ushort C = 0x8000;   // Control bit (CBIT, bit 15)
        private const ushort B = 0x4000;   // Broadcast bit (bit 14)
        private const ushort E = 0x0080;   // Emergency bit (EBIT, bit 7)
        private const ushort K = 0x0040;   // Kick bit (bit 6)
        private const ushort M = 0x0020;   // Multibyte bit (bit 5)
        private const ushort S = 0x0010;   // Start bit (bit 4)

        /// <summary>SCSI DIOC station 13 octal = 11 decimal.</summary>
        private const byte Dioc = OctobusScsiDiocStation.DefaultStationNumber;

        /// <summary>The requester/ND-100 side in these tests is station 1.</summary>
        private const byte Host = 1;

        /// <summary>Build a frame with the destination in bits 13-8.</summary>
        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
        }

        /// <summary>
        /// Minimal fabric station that records every frame the fabric delivers to
        /// it - stands in for the ND-100 (station 1) so we can capture exactly what
        /// the DIOC sends back, and assert it sends NOTHING unsolicited.
        /// </summary>
        private sealed class RecordingStation : OctobusStationBase
        {
            public readonly List<ushort> Frames = new List<ushort>();

            public RecordingStation(byte number)
                : base(number, OctobusStationType.ND120_CPU)
            {
            }

            public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
            {
                Frames.Add(frame);
                return null; // the host answers via SINTRAN, never with a bus-level frame
            }
        }

        /// <summary>Send a complete OMD-0 test-protocol request (magic 0x71C7 + command) to the DIOC.</summary>
        private static void SendOmd0Command(IOctobusFabric fabric, byte from, byte to, ushort command)
        {
            byte[] payload = { 0x71, 0xC7, (byte)(command >> 8), (byte)command };

            fabric.SendFrame(from, Frame(C | M | S, to, 0));   // SOMB, OMD 0
            fabric.SendFrame(from, Frame(0, to, 0));           // srcOMD = 0 (reply to OMD 0)
            fabric.SendFrame(from, Frame(0, to, (byte)payload.Length)); // byte count
            for (int i = 0; i < payload.Length; i++)
                fabric.SendFrame(from, Frame(0, to, payload[i]));       // payload bytes
            fabric.SendFrame(from, Frame(C | M, to, 0));       // EOMB, OMD 0
        }

        /// <summary>
        /// Reassemble one OMD-0 reply the DIOC sent back to the recording host:
        /// SOMB, srcOMD, count, payload bytes, EOMB. Returns the payload as
        /// big-endian words. Asserts the envelope is well-formed.
        /// </summary>
        private static ushort[] ReassembleReply(RecordingStation host, out int sourceStation)
        {
            List<ushort> f = host.Frames;
            Assert.That(f.Count, Is.GreaterThanOrEqualTo(3), "reply must be at least SOMB + count + EOMB");

            int i = 0;
            Assert.That((f[i] & 0x30), Is.EqualTo(0x30), "first frame must be the SOMB (M+S in low byte)");
            sourceStation = (f[i] >> 8) & 0x3F;
            i++;

            byte srcOmd = (byte)(f[i++] & 0xFF);
            Assert.That(srcOmd, Is.EqualTo(0), "reply srcOMD = 0 (addressed to OMD 0)");
            byte count = (byte)(f[i++] & 0xFF);

            byte[] bytes = new byte[count];
            for (int b = 0; b < count; b++)
                bytes[b] = (byte)(f[i++] & 0xFF);

            Assert.That((f[i] & 0x20), Is.EqualTo(0x20), "final frame must be the EOMB (M set, S clear)");

            ushort[] words = new ushort[count / 2];
            for (int w = 0; w < words.Length; w++)
                words[w] = (ushort)((bytes[2 * w] << 8) | bytes[2 * w + 1]);
            return words;
        }

        // ---- S1-a: registration + controller hook-up ----

        [Test]
        public void Registers_On_Fabric_At_Station_13B()
        {
            var fabric = new OctobusFabric();
            var dioc = new OctobusScsiDiocStation();
            dioc.AttachFabric(fabric);

            Assert.That(dioc.StationNumber, Is.EqualTo(11), "13 octal = 11 decimal");
            Assert.That(dioc.StationType, Is.EqualTo(OctobusStationType.SCSI));
            Assert.That(fabric.RegisterStation(dioc), Is.True);
            Assert.That(fabric.HasStation(11), Is.True);
        }

        [Test]
        public void Hooks_Up_To_The_Octobus_Controller()
        {
            // RegisterStation on the ND-100 card auto-attaches the fabric, so the
            // DIOC is fully wired just by handing it to the controller.
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var dioc = new OctobusScsiDiocStation();

            octobus.RegisterStation(dioc);

            Assert.That(octobus.Fabric.HasStation(11), Is.True,
                "the DIOC must be reachable on the controller's fabric after RegisterStation");
        }

        // ---- S1-b: OMD-0 test protocol answers (station discovery) ----

        [Test]
        public void Identify_Yourself_Returns_Ok_Header()
        {
            var fabric = new OctobusFabric();
            var host = new RecordingStation(Host);
            var dioc = new OctobusScsiDiocStation();
            host.AttachFabric(fabric);
            dioc.AttachFabric(fabric);
            fabric.RegisterStation(host);
            fabric.RegisterStation(dioc);

            SendOmd0Command(fabric, Host, Dioc, 0x0000); // Identify yourself

            ushort[] words = ReassembleReply(host, out int src);
            Assert.That(src, Is.EqualTo(Dioc), "reply frames carry the DIOC station (fabric dest->source rewrite)");
            Assert.That(words[0], Is.EqualTo(0x71C7), "word0 = magic");
            Assert.That(words[1], Is.EqualTo(0x0001), "word1 = command + 1");
            Assert.That(words[2], Is.EqualTo(Dioc), "word2 = responder station");
            Assert.That(words[3], Is.EqualTo(0x0000), "word3 = status Ok");
        }

        [Test]
        public void Get_Module_Type_Returns_Domino_Controller()
        {
            var fabric = new OctobusFabric();
            var host = new RecordingStation(Host);
            var dioc = new OctobusScsiDiocStation();
            host.AttachFabric(fabric);
            dioc.AttachFabric(fabric);
            fabric.RegisterStation(host);
            fabric.RegisterStation(dioc);

            SendOmd0Command(fabric, Host, Dioc, 0x001A); // Get module type

            ushort[] words = ReassembleReply(host, out _);
            Assert.That(words[1], Is.EqualTo(0x001B), "word1 = command + 1");
            Assert.That(words[3], Is.EqualTo(0x0000), "status Ok");
            Assert.That(words[4], Is.EqualTo(0x0001), "module type 1 = Domino controller");
        }

        // ---- S1-c: emits nothing unsolicited ----

        [Test]
        public void Kick_Produces_No_Unsolicited_Frame()
        {
            var fabric = new OctobusFabric();
            var host = new RecordingStation(Host);
            var dioc = new OctobusScsiDiocStation();
            host.AttachFabric(fabric);
            dioc.AttachFabric(fabric);
            fabric.RegisterStation(host);
            fabric.RegisterStation(dioc);

            int seenKick = -1;
            dioc.KickReceived += n => seenKick = n;

            // Kick 1 (the NUCLEUS doorbell) with no NUCLEUS client yet must not
            // make the DIOC send anything back to the host.
            fabric.SendFrame(Host, Frame(C | K, Dioc, 1));

            Assert.That(seenKick, Is.EqualTo(1), "KickReceived surfaced kick 1");
            Assert.That(host.Frames.Count, Is.EqualTo(0), "S1 DIOC must emit nothing on a kick");
        }

        [Test]
        public void Broadcast_Kick_Is_Rejected()
        {
            var fabric = new OctobusFabric();
            var host = new RecordingStation(Host);
            var dioc = new OctobusScsiDiocStation();
            host.AttachFabric(fabric);
            dioc.AttachFabric(fabric);
            fabric.RegisterStation(host);
            fabric.RegisterStation(dioc);

            int seenKick = -1;
            dioc.KickReceived += n => seenKick = n;

            // Deliver a broadcast kick straight to the DIOC; it must be dropped.
            dioc.HandleFrame(Frame(C | B | K, Host, 1), Host);

            Assert.That(seenKick, Is.EqualTo(-1), "broadcast kicks are illegal (page 336) - not surfaced");
            Assert.That(host.Frames.Count, Is.EqualTo(0));
        }

        [Test]
        public void Master_Clear_Resets_And_Fires_Event()
        {
            var dioc = new OctobusScsiDiocStation();
            bool cleared = false;
            dioc.MasterCleared += () => cleared = true;

            // Emergency 241B = 0xA1 master clear.
            dioc.HandleFrame(Frame(C | E, Host, 0xA1), Host);

            Assert.That(cleared, Is.True, "master clear fires MasterCleared");
        }

        [Test]
        public void Ident_Request_Returns_Identity_Frame()
        {
            var dioc = new OctobusScsiDiocStation();

            // Bare ident (C=1, E=K=M=0): the DIOC answers with its identity frame.
            ushort[]? reply = dioc.HandleFrame(Frame(C, Host, 3), Host);

            Assert.That(reply, Is.Not.Null);
            Assert.That(reply!.Length, Is.EqualTo(1));
            Assert.That((reply[0] >> 8) & 0x3F, Is.EqualTo(Dioc), "identity frame carries the DIOC station number");
        }
    }
}
