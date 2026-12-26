//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The ACCP control-store link - the piece that makes the octobus controller's
    /// <c>LOAD-CONTROL-STORE</c> actually land microwords in an ND-5000 instead of a stub.
    /// <para>
    /// These tests replay the exact register sequence carved from the firmware
    /// (NDInsight <c>SINTRAN/ND5000/ACCP-COMPLETE-REFERENCE.md</c> sections 2.4l / 2.4n,
    /// routines <c>0x741E</c>, <c>0x76E6</c>, <c>0x7776</c>, <c>0x775A</c>, <c>0x77B6</c>).
    /// They run in milliseconds; booting the real firmware to reach the same code takes about
    /// twenty minutes, so the fast path is where the protocol gets pinned down and the slow
    /// boot is kept for confirming it end to end.
    /// </para>
    /// <para>
    /// WHY THIS MATTERS: <c>0x660000</c> bit 0 - "control-store operation OK" - was previously
    /// held LOW by a stub, on purpose, so the card reported "no ND-5000 present" rather than
    /// fabricating a pass. The point of these tests is that the bit is now EARNED: it is set
    /// only when a full 128-bit microword really reached the sink.
    /// </para>
    /// </summary>
    [TestFixture]
    public class Nd5000ControlStoreLinkTests
    {
        /// <summary>Records what the ND-5000 side was asked to store.</summary>
        private sealed class RecordingSink : IControlStoreSink
        {
            public readonly List<(int Address, ulong Hi, ulong Lo)> Writes =
                new List<(int, ulong, ulong)>();

            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo)
            {
                Writes.Add((address, hi, lo));
            }

            /// <summary>Serves read-back from what was actually stored, newest write winning.</summary>
            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                for (int i = Writes.Count - 1; i >= 0; i--)
                {
                    if (Writes[i].Address == address)
                    {
                        hi = Writes[i].Hi;
                        lo = Writes[i].Lo;
                        return true;
                    }
                }
                hi = 0;
                lo = 0;
                return false;
            }
        }

        /// <summary>The eight words the firmware shifts out, distinct so order is observable.</summary>
        private static readonly ushort[] Microword =
        {
            0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0xF001
        };

        /// <summary>
        /// Writes one microword the way the firmware does - ROM <c>0x73B2</c>.
        /// </summary>
        /// <param name="link">
        /// The link under test.
        /// </param>
        /// <param name="address">
        /// Control-store address to write.
        /// </param>
        /// <param name="words">
        /// The eight words of the microword.
        /// </param>
        /// <remarks>
        /// <b>REPLACED 2026-08-31.</b> This used to open the <c>0x330000</c> gate and finish with
        /// <c>0x0018</c>. That sequence is not in the ROM: <c>0x73B2</c> writes with WCS and never
        /// touches the gate, and <c>0x0018</c> is AMIRCK, the READ strobe belonging to
        /// <c>0x741E</c>. The fabricated version was carried separately by four fixtures, so the
        /// model got fitted to it four times; the real one now lives once, in
        /// <see cref="AccpControlStoreSequences"/>.
        /// </remarks>
        private static void WriteOneMicroword(Nd5000ControlStoreLink link, ushort address, ushort[] words)
        {
            AccpControlStoreSequences.WriteOneMicroword(link, address, words);
        }

        /// <summary>
        /// Emits the <c>0x2018</c> operation exactly as ROM <c>0x773A</c> drives it: shift the
        /// eight words out UNGATED via <c>0x7776</c>, then issue the command. No gate, no address,
        /// no status check - the three things the <c>0x0018</c> path does and this one does not.
        /// </summary>
        private static void LoadMirRegister(Nd5000ControlStoreLink link, ushort[] words)
        {
            for (int w = 0; w < words.Length; w++)
            {
                link.WriteData(words[w]);
                for (int c = 0; c < 8; c++)
                {
                    link.WriteCommand(Nd5000ControlStoreLink.ClockA);
                    link.WriteCommand(Nd5000ControlStoreLink.ClockB);
                }
            }

            link.WriteCommand(Nd5000ControlStoreLink.CommandOperation); // 0x2018
        }

        /// <summary>
        /// <c>0x2018</c> loads the MIR and must NOT write the control store.
        /// </summary>
        /// <remarks>
        /// <para><b>This test exists because the two commands were conflated, and the conflation
        /// was invisible.</b></para>
        /// Both were routed to the same commit, so every <c>0x2018</c> wrote control-store address
        /// 0 - several hundred times per boot. Nothing failed: the read-back verify still matched,
        /// because it read back the same slot that had just been overwritten. The only externally
        /// visible symptom was a wrong CLAIM ("booting the card loads 281 microwords"), which is
        /// why the guard here is an assertion about the sink being UNTOUCHED rather than about any
        /// value being right.
        /// </remarks>
        [Test]
        public void MirOperation_LoadsTheRegister_AndNeverTouchesTheControlStore()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            LoadMirRegister(link, Microword);

            Assert.Multiple(() =>
            {
                Assert.That(link.MirLoaded, Is.True, "0x2018 must load the MIR");
                Assert.That(link.MirLoads, Is.EqualTo(1), "exactly one MIR load");
                Assert.That(link.MirHi, Is.EqualTo(0x1122334455667788UL),
                    "words 0-3 form the high 64 bits, word 0 most significant");
                Assert.That(link.MirLo, Is.EqualTo(0x99AABBCCDDEEF001UL),
                    "words 4-7 form the low 64 bits");

                Assert.That(sink.Writes.Count, Is.Zero,
                    "THE POINT: an operation with no address cannot write addressed storage. If "
                    + "this fails, 0x2018 is being committed to the control store again");
                Assert.That(link.MicrowordsWritten, Is.Zero,
                    "and it must not be counted as a control-store write");
            });
        }

        /// <summary>
        /// The read-back verify serves whichever thing was last operated on - the firmware uses
        /// ONE verify sequence for both commands.
        /// </summary>
        [Test]
        public void Verify_ReadsBackTheMir_AfterAMirLoad_AndTheStore_AfterAWrite()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            // A control-store write first, so the two sources hold DIFFERENT values - otherwise
            // this test would pass whichever one the read-back happened to serve.
            ushort[] stored = { 0xAAAA, 0xBBBB, 0xCCCC, 0xDDDD, 0xEEEE, 0xFFFF, 0x1111, 0x2222 };
            WriteOneMicroword(link, 0x0044, stored);

            LoadMirRegister(link, Microword);

            link.WriteCommand(Nd5000ControlStoreLink.CommandVerify);
            for (int w = 0; w < Microword.Length; w++)
            {
                link.WriteCommand(Nd5000ControlStoreLink.CommandShiftInWord);
                Assert.That(link.ReadData(), Is.EqualTo(Microword[w]),
                    $"after a MIR load, verify word {w} must come from the MIR");
            }

            // Now write the store again and confirm the read-back switches back.
            WriteOneMicroword(link, 0x0044, stored);
            link.WriteCommand(Nd5000ControlStoreLink.CommandVerify);
            for (int w = 0; w < stored.Length; w++)
            {
                link.WriteCommand(Nd5000ControlStoreLink.CommandShiftInWord);
                Assert.That(link.ReadData(), Is.EqualTo(stored[w]),
                    $"after an addressed write, verify word {w} must come from the control store");
            }
        }

        /// <summary>
        /// NEGATIVE: a short shift must not produce a MIR. Padding a partial register with zeros
        /// would hide a protocol misunderstanding behind a plausible-looking value.
        /// </summary>
        [Test]
        public void MirOperation_WithTooFewWordsShifted_LoadsNothing()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            link.WriteData(0x1234);
            link.WriteData(0x5678);
            link.WriteCommand(Nd5000ControlStoreLink.CommandOperation);

            Assert.Multiple(() =>
            {
                Assert.That(link.MirLoaded, Is.False, "two words are not a 128-bit microword");
                Assert.That(link.MirLoads, Is.Zero, "and it must not be counted as a load");
                Assert.That(sink.Writes.Count, Is.Zero, "and nothing may reach the control store");
            });
        }

        /// <summary>
        /// The whole point: a full sequence puts one 128-bit microword at the addressed slot,
        /// assembled from the eight staged words most-significant first.
        /// </summary>
        [Test]
        public void FullSequence_WritesOneMicrowordAtTheAddressedSlot()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            WriteOneMicroword(link, 0x0123, Microword);

            Assert.That(sink.Writes.Count, Is.EqualTo(1), "exactly one microword must be stored");
            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes[0].Address, Is.EqualTo(0x0123), "the address phase latches the slot");
                Assert.That(sink.Writes[0].Hi, Is.EqualTo(0x1122334455667788UL),
                    "words 0-3 form the high 64 bits, word 0 most significant");
                Assert.That(sink.Writes[0].Lo, Is.EqualTo(0x99AABBCCDDEEF001UL),
                    "words 4-7 form the low 64 bits");
            });
        }

        /// <summary>
        /// The status bit the firmware tests at <c>0x741E:744E</c>. It must be EARNED - low
        /// before anything is written, high only after a complete microword lands.
        /// </summary>
        [Test]
        public void OperationOkBit_IsLowUntilAMicrowordActuallyLands()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            Assert.That(link.Status & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Zero,
                "before any operation the card must report NOT OK - that is what 'no ND-5000' looks like");

            WriteOneMicroword(link, 0x0010, Microword);

            Assert.That(link.Status & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Not.Zero,
                "after a complete microword the operation-OK bit is set");
        }

        /// <summary>
        /// NEGATIVE: a short sequence must NOT report success. This is the test that stops the
        /// link from becoming the very thing the stub was written to avoid - a fabricated pass.
        /// </summary>
        [Test]
        public void ShortSequence_ReportsFailureAndStoresNothing()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            link.WriteData(0x0200);
            link.WriteLatch(Nd5000ControlStoreLink.GateBit);

            // Only three of the eight words - the firmware was interrupted mid-shift.
            for (int w = 0; w < 3; w++) { link.WriteData(Microword[w]); }

            link.WriteCommand(Nd5000ControlStoreLink.CommandReadReclockMir);
            link.WriteLatch(0);

            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes.Count, Is.Zero, "an incomplete microword must not be stored");
                Assert.That(link.Status & Nd5000ControlStoreLink.StatusOperationOkBit, Is.Zero,
                    "and it must report the error the firmware expects, not a fabricated OK");
            });
        }

        /// <summary>
        /// The address-phase word must not leak into the microword as word 0.
        /// </summary>
        /// <remarks>
        /// <b>RENAMED 2026-08-31.</b> This was <c>NinthGatedWord_IsTheAddress_NotMicrowordContent</c>,
        /// after a model that no longer exists: there is no ninth gated word, and a write opens no
        /// gate at all. The address travels through the SAME <c>0x550000</c> port as the microword
        /// halves during the address phase at ROM <c>0x76E6</c>, so the hazard the test guards
        /// against is real and unchanged - only the story about where the address comes from was
        /// wrong. Getting it wrong still shifts every microword by one word.
        /// </remarks>
        [Test]
        public void AddressPhaseWord_DoesNotBecomeMicrowordWordZero()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            WriteOneMicroword(link, 0x0ABC, Microword);

            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes[0].Address, Is.EqualTo(0x0ABC));
                Assert.That(sink.Writes[0].Hi, Is.EqualTo(0x1122334455667788UL),
                    "the address-phase word must NOT become microword word 0");
            });
        }

        /// <summary>
        /// The address is masked into the control store's 16384-word space. The firmware passes
        /// <c>parameter + 0x3FF0</c>, so values near the top of the space are the normal case,
        /// and anything wider must not index out of the store.
        /// </summary>
        [Test]
        public void Address_IsMaskedIntoTheControlStoreSpace()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            WriteOneMicroword(link, 0xC001, Microword);   // beyond 16384

            Assert.That(sink.Writes[0].Address, Is.EqualTo(0xC001 & 0x3FFF),
                "the address must be masked into the 16384-word control store, not passed through");
            Assert.That(sink.Writes[0].Address, Is.LessThan(sink.WordCount));
        }

        /// <summary>
        /// The read-back verify at <c>0x775A</c> / <c>0x77B6</c>: after a write the firmware
        /// shifts the microword back in and compares. It must read back what was stored, word by
        /// word, as each <c>0x2011</c> advances the cursor.
        /// </summary>
        [Test]
        public void ReadBackVerify_ReturnsTheStoredMicrowordWordByWord()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            WriteOneMicroword(link, 0x0040, Microword);

            link.WriteCommand(Nd5000ControlStoreLink.CommandVerify);   // 0x2010 - rewind

            for (int w = 0; w < Microword.Length; w++)
            {
                link.WriteCommand(Nd5000ControlStoreLink.CommandShiftInWord);  // 0x2011
                Assert.That(link.ReadData(), Is.EqualTo(Microword[w]),
                    $"read-back word {w} must match what was written, or the firmware reports "
                    + "CONTROL STORE ERROR");
            }
        }

        /// <summary>
        /// NEGATIVE: with nothing ever committed, read-back yields zero rather than stale or
        /// invented data. A stub returning zeros is the correct "no ND-5000" outcome, and the
        /// link must not improve on it.
        /// </summary>
        [Test]
        public void ReadBackBeforeAnyWrite_ReturnsZero()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            link.WriteCommand(Nd5000ControlStoreLink.CommandVerify);
            link.WriteCommand(Nd5000ControlStoreLink.CommandShiftInWord);

            Assert.That(link.ReadData(), Is.Zero,
                "nothing committed means nothing to verify");
        }

        /// <summary>
        /// Two consecutive microwords must land at their own addresses - the staging buffer has
        /// to reset when the gate reopens, or the second write inherits the first one's words.
        /// </summary>
        [Test]
        public void TwoMicrowords_LandAtSeparateAddresses()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            ushort[] second = { 0x0F0F, 0x1E1E, 0x2D2D, 0x3C3C, 0x4B4B, 0x5A5A, 0x6969, 0x7878 };

            WriteOneMicroword(link, 0x0100, Microword);
            WriteOneMicroword(link, 0x0101, second);

            Assert.Multiple(() =>
            {
                Assert.That(sink.Writes.Count, Is.EqualTo(2));
                Assert.That(sink.Writes[0].Address, Is.EqualTo(0x0100));
                Assert.That(sink.Writes[1].Address, Is.EqualTo(0x0101));
                Assert.That(sink.Writes[1].Hi, Is.EqualTo(0x0F0F1E1E2D2D3C3CUL),
                    "the second microword must be its OWN words, not the first one's");
                Assert.That(link.MicrowordsWritten, Is.EqualTo(2));
            });
        }

        /// <summary>
        /// The clock pairs are counted so a test can see the firmware really drove the shift
        /// engine. 16 address clocks plus 8 words x 8 clocks = 80 pairs per microword.
        /// </summary>
        [Test]
        public void ClockPairs_AreCounted()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            WriteOneMicroword(link, 0x0001, Microword);

            // 16 for the address phase (ROM 0x76E6 drives exactly 16) plus 8 for each of the
            // eight shifted words, LESS ONE.
            //
            // The missing pair is real, not an off-by-one in the count. ROM 0x7736 ends the
            // address phase with a LONE MDCLK (move.w D4,(A0), D4 = 0x0010) - an odd edge with no
            // ADCLK after it. The first MDCLK of the shift-out then arrives as a same-phase
            // repeat, which is not a pair, so the boundary between the two phases swallows one.
            //
            // It read 80 while the helper replayed the invented sequence, which had no trailing
            // MDCLK to strand. Asserting the value the ROM actually produces is the point; do not
            // "restore" 80.
            Assert.That(link.ClockPairs, Is.EqualTo(16 + (8 * 8) - 1),
                "16 address-phase pairs plus 8 per word, minus the one lost to the lone trailing "
                + "MDCLK at ROM 0x7736");
        }

        // ── The two 0x330000 / 0x330001 latch bytes ───────────────────────────

        /// <summary>
        /// The two latch bytes are recorded separately, so a test can see which one the firmware
        /// drove.
        /// </summary>
        /// <remarks>
        /// <b>This deliberately does NOT assert that a 0x330001 write leaves the gate alone,
        /// because it does not - and that is a known open issue, not an oversight.</b> Both gate
        /// bits provably live in <c>0x330000</c> (console bit 2 at ROM <c>0x7434</c>, boot bit 1 at
        /// ROM <c>0x765A</c>, both stored to <c>0x330000</c>), but gating on that byte alone makes
        /// the typed <c>LOAD-CONTROL-STORE</c> stage nothing: the <b>42,297</b> writes to
        /// <c>0x330001</c> versus <b>208</b> to <c>0x330000</c> were holding the gate open across
        /// the shift, and the "address is the ninth gated word" model was derived under that.
        /// Untangling the two needs the staging model reworked, so the old gating is kept on
        /// purpose. See the remarks on <see cref="Nd5000ControlStoreLink.WriteLatch(int,byte)"/>.
        /// </remarks>
        [Test]
        public void LatchBytes_AreRecordedSeparately()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            link.WriteLatch(0, Nd5000ControlStoreLink.GateBit);
            link.WriteLatch(1, 0x5C);

            Assert.Multiple(() =>
            {
                Assert.That(link.Latch, Is.EqualTo(Nd5000ControlStoreLink.GateBit),
                    "the 0x330000 byte must keep its own value");
                Assert.That(link.LatchHigh, Is.EqualTo((byte)0x5C),
                    "the 0x330001 byte must be held separately, not overwrite the other");
                Assert.That(link.LatchWritesLow, Is.EqualTo(1), "one write at 0x330000");
                Assert.That(link.LatchWritesHigh, Is.EqualTo(1), "one write at 0x330001");
            });
        }

        // ── The start-microprogram command pair ───────────────────────────────

        /// <summary>
        /// The <c>0x0017</c> / <c>0x0015</c> pair is recognised, carries the address phase's
        /// address, and touches nothing else.
        /// </summary>
        /// <remarks>
        /// The last assertion is the important one. The firmware's start/stop test passes only if
        /// word[6] of the read-back buffer reads <c>0x0100</c>, so a link that faked any part of a
        /// microprogram run would turn a real failure into a fabricated pass - the same mistake as
        /// holding <c>0x660000</c> bit 0 high for a card that is not there.
        /// </remarks>
        [Test]
        public void StartMicroprogram_IsRecognised_AndChangesNothingElse()
        {
            RecordingSink sink = new RecordingSink();
            Nd5000ControlStoreLink link = new Nd5000ControlStoreLink(sink);

            // The address phase, then the gate, then the pair - as ROM 0x78CA drives it.
            WriteOneMicroword(link, 0x0100, Microword);
            byte statusBefore = link.Status;

            link.WriteLatch(0, Nd5000ControlStoreLink.GateBit);
            link.WriteCommand(Nd5000ControlStoreLink.CommandMicroprogramArm);
            link.WriteCommand(Nd5000ControlStoreLink.CommandReclockMar);
            link.WriteLatch(0, 0);

            Assert.Multiple(() =>
            {
                Assert.That(link.MicroprogramStarts, Is.EqualTo(1), "one 0x0017 arm");
                Assert.That(link.MicroprogramStartsAccepted, Is.EqualTo(0),
                    "a sink that only stores microwords cannot run one, and must say so - "
                    + "claiming otherwise would turn the card's real failure into a fabricated pass");
                Assert.That(link.MicroprogramStartAddress, Is.EqualTo(0x0100),
                    "the start must carry the address the phase latched");

                Assert.That(sink.Writes, Has.Count.EqualTo(1),
                    "recognising the start must not write to the control store");
                Assert.That(link.MirLoaded, Is.False,
                    "recognising the start must not load the MIR");
                Assert.That(link.Status, Is.EqualTo(statusBefore),
                    "recognising the start must not invent a success bit - nothing here executes "
                    + "microcode, so the card's failure report is the honest outcome");
            });
        }
    }
}
