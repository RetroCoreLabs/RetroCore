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
    /// Why do the transcendental golden families diverge ONLY on constant
    /// operands, and is the constant DELIVERY path implicated? Answer, measured
    /// 2026-09-04: it is not. The same values delivered through a REGISTER are
    /// wrong too, so the entries themselves have real defects and the operand
    /// form is a red herring.
    /// </summary>
    /// <remarks>
    /// <para>The question arose because raising the sweep's per-file sample cap
    /// showed that all 156 divergences across ATAN, ASIN, ACOS, ALOG, ALOG2,
    /// ALOG10 and EXP are <c>$constant</c> operands, with no register or memory
    /// case differing anywhere. That is consistent with a broken constant path
    /// AND with the constants simply being the awkward values. Feeding the
    /// corpus's exact bit patterns through a register separates the two.</para>
    /// <para>These started as tests that PINNED the defects. On 2026-09-04 the one
    /// cause behind all of them was found and fixed - JMPREL has a one-word DELAY
    /// SLOT, and the sequencer was skipping it, which dropped the arctangent's
    /// closing multiply by z at 006217B and left the Taylor polynomial's leading
    /// 1.0 standing as the answer. They now assert CORRECTNESS: ATAN, ATAN2, ASIN
    /// and ACOS all agree with the host to better than 1e-7.</para>
    /// <para>Corpus constants decoded as ND single (exponent bits 30-22):
    /// <c>0x3F800000</c> = 0.125, <c>0x40000000</c> = 0.5,
    /// <c>0xBF800000</c> = -0.125.</para>
    /// </remarks>
    [TestFixture]
    public sealed class TranscendentalConstantPathTests
    {
        private const uint LocalBase = 0x6000;
        private const int Budget = 8192;

        private const byte FAsin = 0x5C;
        private const byte FAcos = 0x64;
        private const byte FAtan = 0x6C;
        private const byte FAtan2 = 0x70;

        private static OracleState Seed()
        {
            return new OracleState { L = 0x00051111, B = LocalBase, R = 0x6800 };
        }

        /// <summary>F2 := op(F1) with F1 seeded from RAW ND bits, register operand.</summary>
        private static double RunFromBits(byte opcode, uint bits)
        {
            OracleState s = Seed();
            s.A[0] = bits;
            OracleState r = OracleRunner.RunMicroOnly(
                new byte[] { 0xFF, (byte)(opcode + 1), 0xD0 }, s, null, null, out _, budgetOverride: Budget);
            return Float500.ToDouble(r.A[1]);
        }

        /// <summary>
        /// ATAN is accurate to single precision. It used to be off by EXACTLY ONE,
        /// and the cause was the JMPREL delay slot: 006217B, the Taylor series'
        /// closing multiply by z, sits at the JMPREL's Mpc+1 and the sequencer
        /// skipped it, leaving the polynomial value ~1.0 standing as the answer.
        /// </summary>
        /// <remarks>
        /// A5 traced the offset to the relative-jump dispatch "stepping over"
        /// 006217B. That reading was right about the WORD and wrong about the
        /// mechanism: the target arithmetic <c>Mpc + 1 + CAR</c> is correct and
        /// lands on the right octant constant (measured - AM#27 = 4 selects
        /// 006224B = atan(4/8)); what was missing is that JMPREL executes Mpc+1
        /// as a DELAY SLOT before transferring. See the JMPREL case in
        /// <c>Sequencer.cs</c> for the store-wide evidence.
        /// </remarks>
        [Test]
        public void Atan_IsAccurateToSinglePrecision()
        {
            double x = Float500.ToDouble(0x3F800000);
            double got = RunFromBits(FAtan, 0x3F800000);
            double offset = got - System.Math.Atan(x);
            TestContext.Out.WriteLine($"atan({x}) -> {got}, host {System.Math.Atan(x)}, offset {offset}");
            Assert.That(offset, Is.EqualTo(0.0).Within(1e-6), "atan is correct to single precision");
        }

        /// <summary>
        /// DIAGNOSTIC (prints, asserts nothing that can fail on values): asin over
        /// a range, with the implied second argument of the atan2 core recovered
        /// from the answer. asin(x) = atan2(x, s) where s should be sqrt(1-x*x),
        /// so s = x / tan(asin_result). Comparing the recovered s against the true
        /// sqrt(1-x*x) says whether the fault is in that square root or in the
        /// atan2 core itself.
        /// </summary>
        [Test]
        public void Asin_RecoverTheImpliedSecondArgument_Diagnostic()
        {
            double[] xs = { 0.125, 0.25, 0.5, 0.75, -0.125 };
            foreach (double x in xs)
            {
                uint bits = Float500.FromDouble(x, out _, out _);
                double got = RunFromBits(FAsin, bits);
                double trueS = System.Math.Sqrt(1.0 - x * x);
                double impliedS = System.Math.Abs(System.Math.Tan(got)) < 1e-12
                    ? double.NaN : x / System.Math.Tan(got);
                TestContext.Out.WriteLine(
                    $"x={x,7} asin->{got,20} true={System.Math.Asin(x),20} "
                    + $"impliedS={impliedS,20} trueS={trueS,20} ratio={impliedS / trueS,20}");
            }
            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: the two-argument arctangent, measured directly. It is the
        /// core ASIN and ACOS are built on, and the golden corpus has NO vectors
        /// for it at all, so nothing has ever checked it.
        /// </summary>
        [Test]
        public void Atan2_AgainstHost_Diagnostic()
        {
            (double y, double x)[] cases =
            {
                (0.125, 0.9921567416492215),    // the pair asin(0.125) forms
                (0.25, 0.9682458365518543),
                (0.5, 0.8660254037844386),
                (1.0, 1.0),
                (1.0, 2.0),
                (2.0, 1.0),
            };
            foreach ((double y, double x) in cases)
            {
                OracleState s = Seed();
                s.A[0] = Float500.FromDouble(y, out _, out _);
                s.A[1] = Float500.FromDouble(x, out _, out _);
                OracleState r = OracleRunner.RunMicroOnly(
                    new byte[] { 0xFF, (byte)(FAtan2 + 2), 0xD0, 0xD1 }, s, null, null, out _, budgetOverride: Budget);
                double got = Float500.ToDouble(r.A[2]);
                double want = System.Math.Atan2(y, x);
                TestContext.Out.WriteLine($"atan2({y}, {x}) -> {got,20} host {want,20} err {got - want,20}");
            }
            Assert.Pass();
        }

        /// <summary>
        /// ATAN2 is accurate to single precision across the octants. The golden
        /// corpus has NO vectors for this instruction, so these are the only
        /// checks it has.
        /// </summary>
        /// <remarks>
        /// It used to carry an exact +/-1.0: <c>atan2(1,2)</c> came out +1.0 too
        /// large, <c>atan2(2,1)</c> -1.0 too small, while <c>atan2(1,1)</c> was
        /// already right because it takes a different tail (006146B-006151B) that
        /// never reaches the JMPREL at 006216B. The sign flip was the octant tail
        /// 006213B multiplying by AM#36 = +/-1, which turned one missing multiply
        /// into a symmetric pair of unit errors. Fixed by giving JMPREL its delay
        /// slot - see <see cref="Atan_IsAccurateToSinglePrecision"/>.
        /// </remarks>
        [Test]
        public void Atan2_IsAccurateAcrossOctants()
        {
            double Run(double y, double x)
            {
                OracleState s = Seed();
                s.A[0] = Float500.FromDouble(y, out _, out _);
                s.A[1] = Float500.FromDouble(x, out _, out _);
                OracleState r = OracleRunner.RunMicroOnly(
                    new byte[] { 0xFF, (byte)(FAtan2 + 2), 0xD0, 0xD1 }, s, null, null, out _, budgetOverride: Budget);
                return Float500.ToDouble(r.A[2]);
            }

            // 1,1 is the control that was ALWAYS right - it takes the short tail.
            Assert.That(Run(1.0, 1.0), Is.EqualTo(System.Math.Atan2(1.0, 1.0)).Within(1e-6),
                "atan2(1,1) - the octant constant carries it with no polynomial term");
            Assert.That(Run(1.0, 2.0), Is.EqualTo(System.Math.Atan2(1.0, 2.0)).Within(1e-6), "atan2(1,2)");
            Assert.That(Run(2.0, 1.0), Is.EqualTo(System.Math.Atan2(2.0, 1.0)).Within(1e-6), "atan2(2,1)");

            // Ratios BETWEEN table points, where the Taylor term actually matters:
            // 006217B's multiply by z is the whole difference here.
            Assert.That(Run(1.0, 3.0), Is.EqualTo(System.Math.Atan2(1.0, 3.0)).Within(1e-6), "atan2(1,3) - off a table point");
            Assert.That(Run(1.0, 7.0), Is.EqualTo(System.Math.Atan2(1.0, 7.0)).Within(1e-6), "atan2(1,7) - off a table point");
            Assert.That(Run(-1.0, 2.0), Is.EqualTo(System.Math.Atan2(-1.0, 2.0)).Within(1e-6), "atan2(-1,2) - negative y");
        }

        /// <summary>
        /// ASIN and ACOS are accurate to single precision. Both are wrappers on
        /// the same two-argument arctangent core, so the 8.5e-4 error they used to
        /// carry was one fault, and fixing the JMPREL delay slot fixed both.
        /// </summary>
        /// <remarks>
        /// Their errors cancel on the same argument because <c>acos(x) = pi/2 -
        /// asin(x)</c> makes that arithmetic, so the cancellation alone never
        /// showed which one was at fault - only that ACOS added nothing of its
        /// own. Measured after the fix: asin -5.6e-09, acos -7.0e-08.
        /// </remarks>
        [Test]
        public void AsinAndAcos_AreAccurateToSinglePrecision()
        {
            double[] xs = { 0.125, 0.25, 0.5, 0.75, -0.125, -0.5 };
            for (int i = 0; i < xs.Length; i++)
            {
                double x = xs[i];
                uint bits = Float500.FromDouble(x, out _, out _);
                double asinGot = RunFromBits(FAsin, bits);
                double acosGot = RunFromBits(FAcos, bits);
                TestContext.Out.WriteLine(
                    $"x={x,7}  asin err {asinGot - System.Math.Asin(x),14}  acos err {acosGot - System.Math.Acos(x),14}");
                Assert.That(asinGot, Is.EqualTo(System.Math.Asin(x)).Within(1e-6), $"asin({x})");
                Assert.That(acosGot, Is.EqualTo(System.Math.Acos(x)).Within(1e-6), $"acos({x})");
            }
        }

        /// <summary>
        /// DIAGNOSTIC for the 2026-09-04 hypothesis "the math functions need the
        /// microcode startup/initialise code to run first". The cold start loads
        /// the float constant registers at 000633B-000640B, and the ATAN/ATAN2
        /// error is EXACTLY one, which is exactly what an unloaded +/-1.0
        /// constant would produce. This prints what the harness's boot actually
        /// leaves in them.
        /// </summary>
        /// <remarks>
        /// The init words, from
        /// <c>MC\CONT-STORE-10611-CFG-LABELLED-2026-09-04.txt</c>:
        /// <code>
        /// 000633B ALU,ADIR A,XD,LARG LARG=30020000000 D,AM#4   ; -1.0 most half
        /// 000634B ALU,FZRO                            D,AL#4   ;      least half
        /// 000635B ALU,FZRO                            D,AD#5   ;  0.0 both halves
        /// 000636B ALU,ADIR A,XD,LARG LARG=10020000000 D,AM#6   ; +1.0 most half
        /// 000637B ALU,FZRO                            D,AL#6   ;      least half
        /// 000640B ALU,ADIR A,XD,SARG SARG=177777      D,AD#37  ; integer -1
        /// </code>
        /// ND single float has the sign in bit 31 and a 9-bit exponent in bits
        /// 30-22 biased by 256, with the mantissa normalised to [0.5, 1), so
        /// LARG 30020000000B = 0xC0400000 = -1.0 and 10020000000B = 0x40400000 =
        /// +1.0. AM#n is the MOST significant half of the 64-bit pair and AL#n
        /// the LEAST - a DOUBLE constant needs BOTH, which is why the init writes
        /// them in pairs.
        /// </remarks>
        [Test]
        public void BootLoadsTheFloatConstantRegisters_Diagnostic()
        {
            uint am4 = 0, al4 = 0, am5 = 0, al5 = 0, am6 = 0, al6 = 0, am31 = 0, al31 = 0;
            OracleRunner.RunMicroOnly(
                new byte[] { 0x03 }, Seed(), null, null, out _,
                microSetup: cpu =>
                {
                    am4 = cpu.Regs.Am[4]; al4 = cpu.Regs.Al[4];
                    am5 = cpu.Regs.Am[5]; al5 = cpu.Regs.Al[5];
                    am6 = cpu.Regs.Am[6]; al6 = cpu.Regs.Al[6];
                    am31 = cpu.Regs.Am[31]; al31 = cpu.Regs.Al[31];
                });

            TestContext.Out.WriteLine($"AM#4 =0x{am4:X8} AL#4 =0x{al4:X8}   want C0400000 / 00000000  (-1.0)");
            TestContext.Out.WriteLine($"AM#5 =0x{am5:X8} AL#5 =0x{al5:X8}   want 00000000 / 00000000  ( 0.0)");
            TestContext.Out.WriteLine($"AM#6 =0x{am6:X8} AL#6 =0x{al6:X8}   want 40400000 / 00000000  (+1.0)");
            TestContext.Out.WriteLine($"AM#37=0x{am31:X8} AL#37=0x{al31:X8}   want FFFFFFFF / FFFFFFFF  (int -1)");
            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: which microwords an ATAN2 actually walks, and what the
        /// octant tail (006212B-006214B) has in its registers when it finishes.
        /// </summary>
        /// <remarks>
        /// The tail, read from
        /// <c>MC\CONT-STORE-10611-CFG-LABELLED-2026-09-04.txt</c>:
        /// <code>
        /// 006211B AM#11 := AM#34 * AM#11        SEQ?303 (call) -> 006215B
        /// 006215B CAR   := AM#27 + 1            the octant index
        /// 006216B AM#31 := AM#11 + AM#6         JMPREL -> 006220B + AM#27
        /// 006220B AM#20 := 0.0                  (k=0 arm)   JMPSTK -> 006212B
        /// 006221B.. AM#20 := one of eight LARG constants   JMPSTK -> 006212B
        /// 006212B AM#31 := AM#31 + AM#20
        /// 006213B AM#31 := AM#31 * AM#36
        /// 006214B result := AM#31 + AM#35       PRF,EOP
        /// </code>
        /// Nothing after 006213B touches AM#20/31/35/36, so reading them once the
        /// instruction has retired shows exactly what the tail used. The point of
        /// interest is 006216B's <c>B,AM#6/B,ONE</c>: our disassembler prints two
        /// mnemonics for that B-select code, and if the engine takes the float
        /// constant +1.0 where the hardware does not, the tail's multiply by
        /// AM#36 = +/-1 turns it into the exact +/-1.0 offset that
        /// <see cref="Atan2_HasAnExactUnitOffset_OpenBug"/> pins.
        /// </remarks>
        [Test]
        public void Atan2_OctantTailRegisters_Diagnostic()
        {
            void Trace(double y, double x)
            {
                OracleState s = Seed();
                s.A[0] = Float500.FromDouble(y, out _, out _);
                s.A[1] = Float500.FromDouble(x, out _, out _);
                ushort[] ring = System.Array.Empty<ushort>();
                uint am11 = 0, am20 = 0, am27 = 0, am31 = 0, am33 = 0, am34 = 0, am35 = 0, am36 = 0;
                OracleState r = OracleRunner.RunMicroOnly(
                    new byte[] { 0xFF, (byte)(FAtan2 + 2), 0xD0, 0xD1 }, s, null, null, out _,
                    budgetOverride: Budget,
                    microInspect: cpu =>
                    {
                        ring = cpu.CsRing();
                        am11 = cpu.Regs.Am[9]; am20 = cpu.Regs.Am[16]; am27 = cpu.Regs.Am[23];
                        am31 = cpu.Regs.Am[25]; am33 = cpu.Regs.Am[27]; am34 = cpu.Regs.Am[28];
                        am35 = cpu.Regs.Am[29]; am36 = cpu.Regs.Am[30];
                    });

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < ring.Length; i++)
                {
                    sb.Append(System.Convert.ToString(ring[i], 8)).Append(' ');
                }

                double got = Float500.ToDouble(r.A[2]);
                TestContext.Out.WriteLine($"=== atan2({y}, {x}) -> {got}  host {System.Math.Atan2(y, x)}  err {got - System.Math.Atan2(y, x)}");
                TestContext.Out.WriteLine($"    AM#11={Float500.ToDouble(am11)} AM#20={Float500.ToDouble(am20)} "
                    + $"AM#27=0x{am27:X8} AM#31={Float500.ToDouble(am31)}");
                TestContext.Out.WriteLine($"    AM#33={Float500.ToDouble(am33)} AM#34={Float500.ToDouble(am34)} "
                    + $"AM#35={Float500.ToDouble(am35)} AM#36={Float500.ToDouble(am36)}");
                TestContext.Out.WriteLine("    CS: " + sb.ToString());
            }

            Trace(1.0, 1.0);        // the control - correct today
            Trace(1.0, 2.0);        // +1.0 out
            Trace(2.0, 1.0);        // -1.0 out
            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: where does ALOG's overflow flag come from? The corpus shows
        /// alog and alog10 each diverging on O alone for 8 vectors whose VALUES
        /// agree, and ND-05.009.4 gives ALOG exactly two status bits, Z and S - no
        /// overflow - so an O of ours is wrong however it arises.
        /// </summary>
        /// <remarks>
        /// A sticky flag from the previous vector was the obvious suspect and is
        /// DISPROVED: resetting Regs.Fpu per vector in the sweep changed nothing.
        /// The opcode and operand form here are taken from the corpus bytes
        /// (<c>FF 78 CF xx xx xx xx</c> for <c>F1 alog $const</c>) rather than
        /// reconstructed - a first attempt used FF 79, which is F2, so the result
        /// landed in A2 while the test read A1 and reported zeros.
        /// </remarks>
        [Test]
        public void Alog_OverflowFlagOrigin_Diagnostic()
        {
            uint[] args = { 0x3F800000, 0x40000000, 0x00000000, 0xBF800000 };
            // 0xFF78 = F1 ALOG, 0xFFA4 = D1 ALOG - both taken from the corpus bytes.
            byte[] opcodes = { 0x78, 0xA4 };
            for (int pass = 0; pass < opcodes.Length; pass++)
            for (int i = 0; i < args.Length; i++)
            {
                bool fo = false, fu = false;
                ushort[] ring = System.Array.Empty<ushort>();
                byte[] code =
                {
                    0xFF, opcodes[pass], 0xCF,
                    (byte)(args[i] >> 24), (byte)(args[i] >> 16), (byte)(args[i] >> 8), (byte)args[i],
                };
                OracleState r = OracleRunner.RunMicroOnly(code, Seed(), null, null, out _,
                    budgetOverride: Budget,
                    microInspect: cpu =>
                    {
                        fo = cpu.Regs.Fpu.FO;
                        fu = cpu.Regs.Fpu.FU;
                        ring = cpu.CsRing();
                    });
                System.Text.StringBuilder tail = new System.Text.StringBuilder();
                for (int k = ring.Length > 10 ? ring.Length - 10 : 0; k < ring.Length; k++)
                {
                    tail.Append(System.Convert.ToString(ring[k], 8)).Append(' ');
                }
                TestContext.Out.WriteLine(
                    $"{(pass == 0 ? "F1" : "D1")} alog(0x{args[i]:X8}) -> a1=0x{r.A[0]:X8} e1=0x{r.E[0]:X8} "
                    + $"O={r.Ovfl} Z={r.Zro} S={r.Sgn} Fpu.FO={fo} FU={fu}");
            }
            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: does the microcode's own log routine return EXACTLY zero at
        /// 1.0? The corpus says alog2($1) is 0 with Z set; we return a small
        /// residue. Before calling that our defect, the question is whether the
        /// MICROCODE can produce an exact zero here at all - the golden's 0 comes
        /// from the functional CPU's host math, which is not the authority.
        /// </summary>
        /// <remarks>
        /// Encodings from the corpus: <c>FF 7C</c> = F1 ALOG2, <c>FF A8</c> = D1
        /// ALOG2. Both are driven with a real 1.0 (<c>0x40400000</c>, the value the
        /// init constant AM#6 holds) as well as with the corpus's narrow
        /// <c>$1</c> constant, so the CDF conversion and the polynomial can be told
        /// apart.
        /// </remarks>
        [Test]
        public void Alog2_ExactZeroAtOne_Diagnostic()
        {
            void Run(string label, byte lo, byte[] operand)
            {
                byte[] code = new byte[2 + operand.Length];
                code[0] = 0xFF;
                code[1] = lo;
                System.Array.Copy(operand, 0, code, 2, operand.Length);
                OracleState r = OracleRunner.RunMicroOnly(code, Seed(), null, null, out _,
                    budgetOverride: Budget);
                TestContext.Out.WriteLine(
                    $"{label}: a1=0x{r.A[0]:X8} e1=0x{r.E[0]:X8} Z={r.Zro} S={r.Sgn} "
                    + $"-> {Float500.ToDouble(r.A[0])}");
            }

            byte[] one = { 0xCF, 0x40, 0x40, 0x00, 0x00 };      // $0x40400000 = ND 1.0
            byte[] narrowOne = { 0x01 };                         // the corpus's $1
            Run("F1 alog2 $1.0      ", 0x7C, one);
            Run("F1 alog2 $1 (narrow)", 0x7C, narrowOne);
            Run("D1 alog2 $1.0      ", 0xA8, one);
            Run("D1 alog2 $1 (narrow)", 0xA8, narrowOne);
            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: F TEST on a very small but NON-ZERO float. The corpus's
        /// `F1 test b.120` reads 0x091A2B3C, whose ND exponent field is 36 - about
        /// 6e-67, well inside the format's range - and records Z=0. We answer Z=1.
        /// ND-05.009.4 10.11 says "result = 0 -&gt; Z", so a non-zero operand must
        /// leave Z clear.
        /// </summary>
        [Test]
        public void FTest_TinyNonZeroOperand_MustNotSetZ_Diagnostic()
        {
            // Bracket the threshold: eField 36 (the corpus's value) up through the
            // normal range. Each is (eField << 22) | a mantissa, all NON-ZERO.
            uint[] vals =
            {
                0x091A2B3C,                     // eField 36
                (20u << 22) | 0x100000,         // eField 20
                (40u << 22) | 0x100000,         // eField 40
                (64u << 22) | 0x100000,         // eField 64
                (128u << 22) | 0x100000,        // eField 128
                (200u << 22) | 0x100000,        // eField 200
                0x3F800000,                     // eField 254 = 0.125
                0x00000000,                     // a true zero, the control
            };
            for (int i = 0; i < vals.Length; i++)
            {
                OracleState seed = new OracleState { B = 0x6000 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6000 + 120, 4, vals[i]) };
                // 0x45 = F TEST; 0x5E is the corpus's B-relative word operand for
                // B.120 (0x5E & 0x3F = 30 words x 4 bytes).
                OracleState r = OracleRunner.RunMicroOnly(
                    new byte[] { 0x45, 0x5E }, seed, mem, null, out _, budgetOverride: Budget);
                TestContext.Out.WriteLine(
                    $"F TEST 0x{vals[i]:X8} eField={(vals[i] >> 22) & 0x1FF,3} "
                    + $"({Float500.ToDouble(vals[i])}) -> Z={r.Zro} S={r.Sgn}");
            }
            Assert.Pass();
        }

        /// <summary>
        /// DIAGNOSTIC: does OUR lane flush a sub-IEEE-single argument, or return it?
        /// The sweep's transcendental note claims that for
        /// <c>F1 asin $305419896</c> the corpus generator flushes 0x12345678 (about
        /// 1e-55) to zero while we return the argument - asin of something that
        /// small being the argument back. That claim was written BEFORE finding that
        /// our own float unit narrows through IEEE single too, so it needs checking
        /// rather than inheriting.
        /// </summary>
        [Test]
        public void Asin_SubIeeeSingleArgument_WhichLaneFlushes_Diagnostic()
        {
            uint[] vals = { 0x12345678, 0x091A2B3C, 0x20100000, 0x3F800000 };
            for (int i = 0; i < vals.Length; i++)
            {
                // FF 5C CF xx xx xx xx - the corpus's own F1 ASIN encoding.
                byte[] code =
                {
                    0xFF, 0x5C, 0xCF,
                    (byte)(vals[i] >> 24), (byte)(vals[i] >> 16), (byte)(vals[i] >> 8), (byte)vals[i],
                };
                OracleState r = OracleRunner.RunMicroOnly(code, Seed(), null, null, out _,
                    budgetOverride: Budget);
                TestContext.Out.WriteLine(
                    $"F1 asin 0x{vals[i]:X8} ({Float500.ToDouble(vals[i]):E3}) -> a1=0x{r.A[0]:X8} "
                    + $"Z={r.Zro} S={r.Sgn}  {(r.A[0] == vals[i] ? "ARGUMENT RETURNED" : r.A[0] == 0 ? "FLUSHED" : "computed")}");
            }
            Assert.Pass();
        }
    }
}
