//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100EthIIHleStartNetReplyTests.cs
// PURPOSE: Pin the Ethernet II HLE card's START-NET directory reply record to
//          the oracle wire capture, WITHOUT a 12-minute SINTRAN boot.
//
//   Unlike the conn-to accept (which edits the received message in place), the
//   start-net directory reply is FRESHLY COMPOSED: the card receives a large
//   0x0400 directory query and answers with a small, different 0x054A record in
//   a separate buffer. Proven by the capture (ETHII-HLE-PROTOCOL-SPEC.md
//   "CORRECTION 2026-08-10d") and the firmware CSEVENTS decode (P2 @0xcbcc,
//   senders A @0xdc5c / B @0xdeec; skill nd-ethernet-ii sec 8f).
//
//   THE ROUND-1 CAPTURE (card port 4, oracle log lines 239-245):
//     recv @0x1D30 [0x0400][0x0024]{...8 params, 36 bytes...}   directory QUERY
//     send @0x1E30 [0x054A][0x0008]{0x0102:0x45B8}{0x0202:0x2648}  the REPLY
//   0x45B8 = 17848 = D2XX, echoed verbatim from the query (the SECOND system).
//   0x2648 = 9800 = the card's own sysid, stamped from identity (never a literal).
//
//   This builds the record in a bare card and asserts every word, so a future
//   edit that drifts from the wire fails instantly here instead of only showing
//   up as a dead boot. No machine, no disk image, no 68K - milliseconds, NOT
//   [Explicit].
// ============================================================================

