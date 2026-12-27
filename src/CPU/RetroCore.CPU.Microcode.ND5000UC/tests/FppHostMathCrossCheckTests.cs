//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.ND500;        // ND500Float / ND500Double - native codec (decode microword result -> host double)
// ArrayMicroMemory lives in RetroCore.CPU.Microcode.ND5000UC (this test's own namespace) - no using needed.
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// COMPREHENSIVE FPP (floating-point) cross-check of the microword B30 core against INDEPENDENT
    /// C# host math (no-blind-spots audit, 2026-07-31). Per Ronny's directive: "microword output is
    /// golden, but you need to do C#/C/Python math for the same values to see if they are close to the
    /// truth and not totally fucked." So for every FPP op this suite:
    ///   1. RUNS the macro instruction on the microword CpuND5000UC alone (the ground-truth engine -
    ///      real B30 microcode, one instruction via StepOneMacroInstruction). That result is GOLDEN.
    ///   2. DECODES the golden register result back to a host <see cref="double"/> via the shared
    ///      ND-500 native codec (<see cref="ND500Float"/> / <see cref="ND500Double"/>).
    ///   3. ASSERTS the decoded value is CLOSE to the truth computed by C# <c>double</c> arithmetic,
    ///      within a datatype-appropriate relative tolerance. A large divergence means the microword
    ///      is "totally fucked" for that input and the test goes RED (honest signal, never skipped).
    ///
    /// This is DISTINCT from the functional-vs-microword oracle (MacroOracle*CorpusTests): those are
    /// blind to any bug the functional CpuND500 also has, and for the DOUBLE ops the functional core
    /// currently returns 0 (E1==0), so the oracle cannot validate doubles AT ALL. This suite closes
    /// that blind spot - it needs no functional core, only host math as the answer key.
    ///
    /// OPCODE MAP (verified from the corpus tests + functional decoder, not assumed):
    ///   FLOAT  (variant F): ADD 0x58, SUB 0x64, MUL 0x70, DIV 0x7C, COMP 0x38  (all + 0xD1 = R2)
    ///   DOUBLE (variant D): ADD 0x5C, SUB 0x68, MUL 0x74, DIV 0xE8, COMP 0x3C
    /// "Fn op R2" reads the A-bank (float) / E:A pair (double): op A1(:E1) with A2(:E2) -> A1(:E1).
    ///
    /// NO LINQ.
    /// </summary>
    [TestFixture]
    public class FppHostMathCrossCheckTests
    {
        private const int NoopEntry = 130;      // octal 000202 - the lone G,OOPS prologue microword
        private const uint Program = 0x5000;

        // Relative tolerance for the decoded value vs host truth. Single-precision native float carries
        // ~23 mantissa bits (~7 sig digits) => 1e-5 is comfortably loose enough for rounding yet tight
        // enough to catch a "totally fucked" result (wrong exponent, dropped term, 8-vs-10). Double
        // native carries far more mantissa => 1e-9.
        private const double FloatRelTol = 1e-5;
        private const double DoubleRelTol = 1e-9;

        // ==========================================================================================
        // Micro-only runner - loads the real B30 image, seeds the SRF constant table + architectural
        // registers, primes and retires exactly one macro instruction. Mirrors MacroInstructionOracle
        // .RunMicro (which is private) but returns the microword state alone (no functional core).
        // ==========================================================================================
        private static MacroOracleState RunMicro(byte[] code, MacroOracleState seed)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;

            // The bare harness starts at NoopEntry and never runs the reset microprogram, so the SRF
            // constant cells the float TEST/COMP magnitude mask (and others) read are zero unless we
            // seed them the same way cold-boot INIT_REG (@014621) does. See MicroSrfConstants.
            MicroSrfConstants.Seed(cpu);

            seed.ToMicro(cpu);
            cpu.Regs.P = Program;

            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            // NOOP terminator run: the boundary fetch of the NEXT instruction (which closes the one-
            // instruction step) must land on a decodable byte. 0x03 = NOOP.
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);
            }

            cpu.StepOneMacroInstruction();   // prime: fetch instruction 1 (executes nothing)
            cpu.StepOneMacroInstruction();   // retire exactly instruction 1
            return MacroOracleState.FromMicro(cpu);
        }

        // ------------------------------------------------------------------
        // DIAGNOSTIC (env-gated): tick-by-tick trace of a FLOAT DIVIDE through the DIVFI reciprocal
        // core (@024156..024277), dumping the scratch registers the QUOT_UP/QUOT_DOWN refinement uses.
        // Purpose: pin where the quotient-mantissa fraction is lost/overshoots for the long
        // (non-pow2-divisor) fractional-quotient path (100/10, 90/12) - see
        // FloatDivide_LargeQuotient_MantissaDropped_OPEN. Env: ND5000_DIVTRACE=1 to enable; optional
        // ND5000_DIVTRACE_A / _B to override the dividend/divisor (default 100/10).
        //   dotnet test --filter TraceFloatDivide_Diag   (with ND5000_DIVTRACE=1)
        // ------------------------------------------------------------------
        [Test]
        [Explicit("Diagnostic only; run by name with ND5000_DIVTRACE=1 (optional ND5000_DIVTRACE_A/_B).")]
        public void TraceFloatDivide_Diag()
        {
            if (Environment.GetEnvironmentVariable("ND5000_DIVTRACE") != "1")
            {
                Assert.Ignore("Set ND5000_DIVTRACE=1 (and optionally ND5000_DIVTRACE_A/_B) to trace a float divide.");
                return;
            }
            int a = 100, b = 10;
            string? ea = Environment.GetEnvironmentVariable("ND5000_DIVTRACE_A");
            string? eb = Environment.GetEnvironmentVariable("ND5000_DIVTRACE_B");
            if (!string.IsNullOrWhiteSpace(ea)) int.TryParse(ea.Trim(), out a);
            if (!string.IsNullOrWhiteSpace(eb)) int.TryParse(eb.Trim(), out b);

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);
            Seed(s => { s.A[0] = F(a); s.A[1] = F(b); }).ToMicro(cpu);
            cpu.Regs.P = Program;
            byte[] code = { 0x7C, 0xD1 };
            for (uint i = 0; i < code.Length; i++) mem.Write(Program + i, 1, code[i]);
            for (uint i = 0; i < 8; i++) mem.Write(Program + (uint)code.Length + i, 1, 0x03);

            cpu.StepOneMacroInstruction();   // prime

            // WRF map (Registers.cs): SC1=Wrf[8] SC2=Wrf[9] SC3=Wrf[10] SC4=Wrf[11] SC5=Wrf[16]
            //   SC6=Wrf[17] SC7=Wrf[18] SC10=Wrf[19] SC11=Wrf[20] SC12=Wrf[21] SC13=Wrf[22]; Q=Regs.Q.
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== FLOAT DIVIDE trace: {a}/{b} (true q={(double)a / b}) ===");
            sb.AppendLine("  step  CS(oct)  Q        SC1      SC2      SC3      SC4      SC5      SC6      SC7      SC10     SC11     SC12     SC13     X1       VECT     MSgn MZro");
            const int lo = 10350, hi = 10431;   // octal 024156 (DIVF_1) .. 024277 (DIVFI_RET)
            for (int t = 0; t < 400; t++)
            {
                int csAddr = cpu.State.Mpc;
                cpu.Tick();
                if (csAddr >= lo && csAddr <= hi)
                {
                    sb.AppendLine(
                        $"  {t,4}  {Convert.ToString(csAddr, 8),7}  " +
                        $"{cpu.Regs.Q:X8} {cpu.Regs.Wrf[8]:X8} {cpu.Regs.Wrf[9]:X8} {cpu.Regs.Wrf[10]:X8} {cpu.Regs.Wrf[11]:X8} " +
                        $"{cpu.Regs.Wrf[16]:X8} {cpu.Regs.Wrf[17]:X8} {cpu.Regs.Wrf[18]:X8} {cpu.Regs.Wrf[19]:X8} " +
                        $"{cpu.Regs.Wrf[20]:X8} {cpu.Regs.Wrf[21]:X8} {cpu.Regs.Wrf[22]:X8} {cpu.Regs.Wrf[0]:X8} " +
                        $"{cpu.Regs.MicVect:X8} {cpu.Regs.MSgn,4} {cpu.Regs.MZro,4}");
                }
                if (cpu.State.Stopped != 0 || cpu.Regs.GoopsFlag != 0) break;
            }
            uint result = cpu.Regs.Wrf[4];   // A1 = final quotient
            sb.AppendLine($"RESULT A1 = 0x{result:X8}  decoded={DecodeF(result)}");
            TestContext.Out.WriteLine(sb.ToString());
        }

        // ------------------------------------------------------------------
        // DIAGNOSTIC (env-gated): tick-by-tick trace of a DOUBLE DIVIDE (0xE8) through the DIVD setup
        // (@002516..002540) and the shared DIV_64 integer core (@024400..024445), the 64-bit
        // non-restoring divide loop. Purpose: pin why DIV_64 does not build the quotient (the
        // microword returns the dividend) - the two-word 64-bit divide-step coupling (high @024410 +
        // low @024411) is suspected unmodeled. Env: ND5000_DIVTRACE=1; optional ND5000_DIVTRACE_A/_B
        // (default 10/2). Registers dumped are the DIV_64 accumulator/divisor halves + Q + LC.
        //   dotnet test --filter TraceDoubleDivide_Diag   (with ND5000_DIVTRACE=1)
        // ------------------------------------------------------------------
        [Test]
        [Explicit("Diagnostic only; run by name with ND5000_DIVTRACE=1 (optional ND5000_DIVTRACE_A/_B).")]
        public void TraceDoubleDivide_Diag()
        {
            if (Environment.GetEnvironmentVariable("ND5000_DIVTRACE") != "1")
            {
                Assert.Ignore("Set ND5000_DIVTRACE=1 (and optionally ND5000_DIVTRACE_A/_B) to trace a double divide.");
                return;
            }
            double a = 10, b = 2;
            string? ea = Environment.GetEnvironmentVariable("ND5000_DIVTRACE_A");
            string? eb = Environment.GetEnvironmentVariable("ND5000_DIVTRACE_B");
            if (!string.IsNullOrWhiteSpace(ea)) double.TryParse(ea.Trim(), out a);
            if (!string.IsNullOrWhiteSpace(eb)) double.TryParse(eb.Trim(), out b);

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);
            Seed(s => { SetD(s, 0, DF(a)); SetD(s, 1, DF(b)); }).ToMicro(cpu);
            cpu.Regs.P = Program;
            byte[] code = { 0xE8, 0xD1 };
            for (uint i = 0; i < code.Length; i++) mem.Write(Program + i, 1, code[i]);
            for (uint i = 0; i < 8; i++) mem.Write(Program + (uint)code.Length + i, 1, 0x03);

            cpu.StepOneMacroInstruction();   // prime

            // WRF map: A1=Wrf[4] E1=Wrf[12] A2=Wrf[5] E2=Wrf[13]; SC1=8 SC2=9 SC3=10 SC5=16 SC6=17
            //   SC7=18 SC10=19 SC11=20 SC13=22; Q=Regs.Q; LC=Regs.Lc.
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== DOUBLE DIVIDE trace: {a}/{b} (true q={a / b}) ===");
            // One-time raw decode of the DIVD prologue words - the .md mis-renders some fields, so
            // check the RAW DataType / Dest / AOp of @002516..002521 (decimal 1358..1361 + 1360/1361).
            for (int ad = 1358; ad <= 1363; ad++)
            {
                Microword w = new Microword(cpu.Cs.Hi[ad], cpu.Cs.Lo[ad]);
                sb.AppendLine($"  RAW @{Convert.ToString(ad, 8),6}: DataType={w.DataType} Dest={w.Dest} AOp={w.AOp} BOp={w.BOp} OrEnable={w.OrEnable} Orcon=0x{w.Orcon:X2} ORCON.A={(w.Orcon >> 2) & 3} ORCON.D={w.Orcon & 3}");
            }
            // Sequencer-field decode of the DEX64 normalize branch @024443(10527)/@024444(10532)/
            // BDIV64 @024445(10533)/SHDQ64 @024500(10560): find why the SHDQ64 mask branch is skipped.
            foreach (int ad in new[] { 10531, 10532, 10533, 10560 })
            {
                Microword w = new Microword(cpu.Cs.Hi[ad], cpu.Cs.Lo[ad]);
                sb.AppendLine($"  SEQ @{Convert.ToString(ad, 8),6}: CondSeq={w.CondSeq} InvSeq={w.InvSeq} TrueType={w.SeqTrueType} FalseType={w.SeqFalseType} TrueStk={w.SeqTrueStack} FalseStk={w.SeqFalseStack} TestObj={w.TestObj} CondAlu={w.CondAlu} AbsAddr={Convert.ToString(w.AbsAddr, 8)} AOp={w.AOp} BOp={w.BOp} Dest={w.Dest}");
            }
            sb.AppendLine("  step  CS(oct)  Q        SC1      SC2      SC10     SC4      SC13     SC14     SC5      SC6      MSgn MCry MZro");
            for (int t = 0; t < 2000; t++)
            {
                int csAddr = cpu.State.Mpc;
                cpu.Tick();
                // DIVD setup 002516..002541 (1358..1377) OR DIV_64 core 024400..024447 (10496..10535).
                bool inDivd = csAddr >= 1358 && csAddr <= 1377;
                bool inDiv64 = csAddr >= 10496 && csAddr <= 10592;   // DIV_64 core + EXPRUT/DEX64 normalization
                if (inDivd || inDiv64)
                {
                    sb.AppendLine(
                        $"  {t,4}  {Convert.ToString(csAddr, 8),7}  " +
                        $"{cpu.Regs.Q:X8} {cpu.Regs.Wrf[8]:X8} {cpu.Regs.Wrf[9]:X8} {cpu.Regs.Wrf[19]:X8} " +
                        $"{cpu.Regs.Wrf[11]:X8} {cpu.Regs.Wrf[22]:X8} {cpu.Regs.Wrf[23]:X8} " +
                        $"{cpu.Regs.Wrf[16]:X8} {cpu.Regs.Wrf[17]:X8} " +
                        $"{cpu.Regs.MSgn,4} {cpu.Regs.MCry,4} {cpu.Regs.MZro,4}");
                }
                if (cpu.State.Stopped != 0 || cpu.Regs.GoopsFlag != 0) break;
            }
            sb.AppendLine($"RESULT D1 = 0x{cpu.Regs.Wrf[4]:X8}{cpu.Regs.Wrf[12]:X8}  decoded={DecodeD(cpu.Regs.Wrf[4], cpu.Regs.Wrf[12])}");
            TestContext.Out.WriteLine(sb.ToString());
        }

        // Native single-precision bits for an integer-valued float (exactly representable).
        private static uint F(int v) => (uint)ND500Float.FromInt32(v);
        private static uint FF(double v) => (uint)ND500Float.FromDoubleNative(v, out _, out _);

        // Native double bits.
        private static ulong D(long v) => ND500Double.FromInt64(v).Bits;
        private static ulong DF(double v) => ND500Double.FromIeee754Double(v).Bits;

        // Decode a golden register result back to a host double.
        private static double DecodeF(uint bits) => new ND500Float(bits).NativeToDouble();
        private static double DecodeD(uint hi, uint lo) => new ND500Double(((ulong)hi << 32) | lo).NativeToDouble();

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        private static void SetD(MacroOracleState s, int n, ulong bits)
        {
            s.A[n] = (uint)(bits >> 32);    // HIGH 32 (A=high, hardware-evidenced) [half-swap fix 2026-08-04]
            s.E[n] = (uint)bits;            // LOW 32
        }

        // Relative-closeness check: |golden - truth| <= tol * max(1, |truth|). Exact for zero.
        private static bool Close(double golden, double truth, double relTol)
        {
            double scale = Math.Max(1.0, Math.Abs(truth));
            return Math.Abs(golden - truth) <= relTol * scale;
        }

        // ==========================================================================================
        // SINGLE-PRECISION FLOAT arithmetic (ADD/SUB/MUL/DIV) - value + Z/S flag vs host math.
        // ==========================================================================================

        private sealed class FCase
        {
            public string Label = "";
            public byte Op;              // 0x58 add / 0x64 sub / 0x70 mul / 0x7C div
            public double A, B;          // host operands (A op B)
            public Func<double, double, double> Host = null!;
        }

        private static List<FCase> FloatArithCorpus()
        {
            List<FCase> c = new List<FCase>();
            Func<double, double, double> add = (a, b) => a + b;
            Func<double, double, double> sub = (a, b) => a - b;
            Func<double, double, double> mul = (a, b) => a * b;
            Func<double, double, double> div = (a, b) => a / b;

            // ADD
            c.Add(new FCase { Label = "F 2+3", Op = 0x58, A = 2, B = 3, Host = add });
            c.Add(new FCase { Label = "F -7+2", Op = 0x58, A = -7, B = 2, Host = add });
            c.Add(new FCase { Label = "F 2.5+1.25", Op = 0x58, A = 2.5, B = 1.25, Host = add });
            c.Add(new FCase { Label = "F 100+23", Op = 0x58, A = 100, B = 23, Host = add });
            // SUB (B-A order handled by microcode; architecturally A1 := A1 - A2)
            c.Add(new FCase { Label = "F 10-3", Op = 0x64, A = 10, B = 3, Host = sub });
            c.Add(new FCase { Label = "F 2-5", Op = 0x64, A = 2, B = 5, Host = sub });
            c.Add(new FCase { Label = "F 2.5-1.25", Op = 0x64, A = 2.5, B = 1.25, Host = sub });
            // MUL
            c.Add(new FCase { Label = "F 7*6", Op = 0x70, A = 7, B = 6, Host = mul });
            c.Add(new FCase { Label = "F -4*3", Op = 0x70, A = -4, B = 3, Host = mul });
            c.Add(new FCase { Label = "F 1.5*1.5", Op = 0x70, A = 1.5, B = 1.5, Host = mul });
            // DIV - GREEN regime only: quotients with magnitude < 8 divide correctly. (The >= 8
            // regime drops the mantissa - a real microword defect covered by the KNOWN-OPEN section
            // FloatDivide_LargeQuotient_MantissaDropped_OPEN below.) [host-math cross-check 2026-07-31]
            c.Add(new FCase { Label = "F 12/3", Op = 0x7C, A = 12, B = 3, Host = div });    // = 4
            c.Add(new FCase { Label = "F 7/2", Op = 0x7C, A = 7, B = 2, Host = div });      // = 3.5
            c.Add(new FCase { Label = "F 1/8", Op = 0x7C, A = 1, B = 8, Host = div });      // = 0.125
            c.Add(new FCase { Label = "F 9/4", Op = 0x7C, A = 9, B = 4, Host = div });      // = 2.25
            c.Add(new FCase { Label = "F 100/25", Op = 0x7C, A = 100, B = 25, Host = div }); // = 4
            c.Add(new FCase { Label = "F 10/10", Op = 0x7C, A = 10, B = 10, Host = div });  // = 1
            c.Add(new FCase { Label = "F 8/2", Op = 0x7C, A = 8, B = 2, Host = div });      // = 4
            c.Add(new FCase { Label = "F 6/3", Op = 0x7C, A = 6, B = 3, Host = div });      // = 2
            return c;
        }

        [Test]
        public void FloatArith_ReportGoldenVsHost()
        {
            StringBuilder sb = new StringBuilder("=== FLOAT arith: microword GOLDEN vs C# host truth ===\n");
            foreach (FCase c in FloatArithCorpus())
            {
                MacroOracleState st = RunMicro(new byte[] { c.Op, 0xD1 }, Seed(s => { s.A[0] = FF(c.A); s.A[1] = FF(c.B); }));
                double golden = DecodeF(st.A[0]);
                double truth = c.Host(c.A, c.B);
                sb.AppendLine($"{(Close(golden, truth, FloatRelTol) ? "[OK  ]" : "[FUCK]")} {c.Label,-12} golden={golden} truth={truth} bits=0x{st.A[0]:X8} Z={st.Zro} S={st.Sgn}");
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        [Test]
        public void FloatArith_GoldenCloseToHostTruth()
        {
            foreach (FCase c in FloatArithCorpus())
            {
                MacroOracleState st = RunMicro(new byte[] { c.Op, 0xD1 }, Seed(s => { s.A[0] = FF(c.A); s.A[1] = FF(c.B); }));
                double golden = DecodeF(st.A[0]);
                double truth = c.Host(c.A, c.B);
                Assert.That(Close(golden, truth, FloatRelTol), Is.True,
                    $"'{c.Label}': microword golden={golden} (0x{st.A[0]:X8}) not close to host truth={truth}");

                // Flag cross-check: Z == (truth==0), S == (truth<0). Zero result clears sign.
                int wantZ = truth == 0.0 ? 1 : 0;
                int wantS = truth < 0.0 ? 1 : 0;
                Assert.That(st.Zro, Is.EqualTo(wantZ), $"'{c.Label}': Z flag vs host (truth={truth})");
                Assert.That(st.Sgn, Is.EqualTo(wantS), $"'{c.Label}': S flag vs host (truth={truth})");
            }
        }

        // ==========================================================================================
        // DOUBLE-PRECISION arithmetic (ADD/SUB/MUL/DIV) - value + Z/S flag vs host math. The
        // functional oracle cannot validate these (functional core returns 0); host math is the
        // ONLY answer key, which is exactly why this suite exists.
        // ==========================================================================================

        private static List<FCase> DoubleArithCorpus()
        {
            List<FCase> c = new List<FCase>();
            Func<double, double, double> add = (a, b) => a + b;
            Func<double, double, double> sub = (a, b) => a - b;
            Func<double, double, double> mul = (a, b) => a * b;
            Func<double, double, double> div = (a, b) => a / b;

            c.Add(new FCase { Label = "D 3+5", Op = 0x5C, A = 3, B = 5, Host = add });
            c.Add(new FCase { Label = "D 10+20", Op = 0x5C, A = 10, B = 20, Host = add });
            c.Add(new FCase { Label = "D -4+2", Op = 0x5C, A = -4, B = 2, Host = add });
            c.Add(new FCase { Label = "D 2.5+1.25", Op = 0x5C, A = 2.5, B = 1.25, Host = add });
            c.Add(new FCase { Label = "D -7+-3", Op = 0x5C, A = -7, B = -3, Host = add });

            c.Add(new FCase { Label = "D 10-3", Op = 0x68, A = 10, B = 3, Host = sub });
            c.Add(new FCase { Label = "D 2-5", Op = 0x68, A = 2, B = 5, Host = sub });
            c.Add(new FCase { Label = "D 2.5-1.25", Op = 0x68, A = 2.5, B = 1.25, Host = sub });

            c.Add(new FCase { Label = "D 3*5", Op = 0x74, A = 3, B = 5, Host = mul });
            c.Add(new FCase { Label = "D 7*6", Op = 0x74, A = 7, B = 6, Host = mul });
            c.Add(new FCase { Label = "D -4*3", Op = 0x74, A = -4, B = 3, Host = mul });
            c.Add(new FCase { Label = "D 1.5*1.5", Op = 0x74, A = 1.5, B = 1.5, Host = mul });
            // NOTE: double DIVIDE is NOT here - it is a real defect (returns the dividend untouched),
            // covered by the KNOWN-OPEN section DoubleDivide_ReturnsDividend_OPEN below.
            _ = div;   // keep the delegate referenced (used by the report method's local closures)
            return c;
        }

        [Test]
        public void DoubleArith_ReportGoldenVsHost()
        {
            StringBuilder sb = new StringBuilder("=== DOUBLE arith: microword GOLDEN vs C# host truth ===\n");
            foreach (FCase c in DoubleArithCorpus())
            {
                MacroOracleState st = RunMicro(new byte[] { c.Op, 0xD1 }, Seed(s => { SetD(s, 0, DF(c.A)); SetD(s, 1, DF(c.B)); }));
                double golden = DecodeD(st.A[0], st.E[0]);
                double truth = c.Host(c.A, c.B);
                sb.AppendLine($"{(Close(golden, truth, DoubleRelTol) ? "[OK  ]" : "[FUCK]")} {c.Label,-12} golden={golden} truth={truth} bits=0x{st.A[0]:X8}{st.E[0]:X8} Z={st.Zro} S={st.Sgn}");
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        [Test]
        public void DoubleArith_GoldenCloseToHostTruth()
        {
            foreach (FCase c in DoubleArithCorpus())
            {
                MacroOracleState st = RunMicro(new byte[] { c.Op, 0xD1 }, Seed(s => { SetD(s, 0, DF(c.A)); SetD(s, 1, DF(c.B)); }));
                double golden = DecodeD(st.A[0], st.E[0]);
                double truth = c.Host(c.A, c.B);
                Assert.That(Close(golden, truth, DoubleRelTol), Is.True,
                    $"'{c.Label}': microword golden={golden} (0x{st.A[0]:X8}{st.E[0]:X8}) not close to host truth={truth}");

                int wantZ = truth == 0.0 ? 1 : 0;
                int wantS = truth < 0.0 ? 1 : 0;
                Assert.That(st.Zro, Is.EqualTo(wantZ), $"'{c.Label}': Z flag vs host (truth={truth})");
                Assert.That(st.Sgn, Is.EqualTo(wantS), $"'{c.Label}': S flag vs host (truth={truth})");
            }
        }

        // ==========================================================================================
        // COMPARE (float 0x38, double 0x3C) - writes NO register; result is the Z/S flags. Host truth:
        // Z == (a==b), S == (a<b) (compare computes A1 - A2, sign of the difference).
        // ==========================================================================================

        private sealed class CmpCase
        {
            public string Label = "";
            public double A, B;
        }

        private static readonly CmpCase[] CmpCorpus =
        {
            new CmpCase { Label = "3 == 3", A = 3, B = 3 },
            new CmpCase { Label = "2 < 5", A = 2, B = 5 },
            new CmpCase { Label = "7 > 3", A = 7, B = 3 },
            new CmpCase { Label = "-4 < 2", A = -4, B = 2 },
            new CmpCase { Label = "-1 < 0", A = -1, B = 0 },
            new CmpCase { Label = "0 == 0", A = 0, B = 0 },
            new CmpCase { Label = "2.5 > 1.25", A = 2.5, B = 1.25 },
        };

        [Test]
        public void Compare_ReportFlags()
        {
            StringBuilder sb = new StringBuilder("=== COMPARE flags: micro golden vs host (Z=a==b, S=a<b) ===\n");
            foreach (CmpCase c in CmpCorpus)
            {
                MacroOracleState f = RunMicro(new byte[] { 0x38, 0xD1 }, Seed(s => { s.A[0] = FF(c.A); s.A[1] = FF(c.B); }));
                MacroOracleState d = RunMicro(new byte[] { 0x3C, 0xD1 }, Seed(s => { SetD(s, 0, DF(c.A)); SetD(s, 1, DF(c.B)); }));
                int wantZ = c.A == c.B ? 1 : 0, wantS = c.A < c.B ? 1 : 0;
                sb.AppendLine($"{c.Label,-12} wantZ={wantZ} wantS={wantS} | F Z={f.Zro} S={f.Sgn} | D Z={d.Zro} S={d.Sgn}");
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        [Test]
        public void FloatCompare_FlagsVsHost()
        {
            foreach (CmpCase c in CmpCorpus)
            {
                MacroOracleState st = RunMicro(new byte[] { 0x38, 0xD1 }, Seed(s => { s.A[0] = FF(c.A); s.A[1] = FF(c.B); }));
                int wantZ = c.A == c.B ? 1 : 0;
                int wantS = c.A < c.B ? 1 : 0;
                Assert.Multiple(() =>
                {
                    Assert.That(st.Zro, Is.EqualTo(wantZ), $"F COMP '{c.Label}': Z == (a==b)");
                    Assert.That(st.Sgn, Is.EqualTo(wantS), $"F COMP '{c.Label}': S == (a<b)");
                });
            }
        }

        // ==========================================================================================
        // KNOWN-OPEN FPP DEFECTS (no blind spots). Each of these is a REAL microword defect that the
        // functional-vs-microword oracle MASKS (the functional core is broken the same or worse), and
        // that only this host-math cross-check exposes. (A THIRD defect this suite first exposed -
        // double COMPARE setting no flags - was root-caused and FIXED 2026-07-31; see
        // DoubleCompare_FlagsVsHost above, now green.) Per the project rule "never skip a known-broken
        // behaviour - hard-fail (red) so the gap stays visible", these HARD-ASSERT the correct answer
        // and are therefore RED today. Each SELF-HEALS to a green pass the moment the microcode path is
        // fixed - zero edits. Do NOT weaken any of these to Assert.Ignore; the gap is real.
        // ==========================================================================================

        /// <summary>
        /// DEFECT: FLOAT DIVIDE drops the quotient MANTISSA once the quotient magnitude reaches 8.
        /// Characterized 2026-07-31 via the host-math cross-check: quotients &lt; 8 divide correctly -
        /// INCLUDING ones with a nonzero significand (7/2=3.5, 9/4=2.25, 20/4=5=0.625*2^3 all exact) -
        /// but every quotient in [8,16) collapses to exactly 8 (0x41000000, mantissa=0) and [64,128)
        /// to 64 (0x41C00000): result = 2^floor(log2 q), exponent right, significand fraction lost.
        ///
        /// ROOT CAUSE fully localized 2026-07-31 (single-step traces 100/10 vs 12/3 vs 20/4). The
        /// defect is SPECIFIC to the LONG (non-power-of-2 divisor) Newton-Raphson path DIVFI_UV
        /// @024212+; the SHORT path (power-of-2 divisor -> DIVFI_U) is correct, which is why EVERY
        /// working-with-fraction divide has a pow2 divisor (7/2, 9/4, 20/4=5=0x40D00000 all exact via
        /// the short path) and every failing case is long-path-with-fraction (100/10, 99/9, 1000/10).
        /// The long path is only correct when the true quotient has NO fraction (12/3=4, 6/3=2).
        ///   * The quotient is finalized at QUOT_EXP @024262 as "SC5 = Q + SC2" with Q==0, so SC5=SC2.
        ///     For 100/10 SC2 = 0x41000000 (=8.0) where it must be 0x41100000 (=10.0): the fraction
        ///     bit 0x100000 is missing because Q is 0.
        ///   * The FRACTION SOURCE is confirmed (AAP-issue probe, 100/10 vs 12/3): @024237
        ///     "AAP2,IMULUD A,SC10 B,SC12" computes remainder*reciprocal - for 100/10 hi=0x0050F000
        ///     (SC10=0x01400000, nonzero remainder), for 12/3 =0 (SC10=0, exact quotient, no fraction).
        ///     That product must land in SC12 at @024240 "ALU,XOR A,SC7 B,SC5 D,SC12 AAPSYNC", whose
        ///     ALU op is a PLACEHOLDER (SC7 XOR SC5 = dividend 0x41E40000 XOR quotient 0x41100000 =
        ///     0x00F40000, a meaningless float-XOR). So @024240's D,SC12 must take the PIPELINED
        ///     @024237 IMULUD result, not the XOR - our engine gives it the XOR (no integer AAP pending
        ///     latch), and that wrong SC12 collapses the fraction downstream.
        ///
        /// IGNORED FUNCTIONALITY FOUND (manual re-analysis 2026-07-31) - the AAP does more than our
        /// per-op same-word multiply models:
        ///   * HW Description 10.1: the AAP is AUTONOMOUS - it reads operands at issue, computes, and
        ///     "presents data on the F-bus, ONE WORD IN EACH F-CYCLE"; the CPU reads each presented
        ///     word with a SUCCESSIVE AAPSYNC. So results are DELAYED and MULTI-WORD, not same-word.
        ///   * Microprogram Guide Appendix A grades the integer multiplies by RESULT COUNT:
        ///     AAP2,IMUL / IMULU = "ONE RESULT"; AAP2,IMULD / IMULUD = "TWO RESULTS" (the full 64-bit
        ///     product, two words). Our engine delivers IMULUD as ONE word (high, same-word) - the
        ///     second word is dropped. That dropped word IS the fraction: @024237 IMULUD's HIGH
        ///     (remainder*reciprocal 0x0050F000) must reach @024240's D,SC12.
        ///   * AAP2,CLEAR (App.A 634) = "CLEAR ONGOING AAP2-SEQUENCE" - AAP2 ops form a stateful
        ///     SEQUENCE; we model each op independently and ignore CLEAR (and CTF/CTI/CTIR/SUBAB/
        ///     MULABSA/IMULD/CBF/ADDABS - 8 AAP2 ops with no handler).
        ///
        /// PARTIAL FIX LANDED (2026-07-31, CpuND5000UC _aapImuludHigh): raw-word decode of the two
        /// indistinguishable words found the selector - QReg. @024240 (must CONSUME) has QReg==0 (no
        /// Q,F); @024235/@024225 (must KEEP their ALU/Q result) have QReg==1 (Q,F). So an AAPSYNC word
        /// that issues no AAP op (AapCtrl==0) and does NOT load Q (QReg==0) takes the pending IMULUD
        /// second (HIGH) result onto the F-bus. This delivers @024237's HIGH (remainder*reciprocal
        /// 0x0050F000) into @024240's D,SC12 - VERIFIED by trace (SC12 = 0x0050F000, was the XOR
        /// placeholder 0x00F40000) and NON-BREAKING (full JsonVectorSweep unchanged 21961/1488, every
        /// green FPP test still green).
        ///
        /// PARTIAL FIX #2 LANDED (2026-07-31, CpuND5000UC AAP pipeline-latency on the ALU,A+Q,F words):
        /// the exponent is now correct and the mantissa fraction FLOWS (100/10: 0x41000000=8.0 ->
        /// 0x412877FF~13.06). Root cause of this step, from a full tick trace of 100/10 vs the GREEN
        /// reference 12/3 (@024174..024265): @024242 "ALU,A Q,F AAP2,IMULU A,SC12 B,SC6 D,SC11" is one of
        /// only THREE words in all of B30 that are ALU,A (a REAL ALU output) AND load Q,F (the other two
        /// are @025703/@025730 EXPF/EXPD "ALU,A Q,F AAP2,IMUL A,BM26 B,SC2 D,SC2"). Since the D dest and
        /// Q,F share ONE F-bus they cannot differ - so the AAP product CANNOT be on the F-bus this word;
        /// it is presented one word LATER (pipeline latency) and this word's F-bus carries its ALU,A
        /// output, read by BOTH D and Q. The old code overrode the F-bus with the product, writing SC11=0
        /// (was ALU,A=SC12=0x50F000); that wrong SC11 collapsed the QUOT_UP/QUOT_DOWN refinement to 8.0.
        /// Fix: skip the F-bus override on AAP-multiply words with QReg==1. NON-BREAKING - full
        /// JsonVectorSweep unchanged 21961/1488, all green FPP + all quotient<8 divides still green.
        ///
        /// STILL RED - the mantissa OVERSHOOTS (~13.06 not 10.0). SHARPER ROOT CAUSE (2026-07-31, GREEN
        /// 9/4 vs RED 100/10 trace): this is an UNVALIDATED CODE PATH, not a rounding tweak. The DIVF
        /// reciprocal has a SHORT path (power-of-two divisor, @024177-024211) and a LONG path (non-pow2
        /// divisor, DIVFI_UV @024212+ with the QUOT_UP/QUOT_DOWN fraction refinement). Sorting the whole
        /// green DIVF corpus by which path they take:
        ///   * SHORT path (pow2 divisor): 7/2, 1/8, 9/4, 8/2 - all green.
        ///   * LONG path (non-pow2 divisor): 12/3, 100/25, 6/3, 10/10 - all green BUT every one has an
        ///     INTEGER quotient (4,4,2,1), so its refinement remainder is 0 (SC11=0 -> trivial QUOT_UP,
        ///     Q stays 0). NO green test drives the long path with a FRACTIONAL quotient significand.
        /// 100/10 (q=10, significand 1.25) is the FIRST case to actually exercise the fraction-building
        /// refinement - which has therefore never been validated.
        ///
        /// PRECISE LOCALISATION (2026-07-31, DIVFI_UV microcode read + trace): the FIRST-stage quotient
        /// significand estimate is CORRECT. @024221 "ALU,A+B A,Q B,Q D,SC10" sets SC10 = 2*Q with
        /// Q = 0xA00000 = exactly 1.25 in a bit-23-integer representation (integer bit 0x800000). The
        /// desired final fraction = (Q - 0x800000) >> 1 = (0xA00000-0x800000)>>1 = 0x100000 - EXACTLY the
        /// target. So the good estimate is CORRUPTED DOWNSTREAM by the DIVTAB (@024224 JMPREL into the
        /// reciprocal-constant table @024301-024377) / DIVFI_X0 (@024226 AAP2,IMULUD SC11,SC12) /
        /// QUOT_UP-DOWN second-stage table refinement, which injects the spurious SC11=0x50F000 (should be
        /// ~0 when the estimate is already exact) and drives the wrong QUOT_DOWN branch. NEXT: trace the
        /// DIVTAB index computation and the DIVFI_X0 AAP2,IMULUD for 100/10 - one of those refinement
        /// words (an AAP-latency or a table-index scaling) mis-computes SC11/SC12; pin it against 100/10
        /// (the refinement must leave SC11 ~0 so QUOT_UP keeps Q's 0x200000/0x100000) and a second
        /// fractional long-path case (e.g. 90/12 = 7.5).
        ///
        /// TRACE CONFIRMED + SHARPENED (2026-08-02, TraceFloatDivide_Diag, 100/10 vs 90/12). The
        /// corrupting value is the @024237 "AAP2,IMULUD A,SC10 B,SC12" HIGH product, delivered into
        /// SC12@024240 then copied to Q@024242, which QUOT_DOWN then decrements and >>1's into the final
        /// Q@024257. SC10 = 2*estimate (set @024221 "ALU,A+B A,Q B,Q D,SC10"), SC12 = Q-SC2 = 0x40C00000
        /// (both cases), so the injected Q scales with the estimate:
        ///   100/10: SC10=0x01400000 -> IMULUD hi=0x50F000  -> Q=0x2877FF -> SC5=0x412877FF (13.06)
        ///   90/12 : SC10=0x05400000 -> IMULUD hi=0x153F000 -> Q=0xA9F7FE -> SC5=0x4169F7FE (26.49)
        /// For an exact-significand quotient (10=1.25*2^3) the refinement should contribute ~0, so this
        /// IMULUD result must NOT reach Q as-is. OPEN QUESTION (the real blocker): TWO IMULUD issues are
        /// in flight - @024234 "IMULUD SC12,SC11" and @024237 "IMULUD SC10,SC12" - but the engine's
        /// _aapImuludHigh is a SINGLE-slot latch. @024234's result is never consumed (the intervening
        /// @024235 is Q,F/QReg==1, which the model treats as "keep own ALU result", not "consume") and
        /// @024237 overwrites the slot, so @024240 reads @024237's. Whether @024240 should instead read
        /// @024234's result (a 2-deep / per-issue AAP pipeline) is exactly the AAP result-presentation
        /// handshake the HW figures (ch.11 nanostate timing) would settle. A blind 5th pipeline model
        /// risks the green 21961 sweep (4 prior models regressed) - needs the AAP timing figures or
        /// Ronny's adjudication before changing the engine.
        ///
        /// ALGORITHM UNDERSTOOD (2026-08-02, 12/3 GREEN vs 100/10 RED side-by-side). DIVF is a
        /// reciprocal-seed ESTIMATE (@024212..024221) + non-restoring remainder REFINEMENT
        /// (@024226..024245) + a final remainder->quotient digit FOLD (QUOT_UP/QUOT_DOWN @024246-024262).
        /// The decisive divergence is SC10@024237 (the fraction-refinement input = 2*estimate, set
        /// @024221):
        ///   * 12/3 (exact, INTEGER significand 4=1.0*2^2): the reciprocal iteration @024215
        ///     "SC10=(SC10-SC6)*2" lands EXACTLY 0 -> Q@024221=0 -> SC10@024237=0 -> IMULUD=0 -> no
        ///     fraction. Correct.
        ///   * 100/10 (exact VALUE, FRACTIONAL significand 1.25): @024215 leaves SC10=0x280000 (a real
        ///     leftover, correct) -> Q@024221=0xA00000 (=1.25, correct estimate) -> SC10@024237=0x1400000
        ///     -> IMULUD(0x1400000, SC12=0x40C00000) = full product 0x0050F000_00000000 (HIGH 0x50F000,
        ///     LOW 0).
        /// CONSEQUENCE 1: every GREEN long-path case has an integer significand, so its @024237 IMULUD
        ///   operand is 0 -> 12/3 (and all green vectors) CANNOT validate the AAP handshake; 100/10 is
        ///   the first case to feed it a nonzero operand. This is why the path was never validated.
        /// CONSEQUENCE 2: the fold runs Q<-0x50F000 (@024242), QUOT_DOWN decrements twice, @024257
        ///   Q,Q/LOG (>>1) -> Q=0x2877FF; SC5=Q+SC2. For the exact answer Q must reach 0x200000 before the
        ///   >>1 (fraction 0x100000). So Q enters the fold ~2.5x too large and the fold does not bridge
        ///   it. NEXT: decide (from the reciprocal fixed-point semantics) whether the IMULUD result must
        ///   be shift-scaled on delivery (full product is 0x50F000*2^32 - a >>N is plausible) or the
        ///   QUOT_DOWN/Q,Q/LOG fold recurrence must iterate per fraction bit. Reproduce with
        ///   TraceFloatDivide_Diag (100/10 vs 90/12=7.5, both fractional; 12/3/100/25 as green integer refs).
        ///
        /// ROOT CAUSE #1 FIXED (2026-08-02): the DIVTAB @024300-024377 is a RECIPROCAL-SEED table
        /// indexed by the TOP 6 BITS of the divisor mantissa. DIVFI_00 @024176 "AAP2,IMULUD A,BM20
        /// (=0x10000) B,SC6(divisor mantissa)" computes that index in the product HIGH word (SC6>>16),
        /// which DIVFI_UV @024212 "... D,MIC,VECT ... AAPSYNC" must deliver to MIC,VECT (the JMPREL
        /// vector read at @024224). Our engine's IMULUD consumer only fired on QReg==0 words, but
        /// @024212 is Q,F (QReg==1), so the index was dropped and MIC,VECT took the ALU,AND result
        /// (dividend mantissa), which masks to 0 in the 14-bit JMPREL vector -> EVERY divisor landed on
        /// the DIVTAB base @024300 (no reciprocal seed). Fixed in CpuND5000UC (D,MIC,VECT + AAPSYNC +
        /// pending IMULUD -> MIC,VECT gets the index while Q,F keeps the ALU result). VERIFIED by trace:
        /// MIC,VECT now 0x10 for 100/10, JMPREL now lands on the reciprocal row @024320 and returns
        /// through @024225. Regression-neutral (full suite 26 fail unchanged; power-of-two divisors keep
        /// index 0 -> @024300, correct).
        ///
        /// ROOT CAUSE #2 STILL OPEN: with the reciprocal row now executing, its IMULUD PRODUCT
        /// (LARG * SC12) is still not delivered - @024225 "ALU,AND Q,F A,SC7 B,SC4 D,SC12 AAPSYNC" and
        /// @024230 "ALU,A+B Q,F ... D,SC11 AAPSYNC" are Q,F (QReg==1) words whose D-dest should take the
        /// pending IMULUD product while Q,F keeps the ALU result - but NOT every Q,F AAPSYNC word
        /// consumes (e.g. @024235 D,SC12 legitimately keeps its ALU Q-SC2), so a blanket rule is wrong.
        /// This is the same QReg==1 "D-dest = AAP vs ALU" discriminator that needs per-word derivation
        /// from the reciprocal dataflow.
        ///
        /// BOTH ROOT CAUSES FIXED (2026-08-02, CpuND5000UC commits 7ee8dd811 [#1 via a concurrent commit]
        /// + 7924bebab [#2]): #1 delivers the @024176 reciprocal-seed index to MIC,VECT so the DIVTAB
        /// JMPREL selects the right reciprocal constant; #2 delivers each reciprocal/refinement IMULUD
        /// product to its D-dest on the Q,F sync words (@024225/@024230/@024235) while Q,F keeps ALU.
        /// 100/10 now 0x410FFFFF (9.999998, &lt;2e-7 rel error) instead of 0x412877FF (13.06); this test
        /// is GREEN for all 7 cases. Full suite 26 -&gt; 25 failures, zero regressions. Kept as a
        /// regression lock (renamed off _OPEN). Double divide (0xE8) remains a separate open path.
        /// </summary>
        [Test]
        public void FloatDivide_LargeQuotient_MatchesHostTruth()
        {
            // (dividend, divisor) - all quotients magnitude >= 8; the long non-pow2-divisor reciprocal
            // path with a fractional quotient significand, which used to collapse/overshoot.
            (int A, int B)[] cases = { (100, 10), (50, 5), (200, 20), (1000, 10), (99, 9), (81, 9), (144, 12) };
            foreach ((int a, int b) in cases)
            {
                MacroOracleState st = RunMicro(new byte[] { 0x7C, 0xD1 }, Seed(s => { s.A[0] = F(a); s.A[1] = F(b); }));
                double golden = DecodeF(st.A[0]);
                double truth = (double)a / b;
                Assert.That(Close(golden, truth, FloatRelTol), Is.True,
                    $"F {a}/{b}: microword golden={golden} (0x{st.A[0]:X8}) not close to host truth={truth} " +
                    "[DIVF reciprocal core - regression]");
            }
        }

        /// <summary>
        /// DEFECT: DOUBLE DIVIDE (0xE8, DIVD) does not divide - it returns the DIVIDEND unchanged.
        /// Cross-check 2026-07-31: 10/2 -&gt; 10, 42/6 -&gt; 42, 7/2 -&gt; 7, 1/4 -&gt; 1 (the golden E:A
        /// pair is bit-identical to the seeded D1).
        ///
        /// ROOT CAUSE (DispatchMapB30 map[232-235] note + DIVD @002516 listing): D-divide is
        /// DELIBERATELY routed to a word-divide stub (entry 1304) instead of the real DIVD @002516,
        /// because DIVD's first microword is "ALU,A TYP,DF A,ALU,REG37 B,X1 D,SC5 ... READ ADACT" and
        /// the A,ALU,REG37 (A_OP 63) operand read throws for a plain ALU,A word (unlike ADDD/SUBD/MULD,
        /// whose AAP path bypasses ReadA). Real DIVD then runs a full microcode DIV_64 loop
        /// (002516-002540, a 64-bit non-restoring DIV_64 loop - distinct from the DIVF reciprocal) -
        /// a large bring-up, NOT the single-op net-effect model ADDD/SUBD/MULD use (there is no
        /// AAP2,DIV word to intercept). RED until the DIVD microcode path (REG37 double operand feed
        /// + DIV_64) is brought up.
        /// </summary>
        // DIVD was a self-consistent E=HIGH ISLAND from 2026-08-04 until 2026-08-09, when it was
        // MIGRATED to the engine-wide A=high convention (see CpuND5000UC.OrOperandBank /
        // ConvertAwareDestBank): both the operand prologue banks and the result pair store flipped
        // TOGETHER (the 2026-08-04 "degraded quotient" attempt flipped only one side). This test now
        // seeds/decodes with the shared A=high SetD/DecodeD like every other double test.
        [Test]
        public void DoubleDivide_VsHost()
        {
            (double A, double B)[] cases = { (10, 2), (42, 6), (7, 2), (1, 4) };
            foreach ((double a, double b) in cases)
            {
                MacroOracleState st = RunMicro(new byte[] { 0xE8, 0xD1 },
                    Seed(s => { SetD(s, 0, DF(a)); SetD(s, 1, DF(b)); }));
                double golden = DecodeD(st.A[0], st.E[0]);   // A = HIGH, E = LOW
                double truth = a / b;
                Assert.That(Close(golden, truth, DoubleRelTol), Is.True,
                    $"D {a}/{b}: microword golden={golden} (0x{st.A[0]:X8}{st.E[0]:X8}) not close to host truth={truth} " +
                    "[DIVD A=high migration 2026-08-09]");
            }
        }

        /// <summary>
        /// DOUBLE COMPARE (0x3C) flag cross-check vs host math - Z == (a==b), S == (a&lt;b). FIXED
        /// 2026-07-31 (commit routing COMPD to the macro AAP branch): COMPD @002147 is the one macro
        /// double AAP op carrying TYP,DF, which had sent it into the transcendental branch so the
        /// AAP2,SUBBA never computed and Z/S were stuck at 0. Now green. Float COMPARE (0x38) already
        /// green (see FloatCompare_FlagsVsHost); this is its double sibling.
        /// </summary>
        [Test]
        public void DoubleCompare_FlagsVsHost()
        {
            foreach (CmpCase c in CmpCorpus)
            {
                MacroOracleState st = RunMicro(new byte[] { 0x3C, 0xD1 }, Seed(s => { SetD(s, 0, DF(c.A)); SetD(s, 1, DF(c.B)); }));
                int wantZ = c.A == c.B ? 1 : 0;
                int wantS = c.A < c.B ? 1 : 0;
                Assert.Multiple(() =>
                {
                    Assert.That(st.Zro, Is.EqualTo(wantZ), $"D COMP '{c.Label}': Z == (a==b)");
                    Assert.That(st.Sgn, Is.EqualTo(wantS), $"D COMP '{c.Label}': S == (a<b)");
                });
            }
        }
    }
}
