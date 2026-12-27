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
    /// MILESTONE 20: F LOOPI (176434B/176441B -&gt; entry 000307B) - the LAST
    /// unmapped LOOPI/LOOPD family member - and the D INLINE CONSTANT operand
    /// (address code 0xCC, 8 data-part bytes) that used to throw in the
    /// decoder.
    /// </summary>
    /// <remarks>
    /// <para><b>F LOOPI</b> (all octal, CONT-STORE-10611): entry 000307B
    /// `A,AM#6 D,AM#20 ORB TYP,F EX,CTF XRES F,NAND 42242B` is the exact
    /// F LOOPD shape (000312B) with the INCREMENT constant AM#6 (+1.0)
    /// replacing A,-1 (-1.0): AM#20 := index + 1.0. Body 002242B EX,DIFF of
    /// the new index vs the op2 limit, 002243B BSEL=700 collect + SET
    /// COND,MSORZ (continue while index &lt;= limit - the increment-loop
    /// mirror of F LOOPD's COND,MSGN), then the SHARED integer-LOOPI tail:
    /// 002254B `PRF,CEOPT JMPNS 42323B` and the 002323B ORMEM index
    /// write-back (TYP,F register redirect) into the item-83 SPAREBIT exit.
    /// No new machinery - only the map rows (0xFD1C/0xFD21 per the
    /// functional variant table).</para>
    /// <para><b>D inline constants</b> (INFERRED item 100 - the CONSTANT twin
    /// of items 84/96): a D constant operand has no memory EA and no AL#m
    /// home, so the OR-logic itself must deliver BOTH halves - the MOST word
    /// on the ORB delivery and the LEAST word onto the float bus's XBL latch
    /// at the same delivery (the body's stale-EA MV,DTOXBL reads - D ADD3's
    /// 001160B, D LOOPD's 002262B - run BEFORE the ORB word and are
    /// harmlessly overwritten, the same argument as the item-96 register
    /// case). Widths per ND-05.009.4 Table 13 row D: :D (8 bytes) = NC -
    /// the pair IS the operand; :W/:F (4 bytes) = 32LZ - the least half
    /// zero-filled; :S/:B/:H = CDF (convert to double float), UNMODELED (no
    /// executed path, and the functional CPU is not a valid oracle there -
    /// its SignExtendConstant D arm returns the raw value "for
    /// simplicity").</para>
    /// </remarks>
    [TestFixture]
    public class FLoopiDConstantOracleTests
    {
        private const uint LocalBase = 0x6000;

        /// <summary>Encode a host value as ND-500 native single bits.</summary>
        private static uint F(double v)
        {
            return Float500.FromDouble(v, out _, out _);
        }

        private static uint DMost(double v)
        {
            Float500.PairFromDouble(v, out uint most, out _, out _, out _);
            return most;
        }

        private static uint DLeast(double v)
        {
            Float500.PairFromDouble(v, out _, out uint least, out _, out _);
            return least;
        }

        /// <summary>Writes the 8 big-endian data-part bytes of a :D constant
        /// (MOST word first - the same most/least order every D memory pair
        /// uses) into a code buffer.</summary>
        private static void PutDConst(byte[] code, int at, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            code[at + 0] = (byte)(most >> 24);
            code[at + 1] = (byte)(most >> 16);
            code[at + 2] = (byte)(most >> 8);
            code[at + 3] = (byte)most;
            code[at + 4] = (byte)(least >> 24);
            code[at + 5] = (byte)(least >> 16);
            code[at + 6] = (byte)(least >> 8);
            code[at + 7] = (byte)least;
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

        // ---------------- F LOOPI (entry 000307B) ----------------

        /// <summary>
        /// F LOOPI register index: A1 counts 1.0 UP by +1.0 (the AM#6 init
        /// constant at entry 000307B) against the limit 3.0 in A2 - 3 body
        /// passes on both engines, A1 = +4.0 at exit. Plus the not-taken
        /// case (index above the limit - one pass, falls through).
        /// </summary>
        [Test]
        public void Oracle_FLoopi_RegisterIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("f loopi");

            // L0: W1 + 1 ; F LOOPI A1,A2,-2 (back to L0)
            byte[] code = { 0x54, 0x01, 0xFD, 0x1C, 0xD0, 0xD1, 0xFE };
            OracleState s = Seed();
            s.A[0] = F(1.0);
            s.A[1] = F(3.0);
            // 3 body passes + 3 loopi executions = 6 completions on both sides.
            tally.Count("A1 1.0->4.0 limit 3.0", OracleRunner.RunBoth(code, s, functionalInstructions: 6));

            // Not-taken: index 5.0, limit 3.0 - one pass, falls through.
            OracleState s2 = Seed();
            s2.A[0] = F(5.0);
            s2.A[1] = F(3.0);
            tally.Count("A1 5.0 limit 3.0 not taken", OracleRunner.RunBoth(code, s2, functionalInstructions: 2));

            tally.AssertAndPrint();
        }

        /// <summary>F LOOPI memory-index form: the shared 002323B ORMEM
        /// write-back (the CEOPT twin of F LOOPD's 002324B) lands the
        /// incremented encoded float at the operand EA.</summary>
        [Test]
        public void Oracle_FLoopi_MemoryIndex()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("f loopi mem");

            // L0: W1 + 1 ; F LOOPI B.4:B,A2,-2
            byte[] code = { 0x54, 0x01, 0xFD, 0x1C, 0x41, 0xD1, 0xFE };
            OracleState s = Seed();
            s.A[1] = F(3.0);
            OracleRunner.MemCell[] memSeed = { new OracleRunner.MemCell(LocalBase + 4, 4, F(1.0)) };
            OracleRunner.MemCell[] memCheck = { new OracleRunner.MemCell(LocalBase + 4, 4, 0) };
            tally.Count("mem index 1.0->4.0", OracleRunner.RunBoth(code, s, memSeed, memCheck, functionalInstructions: 6));
            tally.AssertAndPrint();
        }

        /// <summary>F LOOPI :H displacement form (0xFD21 - the TrailingDisp2
        /// row): same loop through the 2-byte backward displacement.</summary>
        [Test]
        public void Oracle_FLoopi_HalfwordDisp()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("f loopi :H");

            // L0: W1 + 1 ; F LOOPI:H A1,A2,-2 (2-byte displacement)
            byte[] code = { 0x54, 0x01, 0xFD, 0x21, 0xD0, 0xD1, 0xFF, 0xFE };
            OracleState s = Seed();
            s.A[0] = F(1.0);
            s.A[1] = F(3.0);
            tally.Count("A1 1.0->4.0 limit 3.0 (:H)", OracleRunner.RunBoth(code, s, functionalInstructions: 6));
            tally.AssertAndPrint();
        }

        // ---------------- D inline constants (item 100) ----------------

        /// <summary>
        /// D ADD3 with a :D constant as operand 1 (the DoublePair two-step
        /// constant delivery - most on the entry ORB, least on the 001157B
        /// second step; the EA1 advance on completion skips the constant and
        /// parks on the memory DEST for the 001106B/001107B pair store):
        /// [0x6200] := 2.5:D + D2. (The dest is MEMORY - a D REGISTER
        /// destination is a separate unmodeled path, ExecuteDestOperandWrite
        /// remarks.)
        /// </summary>
        [Test]
        public void Oracle_DAdd3_ConstantOp1()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d add3 const");
            OracleState s = Seed();
            SeedD(s, 2, 4.25);
            // D ADD3 2.5:D, D2, [0x6200]
            byte[] code = new byte[17];
            code[0] = 0xFC;
            code[1] = 0x6B;
            code[2] = 0xCC;
            PutDConst(code, 3, 2.5);            // bytes 3..10
            code[11] = 0xD1;                    // op2 = D2
            code[12] = 0xC4;                    // dest = absolute [0x6200]
            code[13] = 0x00; code[14] = 0x00; code[15] = 0x62; code[16] = 0x00;
            var memCheck = new[]
            {
                new OracleRunner.MemCell(0x6200, 4, 0),
                new OracleRunner.MemCell(0x6204, 4, 0),
            };
            tally.Count("2.5:D + 4.25", OracleRunner.RunBoth(code, s, null, memCheck));
            tally.AssertAndPrint();
        }

        /// <summary>
        /// D ADD3 with a MEMORY operand 1 and a :D constant as operand 2 -
        /// the constant least is consumed OFF THE XBL LATCH (the 001160B
        /// MV,DTOXBL read is stale-EA for a constant op2 and is overwritten
        /// by the 001161B ORB delivery, which runs after it in word order):
        /// [0x6200] := [0x6100] + 1.25:D.
        /// </summary>
        [Test]
        public void Oracle_DAdd3_ConstantOp2()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d add3 const op2");
            OracleState s = Seed();
            // D ADD3 [0x6100], 1.25:D, [0x6200]
            byte[] code = new byte[21];
            code[0] = 0xFC;
            code[1] = 0x6B;
            code[2] = 0xC4;                     // op1 = absolute [0x6100]
            code[3] = 0x00; code[4] = 0x00; code[5] = 0x61; code[6] = 0x00;
            code[7] = 0xCC;
            PutDConst(code, 8, 1.25);           // bytes 8..15
            code[16] = 0xC4;                    // dest = absolute [0x6200]
            code[17] = 0x00; code[18] = 0x00; code[19] = 0x62; code[20] = 0x00;
            var memSeed = new[]
            {
                new OracleRunner.MemCell(0x6100, 4, DMost(3.5)),
                new OracleRunner.MemCell(0x6104, 4, DLeast(3.5)),
            };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(0x6200, 4, 0),
                new OracleRunner.MemCell(0x6204, 4, 0),
            };
            tally.Count("3.5 + 1.25:D", OracleRunner.RunBoth(code, s, memSeed, memCheck));
            tally.AssertAndPrint();
        }

        /// <summary>Builds `L0: W1 + 1 ; D LOOPD D1, &lt;limit&gt;:D, -2` (back
        /// to L0).</summary>
        private static byte[] DLoopdConstCode(double limit)
        {
            byte[] code = new byte[15];
            code[0] = 0x54;
            code[1] = 0x01;
            code[2] = 0xFD;
            code[3] = 0x27;
            code[4] = 0xD0;                     // index D1
            code[5] = 0xCC;
            PutDConst(code, 6, limit);          // bytes 6..13
            code[14] = 0xFE;                    // disp -2 (relative to instruction start)
            return code;
        }

        /// <summary>
        /// D LOOPD with a :D constant LIMIT (the DoubleXbl most-only constant
        /// delivery - the 002262B limit-least MV,DTOXBL read is stale-EA for
        /// a constant and the 002263B ORB delivery overwrites the latch):
        /// D1 counts 5.0 down to 1.0 against the constant limit 2.0 - 4 body
        /// passes, D1 = 1.0 and P on the fall-through at exit. MICRO-ONLY:
        /// the functional Loopd reads F/D constant limits as INTEGER
        /// constants (see the discrepancy probe below), so it is not a valid
        /// answer key here - the loop count and exit value pin the microcode
        /// behavior directly.
        /// </summary>
        [Test]
        public void DLoopd_ConstantLimit_MicroPin()
        {
            byte[] code = DLoopdConstCode(2.0);
            OracleState s = Seed();
            SeedD(s, 1, 5.0);
            // 4 body passes + 4 loopd executions = 8 completions.
            OracleState final = OracleRunner.RunMicroOnly(code, s, null, null, out _, microCompletions: 8);
            Assert.That(final.X[0], Is.EqualTo(4u), "4 body passes (W1 + 1 each)");
            Assert.That(Float500.PairToDouble(final.A[0], final.E[0]), Is.EqualTo(1.0),
                "D1 decremented 5.0 -> 1.0 against the 2.0:D constant limit");
            Assert.That(final.P, Is.EqualTo(0x500Fu), "exit on the fall-through after the 15-byte loopd");

            // Not-taken: index 1.0 below the constant limit - one pass.
            OracleState s2 = Seed();
            SeedD(s2, 1, 1.0);
            OracleState f2 = OracleRunner.RunMicroOnly(code, s2, null, null, out _, microCompletions: 2);
            Assert.That(f2.X[0], Is.EqualTo(1u), "one body pass");
            Assert.That(Float500.PairToDouble(f2.A[0], f2.E[0]), Is.EqualTo(0.0), "D1 1.0 -> 0.0, below the limit");
            Assert.That(f2.P, Is.EqualTo(0x500Fu), "not taken - falls through");
        }

        /// <summary>KNOWN FUNCTIONAL-CPU DISCREPANCY (probe-pinned, functional
        /// NOT fixed - it is the read-only answer key): the functional Loopd
        /// (and Loopi/Loop) reads a CONSTANT limit of an F/D loop through
        /// ReadOperandAsIeeeFloatOrIntConstant, which treats EVERY constant
        /// as an INTEGER word - "(int)ReadOperandValue(operand, W, 4)"
        /// (mirroring the C reference's nd500_sign_extend_by_dtype WORD
        /// rule). For an 8-byte :D constant that keeps only the LOW 32 bits -
        /// the 2.0:D pattern 0x4080000000000000 becomes limit 0.0, and the
        /// functional loops until its budget runs out. The classic microcode
        /// delivers the raw pair (Table 13 row D: :D = NC - the 002263B
        /// EX,DIFF DOUBLE compares bit patterns, no conversion words exist on
        /// the path). The probe asserts the divergence is still there.</summary>
        [Test]
        public void DLoopd_ConstantLimit_KnownFunctionalCpuDiscrepancy_Probe()
        {
            byte[] code = DLoopdConstCode(2.0);
            OracleState s = Seed();
            SeedD(s, 1, 1.0);
            // Micro: 1.0 -> 0.0 < 2.0, falls through after ONE pass. The
            // functional's limit-0.0 misread TAKES the branch (0.0 >= 0.0).
            OracleRunner.Result r = OracleRunner.RunBoth(code, s, functionalInstructions: 2);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Diverge),
                "the int-constant-limit discrepancy must still be there (functional aligned? widen the corpus)");
            Assert.That(r.Micro!.P, Is.EqualTo(0x500Fu), "microword: not taken, falls through (limit = 2.0:D raw pair)");
            TestContext.Out.WriteLine($"probe diff (functional!=microword): {r.Diff}");
        }

        /// <summary>
        /// D MULAD with a :D constant x operand (the DoubleXbl shape's op1 -
        /// the ENTRY word's EA1+4 MV,DTOXBL read is stale for a constant op1,
        /// overwritten at the 002135B ORB): D1 := D1 * 2.0:D + D2.
        /// </summary>
        [Test]
        public void Oracle_DMulad_ConstantX()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d mulad const");
            OracleState s = Seed();
            SeedD(s, 1, 3.0);
            SeedD(s, 2, 1.25);
            // D1 MULAD 2.0:D, D2 = 3.0*2.0 + 1.25 = 7.25
            byte[] code = new byte[12];
            code[0] = 0xFC;
            code[1] = 0xF4;
            code[2] = 0xCC;
            PutDConst(code, 3, 2.0);            // bytes 3..10
            code[11] = 0xD1;                    // y = D2
            tally.Count("3.0*2.0:D+1.25", OracleRunner.RunBoth(code, s));
            tally.AssertAndPrint();
        }

        /// <summary>A :W constant feeding a D-typed instruction is Table 13's
        /// 32LZ row - the 4 data-part bytes are the MOST word, the 32 least
        /// significant bits are zero-filled (0x40800000:W under D = +2.0).
        /// This was a probe-pinned DISCREPANCY while the functional
        /// SignExtendConstant's D arm returned the raw value "for
        /// simplicity", which landed the 4 bytes in the LEAST half (a
        /// denormal-tiny D). The functional CPU now converts constants per
        /// Table 13 (ConvertConstantToFloatType), so both lanes must AGREE
        /// and the microword (Table 13) value is still asserted hard.</summary>
        [Test]
        public void DAdd3_WordConstant_32LZ_FunctionalCpuAgreesWithMicroword()
        {
            OracleState s = Seed();
            SeedD(s, 2, 1.5);
            // D ADD3 2.0:W, D2, [0x6200] - the :W constant carries the F/most
            // bit pattern of +2.0; 32LZ makes it the D value +2.0.
            uint w = F(2.0);
            byte[] code = { 0xFC, 0x6B, 0xCF, (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w,
                0xD1, 0xC4, 0x00, 0x00, 0x62, 0x00 };
            var memCheck = new[]
            {
                new OracleRunner.MemCell(0x6200, 4, 0),
                new OracleRunner.MemCell(0x6204, 4, 0),
            };
            OracleRunner.Result r = OracleRunner.RunBoth(code, s, null, memCheck);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "functional and microword must agree on the 32LZ row of Table 13: " + r.Diff);

            // The MICROWORD (Table 13) value asserted hard, micro-only.
            OracleRunner.RunMicroOnly(code, Seed2Of(1.5), null, memCheck, out uint[] microVals);
            double got = Float500.PairToDouble(microVals[0], microVals[1]);
            Assert.That(got, Is.EqualTo(3.5), "microword: 2.0:W (32LZ) + 1.5 = 3.5 per Table 13 row D");
        }

        /// <summary>Fresh seed with D2 = the given value (the probe reruns the
        /// micro side alone and must not reuse a consumed OracleState).</summary>
        private static OracleState Seed2Of(double d2)
        {
            OracleState s = Seed();
            SeedD(s, 2, d2);
            return s;
        }
    }
}
