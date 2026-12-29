//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;
using static RetroCore.Machines.ND100.Tests.NDBusDevices.HdlcSintranRig;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// Two ND HDLC cards talking to each other over a real TCP line on 127.0.0.1, both driven only
    /// through IOX, IDENT and their own ND memory in SINTRAN K's recorded order: the proof that the
    /// card really carries frames, byte for byte, in both directions.
    /// </summary>
    /// <remarks>
    /// The C# copy of nd100x tests/test_hdlc_loki_interop.c (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md
    /// section 7.4). There, an nd100x card talked to a LOKI card; here both ends are RetroCore cards,
    /// each with its own TelnetModem (A listens, B connects).
    ///
    /// 200 frames each way. Sizes and payloads come from the same fixed-seed generator as nd100x's
    /// test: 1 byte, odd lengths, the receive block edge (624 bytes), frames bigger than one receive
    /// block, the largest frame (1022 bytes); odd-numbered frames are put in send blocks of 201
    /// bytes. The first 100 each way go stop-and-wait, the rest back to back with up to 8 frames
    /// not yet taken by the peer. One frame per send list, as SINTRAN K was recorded sending.
    ///
    /// For each frame the MD5 of the payload as it stands in the SENDER's ND memory must equal the
    /// MD5 of the payload found in the RECEIVER's ND memory (read back through the receive blocks'
    /// byte counts and displacement), in order, nothing lost, repeated or extra.
    ///
    /// Also checked on every interrupt, as SINTRAN would see it: IDENT gives 150; each send ends in
    /// one level 12 reading +12 = 007505 with every list key written back 002400 + its RSOM/REOM;
    /// each received frame gives one level 13 with frame end, keys 001401 on a frame's first blocks
    /// and 001403 on its last; never list empty or overrun.
    /// </remarks>
    [TestFixture]
    public class TestNDHDLCInterop
    {
        private const int FramesPerDirection = 200;
        private const int BatchMax = 8;
        private const int TxBlockSplit = 201;

        /// <summary>
        /// +10 after a received frame: 001555, the same as nd100x since its commit 2eea19c (before
        /// it, nd100x lost carrier at device clear and gave 001515).
        /// </summary>
        private static readonly ushort RrtsAfterFrame = Oct16("1555");

        /// <summary>
        /// List End, bit 10 of +10. The ring's last entry is a new-list pointer, and a list change in the
        /// middle of a frame "will give List End interrupt" (ND-12.018.01, page II-3-11, CASE 2). So it
        /// comes on top of 001555 for a frame that begins before the end of the ring and goes on at its
        /// start, and for no other. SINTRAN does not look at this bit (HIINT, 104436 on).
        /// </summary>
        private static readonly ushort RsListEnd = Oct16("2000");

        /// <summary>Sizes that matter first, then random ones (same table as nd100x's test).</summary>
        private static readonly ushort[] SpecialSizes =
            { 1, 2, 3, 5, 7, 200, 201, 202, 402, 403, 623, 624, 625, 626, 1021, MaxFrame, MaxFrame, 1 };

        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
        }

        [Test]
        public void Md5_MatchesRfc1321TestVectors()
        {
            // The MD5 this test relies on, checked against RFC 1321 appendix A.5 (the same seven
            // vectors as nd100x tests/test_hdlc_loki_interop.c test_md5_vectors).
            Assert.That(Md5Hex(""), Is.EqualTo("d41d8cd98f00b204e9800998ecf8427e"));
            Assert.That(Md5Hex("a"), Is.EqualTo("0cc175b9c0f1b6a831c399e269772661"));
            Assert.That(Md5Hex("abc"), Is.EqualTo("900150983cd24fb0d6963f7d28e17f72"));
            Assert.That(Md5Hex("message digest"), Is.EqualTo("f96b697d7cb7938d525a2f31aaf161d0"));
            Assert.That(Md5Hex("abcdefghijklmnopqrstuvwxyz"), Is.EqualTo("c3fcd3d76192e4007dfb496cca67e13b"));
            Assert.That(Md5Hex("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"),
                Is.EqualTo("d174ab98d277d9f5a5611c2c9f419d9f"));
            Assert.That(Md5Hex("12345678901234567890123456789012345678901234567890123456789012345678901234567890"),
                Is.EqualTo("57edf4a22be3c955ac49da2e2107b67a"));
        }

        [Test]
        public void TwoCards_200FramesEachWay_PayloadMd5SameInBothMemories()
        {
            int port = FreeLoopbackPort();
            using var a = new Side("A", $"SERVER;127.0.0.1;{port}", 0x1234567u);
            using var b = new Side("B", $"CLIENT;127.0.0.1;{port}", 0x89abcdeu);

            var sw = Stopwatch.StartNew();
            while (!(a.Rig.Card.Modem.IsConnected && b.Rig.Card.Modem.IsConnected &&
                     a.Rig.Card.Modem.ClearToSend && b.Rig.Card.Modem.ClearToSend))
            {
                Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)), "the two cards' modems connect");
                a.Rig.Tick(10);
                b.Rig.Tick(10);
            }

            a.StartUp();
            b.StartUp();
            a.ReceiverSetUp();
            b.ReceiverSetUp();

            long ticks = 0;
            var run = Stopwatch.StartNew();
            while (run.Elapsed < TimeSpan.FromSeconds(120))
            {
                a.MaybeSend(b);
                b.MaybeSend(a);
                TickBoth(a, b);
                ticks++;
                if (a.RecvCount >= FramesPerDirection && b.RecvCount >= FramesPerDirection && !a.TxBusy && !b.TxBusy)
                {
                    break;
                }
                if (a.RecvCount > FramesPerDirection || b.RecvCount > FramesPerDirection)
                {
                    break;
                }
            }

            // A quiet time: anything that arrives now is extra.
            var quiet = Stopwatch.StartNew();
            while (quiet.Elapsed < TimeSpan.FromMilliseconds(300))
            {
                TickBoth(a, b);
                ticks++;
            }

            string aToB = Hex(a.CombinedSent());
            string bToA = Hex(b.CombinedSent());
            TestContext.Out.WriteLine(
                $"ticks {ticks}, {run.Elapsed.TotalSeconds:F2} s; A->B combined MD5 sent {aToB} received {Hex(b.CombinedReceived())}; " +
                $"B->A sent {bToA} received {Hex(a.CombinedReceived())}");
            TestContext.Out.WriteLine(
                "nd100x's test (same generator, same seeds) reported A->B 945ec5cb1a09bd3e67ec32136a6e5082, " +
                "B->A e357783b6b06a73b80607b683b76e821 (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md 7.4)");

            var problems = new List<string>();
            problems.AddRange(a.Problems);
            problems.AddRange(b.Problems);
            Check(problems, a.SentCount == FramesPerDirection, $"A put {a.SentCount} frames in send lists, expected {FramesPerDirection}");
            Check(problems, b.SentCount == FramesPerDirection, $"B put {b.SentCount} frames in send lists, expected {FramesPerDirection}");
            Check(problems, b.RecvCount == a.SentCount, $"B received {b.RecvCount} frames, A sent {a.SentCount}");
            Check(problems, a.RecvCount == b.SentCount, $"A received {a.RecvCount} frames, B sent {b.SentCount}");
            Check(problems, !a.TxBusy, "A's last send list finished");
            Check(problems, !b.TxBusy, "B's last send list finished");
            Check(problems, a.Level13FrameEnd == a.RecvCount, $"A: {a.Level13FrameEnd} level 13 with frame end for {a.RecvCount} frames");
            Check(problems, b.Level13FrameEnd == b.RecvCount, $"B: {b.Level13FrameEnd} level 13 with frame end for {b.RecvCount} frames");
            Check(problems, a.Level12Finished == a.TxStarts, $"A: {a.Level12Finished} finishing level 12 for {a.TxStarts} send lists");
            Check(problems, b.Level12Finished == b.TxStarts, $"B: {b.Level12Finished} finishing level 12 for {b.TxStarts} send lists");
            Check(problems, a.Level12Events == a.TxStarts, $"A: {a.Level12Events} level 12 in all for {a.TxStarts} send lists");
            Check(problems, b.Level12Events == b.TxStarts, $"B: {b.Level12Events} level 12 in all for {b.TxStarts} send lists");
            Check(problems, a.Rig.Card.DiagFramesSent == a.SentCount, $"A's card counted {a.Rig.Card.DiagFramesSent} frames sent");
            Check(problems, b.Rig.Card.DiagFramesSent == b.SentCount, $"B's card counted {b.Rig.Card.DiagFramesSent} frames sent");
            Check(problems, a.Rig.Card.DiagFramesBadFcs == 0 && b.Rig.Card.DiagFramesBadFcs == 0,
                $"frames with a bad checksum: A {a.Rig.Card.DiagFramesBadFcs}, B {b.Rig.Card.DiagFramesBadFcs}");
            Check(problems, a.Rig.Card.DiagFramesNoBuffer == 0 && b.Rig.Card.DiagFramesNoBuffer == 0,
                $"frames lost for want of a receive block: A {a.Rig.Card.DiagFramesNoBuffer}, B {b.Rig.Card.DiagFramesNoBuffer}");
            Check(problems, a.Rig.Card.DiagDropsReceiverInactive == 0 && b.Rig.Card.DiagDropsReceiverInactive == 0,
                $"line reads dropped with the receiver off: A {a.Rig.Card.DiagDropsReceiverInactive}, B {b.Rig.Card.DiagDropsReceiverInactive}");
            Check(problems, aToB == Hex(b.CombinedReceived()), $"A->B combined MD5: sent {aToB}, received {Hex(b.CombinedReceived())}");
            Check(problems, bToA == Hex(a.CombinedReceived()), $"B->A combined MD5: sent {bToA}, received {Hex(a.CombinedReceived())}");

            Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, Head(problems, 25)));
        }

        private static void TickBoth(Side a, Side b)
        {
            a.Rig.Tick();
            a.Service(b);
            b.Rig.Tick();
            b.Service(a);
        }

        private static void Check(List<string> problems, bool ok, string what)
        {
            if (!ok) problems.Add(what);
        }

        private static List<string> Head(List<string> list, int n)
        {
            var head = new List<string>(n);
            for (int i = 0; i < list.Count && i < n; i++) head.Add(list[i]);
            if (list.Count > n) head.Add($"... and {list.Count - n} more");
            return head;
        }

        private static int FreeLoopbackPort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static string Md5Hex(string s) => Hex(MD5.HashData(Encoding.ASCII.GetBytes(s)));

        private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

        /// <summary>One card and the SINTRAN driver state around it.</summary>
        private sealed class Side : IDisposable
        {
            private readonly List<(int Len, byte[] Md5)> sent = new List<(int, byte[])>();
            private readonly IncrementalHash combinedRx = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            private uint rng;
            private ushort[] txLows = Array.Empty<ushort>();

            public Side(string name, string proxy, uint seed)
            {
                Rig = new HdlcSintranRig(name, proxy);
                rng = seed;
            }

            public HdlcSintranRig Rig { get; }

            public List<string> Problems { get; } = new List<string>();

            public int SentCount => sent.Count;

            public int RecvCount { get; private set; }

            public bool TxBusy { get; private set; }

            public int TxStarts { get; private set; }

            public int Level12Events { get; private set; }

            public int Level12Finished { get; private set; }

            public int Level13FrameEnd { get; private set; }

            public void StartUp()
            {
                Rig.SintranStartUp();
                Expect(Rig.Rd(RDCR) == 0, "start-up: +16 reads 0 after INITIALIZE");
                Expect(Rig.Mem[RecParam + 6] == Oct16("102164"), "start-up: INITIALIZE wrote back 0102164");
                Expect(!Rig.Level(12) && !Rig.Level(13), "start-up: no interrupt");
            }

            public void ReceiverSetUp()
            {
                Rig.SintranReceiverStart();
                Expect(Rig.Rd(RDCR) == 0, "rx set-up: +16 reads 0 after RECEIVER START");
                Rig.Wr(WRTC, Oct16("1734"));
                Expect(Rig.Level(13), "rx set-up: one level 13 for the modem status change");
                if (Rig.Level(13))
                {
                    Rig.Ident(13);
                }
                Rig.Rd(RRTS);
                Rig.Wr(WRTC, Oct16("1734"));
                Expect(!Rig.Level(13), "rx set-up: no level 13 after the second 001734");
            }

            public void MaybeSend(Side peer)
            {
                if (TxBusy || sent.Count >= FramesPerDirection) return;
                int window = sent.Count < FramesPerDirection / 2 ? 1 : BatchMax;
                if (sent.Count - peer.RecvCount >= window) return;

                int index = sent.Count;
                int len = FrameSize(index);
                byte[] payload = new byte[len];
                for (int i = 0; i < len; i++)
                {
                    payload[i] = (byte)XorShift32();
                }
                int split = (index % 2) == 1 ? TxBlockSplit : MaxFrame;
                txLows = Rig.SintranPutSendList(payload, split);

                // The MD5 is taken from what now stands in the sender's ND memory, block by block.
                using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
                for (int e = 0; e < txLows.Length; e++)
                {
                    uint at = Bank(TxBank) + TxList + (uint)e * 4;
                    uint count = Rig.Mem[at + 1];
                    uint buf = Rig.EntryAddress(at);
                    for (uint i = 0; i < count; i++)
                    {
                        md5.AppendData(new[] { Rig.MemByte(buf, i) });
                    }
                }
                sent.Add((len, md5.GetHashAndReset()));

                Expect(Rig.Rd(RDCR) == 0, "send: +16 reads 0 after TRANSMITTER START");
                Rig.Wr(WTTC, Oct16("1134"));
                TxBusy = true;
                TxStarts++;
            }

            public void Service(Side peer)
            {
                if (Rig.Level(13)) OnLevel13(peer);
                if (Rig.Level(12)) OnLevel12();
            }

            public byte[] CombinedSent()
            {
                using var m = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
                for (int i = 0; i < sent.Count; i++) m.AppendData(sent[i].Md5);
                return m.GetHashAndReset();
            }

            public byte[] CombinedReceived() => combinedRx.GetCurrentHash();

            public void Dispose()
            {
                combinedRx.Dispose();
                Rig.Dispose();
            }

            private void OnLevel12()
            {
                Expect(Rig.Ident(12) == IdentCode, "level 12: IDENT gives 150");
                ushort rtts = Rig.Rd(RTTS);
                Level12Events++;
                if ((rtts & TsFinished) == 0)
                {
                    Expect(false, $"level 12 before the send list ended (+12 = {O(rtts)})");
                    return;
                }
                Level12Finished++;
                Expect(rtts == Oct16("7505"), $"level 12 at list end: +12 = {O(rtts)}, expected 007505");
                for (int e = 0; e < txLows.Length; e++)
                {
                    ushort key = Rig.SendKey(e);
                    Expect(key == (ushort)(KeySent | txLows[e]),
                        $"send list entry {e} key {O(key)}, expected {O(KeySent | txLows[e])}");
                }
                TxBusy = false;
            }

            private void OnLevel13(Side peer)
            {
                Expect(Rig.Ident(13) == IdentCode, "level 13: IDENT gives 150");
                ushort rrts = Rig.Rd(RRTS);
                Expect((rrts & (RsListEmpty | RsOverrun)) == 0,
                    $"level 13: +10 = {O(rrts)} reports list empty or overrun (frames would be lost)");
                if ((rrts & RsFrameEnd) != 0)
                {
                    Level13FrameEnd++;
                    ushort expected = RrtsAfterFrame;
                    if (Harvest(peer)) expected |= RsListEnd;
                    Expect(rrts == expected, $"level 13 after a frame: +10 = {O(rrts)}, expected {O(expected)}");
                }
                else
                {
                    Expect(false, $"level 13 without frame end: +10 = {O(rrts)}");
                }
                Rig.Wr(WRTC, Oct16("1734"));
            }

            // True when a frame taken now ran over the end of the ring.
            private bool Harvest(Side peer)
            {
                bool overTheEnd = false;
                while (true)
                {
                    var keys = new List<ushort>();
                    uint first = Rig.RxCursor;
                    byte[]? got = Rig.TakeFrame(keys);
                    if (got == null) return overTheEnd;
                    if (first + (uint)keys.Count > RxRing) overTheEnd = true;

                    for (int k = 0; k < keys.Count; k++)
                    {
                        ushort expect = (ushort)(KeyFullRx | (k + 1 == keys.Count ? 3 : 1));
                        Expect(keys[k] == expect,
                            $"frame {RecvCount} block {k}: receive key {O(keys[k])}, expected {O(expect)}");
                    }

                    byte[] digest = MD5.HashData(got);
                    combinedRx.AppendData(digest);
                    int index = RecvCount;
                    RecvCount++;
                    if (index >= peer.sent.Count)
                    {
                        Expect(false, $"frame {index} arrived that the peer never sent (extra or repeated)");
                        continue;
                    }
                    Expect(got.Length == peer.sent[index].Len,
                        $"frame {index}: {got.Length} bytes received, {peer.sent[index].Len} sent");
                    Expect(Hex(digest) == Hex(peer.sent[index].Md5),
                        $"frame {index} ({peer.sent[index].Len} bytes): MD5 sent {Hex(peer.sent[index].Md5)} received {Hex(digest)}");
                }
            }

            private int FrameSize(int index)
            {
                if (index < SpecialSizes.Length) return SpecialSizes[index];
                if (index % 25 == 0) return MaxFrame;
                return (int)(1 + XorShift32() % MaxFrame);
            }

            private uint XorShift32()
            {
                uint x = rng;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                rng = x;
                return x;
            }

            private void Expect(bool ok, string what)
            {
                if (!ok && Problems.Count < 200) Problems.Add($"{Rig.Name}: {what}");
            }
        }
    }
}
