//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 18: SOLO (177000B -&gt; entry 000341B) / TUTTI (177001B -&gt;
    /// entry 000342B) - the process-switch-disable pair RESOLVED - and the
    /// F LOOPD float loop (176446B/176453B -&gt; entry 000312B).
    /// </summary>
    /// <remarks>
    /// <para><b>SOLO/TUTTI</b>: the milestone-14 item-85 guess "TUTTI -&gt;
    /// 000452B (bare no-op)" is REFUTED. ND-05.009.4 §6.5 places PSD
    /// ("Process Switch Disabled - only modifiable by the SOLO and TUTTI
    /// instructions") at ST bit 4, and the adjacent entry pair 000341B/
    /// 000342B is the image's only S1-bit-4 writer pair: SOLO zeroes the
    /// cycle counter AL#15, screens a REPEAT (S1 bit 4 already set -&gt; the
    /// 002667B/002670B arm: XST1 |= BM#37 and a JMP to the trap-force word
    /// 000627B - "timeout occurs if unprivileged users attempt to repeat
    /// SOLO's"), then SETS S1 bit 4 (002665B) and exits through the
    /// 002666B SPAREBIT terminator; TUTTI's entry word itself CLEARS the
    /// bit and dispatches through 002221B. ENTT's invocation clears the
    /// SAME bit (011620B/011621B). GENERATION NOTE: the classic repeat arm
    /// TRAPS the nested SOLO immediately; the functional CpuND500 (mirroring
    /// the ND-5000 B30 microcode's modus-bit level-set) treats a nested
    /// SOLO as benign - the repeat arm is therefore pinned micro-only and
    /// NOT oracled (the functional stays untouched; its Solo.cs documents
    /// the B30 adjudication).</para>
    /// <para><b>F LOOPD</b>: entry 000312B decrements the F index by the
    /// init constant AM#4 (-1.0) through EX,SUM, compares against the limit
    /// with EX,DIFF (002257B/002260B - COND,MSGN over the encoded ND float
    /// difference, a true float ordering because the format is
    /// sign+magnitude-ordered), and rides the SAME 002271B CEOPF arm /
    /// 002324B ORMEM index write-back / SPAREBIT exit skeleton as the
    /// integer LOOPD 000311B. The D twins (LOOPD 000313B, LOOPI 000310B,
    /// MULAD 000260B) were the milestone-18 deferral - their ENTRY words
    /// read the D operand's LEAST half at EA1+4 with MV,DTOXBL BEFORE any
    /// ORB. MILESTONE 19 landed that machinery (RowFlags.DoubleXbl, items
    /// 95-99): the old blocker probe is now the positive
    /// <see cref="DMulad_EntryShape_Machinery_Landed"/>, and the family
    /// runs in DTwinXblFamilyOracleTests.</para>
    /// </remarks>
    [TestFixture]
    public class SoloTuttiLoopdOracleTests
    {
        private const uint LocalBase = 0x6000;

        // ND single floats (sign 31, exponent bits 30-22 excess-400B, hidden-bit
        // mantissa - pinned by the init constants: +1.0 = 0x40400000).
        private const uint F1 = 0x40400000;         // +1.0
        private const uint F2 = 0x40800000;         // +2.0
        private const uint F5 = 0x40D00000;         // +5.0 (0.625 * 2^3)

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = 0x6800,
            };
            s.X[0] = 0x01010101;
            s.X[1] = 0x02020202;
            s.X[2] = 0x03030303;
            s.X[3] = 0x04040404;
            return s;
        }

        /// <summary>
        /// SOLO ; W1 + 1 ; TUTTI as a straight-line oracle run - both engines
        /// must agree on P (the 2-byte opcodes advance through the SPAREBIT /
        /// in-place exits), the registers and the flags. PSD itself sits
        /// outside the compared flag set; the micro-only pins below cover it.
        /// </summary>
        [Test]
        public void Oracle_SoloTutti_StraightLine()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("solo/tutti");
            byte[] code = { 0xFE, 0x00, 0x54, 0x01, 0xFE, 0x01 };
            tally.Count("solo;w1+1;tutti", OracleRunner.RunBoth(code, Seed(), functionalInstructions: 3));
            tally.AssertAndPrint();
        }

        /// <summary>SOLO sets S1 bit 4 (PSD) - 002665B - and leaves the other
        /// status bits alone; TUTTI's entry word clears it.</summary>
        [Test]
        public void Micro_Solo_SetsPsd_Tutti_ClearsIt()
        {
            uint s1AfterSolo = 0;
            OracleRunner.RunMicroOnly(new byte[] { 0xFE, 0x00 }, Seed(), null, null, out _,
                microCompletions: 1, microInspect: cpu => s1AfterSolo = cpu.Regs.S1);
            Assert.That(s1AfterSolo & (1u << 4), Is.Not.Zero, "SOLO sets PSD (S1 bit 4, 002665B)");

            uint s1AfterTutti = 0;
            OracleRunner.RunMicroOnly(new byte[] { 0xFE, 0x00, 0xFE, 0x01 }, Seed(), null, null, out _,
                microCompletions: 2, microInspect: cpu => s1AfterTutti = cpu.Regs.S1);
            Assert.That(s1AfterTutti & (1u << 4), Is.Zero, "TUTTI clears PSD (entry 000342B)");
        }

        /// <summary>
        /// F LOOPD register form: A1 counts 5.0 down to 1.0 against the limit
        /// 2.0 in A2, the armed backward displacement re-runs the W1+1 body -
        /// 4 body passes on BOTH engines, A1 = +1.0 at exit.
        /// </summary>
        [Test]
        public void Oracle_FLoopd_RegisterIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("f loopd");

            // L0: W1 + 1 ; F LOOPD A1,A2,-2 (back to L0)
            byte[] code = { 0x54, 0x01, 0xFD, 0x26, 0xD0, 0xD1, 0xFE };
            OracleState s = Seed();
            s.X[0] = 0;
            s.A[0] = F5;
            s.A[1] = F2;
            // 4 body passes + 4 loopd executions = 8 completions on both sides.
            tally.Count("A1 5.0->1.0 limit 2.0", OracleRunner.RunBoth(code, s, functionalInstructions: 8));

            // Not-taken case: index 1.0, limit 2.0 - one pass, falls through.
            OracleState s2 = Seed();
            s2.X[0] = 0;
            s2.A[0] = F1;
            s2.A[1] = F2;
            tally.Count("A1 1.0 limit 2.0 not taken", OracleRunner.RunBoth(code, s2, functionalInstructions: 2));

            tally.AssertAndPrint();
        }

        /// <summary>F LOOPD memory-index form: the 002324B ORMEM write-back
        /// lands the decremented encoded float at the operand EA.</summary>
        [Test]
        public void Oracle_FLoopd_MemoryIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("f loopd mem");

            // L0: W1 + 1 ; F LOOPD B.4:B,A2,-2
            byte[] code = { 0x54, 0x01, 0xFD, 0x26, 0x41, 0xD1, 0xFE };
            OracleState s = Seed();
            s.X[0] = 0;
            s.A[1] = F2;
            OracleRunner.MemCell[] memSeed = { new OracleRunner.MemCell(LocalBase + 4, 4, F5) };
            OracleRunner.MemCell[] memCheck = { new OracleRunner.MemCell(LocalBase + 4, 4, 0) };
            tally.Count("mem index 5.0->1.0", OracleRunner.RunBoth(code, s, memSeed, memCheck, functionalInstructions: 8));
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The milestone-18 blocker probe, CONVERTED POSITIVE by milestone 19:
        /// D MULAD's entry 000260B (and D LOOPI/LOOPD 000310B/000313B - the
        /// same `A,XD,SARG MEM,RD1 ... AA,EA1 MV,DTOXBL +4` shape) reads
        /// operand 1's LEAST word at EA1+4 BEFORE any ORB delivery. The
        /// decode-time EA1 latch, the most-only ORB delivery and the 64-bit
        /// ORA/ORD pairs (RowFlags.DoubleXbl, items 95-99) landed - the SAME
        /// bytes that used to surface as unsupported must now compute and
        /// MATCH the functional CPU. The wider family lives in
        /// DTwinXblFamilyOracleTests.
        /// </summary>
        [Test]
        public void DMulad_EntryShape_Machinery_Landed()
        {
            // D1 MULAD B.4:B, B.8:B (0xFCF4 = 176364B). The two 8-byte
            // operands OVERLAP (x least = y most) - deliberately kept from
            // the probe: x = pair(F2, 0) = 2.0, y = pair(0, 0) = 0.0, so
            // D1 := 0.0 * 2.0 + 0.0 = 0.0 on both engines.
            byte[] code = { 0xFC, 0xF4, 0x41, 0x42 };
            OracleState s = Seed();
            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(LocalBase + 4, 4, F2),
                new OracleRunner.MemCell(LocalBase + 8, 4, 0),
            };
            OracleRunner.Result r = OracleRunner.RunBoth(code, s, memSeed, functionalInstructions: 1);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "D MULAD through the XBL-entry machinery: " + r.Diff + r.UnsupportedReason);
        }
    }
}
