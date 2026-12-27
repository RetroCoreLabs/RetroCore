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
    /// A1 (2026-09-02): the EXP / ALOG / ALOG2 / ALOG10 family RUN on the real
    /// microcode from entries 001064B-001073B. The real CPU-STAT trapped on
    /// <c>d4 alog2 r1</c> (FF AB D0) under the microword lane because the
    /// family had no map row; the rows are FamilyInferred and these tests are
    /// the measurement that decides whether they stay and which member each
    /// entry is.
    /// </summary>
    /// <remarks>
    /// <para><b>Running named the entries.</b> The first reading called
    /// 001064B "ALOG2" because it loads log2(e). Run, it delivered e^x - an
    /// exponential needs that constant just as much. The four pairs are EXP,
    /// ALOG, ALOG2, ALOG10 in that order (scale factors ln 2, 1.0, log10 2 in
    /// front of one shared log2 core).</para>
    /// <para><b>Two axes</b>: the host-math axis (micro alone, decoded to a
    /// host double, compared to the C# function with a tolerance) is the
    /// primary check - a polynomial is not bit-exact against Math.Exp/Log.
    /// The differential axis (RunBoth against the functional CpuND500) is run
    /// on values whose answer is an exact small number, where both engines
    /// should land on the same bits; a DIVERGE there with a correct host-math
    /// result is a last-bit or flag question to adjudicate, not a wrong
    /// entry.</para>
    /// <para>Budget: each routine is 60-100 straight words plus subroutines,
    /// far over the 64-word default.</para>
    /// </remarks>
    [TestFixture]
    public class FloatTranscendentalOracleTests
    {
        private const uint LocalBase = 0x6000;

        /// <summary>Relative tolerance for the single-precision result (22-bit
        /// mantissa; the same 1e-5 the float host-math axis uses).</summary>
        private const double FloatRelTol = 1e-5;

        /// <summary>Relative tolerance for the double result. The routines are
        /// polynomials evaluated in the ND 54-bit format; 1e-9 asks "is this
        /// the function" without asking for the last bits.</summary>
        private const double DoubleRelTol = 1e-9;

        /// <summary>Microword budget for one completion.</summary>
        private const int Budget = 8192;

        // Opcode bytes (functional table, Instructionset.Init.cs): F form
        // result register n is opcode+(n-1); the D form the same 0x2C higher.
        private const byte FExp = 0x74;
        private const byte FAlog = 0x78;
        private const byte FAlog2 = 0x7C;
        private const byte FAlog10 = 0x80;
        private const byte DExp = 0xA0;
        private const byte DAlog = 0xA4;
        private const byte DAlog2 = 0xA8;
        private const byte DAlog10 = 0xAC;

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
                R = 0x6800,
            };
            return s;
        }

        /// <summary>Seeds Dn (the AM#n:AL#n pair) with a host double.</summary>
        private static void SeedD(OracleState s, int n, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            s.A[n - 1] = most;
            s.E[n - 1] = least;
        }

        private static void AssertClose(double got, double truth, double relTol, string name)
        {
            if (truth == 0.0)
            {
                Assert.That(got, Is.EqualTo(0.0).Within(1e-6), $"{name}: expected 0, got {got}");
                return;
            }
            double rel = System.Math.Abs((got - truth) / truth);
            Assert.That(rel, Is.LessThan(relTol), $"{name}: got {got}, truth {truth}, rel err {rel}");
        }

        /// <summary>Fn OP A1 with the result in F2 (opcode+1, operand byte 0xD0
        /// = register 1), micro alone, decoded to a host double.</summary>
        private static double RunF(byte fOpcode, double x)
        {
            OracleState s = Seed();
            s.A[0] = F(x);
            OracleState r = OracleRunner.RunMicroOnly(new byte[] { 0xFF, (byte)(fOpcode + 1), 0xD0 }, s, null, null, out _,
                budgetOverride: Budget);
            return Float500.ToDouble(r.A[1]);
        }

        /// <summary>Dn OP D1 with the result in D4 (opcode+3 - the exact
        /// register shape CPU-STAT executes), micro alone.</summary>
        private static double RunD(byte dOpcode, double x)
        {
            OracleState s = Seed();
            SeedD(s, 1, x);
            OracleState r = OracleRunner.RunMicroOnly(new byte[] { 0xFF, (byte)(dOpcode + 3), 0xD0 }, s, null, null, out _,
                budgetOverride: Budget);
            return Float500.PairToDouble(r.A[3], r.E[3]);
        }

        private static void CheckFamily(string name, byte fOpcode, byte dOpcode, double[] xs, System.Func<double, double> truth)
        {
            for (int i = 0; i < xs.Length; i++)
            {
                double x = xs[i];
                double t = truth(x);
                double gf = RunF(fOpcode, x);
                TestContext.Out.WriteLine($"F {name}({x}) = {gf}  (truth {t})");
                AssertClose(gf, t, FloatRelTol, $"F {name}({x})");
                double gd = RunD(dOpcode, x);
                TestContext.Out.WriteLine($"D {name}({x}) = {gd}  (truth {t})");
                AssertClose(gd, t, DoubleRelTol, $"D {name}({x})");
            }
        }

        /// <summary>EXP from 001064B/001065B - the entries the first reading
        /// mislabelled ALOG2. Register operands, F and D forms.</summary>
        [Test]
        public void HostMath_Exp()
        {
            CheckFamily("exp", FExp, DExp, new[] { 0.0, 1.0, 2.0, 8.0, 0.25, -1.0, -3.5, 10.0 }, System.Math.Exp);
        }

        /// <summary>ALOG (natural log) from 001066B/001067B - scale ln 2 in
        /// front of the shared log2 core.</summary>
        [Test]
        public void HostMath_Alog()
        {
            CheckFamily("alog", FAlog, DAlog, new[] { 1.0, 2.0, 8.0, 0.5, 1024.0, 3.0, 10.0, 0.1 }, System.Math.Log);
        }

        /// <summary>ALOG2 from 001070B/001071B - scale 1.0 (AM#6), the
        /// instruction CPU-STAT trapped on.</summary>
        [Test]
        public void HostMath_Alog2()
        {
            CheckFamily("alog2", FAlog2, DAlog2, new[] { 1.0, 2.0, 4.0, 8.0, 0.5, 1024.0, 3.0, 10.0, 0.1, 1.5 }, System.Math.Log2);
        }

        /// <summary>ALOG10 from 001072B/001073B - scale log10 2.</summary>
        [Test]
        public void HostMath_Alog10()
        {
            CheckFamily("alog10", FAlog10, DAlog10, new[] { 1.0, 10.0, 100.0, 2.0, 0.001, 1024.0, 3.0 }, System.Math.Log10);
        }

        /// <summary>
        /// Memory operands: the F form's single-word <c>ORB TYP,F W,PMEM</c>
        /// read (4 bytes at B+0x14) and the D form's <c>MEM,RD1 MEMNBY=3</c>
        /// fetch plus the least-word ORB (8 bytes at B+0x18) - the DoublePair
        /// two-step delivery the F/D split rests on.
        /// </summary>
        [Test]
        public void HostMath_Alog2_MemoryOperands()
        {
            OracleState s = Seed();
            OracleState r = OracleRunner.RunMicroOnly(new byte[] { 0xFF, FAlog2, 0xC1, 0x14 }, s,
                new[] { new OracleRunner.MemCell(LocalBase + 0x14, 4, F(64.0)) }, null, out _,
                budgetOverride: Budget);
            double gf = Float500.ToDouble(r.A[0]);
            TestContext.Out.WriteLine($"F1 alog2 mem(64.0) -> A1=0x{r.A[0]:X8} = {gf}");
            AssertClose(gf, 6.0, FloatRelTol, "F alog2(mem 64.0)");

            Float500.PairFromDouble(256.0, out uint most, out uint least, out _, out _);
            OracleState d = Seed();
            OracleState rd = OracleRunner.RunMicroOnly(new byte[] { 0xFF, DAlog2, 0xC1, 0x18 }, d,
                new[]
                {
                    new OracleRunner.MemCell(LocalBase + 0x18, 4, most),
                    new OracleRunner.MemCell(LocalBase + 0x1C, 4, least),
                },
                null, out _, budgetOverride: Budget);
            double gd = Float500.PairToDouble(rd.A[0], rd.E[0]);
            TestContext.Out.WriteLine($"D1 alog2 mem(256.0) -> D1=0x{rd.A[0]:X8}:{rd.E[0]:X8} = {gd}");
            AssertClose(gd, 8.0, DoubleRelTol, "D alog2(mem 256.0)");
        }

        /// <summary>
        /// The differential axis on values with exact small answers, F form
        /// only (the functional D path drops mantissa bits by design - survey
        /// section 1.6 - so D is host-math only). A DIVERGE here alongside a
        /// green host-math test is a last-bit or flag difference to
        /// adjudicate, recorded by the tally.
        /// </summary>
        [Test]
        public void Oracle_F_ExactAnswers()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("transcendental F");
            (byte op, double x, string name)[] cases =
            {
                (FExp, 0.0, "exp(0)=1"),
                (FAlog, 1.0, "alog(1)=0"),
                (FAlog2, 1.0, "alog2(1)=0"),
                (FAlog2, 2.0, "alog2(2)=1"),
                (FAlog2, 8.0, "alog2(8)=3"),
                (FAlog2, 0.25, "alog2(0.25)=-2"),
                (FAlog2, 1024.0, "alog2(1024)=10"),
                (FAlog10, 1.0, "alog10(1)=0"),
                (FAlog10, 100.0, "alog10(100)=2"),
            };
            for (int i = 0; i < cases.Length; i++)
            {
                OracleState s = Seed();
                s.A[0] = F(cases[i].x);
                tally.Count(cases[i].name,
                    OracleRunner.RunBoth(new byte[] { 0xFF, (byte)(cases[i].op + 1), 0xD0 }, s, budgetOverride: Budget));
            }
            tally.AssertAndPrint();
        }

        // Opcode bytes for the INT/INTR family (functional table): F INT
        // 0xFE60+, D INT 0xFE64+, F INTR 0xFE68+, D INTR 0xFE6C+.
        private const byte FInt = 0x60;
        private const byte DInt = 0x64;
        private const byte FIntr = 0x68;
        private const byte DIntr = 0x6C;

        private static double RunFe(byte opcode, int resultReg, double x, bool isDouble)
        {
            OracleState s = Seed();
            if (isDouble)
            {
                SeedD(s, 1, x);
            }
            else
            {
                s.A[0] = F(x);
            }
            OracleState r = OracleRunner.RunMicroOnly(new byte[] { 0xFE, (byte)(opcode + resultReg - 1), 0xD0 }, s, null, null, out _,
                budgetOverride: Budget);
            return isDouble ? Float500.PairToDouble(r.A[resultReg - 1], r.E[resultReg - 1]) : Float500.ToDouble(r.A[resultReg - 1]);
        }

        /// <summary>
        /// INT (000250B/000251B) and INTR (000253B/000254B), F and D forms,
        /// against Math.Truncate and round-half-away-from-zero. The exact-.5
        /// inputs are PRINTED, not asserted against a truth: the hardware's
        /// rounding at .5 is not established (half-away is what the engine
        /// implements, marked [I] in FloatUnit.IntrDouble).
        /// </summary>
        [Test]
        public void HostMath_Int_Intr()
        {
            double[] xs = { 0.0, 1.0, 2.4, 2.6, -2.4, -2.6, 1234.75, -0.3, 1e6 + 0.5 - 0.5 };
            for (int i = 0; i < xs.Length; i++)
            {
                double x = xs[i];
                double tInt = System.Math.Truncate(x);
                double tIntr = System.Math.Sign(x) * System.Math.Floor(System.Math.Abs(x) + 0.5);

                double fi = RunFe(FInt, 2, x, false);
                double di = RunFe(DInt, 4, x, true);
                double fr = RunFe(FIntr, 2, x, false);
                double dr = RunFe(DIntr, 4, x, true);
                TestContext.Out.WriteLine($"int({x}): F={fi} D={di} (truth {tInt});  intr({x}): F={fr} D={dr} (truth {tIntr})");
                AssertClose(fi, tInt, FloatRelTol, $"F int({x})");
                AssertClose(di, tInt, DoubleRelTol, $"D int({x})");
                AssertClose(fr, tIntr, FloatRelTol, $"F intr({x})");
                AssertClose(dr, tIntr, DoubleRelTol, $"D intr({x})");
            }

            // Exact halves: recorded, not asserted (see the summary).
            double[] halves = { 0.5, 1.5, 2.5, -0.5, -2.5 };
            for (int i = 0; i < halves.Length; i++)
            {
                double x = halves[i];
                TestContext.Out.WriteLine($"[I] intr({x}): F={RunFe(FIntr, 2, x, false)} D={RunFe(DIntr, 4, x, true)} (engine: half-away-from-zero; hardware mode NOT established)");
            }
        }

        /// <summary>
        /// The differential axis for the F forms of INT and INTR, on values
        /// whose integer part is exact in both engines and away from .5 (the
        /// functional Intr uses Math.Round = half-to-even, and neither engine
        /// is the authority on that bit).
        /// </summary>
        [Test]
        public void Oracle_F_IntIntr()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("int/intr F");
            (byte op, double x, string name)[] cases =
            {
                (FInt, 2.75, "int(2.75)=2"),
                (FInt, -2.75, "int(-2.75)=-2"),
                (FInt, 0.25, "int(0.25)=0"),
                (FInt, 1024.0, "int(1024)=1024"),
                (FIntr, 2.75, "intr(2.75)=3"),
                (FIntr, -2.75, "intr(-2.75)=-3"),
                (FIntr, 2.25, "intr(2.25)=2"),
                (FIntr, 0.25, "intr(0.25)=0"),
            };
            for (int i = 0; i < cases.Length; i++)
            {
                OracleState s = Seed();
                s.A[0] = F(cases[i].x);
                tally.Count(cases[i].name,
                    OracleRunner.RunBoth(new byte[] { 0xFE, (byte)(cases[i].op + 1), 0xD0 }, s, budgetOverride: Budget));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// Dn COMP (0x3C+, entry 000025B -> 001125B, a status-only DIFF DOUBLE
        /// of the Rn pair minus the operand pair) - the third instruction in
        /// CPU-STAT's ceil(log2) routine. Micro-only flag pins, the same
        /// convention the F COMP pin uses: Z = 1 on equal, S = sign of (Rn -
        /// operand). The functional CpuND500 runs F/D COMP on the shared
        /// INTEGER entry (raw-bit subtract, Comp.cs:100-110), so RunBoth is
        /// not the axis here - the F COMP probe in FloatFamilyOracleTests
        /// records that discrepancy already.
        /// </summary>
        [Test]
        public void MicroPin_DComp_Flags()
        {
            (double rn, double op, int z, int s, string name)[] cases =
            {
                (3.0, 3.0, 1, 0, "3.0 comp 3.0 -> Z"),
                (3.0, 2.5, 0, 0, "3.0 comp 2.5 -> greater"),
                (2.5, 3.0, 0, 1, "2.5 comp 3.0 -> less (S)"),
                (-1.0, -2.0, 0, 0, "-1 comp -2 -> greater"),
                (0.0, 0.0, 1, 0, "0 comp 0 -> Z"),
                (1e15 + 1.0, 1e15, 0, 0, "double-precision difference seen"),
            };
            for (int i = 0; i < cases.Length; i++)
            {
                OracleState st = Seed();
                SeedD(st, 4, cases[i].rn);      // D4 = Rn
                SeedD(st, 1, cases[i].op);      // D1 = operand register
                OracleState r = OracleRunner.RunMicroOnly(new byte[] { 0x3F, 0xD0 }, st, null, null, out _,
                    budgetOverride: Budget);   // d4 comp r1 - CPU-STAT's own bytes
                TestContext.Out.WriteLine($"{cases[i].name}: Z={r.Zro} S={r.Sgn} C={r.Cry}");
                Assert.That(r.Zro, Is.EqualTo(cases[i].z), $"{cases[i].name}: Z");
                Assert.That(r.Sgn, Is.EqualTo(cases[i].s), $"{cases[i].name}: S");
                Assert.That(r.A[3], Is.EqualTo(st.A[3]), $"{cases[i].name}: D4 most untouched (status-only)");
                Assert.That(r.E[3], Is.EqualTo(st.E[3]), $"{cases[i].name}: D4 least untouched (status-only)");
            }
        }

        /// <summary>
        /// D BYCONV (0xFD5E, entry 000426B -> 002744B/002745B -> the 002726B
        /// F->BY tail): a double converted to a byte, the fourth instruction
        /// CPU-STAT's ceil(log2) routine needs. Register source D1, register
        /// destination R2 (FD 5E D0 D1), against the functional Byconv (ToInt64,
        /// truncation). The 002744B word adds BM#0 into the least word with a
        /// carry into the most - if that is a rounding step the 3.7 case says
        /// so by diverging, which is a finding, not a failure to hide.
        /// </summary>
        [Test]
        public void Oracle_DByconv()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("d byconv");
            double[] xs = { 3.0, -2.0, 0.0, 100.0, 3.7, -3.7, 127.0 };
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s = Seed();
                SeedD(s, 1, xs[i]);
                s.X[1] = 0x55555555;                    // R2 upper bytes: shows how the BY write lands
                OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0xFD, 0x5E, 0xD0, 0xD1 }, s, budgetOverride: Budget);
                if (r.Micro != null)
                {
                    TestContext.Out.WriteLine($"d byconv({xs[i]}): micro R2=0x{r.Micro.X[1]:X8} outcome={r.Outcome} {r.Diff}");
                }
                tally.Count($"d byconv({xs[i]})", r);
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY (probe-pinned, not fixed here): a
        /// double that does not fit a byte. The convert tail 002726B carries
        /// <c>COND,OVFL ... SET</c> and the microcode sets O = 1 (ND-05.009.4:
        /// overflow on a narrowing convert); the functional Byconv computes its
        /// <c>overflow</c> local and never writes the status bit. Micro-only
        /// pin: the low byte lands and O is set.
        /// </summary>
        [Test]
        public void DByconv_Overflow_SetsO_KnownFunctionalCpuDiscrepancy()
        {
            OracleState s = Seed();
            SeedD(s, 1, 1e6);
            s.X[1] = 0x55555555;
            OracleState r = OracleRunner.RunMicroOnly(new byte[] { 0xFD, 0x5E, 0xD0, 0xD1 }, s, null, null, out _,
                budgetOverride: Budget);
            TestContext.Out.WriteLine($"d byconv(1e6): micro R2=0x{r.X[1]:X8} O={r.Ovfl} - the functional leaves O=0");
            Assert.That(r.X[1], Is.EqualTo(0x40u), "low byte of 1000000 = 0x40, zero-filled");
            Assert.That(r.Ovfl, Is.EqualTo(1), "microcode: COND,OVFL SET on a narrowing convert");
        }
    }
}
