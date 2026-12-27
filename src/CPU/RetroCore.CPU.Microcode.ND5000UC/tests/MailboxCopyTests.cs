//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Drives the REAL B30 mailbox memory-copy handlers (the "resident"/physical-window block
    /// move family: MICFU 10/11 DMEMRD/WR, 13/14 RESIRD/WR, 30/31 PHYSRD/WR, 34/35 IMEMRD/WR)
    /// through the same IDLE->ACTIVATE->dispatch path the version-read test uses. This is the
    /// octobus block-transfer door: how the ND-100 loads code/data into the ND-500.
    /// </summary>
    /// <remarks>
    /// Message header (halfwords): LINK@0(word), N5STA@2, X5CPU@4, X5ACT@5, MICFU@6. The
    /// per-MICFU parameters follow the 6-halfword header - EMPIRICALLY CALIBRATED here against
    /// the B30 image [V]:
    ///   msg+14 (word)     = addrA  -> SC3   (015535)
    ///   msg+18 (word)     = addrB  -> SC7   (015536)
    ///   msg+22 (halfword) = count in BYTES -> SC4 (015537)
    /// The copy moves addrB -> addrA, count/4 words with a byte/halfword tail, incrementing
    /// both pointers (MICRO-5800-B30 RESIWR 015534-015560). SINTRAN swaps which side is the
    /// ND-100/5MPM buffer vs the ND-500 resident address per RD/WR, so the engine itself is
    /// direction-fixed (B->A) for the whole family.
    ///
    /// The block-address arithmetic requires the one-word-delayed DPA (CpuND5000UC._dpaForEa):
    /// RESIWR seeds the source and destination pointers with two consecutive D,DAC,DPA writes
    /// (015542/015543), and the EA-save in each of those words must read the PRIOR DPA, not its
    /// own just-written value - otherwise source and destination collapse to one address. This
    /// test is the regression guard for that fix.
    /// </remarks>
    [TestFixture]
    public class MailboxCopyTests
    {
        private const int IdleAddress = 0x29B8;   // octal 024670
        private const uint ExtBlock = 0x1000;     // extension block byte address
        private const uint HeaderBase = 0x2000;   // X500DF global header (image-baked base)
        private const uint Message = 0x2800;      // message byte address
        private const uint RingBase = 0x3000;     // X5FIF ring byte address (srf 0o2002)
        private const uint AddrA = 0x4000;        // param addrA (SC3) - copy DESTINATION
        private const uint AddrB = 0x5000;        // param addrB (SC7) - copy SOURCE

        /// <summary>
        /// RESIWR (MICFU 0o14) copies a block addrB -> addrA, byte-exact, iterating the full
        /// byte count with post-increment. Directly exercises the octobus block-transfer path
        /// and guards the one-word-delayed-DPA block-address arithmetic.
        /// </summary>
        // Differential oracle: [Values] Engine runs the SAME test through BOTH the real B30
        // microword CpuND5000UC and the hand-written C# Nd500MicrocodeServicer - a Servicer failure
        // here is a real finding (copy count granularity / param layout), not a broken test.
        [Test, Combinatorial]
        public void Resiwr_CopiesBlock_AddrBToAddrA_ByteExact(
            [Values(4u /*1 word*/, 16u /*4 words*/, 32u /*8 words*/)] uint byteCount,
            [Values] Engine engine)
        {
            ArrayMicroMemory mem = BuildMailbox(0x0C /* RESIWR */, byteCount);

            // Seed source (addrB) with a recognisable pattern; poison the destination.
            uint words = byteCount / 4;
            for (uint i = 0; i < words + 2; i++)
            {
                mem.Write(AddrB + i * 4, 4, 0xB0000000u + i);
                mem.Write(AddrA + i * 4, 4, 0xDEAD0000u + i);
            }

            MailboxOracleRunner.RunToAnswer(mem, engine);

            // Every counted word must have moved addrB[i] -> addrA[i].
            for (uint i = 0; i < words; i++)
            {
                Assert.That(mem.Read(AddrA + i * 4, 4), Is.EqualTo(0xB0000000u + i),
                    $"word {i} copied");
            }
            // The word just past the block must be untouched (no over-run).
            Assert.That(mem.Read(AddrA + words * 4, 4), Is.EqualTo(0xDEAD0000u + words),
                "no over-run past the counted block");
        }

        /// <summary>
        /// The whole physical-window copy family dispatches and answers (N5STA := 3) without
        /// throwing - the earlier operand-routing + the delayed-DPA fix cover every one.
        /// </summary>
        // MICFU dispatch parity across both engines (the whole physical-window copy family).
        // 0x0B RESIRD, 0x0C RESIWR, 0x18 PHYSRD, 0x19 PHYSWR, 0x1C IMEMRD, 0x1D IMEMWR.
        //
        // TWO MEMBERS ARE DELIBERATELY ABSENT, AND NEITHER MAY BE PUT BACK. Both carry a LOGICAL
        // data address in the running process's context, so neither is a "physical-window" member
        // at all - the heading is the whole argument. Each has its own test below, because with no
        // ProcessHost attached the honest answer is an ERROR answer, not 3.
        //
        //   0x08 DMEMRD - removed 2026-09-07, defect B12. Read as a raw physical address,
        //                 0x08001478 falls outside the 8 MB window, the copy returned zeros and
        //                 SINTRAN answered MON 50B with 153B "illegal address reference".
        //                 Fixed in Nd500MicrocodeServicer by commit 8d46af9c5.
        //   0x09 DMEMWR - removed 2026-09-22, the WRITE half of the same defect. Fixed in
        //                 Nd500MicrocodeServicer by commit a154fea66 (2026-09-20), which routed
        //                 DMEMWR through ProcessHost.TryWriteDataBytes; this sweep was simply not
        //                 updated to match, so it failed for two days asserting the old behaviour.
        //
        // IF THIS TEST FAILS FOR DMEMWR AGAIN, THE SERVICER IS RIGHT AND THE TEST IS WRONG.
        // Do NOT "fix" it by restoring the block-copy fallback in Nd500MicrocodeServicer. That
        // fallback is the bug, it is excluded there on EVERY generation on purpose, and the cost
        // is measured, not theoretical: on NC-A06 the copy landed at PHYSICAL 0x27F instead of the
        // process's logical 0x27F, NC re-read 0x3A forever and the `NC:` prompt never printed on
        // any run. See the comment block at Nd500MicrocodeServicer.cs "DMEMWR IS EXCLUDED FROM
        // THIS SHORTCUT ON EVERY GENERATION" for the NPL citations (RP-P2-N500.NPL 130470-130506).
        [Test, Combinatorial]
        public void CopyFamily_Dispatches_AndAnswers(
            [Values(0x0B, 0x0C, 0x18, 0x19, 0x1C, 0x1D)] int micfu,
            [Values] Engine engine)
        {
            ArrayMicroMemory mem = BuildMailbox(micfu, 16);
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(AddrB + i * 4, 4, 0xB0000000u + i);
            }

            MailboxOracleRunner.RunToAnswer(mem, engine);

            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(3u),
                $"MICFU 0x{micfu:X2} ({engine}) must answer N5STA=3");
        }

        /// <summary>
        /// <c>DMEMRD</c> (MICFU 0x08) with NO process context: the servicer must REFUSE rather
        /// than fall back to a raw physical copy, and the two engines legitimately differ.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is separate from the sweep above</b></para>
        /// <c>DMEMRD</c> carries a LOGICAL data address in the running process's context - SINTRAN
        /// does not translate the ND-500 pointer itself, it asks the ND-500 side to fetch the
        /// descriptor. Reading that address as a raw physical one is defect B12: <c>0x08001478</c>
        /// taken as physical is outside the 8 MB window, so the copy returned zeros, the descriptor
        /// pointer came back null, and SINTRAN answered <c>MON 50B</c> with <c>153B</c> "illegal
        /// address reference". Fixed in <c>Nd500MicrocodeServicer</c> (commit 8d46af9c5) by taking
        /// <c>DataMemoryRead</c> out of the block-copy shortcut.
        /// <para>
        /// This bed attaches no <c>ProcessHost</c>, so there IS no context to translate through.
        /// The servicer therefore answers <c>5ERANSWER(4)</c> - and that is the point: the
        /// alternative, silently copying from a wrong address and answering <c>ANSWER(3)</c>, is
        /// the bug, and it answered 3 for months. An error answer that says "I cannot do this" is
        /// the correct outcome, so this test pins it deliberately.
        /// </para>
        /// <para>
        /// The MICROCODE engine still answers 3, and that is not a contradiction: it performs the
        /// read in its own flat memory where the logical and physical views coincide, having no
        /// MMU set up in this bed. The divergence is a property of the BED, not of either engine,
        /// which is why each engine's answer is asserted separately instead of being forced equal.
        /// </para>
        /// </remarks>
        [Test]
        public void Dmemrd_WithNoProcessContext_ServicerRefusesInsteadOfCopyingPhysically(
            [Values] Engine engine)
        {
            ArrayMicroMemory mem = BuildMailbox(0x08 /* DMEMRD */, 16);
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(AddrB + i * 4, 4, 0xB0000000u + i);
            }

            MailboxOracleRunner.RunToAnswer(mem, engine);

            uint answer = mem.Read(Message + 4, 2);
            uint expected = engine == Engine.Servicer ? 4u : 3u;

            Assert.That(answer, Is.EqualTo(expected),
                engine == Engine.Servicer
                    ? "with no ProcessHost the servicer cannot translate DMEMRD's logical address "
                      + "and must answer 5ERANSWER(4) - answering 3 means it fell back to the raw "
                      + "physical copy, which is defect B12"
                    : "the microcode reads through its own flat memory, where the logical and "
                      + "physical views coincide in this bed, so it answers ANSWER(3)");
        }

        /// <summary>
        /// <c>DMEMWR</c> (MICFU 0x09) with NO process context: the servicer must REFUSE rather
        /// than fall back to a raw physical copy. The exact mirror of the DMEMRD test above.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is separate from the sweep above</b></para>
        /// <c>DMEMWR</c> carries a LOGICAL data address in the running process's context
        /// (<c>RP-P2-N500.NPL</c> 130475: <c>AD:=X.ISTRA=:X.N500ADR</c>), exactly as
        /// <c>DMEMRD</c> does. It is the WRITE half of defect B12, and it was fixed later than
        /// the read half - commit <c>a154fea66</c> (2026-09-20) routed it through
        /// <c>ProcessHost.TryWriteDataBytes</c>. Until then it was still going through the
        /// physical block copy, which is why it sat in the sweep above with a comment saying the
        /// write side was "untested either way". It is tested now, and it is out of the sweep.
        /// <para>
        /// <b>The cost of the wrong behaviour is measured, not theoretical.</b> NC-A06 reads its
        /// command line one byte at a time with <c>MON 503B</c>, and SINTRAN's terminal-input
        /// mover XIBMOVE delivers each byte as a <c>3WMED</c> = <c>DMEMWR</c> with
        /// <c>N500ADR = 0x27F</c>, <c>NRBYT = 1</c>. Treated as physical, the byte landed at
        /// PHYSICAL <c>0x27F</c> while the process's own <c>0x27F</c> never changed; NC kept
        /// reading <c>0x3A</c> and called <c>503B</c> forever, and the <c>NC:</c> prompt never
        /// printed on any run since that path existed.
        /// </para>
        /// <para>
        /// This bed attaches no <c>ProcessHost</c>, so there IS no context to translate through,
        /// and the servicer answers <c>5ERANSWER(4)</c>. That is the correct outcome: an error
        /// answer saying "I cannot do this" beats silently writing to a wrong address and
        /// answering <c>ANSWER(3)</c>. Do not "fix" a failure here by restoring the fallback in
        /// <c>Nd500MicrocodeServicer</c> - see the warning on the sweep above.
        /// </para>
        /// <para>
        /// The MICROCODE engine still answers 3, for the same reason it does on <c>DMEMRD</c>:
        /// it writes into its own flat memory, where the logical and physical views coincide in
        /// this bed, having no MMU set up. The divergence is a property of the BED, not of either
        /// engine, so each engine's answer is asserted separately instead of being forced equal.
        /// </para>
        /// </remarks>
        [Test]
        public void Dmemwr_WithNoProcessContext_ServicerRefusesInsteadOfCopyingPhysically(
            [Values] Engine engine)
        {
            ArrayMicroMemory mem = BuildMailbox(0x09 /* DMEMWR */, 16);
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(AddrB + i * 4, 4, 0xB0000000u + i);
            }

            MailboxOracleRunner.RunToAnswer(mem, engine);

            uint answer = mem.Read(Message + 4, 2);
            uint expected = engine == Engine.Servicer ? 4u : 3u;

            Assert.That(answer, Is.EqualTo(expected),
                engine == Engine.Servicer
                    ? "with no ProcessHost the servicer cannot translate DMEMWR's logical address "
                      + "and must answer 5ERANSWER(4) - answering 3 means it fell back to the raw "
                      + "physical copy, which is the write half of defect B12"
                    : "the microcode writes through its own flat memory, where the logical and "
                      + "physical views coincide in this bed, so it answers ANSWER(3)");
        }

        /// <summary>
        /// Instruction-memory round-trip: IMEMWR stores a block into I-space at addrA (via the
        /// MIB commit + IMM,LA), then IMEMRD reads that I-space block back out to addrB (via the
        /// A,IMM,MEM read + the IRL latch). Byte-exact end to end proves both the read latch and
        /// the write-commit path against real memory (not the old silent register slots).
        /// </summary>
        [Test, Combinatorial]
        public void Imem_WriteThenRead_RoundTrips_ByteExact(
            [Values(4u, 16u, 32u)] uint byteCount,
            [Values] Engine engine)
        {
            uint words = byteCount / 4;
            uint ispace = AddrA;    // I-space block address (IMEMWR dest / IMEMRD source)
            uint buffer = AddrB;    // POF data buffer (IMEMWR source / IMEMRD dest)

            // --- IMEMWR: buffer(seed) -> I-space(ispace) ---
            ArrayMicroMemory mem = BuildMailbox(0x1D /* IMEMWR */, byteCount);
            for (uint i = 0; i < words + 2; i++)
            {
                mem.Write(buffer + i * 4, 4, 0xC0DE0000u + i);
                mem.Write(ispace + i * 4, 4, 0);
            }
            MailboxOracleRunner.RunToAnswer(mem, engine);
            for (uint i = 0; i < words; i++)
            {
                Assert.That(mem.Read(ispace + i * 4, 4), Is.EqualTo(0xC0DE0000u + i),
                    $"IMEMWR word {i} stored to I-space");
            }

            // --- IMEMRD: I-space(ispace) -> buffer2 ---
            // Reuse the same memory so the I-space block persists; retarget the copy buffer.
            uint buffer2 = AddrB;
            for (uint i = 0; i < words + 2; i++)
            {
                mem.Write(buffer2 + i * 4, 4, 0xEEEE0000u + i); // poison the readback target
            }
            // Rebuild only the mailbox header/params for an IMEMRD of the same block.
            RewriteMessage(mem, 0x1C /* IMEMRD */, byteCount);
            MailboxOracleRunner.RunToAnswer(mem, engine);
            for (uint i = 0; i < words; i++)
            {
                Assert.That(mem.Read(buffer2 + i * 4, 4), Is.EqualTo(0xC0DE0000u + i),
                    $"IMEMRD word {i} read back from I-space");
            }
        }

        /// <summary>
        /// Answer-ring parity (differential-oracle finding #3): after ANY message is answered,
        /// GIVEINT inserts the answered message's byte address into the X5FIF ring at slot
        /// [X5FYL] and advances X5FYL (mod X5MXF). The microword CpuND5000UC uses the ring base
        /// from srf[0o2002] (FIFOB) DIRECTLY as a byte address (MailboxIdleTests proves
        /// RingBase slot0 == message, X5FYL -> 1); the servicer reads the same base from the
        /// header word 6 (X5FIF @+0x0C) that SYS_DATAF caches into that srf cell. Both must
        /// land the SAME slot value at the SAME address - the servicer's earlier hardcoded
        /// word&lt;&lt;1 doubled the ring base on the octobus path. Run BOTH engines, assert equal.
        /// </summary>
        [Test, Combinatorial]
        public void AnswerRing_InsertsMessagePointer_AndAdvancesFyl([Values] Engine engine)
        {
            // A plain RESIWR answer is enough to reach GIVEINT; the copy content is irrelevant
            // to the ring insert. RewriteMessage wires X5FIF (header word 6) = RingBase.
            ArrayMicroMemory mem = BuildMailbox(0x0C /* RESIWR */, 16);

            MailboxOracleRunner.RunToAnswer(mem, engine);

            // GIVEINT stores the answered message's BYTE address into the first ring slot and
            // steps X5FYL from 0 to 1. Byte-identical for microcode and servicer after the fix.
            Assert.That(mem.Read(RingBase, 4), Is.EqualTo(Message),
                $"X5FIF slot 0 := answered message byte address ({engine})");
            Assert.That(mem.Read(HeaderBase + 8, 2), Is.EqualTo(1u),
                $"X5FYL advanced 0 -> 1 ({engine})");
        }

        /// <summary>
        /// 3RMICV (MICFU 01) version/CPU-parameter answer parity. The microcode writes TWO
        /// consecutive halfwords (MSG_VERSRD 015333/015334): the control-store version into
        /// message word 7 / byte 14, then the CPU-parameter into word 8 / byte 16 (= "HW 10B"
        /// OCTAL = offset 8, the N500A_LO slot - NOT decimal byte 20). The servicer answers from
        /// its MicroVersion / CpuParameter properties to the same two slots. Both must match.
        /// NB the fixture's srf CPUPAR (0o2015) is 0, so BOTH answer CPUPAR = 0 here; the live
        /// 0x03E1 seen on real hardware is the runtime srf[0o2015] value, not reproduced by this
        /// synthetic boot (documented divergence, not a bug).
        /// </summary>
        [Test, Combinatorial]
        public void Rmicv_AnswersVersionAndCpuParam_BothEngines([Values] Engine engine)
        {
            ArrayMicroMemory mem = BuildMailbox(0x01 /* 3RMICV */, 0);

            MailboxOracleRunner.RunToAnswer(mem, engine);

            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(3u), $"N5STA=ANSWER ({engine})");
            // Word 7 / byte 14 = version (0x2E9A = 027232B, the B30 control-store version).
            Assert.That(mem.Read(Message + 14, 2), Is.EqualTo(0x2E9Au),
                $"3RMICV version halfword in word 7 ({engine})");
            // Word 8 / byte 16 = CPU parameter; 0 in the synthetic fixture (srf[0o2015]=0).
            Assert.That(mem.Read(Message + 16, 2), Is.EqualTo(0u),
                $"3RMICV CPU-parameter halfword in word 8 ({engine})");
        }

        /// <summary>
        /// X5BEX-resolves-to-zeros diagnostic: X5BEX points at a LEADING node whose N5STA=0 (a
        /// queue/list header, NOT a message), with the real 3RMICV message hanging off its LINK@0 -
        /// the exact shape of the live STATUS stall (X5BEX=0xBE30 -> node N5STA=0 -> real msg). Runs
        /// the SAME chain through BOTH engines to see whether they walk past the non-message head
        /// node identically. If both answer the real message, the ND-500 side is correct and the
        /// blocker is purely the ND-100 completion-wake (XN500/CHN5STATUS/5RRTWT). If they diverge,
        /// that IS the finding (e.g. the microcode requires X5BEX to point AT a message).
        /// </summary>
        [Test, Combinatorial]
        public void X5BexChain_LeadingZeroStaNode_RealMessageAnswered_BothEngines([Values] Engine engine)
        {
            const uint NodeA = Message;          // 0x2800 - X5BEX head (list node, N5STA=0)
            const uint NodeB = Message + 0x200;  // 0x2A00 - the real 3RMICV message

            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            // Ext block: X5BEX -> nodeA; X5ACT=0 (work available).
            mem.Write(ExtBlock + 0, 4, NodeA);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            // Header + ring (byte-offset X5FIF base, per finding #3).
            mem.Write(HeaderBase + 0, 4, 0);     // X5SEM free
            mem.Write(HeaderBase + 6, 2, 0);     // X5HEN
            mem.Write(HeaderBase + 8, 2, 0);     // X5FYL
            mem.Write(HeaderBase + 10, 2, 8);    // X5MXF
            mem.Write(HeaderBase + 12, 4, RingBase);
            // nodeA: LINK -> nodeB, N5STA = 0 (a list/queue header, not addressed to the ND-500).
            mem.Write(NodeA + 0, 4, NodeB);
            mem.Write(NodeA + 4, 2, 0);
            // nodeB: LINK = -1 (end), N5STA = 1 (MSGN500), MICFU = 1 (3RMICV).
            mem.Write(NodeB + 0, 4, 0xFFFFFFFF);
            mem.Write(NodeB + 4, 2, 1);
            mem.Write(NodeB + 12, 2, 1);

            MailboxOracleRunner.RunChainToAnswer(mem, engine, NodeA, NodeB + 4);

            // Diagnostic dump BEFORE the assert so a divergence is visible in the log either way.
            TestContext.Out.WriteLine(
                $"[{engine}] X5BEX-chain: nodeA(head) N5STA=0x{mem.Read(NodeA + 4, 2):X4} " +
                $"nodeB(msg) N5STA=0x{mem.Read(NodeB + 4, 2):X4} " +
                $"ring[0]=0x{mem.Read(RingBase, 4):X8} X5FYL={mem.Read(HeaderBase + 8, 2)}");

            // The real message must be answered by BOTH engines (walk past the zero-STA head node).
            Assert.That(mem.Read(NodeB + 4, 2), Is.EqualTo(3u),
                $"nodeB (real 3RMICV, behind a N5STA=0 head node) must be answered ({engine})");
        }

        /// <summary>
        /// Builds the standard hand-made mailbox (mirrors <see cref="MailboxIdleTests"/>) with a
        /// single message of the given MICFU carrying the calibrated three-param copy header.
        /// </summary>
        private static ArrayMicroMemory BuildMailbox(int micfu, uint byteCount)
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            RewriteMessage(mem, micfu, byteCount);
            return mem;
        }

        /// <summary>
        /// Re-arms the mailbox geography on existing memory for a fresh message (used to send a
        /// second message - e.g. an IMEMRD after an IMEMWR - through the same memory image).
        /// </summary>
        private static void RewriteMessage(ArrayMicroMemory mem, int micfu, uint byteCount)
        {
            mem.Write(ExtBlock + 0, 4, Message);       // X5BEX -> message
            mem.Write(ExtBlock + 0x0A, 2, 0);          // X5ACT = 0 -> work available
            mem.Write(HeaderBase + 0, 4, 0);           // X5SEM queue lock free (word 0)
            mem.Write(HeaderBase + 6, 2, 0);           // X5HEN = 0 (word 3, byte +0x06)
            mem.Write(HeaderBase + 8, 2, 0);           // X5FYL back to 0 (word 4, byte +0x08)
            mem.Write(HeaderBase + 10, 2, 8);          // X5MXF ring capacity (word 5, byte +0x0A)
            // X5FIF ring base (word 6, byte +0x0C, 32-bit): the microcode caches this in
            // srf[0o2002] (FIFOB) via SYS_DATAF; the servicer reads it here. Wire BOTH to the
            // same base so the answer-ring insert is a valid differential-oracle comparison
            // (finding #3). [MAILBOX-MICROCODE-PSEUDOCODE.md 3.1b]
            mem.Write(HeaderBase + 12, 4, RingBase);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);     // LINK = -1
            mem.Write(Message + 4, 2, 1);              // N5STA = MSGN500
            mem.Write(Message + 12, 2, (uint)micfu);   // MICFU
            mem.Write(Message + 14, 4, AddrA);         // param addrA -> SC3
            mem.Write(Message + 18, 4, AddrB);         // param addrB -> SC7
            mem.Write(Message + 22, 2, byteCount);     // count in bytes -> SC4
        }

        // NB: the boot-and-run-to-answer loop moved to MailboxOracleRunner so the SAME test can run
        // through either engine (microcode vs C# servicer). BuildMailbox/RewriteMessage stay here -
        // they are the message-build the differential test shares across both engines.
    }
}
