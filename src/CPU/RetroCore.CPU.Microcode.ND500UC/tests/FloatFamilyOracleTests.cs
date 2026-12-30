//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using MemCell = RetroCore.CPU.Microcode.ND500UC.Tests.OracleRunner.MemCell;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 7: the SINGLE-float instruction family through the
    /// differential oracle - F+ (entry 000050B), F- (000054B), F* (000060B),
    /// F/ (000066B -&gt; 001261-001262 -&gt; collect 001105B), F COMP (000024B)
    /// and F INCR (000155B -&gt; collect 001110B), all running the REAL
    /// CONT-STORE-10611 microwords against the functional CpuND500 answer key.
    /// </summary>
    /// <remarks>
    /// <para><b>Corpus bounds</b>: operand magnitudes stay inside the IEEE
    /// float range because BOTH engines deliberately use a host-float
    /// intermediate for add/sub/div (the functional ToIeee754Single path;
    /// Aap.cs:198-221 precedent) - ND-native values beyond 3.4e38 are legal in
    /// the 9-bit-exponent format but clip to infinity in that intermediate.
    /// Divide-by-zero stays out: the classic DZ arm (001264B -&gt; 5221B) walks
    /// uncarved trap-raise words.</para>
    /// <para><b>F COMP used to diverge by design, and no longer does (2026-09-22).</b> The
    /// classic entry 000024B is a TRUE float compare (EX,DIFF + ST,SAVF: C := 0, S = sign of
    /// the float difference), while the functional Comp.cs had been adjudicated against the
    /// ND-5000 B30, where F COMP runs on the SHARED INTEGER entry (raw-bit subtract: C =
    /// unsigned no-borrow, S = raw sign XOR W-overflow). Comp.cs said so itself and warned
    /// "if F COMP is ever remapped to COMPF this must extend to F too" - the classic microcode
    /// IS that remap, and the functional lane has since been aligned: it now routes
    /// DataType.F and .D to COMPF/COMPD with ST,SAVF clearing C. All three pinned cases match.</para>
    /// </remarks>
    [TestFixture]
    public class FloatFamilyOracleTests
    {
        private const uint LocalBase = 0x6000;
        private const uint RecordBase = 0x6800;

        /// <summary>Encode a host value as ND-500 native single bits.</summary>
        private static uint F(double v)
        {
            return Float500.FromDouble(v, out _, out _);
        }

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = RecordBase,
            };
            s.X[0] = 0x01010101;
            s.X[1] = 0x02020202;
            s.X[2] = 0x03030303;
            s.X[3] = 0x04040404;
            for (int i = 0; i < 4; i++)
            {
                s.A[i] = 0;                     // float accumulators seeded per case
                s.E[i] = 0xE0E0E000u + (uint)i;
            }
            return s;
        }

        private static void RunCase(OracleRunner.Tally tally, string name, byte[] code,
            OracleState seed, MemCell[]? memSeed = null, MemCell[]? memCheck = null)
        {
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck);
            tally.Count(name, r);
        }

        // Value pairs for the add/sub corpus (host doubles; all inside the
        // IEEE-float intermediate range - see fixture remarks).
        private static readonly double[,] AddPairs =
        {
            { 1.0, 2.0 },
            { 1.5, -0.5 },
            { -1.0, -2.25 },
            { 0.0, 3.25 },
            { 3.25, 0.0 },
            { 0.1, 0.2 },
            { 12345.678, -0.0009765625 },
            { 1e30, 1e30 },
            { -1.0, 1.0 },              // exact zero result
        };

        /// <summary>Fn + (opcodes 130B+ = 0x58+, entry 000050B = EX,SUM + XRES
        /// + ST,SAVF in ONE word) and Fn - (144B+ = 0x64+, entry 000054B =
        /// EX,DIFF): register, memory and float-overflow cases.</summary>
        [Test]
        public void Oracle_FAdd_FSub()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("F+/F-");
            // SINGLE-PRECISION ROUNDING, ONE ULP - the open T4.2 question, not a pass.
            // functional 3FCCCCCC vs microword 3FCCCCCD for 0.1+0.2, and 43A0735A vs 43A0735B
            // for 12345.678-0.0009765625. The two lanes round the last mantissa bit
            // differently; which one the real ARITH boards produce is UNVERIFIED and there is
            // no machine to ask. These two are named so the rest of the family stays a strict
            // zero-diverge gate, and so that a THIRD rounding case would still fail here.
            // Same class as the sweep's 52 F-typed off-by-1 divergences.
            // SETTLED: the rule is in ND-05.009.4, 7.2.7 (up when G is 1 and St or L is 1), FloatAdder does it, and both cases agree. No case
            // of this family may differ any more.
            for (int i = 0; i < AddPairs.GetLength(0); i++)
            {
                double x = AddPairs[i, 0];
                double y = AddPairs[i, 1];

                // F1 + A2 (register-mode operand reads the float accumulator).
                OracleState s = Seed();
                s.A[0] = F(x);
                s.A[1] = F(y);
                RunCase(tally, $"F1+A2 {x}+{y}", new byte[] { 0x58, 0xD1 }, s);

                // F2 - A3.
                OracleState s2 = Seed();
                s2.A[1] = F(x);
                s2.A[2] = F(y);
                RunCase(tally, $"F2-A3 {x}-{y}", new byte[] { 0x65, 0xD2 }, s2);
            }

            // Memory operands (4-byte float read through the OR'ed operand).
            OracleState sm = Seed();
            sm.A[0] = F(2.5);
            RunCase(tally, "F1+mem 2.5+0.75", new byte[] { 0x58, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, F(0.75)) });
            OracleState sm2 = Seed();
            sm2.A[3] = F(-10.0);
            RunCase(tally, "F4-mem -10-2.5", new byte[] { 0x67, 0xC1, 0x18 }, sm2,
                new MemCell[] { new MemCell(LocalBase + 0x18, 4, F(2.5)) });

            tally.AssertAndPrint();
        }

        /// <summary>
        /// <c>3e38 + 3e38</c> - BOTH LANES COMPUTE IT IN THE NATIVE RANGE (resolved 2026-09-22).
        ///
        /// <para><b>This was a pinned functional-CPU discrepancy and is not one any more.</b> It
        /// read: on float overflow the functional encodes the infinite intermediate as bits
        /// <c>0x00000000</c> - <c>ND500Float.FromDoubleNative</c> has no infinity branch, so
        /// <c>Math.ILogB(inf)</c> wraps the exponent negative and the underflow arm returns
        /// signed zero. Both lanes now answer <c>0x6070D8F3</c> = 6e38, bit for bit.</para>
        ///
        /// <para><b>The cause was never overflow POLICY - it was where the intermediate got
        /// narrowed.</b> <c>3e38+3e38 = 6e38</c> is REPRESENTABLE in the ND 9-bit exponent
        /// format, so there is no overflow to have a policy about. The microword side stopped
        /// narrowing through a host <c>float</c> on 2026-09-05, the functional side no longer
        /// produces an infinite intermediate either, and with no infinity there is nothing for
        /// <c>ILogB</c> to wrap.</para>
        ///
        /// <para><b>The old caveat is kept because it still stands.</b> Two emulators agreeing is
        /// not evidence about the hardware: what the real ARITH boards answer here is UNVERIFIED
        /// and cannot be checked - there is no machine. Both lanes now follow the
        /// representable-range reading, which is the manual's, but that is a reading.</para>
        /// </summary>
        [Test]
        public void FAdd_Overflow_BothLanesComputeInNativeRange()
        {
            OracleState so = Seed();
            so.A[0] = F(3e38);
            so.A[1] = F(3e38);
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0x58, 0xD1 }, so);
            TestContext.Out.WriteLine(
                $"3e38+3e38  outcome={r.Outcome}  "
                + $"functional A1=0x{(r.Functional == null ? 0 : r.Functional.A[0]):X8} "
                + $"({(r.Functional == null ? 0 : Float500.ToDouble(r.Functional.A[0])):G6})  "
                + $"microword A1=0x{(r.Micro == null ? 0 : r.Micro.A[0]):X8} "
                + $"({(r.Micro == null ? 0 : Float500.ToDouble(r.Micro.A[0])):G6})");
            // RESOLVED 2026-09-22 - BOTH LANES NOW ANSWER 6e38, bit for bit (0x6070D8F3).
            // The discrepancy was never about overflow policy in the end: it existed because the
            // two lanes narrowed the intermediate differently. The microword side stopped
            // narrowing through a host `float` on 2026-09-05 (3e38+3e38 = 6e38 IS representable
            // in the ND 9-bit exponent format - see HostMath_FAdd_BeyondFloatRange_ReportOnly),
            // and the functional lane no longer produces an infinite intermediate either, so
            // there is no infinity left for ILogB to wrap into zero bits.
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "both lanes should compute 3e38+3e38 in the native range. A Diverge means one of "
                + "them went back to narrowing the intermediate through a host float, which "
                + "produces an infinity and then encodes it as zero bits");
            Assert.That(Float500.ToDouble(r.Micro!.A[0]), Is.EqualTo(6e38).Within(1e32),
                "microword: the real sum, in range, no saturation");
            Assert.That(r.Micro!.Ovfl, Is.EqualTo(0), "microword: 6e38 is in range, so no overflow");
            Assert.That(r.Functional!.A[0], Is.EqualTo(r.Micro!.A[0]),
                "functional: the same encoding, not the old zero-bits infinity");

            // STILL UNVERIFIED, and the old comment's caveat is kept because agreement between
            // two emulators is not evidence about the hardware: what the real ARITH boards
            // answer for this sum has never been checked, and cannot be - there is no machine.
            // Both lanes now follow the representable-range reading, which is the manual's, but
            // that is a reading and not a measurement.
        }

        /// <summary>Fn * (160B+ = 0x70+, entry 000060B = EX,MUL under TYP,F,
        /// XRES + ST,SAVF in one word).</summary>
        [Test]
        public void Oracle_FMul()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("F*");
            double[,] pairs =
            {
                { 1.5, 2.0 },
                { -2.5, 3.0 },
                { -1.25, -4.0 },
                { 0.0, 55.5 },
                { 55.5, 0.0 },
                { 0.1, 10.0 },
                { 1e19, 1e19 },         // product 1e38: inside the float range
            };
            for (int i = 0; i < pairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.A[0] = F(pairs[i, 0]);
                s.A[1] = F(pairs[i, 1]);
                RunCase(tally, $"F1*A2 {pairs[i, 0]}*{pairs[i, 1]}", new byte[] { 0x70, 0xD1 }, s);
            }
            OracleState sm = Seed();
            sm.A[2] = F(6.5);
            RunCase(tally, "F3*mem 6.5*-2", new byte[] { 0x72, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, F(-2.0)) });
            tally.AssertAndPrint();
        }

        /// <summary>Fn / (174B+ = 0x7C+, entry 000066B): the REAL reciprocal
        /// pipeline - EX,ARMULA at the entry, EX,BRMULP at 001261B, EX,APIMUL
        /// at 001262B, collect at 001105B (ALU,BDIR BSEL=700 XRES ST,SAVF) -
        /// plus the dividend-zero arm (001262B's MZRO test -&gt; 001263B FZRO).</summary>
        [Test]
        public void Oracle_FDiv()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("F/");
            // THE KNOWN DIVERGENCE HERE IS GONE - ENTRY REMOVED 2026-09-27, AND THE TEST DEMANDED IT.
            //
            // It used to read `tally.AllowKnownDiverge("F1/A2 1/3")` for the one-ULP rounding question
            // of T4.2: 1/3 gave functional 3FD55555 against microword 3FD55556. T4.2 removed the
            // host-float casts from EX,ARMULA so the divide rounds ONCE instead of twice, and this case
            // now MATCHES.
            //
            // The tally refused to let the stale entry stand, which is the behaviour worth keeping:
            // "'F1/A2 1/3' is listed as a KNOWN divergence but did NOT diverge. If it is fixed, delete
            // the AllowKnownDiverge entry ... leaving it would hide a later regression on this case."
            // A whitelist that outlives its defect silences the next one, so the test fails on a fixed
            // case just as loudly as on a broken one. Every divide in this family is now strict.
            double[,] pairs =
            {
                { 6.0, 3.0 },
                { 1.0, 3.0 },
                { -7.5, 2.5 },
                { 100.0, -8.0 },
                { -1.0, -4.0 },
                { 0.0, 5.0 },           // dividend zero -> the FZRO arm
                { 0.015625, 64.0 },
            };
            for (int i = 0; i < pairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.A[0] = F(pairs[i, 0]);
                s.A[1] = F(pairs[i, 1]);
                RunCase(tally, $"F1/A2 {pairs[i, 0]}/{pairs[i, 1]}", new byte[] { 0x7C, 0xD1 }, s);
            }
            OracleState sm = Seed();
            sm.A[1] = F(9.0);
            RunCase(tally, "F2/mem 9/1.5", new byte[] { 0x7D, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, F(1.5)) });
            tally.AssertAndPrint();
        }

        /// <summary>Fn COMP (070B+ = 0x38+, entry 000024B - the true float
        /// compare): the corpus keeps to the cases where the classic SAVF shape
        /// and the functional's B30-shaped raw-bit compare AGREE (a &lt; b with
        /// C = 0 on both; positive-vs-negative where the raw W-overflow
        /// correction lands on the float answer). The disagreeing cases are
        /// pinned in the probe below.</summary>
        [Test]
        public void Oracle_FComp_AgreeingCases()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("F COMP (agreeing)");
            double[,] pairs =
            {
                { 1.0, 2.0 },           // a<b positive: C=0/S=1/Z=0 on both
                { 0.5, 100.0 },
                { 0.001, 0.0015 },
                { 1.0, -1.0 },          // pos vs neg: raw overflow correction agrees
                { 2.5, -1000.0 },
            };
            for (int i = 0; i < pairs.GetLength(0); i++)
            {
                OracleState s = Seed();
                s.A[0] = F(pairs[i, 0]);
                s.A[1] = F(pairs[i, 1]);
                RunCase(tally, $"F1 COMP A2 {pairs[i, 0]} vs {pairs[i, 1]}", new byte[] { 0x38, 0xD1 }, s);
            }
            OracleState sm = Seed();
            sm.A[0] = F(1.5);
            RunCase(tally, "F1 COMP mem 1.5 vs 2.5", new byte[] { 0x38, 0xC1, 0x14 }, sm,
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, F(2.5)) });
            tally.AssertAndPrint();
        }

        /// <summary>
        /// F COMP - BOTH LANES NOW COMPARE AS FLOAT (resolved 2026-09-22).
        ///
        /// <para>The classic F COMP entry 000024B saves FLOAT status (ST,SAVF: C := 0 always,
        /// S = sign of the float difference). The functional <c>Comp.cs</c> used to run the
        /// B30's raw-bit integer compare for F (C = unsigned no-borrow, S = raw sign XOR
        /// W-overflow), so these three cases were pinned as expected divergences with the
        /// note *"if the functional is ever aligned to the classic, these turn red"*.</para>
        ///
        /// <para><b>They turned red, and the functional was the side that moved:</b> it now
        /// routes <c>DataType.F</c> and <c>.D</c> to COMPF @002143 / COMPD @002147 and saves
        /// via ST,SAVF. All three cases match with an EMPTY diff. Flipped to assert Match, so
        /// they now pin the agreement and fail if either lane regresses.</para>
        ///
        /// <para>The MICROWORD values are still asserted hard, because it is the authority -
        /// a Match against a functional lane that had drifted would otherwise be worthless.</para>
        /// </summary>
        [Test]
        public void FComp_BothLanesCompareAsFloat()
        {
            // Case 1: a > b positive (2.0 vs 1.0). Classic: C=0 (SAVF), S=0,
            // Z=0. Functional: C=1 (no borrow on raw bits).
            OracleState s = Seed();
            s.A[0] = F(2.0);
            s.A[1] = F(1.0);
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0x38, 0xD1 }, s);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "both lanes should run F COMP as a FLOAT compare with ST,SAVF clearing C. A "
                + "Diverge means the functional went back to the B30 raw-bit integer compare");
            Assert.That(r.Micro!.Cry, Is.Zero, "classic SAVF: C := 0 always");
            Assert.That(r.Micro!.Sgn, Is.Zero, "classic: S = sign of (2.0 - 1.0) = 0");
            Assert.That(r.Micro!.Zro, Is.Zero);
            TestContext.Out.WriteLine($"probe diff (functional!=microword): {r.Diff}");

            // Case 2: both negative (-1.0 vs -2.0; -1.0 > -2.0). Classic:
            // S=0 (float difference +1.0). Functional: raw-bit subtract gives
            // S=1 (no W-overflow between same-sign bit patterns).
            OracleState s2 = Seed();
            s2.A[0] = F(-1.0);
            s2.A[1] = F(-2.0);
            OracleRunner.Result r2 = OracleRunner.RunBoth(new byte[] { 0x38, 0xD1 }, s2);
            Assert.That(r2.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "the negative pair orders by true float value on both lanes now");
            Assert.That(r2.Micro!.Sgn, Is.Zero, "classic: -1.0 > -2.0 -> S = 0 (true float ordering)");
            Assert.That(r2.Micro!.Cry, Is.Zero, "classic SAVF: C := 0");
            TestContext.Out.WriteLine($"probe diff (functional!=microword): {r2.Diff}");

            // Case 3: equal values. Classic: Z=1, C=0. Functional: Z=1, C=1.
            OracleState s3 = Seed();
            s3.A[0] = F(42.5);
            s3.A[1] = F(42.5);
            OracleRunner.Result r3 = OracleRunner.RunBoth(new byte[] { 0x38, 0xD1 }, s3);
            Assert.That(r3.Outcome, Is.EqualTo(OracleRunner.Outcome.Match));
            Assert.That(r3.Micro!.Zro, Is.EqualTo(1), "classic: equal -> Z = 1");
            Assert.That(r3.Micro!.Cry, Is.Zero, "classic SAVF: C := 0");
        }

        /// <summary>F INCR (opcode 120B = 0x50, entry 000155B: EX,SUM with the
        /// init constant AM#6 = +1.0, collect 001110B writes the result back
        /// through a plain 4-byte MEMRQ at the operand EA + ST,SAVF). Memory
        /// operands only - the collect's plain write targets EA1, which only a
        /// memory operand defines (the register-mode fan-out is untested until
        /// a register case pins how the hardware suppresses that write).</summary>
        [Test]
        public void Oracle_FIncr_Memory()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("F INCR");
            double[] values = { 2.5, -1.0, 0.0, -0.25, 1e10 };
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = Seed();
                RunCase(tally, $"F INCR mem {values[i]}", new byte[] { 0x50, 0xC1, 0x14 }, s,
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, F(values[i])) },
                    new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0) });
            }
            tally.AssertAndPrint();
        }
    }
}