using RetroCore.Buses.NDBus; // NDBusEthernetIIHle
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100EthIIHleStartNetReplyTests
    {
        // Round-1 golden values from the oracle capture.
        private const ushort Header0x054A = 0x054A;   // serial 5 | service 0x4A (XSDSY)
        private const ushort EchoedSysno = 0x45B8;    // 17848 = D2XX, echoed from the query
        private const ushort OwnSysid0 = 0x2648;      // 9800 = thumbwheel-0 sysid

        // Send-descriptor test inputs. handle is the live XFRRE handle (MESAD) of the received query; magA/magD
        // are the sender magic threaded live from XFMST(A=0xFFFF).
        private const ushort TestHandle = 0xE385;
        private const ushort TestMagA = 0x0064;   // node 100 (kernel), from the capture's XFSND(A=0x0064)
        private const ushort TestMagD = 0x0271;
        private const int DescStride = 12;        // bytes per PIOCOS block (6 words)

        /// <summary>Read reply word <paramref name="word"/> (0..5) from the card's start-net reply buffer.</summary>
        private static ushort ReplyWord(NDBusEthernetIIHle card, int word)
            => card.DebugPeekDramWord(NDBusEthernetIIHle.SN_REPLY_BUF + (uint)(word * 2));

        /// <summary>Read send-descriptor <paramref name="index"/> word <paramref name="word"/> (0..5).</summary>
        private static ushort DescWord(NDBusEthernetIIHle card, int index, int word)
            => card.DebugPeekDramWord(NDBusEthernetIIHle.SN_DESC_ARRAY + (uint)(index * DescStride) + (uint)(word * 2));

        [Test]
        public void BuildStartNetDirectoryReply_MatchesTheRound1Capture()
        {
            var card = new NDBusEthernetIIHle(0);
            ushort ownSysid = card.OwnSysid; // 9800 = 0x2648 for thumbwheel 0

            int len = card.BuildStartNetDirectoryReply(Header0x054A, EchoedSysno, ownSysid);

            Assert.That(len, Is.EqualTo(12), "reply is 6 words = 12 bytes -> the XFWRI length");
            Assert.That(ReplyWord(card, 0), Is.EqualTo(Header0x054A), "word0 = XROUT header 0x054A");
            Assert.That(ReplyWord(card, 1), Is.EqualTo((ushort)0x0008), "word1 = param byte length 8");
            Assert.That(ReplyWord(card, 2), Is.EqualTo((ushort)0x0102), "word2 = param 1, len 2");
            Assert.That(ReplyWord(card, 3), Is.EqualTo(EchoedSysno), "word3 = echoed second-system number");
            Assert.That(ReplyWord(card, 4), Is.EqualTo((ushort)0x0202), "word4 = param 2, len 2");
            Assert.That(ReplyWord(card, 5), Is.EqualTo(OwnSysid0), "word5 = the card's own sysid");
        }

        [Test]
        public void BuildStartNetDirectoryReply_StampsOwnSysidPerThumbwheel()
        {
            // The reply must carry the card's OWN sysid, node-invariantly (9800 + thumbwheel), never a literal.
            for (byte tw = 0; tw < 4; tw++)
            {
                var card = new NDBusEthernetIIHle(tw);
                card.BuildStartNetDirectoryReply(Header0x054A, EchoedSysno, card.OwnSysid);
                Assert.That(ReplyWord(card, 5), Is.EqualTo((ushort)(9800 + tw)), $"tw{tw} own sysid in word5");
                // The echoed second-system number is verbatim, independent of our identity.
                Assert.That(ReplyWord(card, 3), Is.EqualTo(EchoedSysno), $"tw{tw} echoed sysno unchanged");
            }
        }

        [Test]
        public void BuildStartNetReplyDescriptors_MatchTheXfsmcSendRecipe()
        {
            var card = new NDBusEthernetIIHle(0);
            card.BuildStartNetReplyDescriptors(TestHandle, TestMagA, TestMagD);

            // Descriptor #0 - XFSCM (8): set the received directory query current; handle threaded live.
            Assert.That(DescWord(card, 0, 0), Is.EqualTo((ushort)0x0008), "desc0 T must be XFSCM (8)");
            Assert.That(DescWord(card, 0, 1), Is.EqualTo(TestHandle), "desc0 A must be the live handle");
            Assert.That(DescWord(card, 0, 2), Is.EqualTo((ushort)0x0000), "desc0 D");
            Assert.That(DescWord(card, 0, 3), Is.EqualTo((ushort)0x0000), "desc0 X");
            Assert.That(DescWord(card, 0, 4), Is.EqualTo((ushort)0x0000), "desc0 uaddrHi");
            Assert.That(DescWord(card, 0, 5), Is.EqualTo((ushort)0x0000), "desc0 uaddrLo");

            // Descriptor #1 - XFWRI (7): overwrite the current message with the whole 12-byte reply at disp 0.
            Assert.That(DescWord(card, 1, 0), Is.EqualTo((ushort)0x0007), "desc1 T must be XFWRI (7)");
            Assert.That(DescWord(card, 1, 1), Is.EqualTo((ushort)0x0000), "desc1 A");
            Assert.That(DescWord(card, 1, 2), Is.EqualTo((ushort)12), "desc1 D must be length 12 (the whole record)");
            Assert.That(DescWord(card, 1, 3), Is.EqualTo((ushort)0x0000), "desc1 X must be displacement 0");
            Assert.That(DescWord(card, 1, 4), Is.EqualTo((ushort)(NDBusEthernetIIHle.SN_REPLY_BUF >> 16)), "desc1 uaddrHi");
            Assert.That(DescWord(card, 1, 5), Is.EqualTo((ushort)(NDBusEthernetIIHle.SN_REPLY_BUF & 0xFFFF)), "desc1 uaddrLo");

            // Descriptor #2 - XFSND|XFSEC (0x020C): send SECURE to the sender magic (from XFMST).
            Assert.That(DescWord(card, 2, 0), Is.EqualTo((ushort)0x020C), "desc2 T must be XFSND|XFSEC (0x020C)");
            Assert.That(DescWord(card, 2, 1), Is.EqualTo(TestMagA), "desc2 A must be sender magic high");
            Assert.That(DescWord(card, 2, 2), Is.EqualTo(TestMagD), "desc2 D must be sender magic low");
            Assert.That(DescWord(card, 2, 3), Is.EqualTo((ushort)0x0000), "desc2 X");
            Assert.That(DescWord(card, 2, 4), Is.EqualTo((ushort)0x0000), "desc2 uaddrHi");
            Assert.That(DescWord(card, 2, 5), Is.EqualTo((ushort)0x0000), "desc2 uaddrLo");
        }

        [Test]
        public void ParseXrout_HeaderAndIntParams_OnTheReplyRecord()
        {
            // The round-1 reply record, message-buffer form (word0 header, word1 param byte-length, then params).
            byte[] rec = { 0x05, 0x4A, 0x00, 0x08, 0x01, 0x02, 0x45, 0xB8, 0x02, 0x02, 0x26, 0x48 };

            Assert.That(NDBusEthernetIIHle.ParseXroutHeader(rec), Is.EqualTo((ushort)0x054A), "header = serial5|svc0x4A");

            Assert.That(NDBusEthernetIIHle.TryGetXroutIntParam(rec, 1, out ushort p1), Is.True, "int param 1 present");
            Assert.That(p1, Is.EqualTo((ushort)0x45B8), "param 1 = remote sysno (D2XX)");
            Assert.That(NDBusEthernetIIHle.TryGetXroutIntParam(rec, 2, out ushort p2), Is.True, "int param 2 present");
            Assert.That(p2, Is.EqualTo((ushort)0x2648), "param 2 = own sysid (9800)");
            Assert.That(NDBusEthernetIIHle.TryGetXroutIntParam(rec, 3, out _), Is.False, "param 3 absent");
        }

        [Test]
        public void ParseXrout_SkipsStringParams_WordAligned()
        {
            // A record with a string param (byte0 negative = 0xFF = -1 => string param 1) of odd length 3,
            // word-aligned with a pad byte, followed by int param 2. The walk must skip the padded string.
            // header 0x0100, byteLen = 2(tag)+4(str "ABC"+pad)+2(tag)+2(val) = 10 = 0x000A.
            byte[] rec = { 0x01, 0x00, 0x00, 0x0A, 0xFF, 0x03, (byte)'A', (byte)'B', (byte)'C', 0x00, 0x02, 0x02, 0x45, 0xB8 };

            Assert.That(NDBusEthernetIIHle.TryGetXroutIntParam(rec, 2, out ushort v), Is.True, "int param 2 found past the string");
            Assert.That(v, Is.EqualTo((ushort)0x45B8), "param 2 value read after skipping the padded string");
        }

        [Test]
        public void SnAccumulate_AddsRemote_DedupsAndFiltersOwn()
        {
            var card = new NDBusEthernetIIHle(0); // OwnSysid = 9800 = 0x2648
            card.SnResetRemotes();

            // A [0x0100] node record carrying the remote sysno as int param 2 (D2XX = 0x45B8).
            byte[] node = { 0x01, 0x00, 0x00, 0x04, 0x02, 0x02, 0x45, 0xB8 };
            Assert.That(card.SnAccumulateFromRecord(node), Is.True, "first sight of the remote is added");
            Assert.That(card.SnRemoteCount, Is.EqualTo(1));
            Assert.That(card.SnGetRemote(0), Is.EqualTo((ushort)0x45B8));

            // A repeat is idempotent (dedup) - real ND machines retransmit everything.
            Assert.That(card.SnAccumulateFromRecord(node), Is.False, "duplicate not re-added");
            Assert.That(card.SnRemoteCount, Is.EqualTo(1));

            // Our own sysid must never be recorded as a remote.
            byte[] ownRec = { 0x01, 0x00, 0x00, 0x04, 0x02, 0x02, 0x26, 0x48 };
            Assert.That(card.SnAccumulateFromRecord(ownRec), Is.False, "own sysid filtered");
            Assert.That(card.SnRemoteCount, Is.EqualTo(1));
        }

        [Test]
        public void ClassifyPortLetter_TheStartLetterIsAnsweredWhateverItsServiceCode()
        {
            // Headers and lengths from the card's own receive log (2026-11-23): X-C sends the op1 START
            // letter as 0x0154 after RT ENNS0, and as 0x0141 when START-NETWORK-SERVER starts ENNS0 itself.
            // The real 68000 card answers 0x0141 (ETHII-ORACLE-STARTNET-CAPTURE-2026-08-09.log, 11:59:49.450).
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE385, 0x0154, 0x0018, 0x001C),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.StartNetRecord));
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE385, 0x0141, 0x0018, 0x001C),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.StartNetRecord), "the letter X-C sends when it starts ENNS0 itself");
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE385, 0x0441, 0x0024, 0x0028),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.RouteDefine));
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE385, 0x0100, 0x000C, 0x0010),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.StartNetRecord), "a node record (a reply, status 0)");
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE39A, 0x0500, 0x0006, 0x000A),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.Drain), "another reply is not read");
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE39A, 0x0081, 0x2648, 0x000A),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.ServerParams), "XROUT's 0x0081 letter is not a start-net record (word 1 is no length); the firmware answers it (see ServerParamsLetter_IsAnsweredWithHeaderAndServerName)");
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0x0000, 0x0141, 0x0018, 0x001C),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.Empty), "no message handle = nothing received");
        }

        [Test]
        public void StartNetAckHeader_KeepsTheLetterSerialAndClearsTheStatus()
        {
            // Firmware op1 arm (@0xCDC8): clr.b status - the serial number byte stays.
            Assert.That(NDBusEthernetIIHle.StartNetAckHeader(0x0141), Is.EqualTo((ushort)0x0100));
            Assert.That(NDBusEthernetIIHle.StartNetAckHeader(0x0154), Is.EqualTo((ushort)0x0100));
            Assert.That(NDBusEthernetIIHle.StartNetAckHeader(0x0354), Is.EqualTo((ushort)0x0300), "serial 3 stays serial 3");
        }

        /// <summary>
        /// Start-net op1 ack, from the firmware op switch (0xCDF0, carved 2026-11-23): the reply is the letter's
        /// 4-byte header with the status byte cleared and the length word as received, and no parameters.
        /// Measured on the firmware card the same day: X-C's buffer after the ack holds [0x0100][0x0018] with
        /// its 0x27 end mark at byte 4, a 4-byte message. The native card wrote only the 2-byte header word,
        /// so X-C got a 2-byte message ([0x0100][0x2718], end mark at byte 2), and XROUT then kept D2XX with
        /// next hop 0 instead of 17848 and refused conn-to d102.
        /// </summary>
        [Test]
        public void StartNetOp1Ack_IsTheFourByteHeaderWithStatusCleared()
        {
            var card = new NDBusEthernetIIHle(0);
            card.WriteStartNetOp1Ack(0x0141, 0x0018);
            card.BuildStartNetOp1AckDescriptors(TestHandle, TestMagA, TestMagD);
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.SN_ACK_BUF + 0), Is.EqualTo((ushort)0x0100), "header: serial 1, status 0");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.SN_ACK_BUF + 2), Is.EqualTo((ushort)0x0018), "length word as received");
            Assert.That(DescWord(card, 1, 2), Is.EqualTo((ushort)4), "XFWRI writes 4 bytes, so the message is 4 bytes long");
        }

        /// <summary>
        /// DEF-NETWORK-CONN reply (op2), from the firmware op switch (0xCE00): the letter's header with the
        /// status byte cleared, the length word as received, then one parameter {0x11: own sysid} - 8 bytes.
        /// The firmware card's reply as X-C sees it is [0x0400][0x0024][0x1102][0x2648] with the end mark at
        /// byte 8. The native card used to send 40 bytes copied from X-C's buffer, including old words after
        /// byte 8 that looked like parameters 0x27 and 0x03.
        /// </summary>
        [Test]
        public void RouteDefineReply_IsHeaderPlusOwnSysid()
        {
            var card = new NDBusEthernetIIHle(0);
            int bytes = card.BuildRouteDefineDirectoryReply(0x0441, 0x0024, 0x2648);
            card.BuildRouteReplyDescriptors(TestHandle, TestMagA, TestMagD);
            Assert.That(bytes, Is.EqualTo(8), "header + one 4-byte parameter");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.ROUTE_REPLY_BUF + 0), Is.EqualTo((ushort)0x0400), "serial 4, status 0");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.ROUTE_REPLY_BUF + 2), Is.EqualTo((ushort)0x0024), "length word as received");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.ROUTE_REPLY_BUF + 4), Is.EqualTo((ushort)0x1102), "param tag 0x11, length 2");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.ROUTE_REPLY_BUF + 6), Is.EqualTo((ushort)0x2648), "own sysid");
            Assert.That(DescWord(card, 1, 2), Is.EqualTo((ushort)8), "XFWRI writes the 8 bytes");
        }

        /// <summary>
        /// XROUT's server-parameter letter 0x0081 (<c>0081 2648 0270 00C8 0032</c>, 10 bytes, sent to the card
        /// right after start-net) is a REQUEST the firmware answers (class-1 handler 0xD1FC..0xD2F4, carved
        /// 2026-11-23): it keeps word 1 as its own sysid (0x1E222), checks word 2 (0x0270) is at most 0x514,
        /// clears the status byte and marks the server up (0x1E224 = 1), then sends back the letter's 4-byte
        /// header plus the 9-byte server name "*XM-ENNS0" (0x1E210, from ROM 0x2D282 with the PIOC number added
        /// to the last character). The oracle device log shows that multicall: XFSCM, XFWRI 4 bytes at 0,
        /// XFWRI 9 bytes from 0x1E210 appended, XFSND|XFSEC to the sender. The native card dropped the letter,
        /// and XROUT then kept the server and D2XX entries that refuse conn-to d102.
        /// </summary>
        [Test]
        public void ServerParamsLetter_IsAnsweredWithHeaderAndServerName()
        {
            Assert.That(NDBusEthernetIIHle.ClassifyPortLetter(0xE39A, 0x0081, 0x2648, 0x000A),
                Is.EqualTo(NDBusEthernetIIHle.PortLetterKind.ServerParams), "the 0x0081 letter is answered, not drained");

            var card = new NDBusEthernetIIHle(0);
            int bytes = card.BuildServerParamsReply(0x0081, 0x2648, 0x0270);
            Assert.That(bytes, Is.EqualTo(13), "4-byte header + 9-byte name");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.SERVER_REPLY_BUF + 0), Is.EqualTo((ushort)0x0000), "status byte cleared");
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.SERVER_REPLY_BUF + 2), Is.EqualTo((ushort)0x2648), "word 1 as received");
            byte[] name = { 0x2A, 0x58, 0x4D, 0x2D, 0x45, 0x4E, 0x4E, 0x53, 0x30 }; // "*XM-ENNS0"
            byte[] sent = card.DebugPeekDramBytes(NDBusEthernetIIHle.SERVER_REPLY_BUF + 4, name.Length);
            for (int i = 0; i < name.Length; i++)
                Assert.That(sent[i], Is.EqualTo(name[i]), $"name byte {i}");

            Assert.That(card.BuildServerParamsReply(0x0081, 0x2648, 0x0515), Is.EqualTo(13));
            Assert.That(card.DebugPeekDramWord(NDBusEthernetIIHle.SERVER_REPLY_BUF + 0), Is.EqualTo((ushort)0x002B), "word 2 above 0x514: status 0x2B");
        }

        /// <summary>
        /// The firmware sends its 0x0081 answer FROM the port the letter came in on: its multicall at
        /// 0x1D38A ends with XFSND|SEC (0x020C) A=0x0064 D=0x032F X=0x0005, and 5 is the port its XFRRE
        /// parked on (oracle device log 2026-11-23). X of XFSND is the sending port; 0 would mean the task's
        /// default port, which is not the server port XROUT addressed.
        /// </summary>
        [Test]
        public void ServerParamsAnswer_IsSentFromTheServerPort()
        {
            var card = new NDBusEthernetIIHle(0);
            card.BuildServerParamsReplyDescriptors(TestHandle, TestMagA, TestMagD, 5);
            Assert.That(DescWord(card, 3, 0), Is.EqualTo((ushort)0x020C), "desc3 T = XFSND|XFSEC");
            Assert.That(DescWord(card, 3, 1), Is.EqualTo(TestMagA), "desc3 A = sender magic high");
            Assert.That(DescWord(card, 3, 2), Is.EqualTo(TestMagD), "desc3 D = sender magic low");
            Assert.That(DescWord(card, 3, 3), Is.EqualTo((ushort)5), "desc3 X = the server port the letter came in on");
        }
    }
}
