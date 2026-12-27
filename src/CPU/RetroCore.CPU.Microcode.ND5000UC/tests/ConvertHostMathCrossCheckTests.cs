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
using RetroCore.CPU.ND500;        // ND500Float - native codec (decode microword result -> host double)
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// HOST-MATH CROSS-CHECK of the single-precision int&lt;-&gt;float CONVERT family against independent
    /// C# math. GREEN as of 2026-08-01 (was the no-blind-spots audit's one true silent blind spot).
    ///
    /// WHY THIS EXISTS - a CORPUS BLIND SPOT (found 2026-07-31). The mass differential sweep
    /// (JsonVectorSweepTests) validates the microword ONLY on the golden vectors, and those exist for
    /// just three convert opcodes (hconv, pwconv, wpconv). The functional CpuND500 implements a whole
    /// convert family but NONE of the int&lt;-&gt;float opcodes are in the corpus, so nothing checked
    /// them and the sweep was blind. This suite runs the converts on the microword ALONE and
    /// hard-asserts the decoded result against C# host math.
    ///
    /// ROOT CAUSE (fixed 2026-08-01, 3 coordinated changes):
    ///  (1) DISPATCH-BLOCK INVERSION. The reconstructed DispatchMapB30 read routine labels as
    ///      &lt;target&gt;CONV&lt;source&gt; when the real convention (proven by the microcode's own
    ///      AAP2,CTF/CTI tokens) is &lt;source&gt;CONV&lt;target&gt;: WCONVF@002711 issues AAP2,CTF =
    ///      word-&gt;float, FCONVW@002727 issues AAP2,CTI = float-&gt;word. So EVERY convert opcode X-&gt;Y
    ///      was wired to the routine that does Y-&gt;X. The single-precision int&lt;-&gt;float pairs were
    ///      un-swapped (W FCONV 0xFD56 -&gt; WCONVF@002711; F WCONV 0xFD5B -&gt; FCONVW@002727; +H/BY).
    ///  (2) AAP2 CTF (op 29, int-&gt;float) and CTI (op 27, float-&gt;int) primitives implemented in
    ///      Aap.SingleFromInt32 / SingleToInt32 (bit-for-bit ports of ND500Float.FromInt32/ToInt32),
    ///      latched + delivered on the AAPSYNC word exactly like AAP2,ADD/MUL.
    ///  (3) REG37 dest-bank keyed off the DELIVERY word's own TYP (float-&gt;A bank) instead of the
    ///      instruction's source datatype - a latent ResolveOrDestination bug that only a convert
    ///      (source type != dest type) exposes: W FCONV's float result was landing in X2, not A2.
    /// The manual is authoritative: "W FCONV = word to float = 0FD56H" (ND-05.009.4 :9304).
    ///
    /// STILL DEFERRED: the DOUBLE converts (BY/H/W DCONV and D BY/H/WCONV) - their CTDF/DFL_INT
    /// two-half operand plumbing is not modelled, so those dispatch entries are left as-is.
    ///
    /// ENCODING: a two-byte opcode 0xFD.. followed by two register operand specifiers 0xD0 (source,
    /// register index 0) and 0xD1 (dest, register index 1). int-&gt;float: source int in X1, float
    /// result in A2. float-&gt;int: source float in A1 (float operands live in the A bank), int result
    /// in X2.  Wn FCONV=0xFD56  Hn FCONV=0xFD51  BYn FCONV=0xFD4C ; Fn WCONV=0xFD5B  Fn HCONV=0xFD5A
    /// Fn BYCONV=0xFD59 (each +(n-1)). Reference: ND-500 Reference Manual ch.15.2; Fconv.cs. NO LINQ.
    /// </summary>
    [TestFixture]
    public class ConvertHostMathCrossCheckTests
    {
        private const int NoopEntry = 130;      // octal 000202 - the lone G,OOPS prologue microword
        private const uint Program = 0x5000;
        private const double FloatRelTol = 1e-5;

        // Micro-only runner - loads the real B30 image, seeds the SRF constants + architectural
        // registers, primes and retires exactly one macro instruction (mirrors FppHostMathCrossCheck).
        private static MacroOracleState RunMicro(byte[] code, MacroOracleState seed)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);
            seed.ToMicro(cpu);
            cpu.Regs.P = Program;
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            for (uint i = 0; i < 8; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);   // NOOP terminators
            }
            cpu.StepOneMacroInstruction();   // prime: fetch instruction 1
            cpu.StepOneMacroInstruction();   // retire exactly instruction 1
            return MacroOracleState.FromMicro(cpu);
        }

        private static double DecodeF(uint bits) => bits == 0 ? 0.0 : new ND500Float(bits).NativeToDouble();

        // Relative-closeness: |golden - truth| <= tol * max(1,|truth|); exact for zero.
        private static bool Close(double golden, double truth, double relTol)
            => Math.Abs(golden - truth) <= relTol * Math.Max(1.0, Math.Abs(truth));

        private sealed class CCase
        {
            public string Label = "";
            public byte Op;         // second opcode byte (0x56 word / 0x51 half / 0x4C byte)
            public uint Src;        // value placed in X1 (source register)
            public double Truth;    // expected float value
        }

        private static List<CCase> Corpus()
        {
            List<CCase> c = new List<CCase>();
            // Wn FCONV (word -> float) = 0xFD56.
            int[] w = { 5, 1, 100, -3, 0, 12345 };
            foreach (int n in w)
            {
                c.Add(new CCase { Label = $"W FCONV {n}", Op = 0x56, Src = (uint)n, Truth = n });
            }
            // Hn FCONV (halfword -> float) = 0xFD51. Source read as signed 16-bit.
            int[] h = { 5, -3, 1000, -32768, 32767 };
            foreach (int n in h)
            {
                c.Add(new CCase { Label = $"H FCONV {n}", Op = 0x51, Src = (uint)(ushort)(short)n, Truth = n });
            }
            // BYn FCONV (byte -> float) = 0xFD4C. Source read as signed 8-bit.
            int[] b = { 5, -3, 127, -128, 0 };
            foreach (int n in b)
            {
                c.Add(new CCase { Label = $"BY FCONV {n}", Op = 0x4C, Src = (uint)(byte)(sbyte)n, Truth = n });
            }
            return c;
        }

        // Non-asserting report - shows exactly what the microword produces vs host truth for every case.
        [Test]
        public void FConv_ReportGoldenVsHost()
        {
            StringBuilder sb = new StringBuilder("=== FCONV int->float: microword GOLDEN vs C# host truth ===\n");
            foreach (CCase c in Corpus())
            {
                MacroOracleState st = RunMicro(new byte[] { 0xFD, c.Op, 0xD0, 0xD1 },
                    MakeSeed(c.Src));
                double golden = DecodeF(st.A[1]);   // dest = A2 (Operands[1], type F)
                sb.AppendLine($"{(Close(golden, c.Truth, FloatRelTol) ? "[OK  ]" : "[FUCK]")} {c.Label,-14} " +
                              $"golden={golden} truth={c.Truth} A2=0x{st.A[1]:X8} wantBits=0x{(uint)ND500Float.FromInt32((int)c.Truth):X8}");
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        // GREEN (2026-08-01): int->float single converts now compute the true value. The AAP2 CTF
        // op is modelled (Aap.SingleFromInt32) and the dispatch block was un-swapped (W FCONV ->
        // WCONVF@002711, not FCONVW). Covers W/H/BY FCONV -> single float; dest = A2 (Operands[1]).
        [Test]
        public void FConv_IntToFloat_MatchesHostTruth()
        {
            foreach (CCase c in Corpus())
            {
                MacroOracleState st = RunMicro(new byte[] { 0xFD, c.Op, 0xD0, 0xD1 }, MakeSeed(c.Src));
                double golden = DecodeF(st.A[1]);
                Assert.That(Close(golden, c.Truth, FloatRelTol), Is.True,
                    $"'{c.Label}': microword golden={golden} (A2=0x{st.A[1]:X8}) not close to host truth={c.Truth}");
            }
        }

        // GREEN (2026-08-01): float->int single converts (F WCONV/HCONV/BYCONV) via the AAP2 CTI op
        // (Aap.SingleToInt32, truncate toward zero) + the un-swapped dispatch (F WCONV -> FCONVW@002727).
        // Source float in operand 0 (A bank - float source), integer result in operand 1 (X bank).
        [Test]
        public void FConv_FloatToInt_MatchesHostTruth()
        {
            foreach (CICase c in IntCorpus())
            {
                MacroOracleState st = RunMicro(new byte[] { 0xFD, c.Op, 0xD0, 0xD1 }, MakeSeedFloat(c.SrcBits));
                // dest = X2 (Operands[1], integer type). Mask to the dest width for byte/half.
                uint raw = st.X[1];
                int golden = c.Width == 4 ? (int)raw
                           : c.Width == 2 ? (short)(ushort)raw
                           : (sbyte)(byte)raw;
                Assert.That(golden, Is.EqualTo(c.Truth),
                    $"'{c.Label}': float->int golden={golden} (X2=0x{st.X[1]:X8} A1=0x{st.A[0]:X8}) truth={c.Truth}");
            }
        }

        private sealed class CICase
        {
            public string Label = "";
            public byte Op;         // second opcode byte (0x5B word / 0x5A half / 0x59 byte)
            public uint SrcBits;    // ND-500 native single bits placed in the float source register
            public int Width;       // dest integer width in bytes (4 word / 2 half / 1 byte)
            public int Truth;       // expected truncated integer value
        }

        private static List<CICase> IntCorpus()
        {
            List<CICase> c = new List<CICase>();
            // Values chosen to truncate cleanly and to exercise sign + fraction-drop.
            (int v, double f)[] vals = { (5, 5.75), (-3, -3.9), (100, 100.0), (0, 0.0), (12345, 12345.5) };
            foreach ((int v, double f) in vals)
            {
                uint bits = ND500Float.FromDoubleNative(f, out _, out _).Bits;
                c.Add(new CICase { Label = $"F WCONV {f}", Op = 0x5B, SrcBits = bits, Width = 4, Truth = v });
            }
            // Halfword/byte destinations - values fit the narrower range.
            (int v, double f)[] hb = { (5, 5.6), (-3, -3.2), (127, 127.9) };
            foreach ((int v, double f) in hb)
            {
                uint bits = ND500Float.FromDoubleNative(f, out _, out _).Bits;
                c.Add(new CICase { Label = $"F HCONV {f}", Op = 0x5A, SrcBits = bits, Width = 2, Truth = v });
                c.Add(new CICase { Label = $"F BYCONV {f}", Op = 0x59, SrcBits = bits, Width = 1, Truth = v });
            }
            return c;
        }

        private static MacroOracleState MakeSeedFloat(uint srcBits)
        {
            MacroOracleState s = new MacroOracleState();
            s.A[0] = srcBits;   // A1 = float source operand (float operands live in the A bank)
            return s;
        }

        private static MacroOracleState MakeSeed(uint src)
        {
            MacroOracleState s = new MacroOracleState();
            s.X[0] = src;   // X1 = integer source operand
            return s;
        }
    }
}
