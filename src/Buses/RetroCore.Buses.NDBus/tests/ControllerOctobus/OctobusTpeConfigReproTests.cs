//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusTpeConfigReproTests.cs
// PURPOSE: Reproduce TPE OCTOBUS B00 tests 4 (Check Octobus configuration) and
//          5 (Echo single word) THROUGH THE REAL REGISTER/FABRIC PATH, exactly
//          the way the diagnostic drives the hardware:
//
//            write +5 (OutputWriteCommand) --> ProcessTransmitFrame --> fabric
//            --> station 10 collects the OMD-0 multibyte message --> ASYNC reply
//            via SendMultibyteMessage --> ND100StationAdapter.OnFrameFromOctobus
//            --> receive FIFO (+ busy-retry) --> poll +2 status / read +0.
//
// WHY THIS EXISTS: the older Test4_StationDiscovery_Station10Responds sends a
// single RAW Ident frame (0x8A00) and hits the SYNCHRONOUS HandleIdentRequest
// path - NOT what TPE does. TPE's "Check Octobus configuration" sends the OMD-0
// MULTIBYTE Test Protocol (magic 0x71C7, command 0x0000/0x000A/0x000C), whose
// reply comes back ASYNCHRONOUSLY on the fabric. The existing unit tests call
// station.HandleFrame(...) directly and bypass that async register/FIFO path -
// the exact path a live TPE run exercises (user report 2026-07-18: tests 4/5
// still report "No answer from Octobus station number: 10D").
//
// This test replays TPE's byte-exact request wire format and applies TPE's OWN
// acceptance criteria (OCTOBUS-TEST-PROTOCOL-RE.md sections 1 + 3.3/3.4):
//   - reply framed as SOMB / srcOMD / count / payload / EOMB
//   - the responding station number is in bits 13:8 of EVERY reply frame word
//   - srcOMD == 0, payload word0 == 0x71C7 magic, word1 == command+1,
//     word2 == responder station number, word3 == 0 (status Ok).
// ============================================================================

