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
    /// MILESTONE 19: the D-twin XBL ENTRY shape (RowFlags.DoubleXbl) runs on
    /// the real microcode - D MULAD (176364B+ -&gt; entry 000260B), D LOOPI
    /// (176435B/176442B -&gt; 000310B) and D LOOPD (176447B/176454B -&gt;
    /// 000313B), the family milestone 18 deferred behind the
    /// DMulad_EntryShape probe.
    /// </summary>
    /// <remarks>
    /// <para><b>The carved shape</b> (all octal, CONT-STORE-10611): the entry
    /// word reads the D operand's LEAST word at `AA,EA1 + 4` with MV,DTOXBL
    /// BEFORE any ORB - so the prefetch latches EA1 at DECODE with the first
    /// memory operand's EA (item 95), ORB delivers each D operand MOST-ONLY
    /// with the least half riding the XBL latch (item 96 - register operands
    /// stash AL#m there), and the EA latches advance to the next memory
    /// operand on delivery, gated by the delivering word's EA1INH/EA2INH
    /// (item 97 - MULAD's 002135B advances EA1 for the op2-least fetch;
    /// LOOPI/LOOPD's 002244B/002261B carry EA1INH so the 8-byte write-back
    /// tail 002251B/002252B - 002266B/002267B still hits the index).</para>
    /// <para><b>D MULAD</b>: 002135B `ORA ORB EX,MULA DOUBLE` (SA := Rn-pair
    /// * op1-pair) + SET COND,MFUFO; 002136B op2 least; 002137B `ORB ORD
    /// EX,ASUM DOUBLE XRES` = Rn-pair := SA + op2-pair (the ORD pair write).
    /// <b>D LOOPI</b>: 002244B AD#20 := index + AM#6 (+1.0) DOUBLE, 002246B
    /// EX,DIFF DOUBLE vs the limit pair, COND,MSORZ (continue while index
    /// &lt;= limit), CEOPT + the pair write-back into the 002325B exit.
    /// <b>D LOOPD</b>: 002261B decrements with a SINGLE EX,SUM - only the
    /// MOST word is rewritten, the AD#20 LEAST half takes the XBL latch =
    /// the index's own least word passed through (item 98, pinned by
    /// <see cref="DLoopd_LeastHalf_PassesThrough_Pin"/>); COND,MSGN + CEOPF
    /// (continue while index &gt;= limit).</para>
    /// <para><b>Oracle policy</b>: RunBoth for values exact in both models
    /// (the functional D path drops 2 mantissa bits by design - survey §1.6 -
    /// so full-precision checks are HOST-MATH micro-only, the same split the
    /// D DIV3/ADD3 family uses).</para>
    /// </remarks>
    [TestFixture]
    public class DTwinXblFamilyOracleTests
    {
        private const uint LocalBase = 0x6000;

        private static uint FMost(double v)
        {
            Float500.PairFromDouble(v, out uint most, out _, out _, out _);
            return most;
        }

        private static uint FLeast(double v)
        {
            Float500.PairFromDouble(v, out _, out uint least, out _, out _);
            return least;
        }

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = 0x6800,
            };
            s.X[0] = 0;
            return s;
        }

        /// <summary>Seeds Dn (the AM#n:AL#n pair) with a host double.</summary>
        private static void SeedD(OracleState s, int n, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            s.A[n - 1] = most;
            s.E[n - 1] = least;
        }

        /// <summary>
        /// D MULAD, register operands: D1 := D1*D2 + D3 = 2.5*4.0 + 1.25 =
        /// 11.25 - the ORA pair (002135B), the register-operand XBL stash and
        /// the ORD pair delivery (002137B), oracled against the functional
        /// Mulad's double path.
        /// </summary>
        [Test]
        public void Oracle_DMulad_RegisterOperands()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d mulad reg");
            OracleState s = Seed();
            SeedD(s, 1, 2.5);
            SeedD(s, 2, 4.0);
            SeedD(s, 3, 1.25);
            byte[] code = { 0xFC, 0xF4, 0xD1, 0xD2 };           // D1 MULAD D2, D3
            tally.Count("2.5*4.0+1.25", OracleRunner.RunBoth(code, s));
            tally.AssertAndPrint();
        }

        /// <summary>
        /// D MULAD, memory operands: the entry word's decode-time EA1 latch
        /// (op1 least at EA1+4), the 002135B completion advancing EA1 to op2
        /// (no EA1INH) and the 002136B op2-least fetch - both 8-byte operands
        /// come from memory.
        /// </summary>
        [Test]
        public void Oracle_DMulad_MemoryOperands()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d mulad mem");
            OracleState s = Seed();
            SeedD(s, 1, 3.0);
            byte[] code = { 0xFC, 0xF4,
                0xC4, 0x00, 0x00, 0x61, 0x00,                   // x = [0x6100] (D pair)
                0xC4, 0x00, 0x00, 0x61, 0x10 };                 // y = [0x6110] (D pair)
            var memSeed = new[]
            {
                new OracleRunner.MemCell(0x6100, 4, FMost(-1.5)),  new OracleRunner.MemCell(0x6104, 4, FLeast(-1.5)),
                new OracleRunner.MemCell(0x6110, 4, FMost(20.25)), new OracleRunner.MemCell(0x6114, 4, FLeast(20.25)),
            };
            // D1 := 3.0 * -1.5 + 20.25 = 15.75.
            tally.Count("3.0*-1.5+20.25", OracleRunner.RunBoth(code, s, memSeed));
            tally.AssertAndPrint();
        }

        /// <summary>
        /// D MULAD full 64-bit precision - HOST-MATH axis (the functional D
        /// path drops 2 mantissa bits by design and is not a valid oracle
        /// here): the least halves must carry through the MULA/ASUM DOUBLE
        /// pipeline.
        /// </summary>
        [Test]
        public void DMulad_Precision_HostMath()
        {
            double x = 1.0 + System.Math.Pow(2, -40);
            double y = System.Math.Pow(2, -38);
            double truth = 3.0 * x + y;

            OracleState s = Seed();
            SeedD(s, 1, 3.0);
            Float500.PairFromDouble(x, out uint xm, out uint xl, out _, out _);
            Float500.PairFromDouble(y, out uint ym, out uint yl, out _, out _);
            byte[] code = { 0xFC, 0xF4,
                0xC4, 0x00, 0x00, 0x61, 0x00,
                0xC4, 0x00, 0x00, 0x61, 0x10 };
            var memSeed = new[]
            {
                new OracleRunner.MemCell(0x6100, 4, xm), new OracleRunner.MemCell(0x6104, 4, xl),
                new OracleRunner.MemCell(0x6110, 4, ym), new OracleRunner.MemCell(0x6114, 4, yl),
            };
            OracleState final = OracleRunner.RunMicroOnly(code, s, memSeed, null, out _);
            double got = Float500.PairToDouble(final.A[0], final.E[0]);
            Assert.That(System.Math.Abs(got - truth) / truth, Is.LessThan(1e-13),
                $"D MULAD host-math: truth {truth:R}, got {got:R}");
        }

        /// <summary>
        /// D LOOPI register index: D1 counts 1.0 up by +1.0 (the AM#6 init
        /// constant, DOUBLE SUM at 002244B) against the limit 3.0 in D2 -
        /// 3 body passes on both engines, D1 = 4.0 at exit. Plus the
        /// not-taken case (one pass, falls through).
        /// </summary>
        [Test]
        public void Oracle_DLoopi_RegisterIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d loopi");

            // L0: W1 + 1 ; D LOOPI D1,D2,-2 (back to L0)
            byte[] code = { 0x54, 0x01, 0xFD, 0x1D, 0xD0, 0xD1, 0xFE };
            OracleState s = Seed();
            SeedD(s, 1, 1.0);
            SeedD(s, 2, 3.0);
            // 3 body passes + 3 loopi executions = 6 completions on both sides.
            tally.Count("D1 1.0->4.0 limit 3.0", OracleRunner.RunBoth(code, s, functionalInstructions: 6));

            // Not-taken: index 5.0, limit 3.0 - one pass, falls through.
            OracleState s2 = Seed();
            SeedD(s2, 1, 5.0);
            SeedD(s2, 2, 3.0);
            tally.Count("D1 5.0 limit 3.0 not taken", OracleRunner.RunBoth(code, s2, functionalInstructions: 2));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// D LOOPI memory index: the carved 8-byte write-back tail - 002251B
        /// stores AM#20 (most) at `PASSAA AA,EA1` and 002252B stores AL#20
        /// (least) at EA1+4; EA1 survived on the index operand because every
        /// body word that could clobber it carries EA1INH (item 97).
        /// </summary>
        [Test]
        public void Oracle_DLoopi_MemoryIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d loopi mem");

            // L0: W1 + 1 ; D LOOPI B.4:B,D2,-2 (index pair at B+4/B+8)
            byte[] code = { 0x54, 0x01, 0xFD, 0x1D, 0x41, 0xD1, 0xFE };
            OracleState s = Seed();
            SeedD(s, 2, 3.0);
            var memSeed = new[]
            {
                new OracleRunner.MemCell(LocalBase + 4, 4, FMost(1.0)),
                new OracleRunner.MemCell(LocalBase + 8, 4, FLeast(1.0)),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(LocalBase + 4, 4, 0),
                new OracleRunner.MemCell(LocalBase + 8, 4, 0),
            };
            tally.Count("mem index 1.0->4.0", OracleRunner.RunBoth(code, s, memSeed, memCheck, functionalInstructions: 6));
            tally.AssertAndPrint();
        }

        /// <summary>
        /// D LOOPD register index: D1 counts 5.0 down to 1.0 against the
        /// limit 2.0 in D2 (002261B single-SUM decrement, 002263B DIFF
        /// DOUBLE, CEOPF continue while index &gt;= limit) - 4 body passes on
        /// both engines. Plus the not-taken case.
        /// </summary>
        [Test]
        public void Oracle_DLoopd_RegisterIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d loopd");

            // L0: W1 + 1 ; D LOOPD D1,D2,-2 (back to L0)
            byte[] code = { 0x54, 0x01, 0xFD, 0x27, 0xD0, 0xD1, 0xFE };
            OracleState s = Seed();
            SeedD(s, 1, 5.0);
            SeedD(s, 2, 2.0);
            // 4 body passes + 4 loopd executions = 8 completions on both sides.
            tally.Count("D1 5.0->1.0 limit 2.0", OracleRunner.RunBoth(code, s, functionalInstructions: 8));

            // Not-taken: index 1.0, limit 2.0 - one pass, falls through.
            OracleState s2 = Seed();
            SeedD(s2, 1, 1.0);
            SeedD(s2, 2, 2.0);
            tally.Count("D1 1.0 limit 2.0 not taken", OracleRunner.RunBoth(code, s2, functionalInstructions: 2));

            tally.AssertAndPrint();
        }

        /// <summary>D LOOPD memory index: the 002266B/002267B write-back pair
        /// lands the decremented D at the operand EA / EA+4.</summary>
        [Test]
        public void Oracle_DLoopd_MemoryIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d loopd mem");

            // L0: W1 + 1 ; D LOOPD B.4:B,D2,-2
            byte[] code = { 0x54, 0x01, 0xFD, 0x27, 0x41, 0xD1, 0xFE };
            OracleState s = Seed();
            SeedD(s, 2, 2.0);
            var memSeed = new[]
            {
                new OracleRunner.MemCell(LocalBase + 4, 4, FMost(5.0)),
                new OracleRunner.MemCell(LocalBase + 8, 4, FLeast(5.0)),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(LocalBase + 4, 4, 0),
                new OracleRunner.MemCell(LocalBase + 8, 4, 0),
            };
            tally.Count("mem index 5.0->1.0", OracleRunner.RunBoth(code, s, memSeed, memCheck, functionalInstructions: 8));
            tally.AssertAndPrint();
        }

        /// <summary>
        /// INFERRED item 98, pinned micro-only: D LOOPD's decrement 002261B
        /// is a SINGLE EX,SUM (no DOUBLE) - the MOST word is rewritten and
        /// the AD#20 LEAST half takes the XBL latch, i.e. the index's own
        /// least word passes through UNCHANGED. Exact when the exponent does
        /// not change across the decrement (the least bits keep their scale):
        /// (5.0 + 2^-30) - 1.0 must come out 4.0 + 2^-30 with the least half
        /// bit-identical. (Alternative refuted by this value: a both-halves
        /// AD write of the single sum would garble the least; a zero-fill
        /// would drop the 2^-30.)
        /// </summary>
        [Test]
        public void DLoopd_LeastHalf_PassesThrough_Pin()
        {
            double index = 5.0 + System.Math.Pow(2, -30);
            double expected = 4.0 + System.Math.Pow(2, -30);
            OracleState s = Seed();
            SeedD(s, 1, index);
            SeedD(s, 2, 10.0);                                  // limit above: no loop taken
            byte[] code = { 0xFD, 0x27, 0xD0, 0xD1, 0xFE };
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _);
            Float500.PairFromDouble(expected, out uint em, out uint el, out _, out _);
            Assert.That(final.A[0], Is.EqualTo(em), "decremented MOST word (single EX,SUM at 002261B)");
            Assert.That(final.E[0], Is.EqualTo(el), "LEAST half passed through off the XBL latch (item 98)");
        }
    }
}
