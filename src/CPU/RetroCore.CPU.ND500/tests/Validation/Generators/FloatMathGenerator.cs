//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Generic;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// SIN COS TAN ASIN ACOS ATAN ATAN2 EXP ALOG ALOG2 ALOG10 and SQRT on F and D operands, with
    /// expectations from <see cref="ND500FloatMath"/> (the B30 microcode's algorithms) and
    /// <see cref="ND500ExactFloat.Sqrt"/>.
    /// </summary>
    /// <remarks>
    /// Operands: a fixed-seed spread over each function's domain, plus the edges where the
    /// microcode takes other paths - zero, minus zero, zero-exponent operands, the large-argument
    /// limits (65536 for SIN COS TAN, 176.7525 for EXP), multiples of pi/2, +-1 and 0.5 for ASIN
    /// ACOS, 2-sqrt(3) for ATAN, and every sign and ordering of ATAN2's two operands. The D
    /// operands are the F operands with a random low word, so every D path is entered at the same
    /// places. Status: Z from the bit pattern of the result's (high) word and S from its sign, C and
    /// O cleared (ST,SAVF; ST,SAVA on SC5 where the ALU writes the result); the invalid operation
    /// exits (IVOZRO, IVOMIN, IVOMAX) are trap cases.
    /// </remarks>
    public class FloatMathGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "FLOAT_MATH";

        private static readonly HashSet<string> Mnemonics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "exp", "alog", "alog2", "alog10", "sqrt",
        };

        private const uint Z = 0x20, C = 0x40, S = 0x80, O = 0x200, Ivo = 0x800;

        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            if (variants.Count == 0 || !Mnemonics.Contains(mnemonic))
                return new List<ComprehensiveTestScenario>();
            return GenerateForVariant(variants[0], "F");
        }

        private static uint Fb(double v)
        {
            if (v == 0) return 0;
            uint sign = v < 0 ? 0x80000000u : 0u;
            v = Math.Abs(v);
            int e = Math.ILogB(v) + 1;
            double m = Math.ScaleB(v, -e);
            ulong q = (ulong)Math.Round(m * (1 << 23));
            if (q >> 23 != 0) { q >>= 1; e++; }
            return sign | ((uint)(e + 256) << 22) | (uint)(q & 0x3FFFFF);
        }

        private static IEnumerable<uint> Around(double v, int k)
        {
            uint b = Fb(v);
            for (int d = -k; d <= k; d++) yield return (uint)(b + d);
        }

        private static List<uint> Operands(string m, Random rng)
        {
            var list = new List<uint> { 0, 0x80000000u, 1, 0x003FFFFFu };
            double lo, hi;
            bool logScale = false;
            switch (m)
            {
                case "sin": case "cos": lo = -40; hi = 40; break;
                case "tan": lo = -3; hi = 3; break;
                case "asin": case "acos": lo = -1; hi = 1; break;
                case "atan": lo = -50; hi = 50; break;
                case "exp": lo = -80; hi = 80; break;
                default: lo = 1e-6; hi = 1e6; logScale = true; break;
            }
            for (int i = 0; i < 40; i++)
            {
                double v = logScale ? Math.Exp(lo == 0 ? 0 : Math.Log(lo) + rng.NextDouble() * (Math.Log(hi) - Math.Log(lo)))
                                    : lo + rng.NextDouble() * (hi - lo);
                list.Add(Fb(v) ^ (uint)rng.Next(256));
            }
            switch (m)
            {
                case "sin": case "cos": case "tan":
                    list.AddRange(new[] { Fb(65536.0), Fb(65536.0) + 1, Fb(1e6), Fb(-1e6), Fb(3e-4), Fb(4e-4) });
                    foreach (int k in new[] { 1, 2, 3, -1, 5 }) list.AddRange(Around(k * Math.PI / 2, 1));
                    break;
                case "asin": case "acos":
                    foreach (double v in new[] { 1.0, -1.0, 0.5, -0.5 }) list.AddRange(Around(v, 2));
                    list.AddRange(new[] { Fb(1.5), Fb(-1.5), Fb(3e-4) });
                    break;
                case "atan":
                    list.AddRange(new[] { Fb(1e30), Fb(-1e30), Fb(3e-4) });
                    list.AddRange(Around(2 - Math.Sqrt(3), 2));
                    list.AddRange(Around(1.0, 1));
                    list.AddRange(Around(-1.0, 1));
                    break;
                case "exp":
                    list.AddRange(new[] { Fb(200.0), Fb(-200.0), Fb(1e-7), Fb(-1e-7) });
                    list.AddRange(Around(176.7525, 2));
                    list.AddRange(Around(-176.7525, 2));
                    break;
                case "alog": case "alog2": case "alog10":
                    list.AddRange(new[] { Fb(-1.0), 0x7FFFFFFFu, 0x00400000u, Fb(1e-70), Fb(1e70), Fb(2.0), Fb(0.5) });
                    list.AddRange(Around(1.0, 2));
                    list.AddRange(Around(Math.Sqrt(0.5), 2));
                    break;
                case "sqrt":
                    list.AddRange(new[] { Fb(-1.0), 0x7FFFFFFFu, 0x00400000u, Fb(4.0), Fb(2.0) });
                    break;
            }
            return list;
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec v, string dataType)
        {
            var list = new List<ComprehensiveTestScenario>();
            string m = v.Mnemonic.ToLowerInvariant();
            var rng = new Random(m.Length * 7919 + m[0] + m[m.Length - 1] * 31);
            if (m == "atan2")
            {
                uint[] vals = { 0, 0x80000000u, Fb(1.0), Fb(-1.0), Fb(0.5), Fb(-0.5), Fb(3.0), Fb(-3.0), Fb(1e-30), Fb(1e30), Fb(0.27), Fb(-0.27) };
                int i = 0;
                foreach (uint y in vals)
                    foreach (uint x in vals)
                        list.Add(Build(v, m, false, y, x, i++));
                for (int k = 0; k < 40; k++)
                    list.Add(Build(v, m, false, Fb(rng.NextDouble() * 100 - 50), Fb(rng.NextDouble() * 100 - 50), i++));
                // D: the same table with zero low words (equal magnitudes, powers of two), then random low words.
                i = 0;
                foreach (uint y in vals)
                    foreach (uint x in vals)
                        list.Add(Build(v, m, true, (ulong)y << 32, (ulong)x << 32, i++));
                for (int k = 0; k < 60; k++)
                    list.Add(Build(v, m, true, Db(Fb(rng.NextDouble() * 100 - 50), rng), Db(Fb(rng.NextDouble() * 100 - 50), rng), i++));
                return list;
            }
            int n = 0;
            List<uint> operands = Operands(m, rng);
            foreach (uint a in operands)
                list.Add(Build(v, m, false, a, 0, n++));
            n = 0;
            foreach (uint a in operands)
            {
                // The edges (zero, the limits, multiples of pi/2, +-1, 0.5) also with a zero low word.
                list.Add(Build(v, m, true, (ulong)a << 32, 0, n++));
                list.Add(Build(v, m, true, Db(a, rng), 0, n++));
            }
            return list;
        }

        /// <summary>An F bit pattern widened to D with a random low word.</summary>
        private static ulong Db(uint f, Random rng) => ((ulong)f << 32) | (uint)rng.Next() | ((ulong)(uint)rng.Next(2) << 31);

        /// <summary>One vector: raw bits a (and b for ATAN2), an F value in the low 32 bits.</summary>
        private ComprehensiveTestScenario Build(InstructionSpec v, string m, bool d, ulong a, ulong b, int index)
        {
            bool ivo;
            ulong r;
            switch (m)
            {
                case "sin": r = ND500FloatMath.SinCos(a, false, d, out ivo); break;
                case "cos": r = ND500FloatMath.SinCos(a, true, d, out ivo); break;
                case "tan": r = ND500FloatMath.Tan(a, d, out ivo); break;
                case "asin": r = ND500FloatMath.AsinAcos(a, false, d, out ivo); break;
                case "acos": r = ND500FloatMath.AsinAcos(a, true, d, out ivo); break;
                case "atan": r = ND500FloatMath.Atan2(a, ND500FloatMath.OneBits(d), d, out ivo); break;
                case "atan2": r = ND500FloatMath.Atan2(a, b, d, out ivo); break;
                case "exp": r = ND500FloatMath.Exp(a, d, out ivo); break;
                case "alog": r = ND500FloatMath.Alog(a, 0, d, out ivo); break;
                case "alog2": r = ND500FloatMath.Alog(a, 2, d, out ivo); break;
                case "alog10": r = ND500FloatMath.Alog(a, 10, d, out ivo); break;
                default:
                    // SQRTF_1 @020402: a negative operand with a nonzero exponent field goes to IVOZRO.
                    uint high = d ? (uint)(a >> 32) : (uint)a;
                    ivo = (high & 0x80000000u) != 0 && (high & 0x7FC00000u) != 0;
                    r = ND500ExactFloat.Sqrt(a, d);
                    break;
            }
            string type = d ? "D" : "F";
            string assembly = m == "atan2" ? $"{type} ATAN2 A1,A2" : $"{type} {m.ToUpperInvariant()} A1";
            var initial = new Dictionary<string, uint> { ["st"] = C | O };
            var expected = new Dictionary<string, uint>();
            if (d)
            {
                initial["a1"] = (uint)(a >> 32); initial["e1"] = (uint)a;
                if (m == "atan2") { initial["a2"] = (uint)(b >> 32); initial["e2"] = (uint)b; }
                expected["a1"] = (uint)(r >> 32); expected["e1"] = (uint)r;
            }
            else
            {
                initial["a1"] = (uint)a;
                if (m == "atan2") initial["a2"] = (uint)b;
                expected["a1"] = (uint)r;
            }
            return Scenario(v, $"FloatMath_{m}_{type}_{index}", assembly, type, initial, expected, d ? r >> 32 : r, ivo);
        }

        private ComprehensiveTestScenario Scenario(InstructionSpec v, string name, string assembly, string dataType,
            Dictionary<string, uint> initial, Dictionary<string, uint> expected, ulong resultHigh, bool ivo)
        {
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            uint size = assembled.Success && assembled.Bytes != null ? (uint)assembled.Bytes.Length : 0;
            uint hi = (uint)resultHigh;
            // Z from the bit pattern of the (high) word: -0 (TAN's small-argument exit) gives Z=0 S=1 in
            // the microcode, and a result the ALU writes is saved with ST,SAVA on SC5 alone.
            bool zero = hi == 0;
            uint st = (zero ? Z : 0) | ((hi & 0x80000000u) != 0 ? S : 0);
            // The invalid-operation exits leave the IVO status bit set (manual 6.1: "When a trap
            // condition occurs, this bit is set"); the trap is not enabled in these cases.
            if (ivo) st |= Ivo;
            var s = new ComprehensiveTestScenario
            {
                Name = name,
                Category = v.Mnemonic,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = v.Mnemonic,
                InstructionClass = v.Class,
                VariantNumber = v.VariantNumber,
                Opcode = v.Opcode,
                ExpectedFlags = st,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };
            s.InitialRegisters["pc"] = DefaultPC;
            foreach (var kv in initial) s.InitialRegisters[kv.Key] = kv.Value;
            s.ExpectedRegisters["pc"] = DefaultPC + size;
            foreach (var kv in expected) s.ExpectedRegisters[kv.Key] = kv.Value;
            // The register in the instruction selects An (and En) only: I1-I4 keep their values. The
            // ND5000 engine wrote the low word of a D result into In as well.
            for (uint n = 1; n <= 4; n++)
            {
                string indexRegister = "i" + n;
                if (s.InitialRegisters.ContainsKey(indexRegister)) continue;
                s.InitialRegisters[indexRegister] = 0x11111111u * n;
                s.ExpectedRegisters[indexRegister] = 0x11111111u * n;
            }
            s.ExpectedRegisters["st"] = st;
            if (ivo)
            {
                s.ExpectedTrap = TrapType.InvalidOperation;
                s.ExpectedTrapBits = Ivo;
                s.ValidateNoTrap = false;
            }
            s.Tags.Add("float-math");
            s.GenerateId();
            return s;
        }
    }
}