using System.Collections.Generic;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    [TestFixture]
    public class OctobusTpeConfigReproTests
    {
        // ---- Register offsets (see OctobusControllerTests / NDBusOctobus.Register) ----
        private const int InputReadData = 0;      // +0 - pop a received frame from the FIFO
        private const int InputWriteControl = 3;  // +3 - DCONT (reset / interrupt-enable)
        private const int OutputWriteCommand = 5; // +5 - write one 16-bit software-format frame
        private const int InputReadStatus = 2;    // +2 - receive status (RFT bit 3 = data available)

        // ---- Input status bits ----
        private const ushort InputStatus_FifoNotFull = 0x0004;      // bit 2 (SET = has space)
        private const ushort InputStatus_ReadyForTransfer = 0x0008; // bit 3 (SET = FIFO has data)

        // ---- Octobus frame flag bits (software format: C=15, B=14, E=7, K=6, M=5, S=4) ----
        private const ushort C = 0x8000; // Control
        private const ushort M = 0x0020; // Multibyte
        private const ushort S = 0x0010; // Start (SOMB); absent on EOMB

        // The station TPE test 4/5 probe on the live machine (10 decimal = 12 octal),
        // registered by the NDBusOctobus constructor as an OctobusSimpleStation.
        private const int Station10 = 10;

        private NDBusOctobus _octobus = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // quiet; flip to Device to see the trace
            Logger.SetDestination(Logger.LogDestination.Console);

            // Interface 0. The constructor auto-registers station 1 (this card's
            // ND100StationAdapter) and station 10 (SCSI, OMD-0 responder).
            _octobus = new NDBusOctobus(thumbwheel: 0);
        }

        // ── TPE sender envelope (OCTOBUS-TEST-PROTOCOL-RE.md section 1) ──
        // Every frame carries the DESTINATION in bits 13:8; the fabric rewrites
        // it to the SOURCE on delivery. TPE writes each frame to +5 in turn.

        /// <summary>SOMB frame for a message to <paramref name="dest"/>, OMD 0 (low byte 0x30).</summary>
        private static ushort Somb(int dest) => (ushort)(C | ((dest & 0x3F) << 8) | M | S /* | omd 0 */);

        /// <summary>EOMB frame for a message to <paramref name="dest"/>, OMD 0 (low byte 0x20).</summary>
        private static ushort Eomb(int dest) => (ushort)(C | ((dest & 0x3F) << 8) | M /* S=0, omd 0 */);

        /// <summary>A plain data frame (C=0) carrying one payload byte to <paramref name="dest"/>.</summary>
        private static ushort Data(int dest, byte b) => (ushort)(((dest & 0x3F) << 8) | b);

        private void Write(int off, ushort v) => _octobus.Write(off, v);
        private ushort Read(int off) => _octobus.Read(off);

        /// <summary>
        /// Send an OMD-0 Test Protocol request to <paramref name="dest"/> exactly as
        /// TPE's octobus_send_multibyte_message does: SOMB, srcOMD byte (0 = reply to
        /// OMD 0), byte count, the payload bytes, EOMB - one +5 write per frame.
        /// The payload starts with the 0x71C7 magic followed by the command word.
        /// </summary>
        private void SendOmd0Request(int dest, byte[] payload)
        {
            Write(OutputWriteCommand, Somb(dest));
            Write(OutputWriteCommand, Data(dest, 0x00));                 // source OMD = 0
            Write(OutputWriteCommand, Data(dest, (byte)payload.Length)); // byte count
            for (int i = 0; i < payload.Length; i++)
                Write(OutputWriteCommand, Data(dest, payload[i]));
            Write(OutputWriteCommand, Eomb(dest));
        }

        /// <summary>Byte payload for a header-only request: magic 0x71C7 + 16-bit command.</summary>
        private static byte[] Request(ushort command)
            => new byte[] { 0x71, 0xC7, (byte)(command >> 8), (byte)command };

        /// <summary>Byte payload for a request carrying two extra parameter words.</summary>
        private static byte[] Request(ushort command, ushort word2, ushort word3)
            => new byte[]
            {
                0x71, 0xC7, (byte)(command >> 8), (byte)command,
                (byte)(word2 >> 8), (byte)word2, (byte)(word3 >> 8), (byte)word3
            };

        /// <summary>True when the receive FIFO has a frame ready (RFT bit 3), like TPE polling +2.</summary>
        private bool DataAvailable() => (Read(InputReadStatus) & InputStatus_ReadyForTransfer) != 0;

        // A station's reply now reaches the card with LATENCY: inbound frames are
        // queued and released one per Clock() tick (NDBusOctobus._inboundDelay -
        // the fix for the synchronous-reply interrupt-timing bug). This register-
        // level harness has no CPU driving the device clock, so it must pump
        // Clock() itself to advance that delivery. Budget covers the initial
        // latency + the largest reply (132-byte get-present = 135 frames).
        private const int MaxPumpTicks = 2000;

        /// <summary>Advance the device clock until a frame is ready in the FIFO, then read it.</summary>
        private bool TryPullFrame(out ushort frame)
        {
            for (int i = 0; i < MaxPumpTicks; i++)
            {
                if (DataAvailable())
                {
                    frame = Read(InputReadData);
                    return true;
                }
                _octobus.Clock();
            }
            frame = 0;
            return false;
        }

        /// <summary>The captured reply, decoded exactly as TPE's receive path.</summary>
        private struct Reply
        {
            public int SourceStation; // bits 13:8 of the SOMB frame word (hardware-inserted)
            public byte SourceOmd;    // srcOMD byte - must be 0 for a Test Protocol reply
            public int ByteCount;     // payload byte count from the count frame
            public ushort[] Words;    // payload reassembled big-endian, word j = bytes 2j..2j+1
        }

        /// <summary>
        /// Receive one complete OMD-0 multibyte reply from the FIFO the way TPE's
        /// octobus_receive_multibyte_message @ ram:d2be does: poll for a SOMB frame
        /// (low byte AND 0x30 == 0x30), take the source station from its bits 13:8,
        /// then read srcOMD, count, count payload bytes, and the EOMB frame. Reads
        /// are gated on RFT so an empty FIFO never returns stale data; each +0 read
        /// also pumps one busy-retry frame (the >16-frame present-stations reply).
        /// </summary>
        private bool TryReceiveOmd0Reply(out Reply reply)
        {
            reply = default;

            // 1) Pump the clock until the SOMB (low byte AND 0x30 == 0x30) is read.
            //    Reply frames arrive with latency now, so each pull advances Clock().
            ushort somb = 0;
            bool gotSomb = false;
            for (int guard = 0; guard < 512; guard++)
            {
                if (!TryPullFrame(out ushort frame))
                    break; // no more frames within the pump budget
                if ((frame & 0x30) == 0x30) // M+S in the low byte = SOMB
                {
                    somb = frame;
                    gotSomb = true;
                    break;
                }
                // Not a SOMB (stray frame) - keep draining until we find one.
            }
            if (!gotSomb)
                return false;

            reply.SourceStation = (somb >> 8) & 0x3F;

            // 2) srcOMD and count frames.
            if (!TryPullFrame(out ushort srcOmdFrame)) return false;
            if (!TryPullFrame(out ushort countFrame)) return false;
            byte srcOmd = (byte)(srcOmdFrame & 0xFF);
            byte count = (byte)(countFrame & 0xFF);
            reply.SourceOmd = srcOmd;
            reply.ByteCount = count;

            // 3) count payload bytes.
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                if (!TryPullFrame(out ushort df)) return false;
                bytes[i] = (byte)(df & 0xFF);
            }

            // 4) EOMB frame (M set, S clear -> low byte AND 0x20 == 0x20).
            if (!TryPullFrame(out ushort eomb)) return false;
            if ((eomb & 0x20) == 0)
                return false;

            // Reassemble payload words big-endian (high byte first), per the RE doc.
            int wordCount = count / 2;
            ushort[] words = new ushort[wordCount];
            for (int j = 0; j < wordCount; j++)
                words[j] = (ushort)((bytes[2 * j] << 8) | bytes[2 * j + 1]);
            reply.Words = words;
            return true;
        }

        /// <summary>
        /// Assert the fixed 4-word reply header TPE validates in otp_response_classify:
        /// magic 0x71C7, word1 == command+1, word2 == responder station, word3 == 0 (Ok),
        /// srcOMD == 0, and the frame source station == responder station.
        /// </summary>
        private static void AssertHeader(Reply reply, ushort command, int expectedStation)
        {
            Assert.That(reply.SourceOmd, Is.EqualTo(0),
                "reply srcOMD must be 0 (a Test Protocol reply is addressed to OMD 0)");
            Assert.That(reply.SourceStation, Is.EqualTo(expectedStation),
                $"reply frames must carry station {expectedStation} in bits 13:8 (fabric dest->source rewrite)");
            Assert.That(reply.Words.Length, Is.GreaterThanOrEqualTo(4), "reply must carry the 4-word header");
            Assert.That(reply.Words[0], Is.EqualTo(0x71C7), "reply word0 = 0x71C7 magic");
            Assert.That(reply.Words[1], Is.EqualTo((ushort)(command + 1)), "reply word1 = request command + 1");
            Assert.That(reply.Words[2], Is.EqualTo((ushort)expectedStation), "reply word2 = responder station number");
            Assert.That(reply.Words[3], Is.EqualTo(0), "reply word3 = status 0 (Ok)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // TEST 4a: "Identify yourself" (command 0x0000) to station 10.
        // Live TPE request body: 00 04 71 C7 00 00. Header-only reply (8 bytes).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Test4_IdentifyYourself_Station10_ReplyReachesFifoThroughRegisters()
        {
            SendOmd0Request(Station10, Request(0x0000));

            Assert.That(TryReceiveOmd0Reply(out Reply reply), Is.True,
                "station 10 must answer the OMD-0 'Identify yourself' - a missing reply is the live "
                + "'No answer from Octobus station number: 10D' failure");

            AssertHeader(reply, 0x0000, Station10);
            Assert.That(reply.ByteCount, Is.EqualTo(8), "identify reply is header-only (8 bytes)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // TEST 4b: "Get present stations" (command 0x000A) to station 10.
        // 132-byte reply (66 words) - OVERFLOWS the 16-word FIFO and exercises the
        // busy-retry queue as the reader drains it. word[3+j] = 1 if station j is
        // present. On this card stations 1 (ND-100 adapter) and 10 (SCSI) exist.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Test4_GetPresentStations_Station10_ThroughBusyRetryQueue()
        {
            SendOmd0Request(Station10, Request(0x000A));

            Assert.That(TryReceiveOmd0Reply(out Reply reply), Is.True,
                "station 10 must answer 'Get present stations'");

            AssertHeader(reply, 0x000A, Station10);
            Assert.That(reply.ByteCount, Is.EqualTo(132), "present-stations reply is 66 words = 132 bytes");

            // word[3+j] = presence of station j (1 = present). The fabric registry
            // holds station 1 (this card) and station 10 (the responder).
            Assert.That(reply.Words[3 + 1], Is.EqualTo(1), "station 1 (ND-100 card) reported present");
            Assert.That(reply.Words[3 + 10], Is.EqualTo(1), "station 10 (responder) reported present");
            Assert.That(reply.Words[3 + 5], Is.EqualTo(0), "station 5 (unregistered) reported absent");
        }

        // ─────────────────────────────────────────────────────────────────────
        // TEST 5: "Echo single word" (command 0x000C) to station 10.
        // Live TPE request body: 00 08 71 C7 00 0C 00 01 FF FF (pattern number 1,
        // pattern 0xFFFF). Reply echoes both at payload words 4 and 5 (12 bytes).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Test5_EchoSingleWord_Station10_EchoesPatternNumberAndPattern()
        {
            const ushort patternNumber = 0x0001;
            const ushort pattern = 0xFFFF;

            SendOmd0Request(Station10, Request(0x000C, patternNumber, pattern));

            Assert.That(TryReceiveOmd0Reply(out Reply reply), Is.True,
                "station 10 must answer 'Echo single word'");

            AssertHeader(reply, 0x000C, Station10);
            Assert.That(reply.ByteCount, Is.EqualTo(12), "echo-single reply is 6 words = 12 bytes");
            Assert.That(reply.Words[4], Is.EqualTo(patternNumber), "reply word4 echoes the pattern number");
            Assert.That(reply.Words[5], Is.EqualTo(pattern), "reply word5 echoes the pattern");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Regression guard for the responder placement: the SAME OMD-0 request to
        // the ND-5000 (SAMSON) CPU station must ALSO be answered by the ACCP (its
        // own Test Protocol responder), reporting module type 3 = ACCP. This is
        // the station class the live machine attaches for the ND-5000; if the
        // ND-100 card only ever wired station 10 (SCSI) the SAMSON path would be
        // silent under TPE's per-station scan.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Test4_IdentifyYourself_Nd5000CpuStation_AnsweredByAccp()
        {
            // Attach a SAMSON CPU station at its default number (70 octal = 56).
            var samson = new OctobusND5000Station();
            _octobus.RegisterStation(samson);
            int samsonStation = samson.StationNumber; // 56

            SendOmd0Request(samsonStation, Request(0x0000));

            Assert.That(TryReceiveOmd0Reply(out Reply reply), Is.True,
                "the ND-5000 ACCP must answer the OMD-0 'Identify yourself'");
            AssertHeader(reply, 0x0000, samsonStation);

            // And 'Get module type' (0x001A) must report 3 = ACCP for this station.
            SendOmd0Request(samsonStation, Request(0x001A));
            Assert.That(TryReceiveOmd0Reply(out Reply moduleReply), Is.True, "ACCP must answer 'Get module type'");
            AssertHeader(moduleReply, 0x001A, samsonStation);
            Assert.That(moduleReply.Words[4], Is.EqualTo(3), "module type 3 = ACCP");
        }
    }
}
