//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A constant operand of an F or D instruction, checked against ND-500 Reference Manual
    /// ND-05.009.4 Table 13 ("Treatment of constants as operands") and against 6.5.1 (DZ).
    /// </summary>
    /// <remarks>
    /// <para><b>Table 13, rows F and D.</b></para>
    /// <code>
    /// Instruction operand type | c:S | c:B | c:H | c:W  | c:F  | c:D
    /// F                        | CF  | CF  | CF  | NC   | NC   | IOS
    /// D                        | CDF | CDF | CDF | 32LZ | 32LZ | NC
    /// </code>
    /// CF = convert to float, CDF = convert to double float, NC = no conversion, 32LZ = the 32
    /// least significant bits zero filled, IOS = illegal operand specifier trap. A :S constant is
    /// the 6 bit signed value (bytes 0x20..0x3F are -32..-1: Table 13 gives SX for the integer
    /// types), :B and :H are signed too.
    ///
    /// <para><b>Where the expected values come from.</b></para>
    /// A hand-written reference in this file, from the manual only: the float format of 7.2.5 and
    /// 7.2.6 (sign bit, 9 bit exponent with bias 256, hidden bit, value = S * 2**e * M with
    /// 0.5 &lt;= M &lt; 1, so an integer whose top set bit is bit p has exponent field p + 257 and
    /// the bits below that bit, left aligned, as mantissa), the Z and S rules of the trap system
    /// chapter (Z = exactly zero, a zero exponent field counts as zero; S = sign bit of the
    /// result), and 6.5.1 DZ ("the largest possible value in the destination with the sign of
    /// the dividend, unless the dividend is also zero. Zero divided by zero gives a result of
    /// zero"). No expected value is taken from running either CPU.
    ///
    /// <para><b>Two lanes, two test methods.</b></para>
    /// The functional CPU (Emulated.HW CpuND500, the same code the ND-500 projects use) and the
    /// microword CPU (CpuND5000UC running the B30 microcode) are held to the same manual values in
    /// separate tests, so one lane being wrong shows as its own red count.
    /// </remarks>
    [TestFixture]
    public class Table13FloatConstantTests
    {
        // ------------------------------------------------------------------------------------
        // The hand-written reference, from ND-05.009.4 7.2.5 / 7.2.6.
        // ------------------------------------------------------------------------------------

        /// <summary>
        /// The ND-500 float (22+1 bit mantissa) or double (54+1 bit mantissa) for an integer.
        /// Value = S * 2**e * M, 0.5 &lt;= M &lt; 1, exponent field = e + 256. An integer whose
        /// top set bit is bit p is 2**(p+1) * (0.5 + below/2**(p+1)), so e = p + 1 and the field is
        /// p + 257. The hidden bit is the top bit and is not stored.
        /// </summary>
        private static ulong Enc(long n, bool dbl)
        {
            if (n == 0)
            {
                return 0;
            }

            bool negative = n < 0;
            ulong magnitude = (ulong)(negative ? -n : n);
            int p = 0;
            while ((magnitude >> (p + 1)) != 0)
            {
                p++;
            }

            int mantissaBits = dbl ? 54 : 22;
            ulong below = magnitude - (1UL << p);
            ulong mantissa = below << (mantissaBits - p);
            ulong exponent = (ulong)(p + 257);
            ulong sign = negative ? 1UL : 0UL;
            int signPosition = dbl ? 63 : 31;
            return (sign << signPosition) | (exponent << mantissaBits) | mantissa;
        }

        /// <summary>Z by the manual: the operand is exactly zero, and an exponent field of zero is exactly zero.</summary>
        private static int ZeroFlag(ulong bits, bool dbl)
        {
            int exponentShift = dbl ? 54 : 22;
            return ((bits >> exponentShift) & 0x1FF) == 0 ? 1 : 0;
        }

        /// <summary>S by the manual: the sign bit, but a zero (exponent field zero) is exactly zero without regard to the sign.</summary>
        private static int SignFlag(ulong bits, bool dbl)
        {
            if (ZeroFlag(bits, dbl) == 1)
            {
                return 0;
            }

            return (int)((bits >> (dbl ? 63 : 31)) & 1);
        }

        // ------------------------------------------------------------------------------------
        // Constant operand bytes (ND-05.009.4 8.12 and Table 13).
        // ------------------------------------------------------------------------------------

        private enum Form { S, B, H, W, D }

        private static byte[] Bytes(Form form, ulong raw)
        {
            switch (form)
            {
                case Form.S:
                    return new[] { (byte)(raw & 0x3F) };
                case Form.B:
                    return new byte[] { 0xCD, (byte)raw };
                case Form.H:
                    return new byte[] { 0xCE, (byte)(raw >> 8), (byte)raw };
                case Form.W:
                    return new byte[] { 0xCF, (byte)(raw >> 24), (byte)(raw >> 16), (byte)(raw >> 8), (byte)raw };
                default:
                    return new byte[]
                    {
                        0xCC, (byte)(raw >> 56), (byte)(raw >> 48), (byte)(raw >> 40), (byte)(raw >> 32),
                        (byte)(raw >> 24), (byte)(raw >> 16), (byte)(raw >> 8), (byte)raw,
                    };
            }
        }

        // ------------------------------------------------------------------------------------
        // The operations: opcode bytes from ND-05.009.4 (Fn/Dn op forms, F/D MOVE, F/D TEST).
        // ------------------------------------------------------------------------------------

        private enum Op { Move, Add, Sub, Mul, Div, Comp, Test }

        private static byte Opcode(Op op, bool dbl)
        {
            switch (op)
            {
                case Op.Move: return dbl ? (byte)0x2C : (byte)0x1B;
                case Op.Add: return dbl ? (byte)0x5C : (byte)0x58;
                case Op.Sub: return dbl ? (byte)0x68 : (byte)0x64;
                case Op.Mul: return dbl ? (byte)0x74 : (byte)0x70;
                case Op.Div: return dbl ? (byte)0xE8 : (byte)0x7C;
                case Op.Comp: return dbl ? (byte)0x3C : (byte)0x38;
                default: return dbl ? (byte)0x46 : (byte)0x45;
            }
        }

        private sealed class Case
        {
            public string Name = "";
            public byte[] Code = Array.Empty<byte>();
            public bool Dbl;
            public ulong RegisterIn;       // F1 / D1 before
            public ulong RegisterOut;      // F1 / D1 after (the manual's value)
            public int Z;
            public int S;
        }

        /// <summary>
        /// Builds one case from an operation, a constant and the value the manual says the
        /// constant has after Table 13. <paramref name="constantBits"/> is the converted F or D
        /// pattern, <paramref name="constantNumber"/> its integer value for the arithmetic (only
        /// used when <paramref name="exact"/>).
        /// </summary>
        private static Case Make(string name, Op op, bool dbl, Form form, ulong raw, ulong constantBits,
            long constantNumber, bool exact, long register)
        {
            Case c = new Case();
            c.Name = name;
            c.Dbl = dbl;
            c.RegisterIn = Enc(register, dbl);
            byte[] cb = Bytes(form, raw);
            bool hasDest = op == Op.Move;
            byte[] code = new byte[1 + cb.Length + (hasDest ? 1 : 0)];
            code[0] = Opcode(op, dbl);
            Array.Copy(cb, 0, code, 1, cb.Length);
            if (hasDest)
            {
                code[code.Length - 1] = 0xD0;   // R1: the float register F1, or the double register D1
            }

            c.Code = code;

            ulong result;
            switch (op)
            {
                case Op.Move:
                    result = constantBits;
                    c.RegisterOut = result;
                    break;
                case Op.Test:
                    result = constantBits;
                    c.RegisterOut = c.RegisterIn;
                    break;
                case Op.Add:
                    result = exact ? Enc(register + constantNumber, dbl) : 0;
                    c.RegisterOut = result;
                    break;
                case Op.Sub:
                    result = exact ? Enc(register - constantNumber, dbl) : 0;
                    c.RegisterOut = result;
                    break;
                case Op.Mul:
                    result = exact ? Enc(register * constantNumber, dbl) : 0;
                    c.RegisterOut = result;
                    break;
                case Op.Div:
                    result = exact ? Enc(register / constantNumber, dbl) : 0;
                    c.RegisterOut = result;
                    break;
                default:
                    result = exact ? Enc(register - constantNumber, dbl) : 0;
                    c.RegisterOut = c.RegisterIn;
                    break;
            }

            c.Z = ZeroFlag(result, dbl);
            c.S = SignFlag(result, dbl);
            return c;
        }

        private static string FormName(Form f) => f.ToString();

        /// <summary>:S, :B and :H constants converted by CF / CDF, for every operation.</summary>
        private static void AddIntegerForms(List<Case> list, bool dbl)
        {
            string t = dbl ? "D" : "F";
            Op[] allOps = { Op.Move, Op.Add, Op.Sub, Op.Mul, Op.Div, Op.Comp, Op.Test };

            // :S - every one of the 64 values for MOVE and TEST, a spread for the arithmetic.
            for (int v = 0; v < 64; v++)
            {
                long number = v >= 32 ? v - 64 : v;
                ulong bits = Enc(number, dbl);
                list.Add(Make($"{t}_Move_S_{number}", Op.Move, dbl, Form.S, (ulong)v, bits, number, true, 7));
                list.Add(Make($"{t}_Test_S_{number}", Op.Test, dbl, Form.S, (ulong)v, bits, number, true, 7));
            }

            long[] shortSpread = { 0, 1, 2, 5, 31, -32, -5, -1 };
            long[] byteSpread = { -128, -1, 0, 1, 100, 127 };
            long[] halfSpread = { -32768, -1000, -1, 0, 1, 255, 1000, 32767 };
            for (int o = 0; o < allOps.Length; o++)
            {
                Op op = allOps[o];
                if (op == Op.Move || op == Op.Test)
                {
                    continue;
                }

                for (int i = 0; i < shortSpread.Length; i++)
                {
                    long number = shortSpread[i];
                    AddArith(list, t, op, dbl, Form.S, (ulong)number, number);
                }

                for (int i = 0; i < byteSpread.Length; i++)
                {
                    long number = byteSpread[i];
                    AddArith(list, t, op, dbl, Form.B, (ulong)number, number);
                }

                for (int i = 0; i < halfSpread.Length; i++)
                {
                    long number = halfSpread[i];
                    AddArith(list, t, op, dbl, Form.H, (ulong)number, number);
                }
            }

            // :B and :H for MOVE and TEST.
            for (int i = 0; i < byteSpread.Length; i++)
            {
                long number = byteSpread[i];
                ulong bits = Enc(number, dbl);
                list.Add(Make($"{t}_Move_B_{number}", Op.Move, dbl, Form.B, (ulong)number, bits, number, true, 7));
                list.Add(Make($"{t}_Test_B_{number}", Op.Test, dbl, Form.B, (ulong)number, bits, number, true, 7));
            }

            for (int i = 0; i < halfSpread.Length; i++)
            {
                long number = halfSpread[i];
                ulong bits = Enc(number, dbl);
                list.Add(Make($"{t}_Move_H_{number}", Op.Move, dbl, Form.H, (ulong)number, bits, number, true, 7));
                list.Add(Make($"{t}_Test_H_{number}", Op.Test, dbl, Form.H, (ulong)number, bits, number, true, 7));
            }
        }

        /// <summary>One arithmetic case with a register value that keeps the result exact.</summary>
        private static void AddArith(List<Case> list, string t, Op op, bool dbl, Form form, ulong raw, long number)
        {
            long register = 100;
            if (op == Op.Div)
            {
                // A divisor must be nonzero, and the quotient exact: a dividend of 2**5 * 5**2 * ...
                // is only divisible by some. Use the divisor itself times a fixed factor.
                if (number == 0)
                {
                    return;
                }

                register = number * 25;
            }

            ulong bits = Enc(number, dbl);
            list.Add(Make($"{t}_{op}_{FormName(form)}_{number}", op, dbl, form, raw, bits, number, true, register));
        }

        /// <summary>
        /// :W and :F constants (F: NC the 32 bits are the float; D: 32LZ the 32 bits are the high
        /// half) and :D constants (D: NC, the 64 bits are the double).
        /// </summary>
        private static void AddRawForms(List<Case> list, bool dbl)
        {
            string t = dbl ? "D" : "F";
            long[] numbers = { 1, -3, 7, 100, -1000 };
            Op[] arith = { Op.Add, Op.Sub, Op.Mul, Op.Comp };
            for (int i = 0; i < numbers.Length; i++)
            {
                long number = numbers[i];
                ulong pattern = Enc(number, dbl);
                // The 32 bits that sit in the instruction: the float itself, or the high half of
                // the double (its low half is zero for these small integers, so 32LZ is exact).
                ulong w = dbl ? (pattern >> 32) : pattern;
                list.Add(Make($"{t}_Move_W_{number}", Op.Move, dbl, Form.W, w, pattern, number, true, 7));
                list.Add(Make($"{t}_Test_W_{number}", Op.Test, dbl, Form.W, w, pattern, number, true, 7));
                for (int o = 0; o < arith.Length; o++)
                {
                    list.Add(Make($"{t}_{arith[o]}_W_{number}", arith[o], dbl, Form.W, w, pattern, number, true, 100));
                }

                list.Add(Make($"{t}_Div_W_{number}", Op.Div, dbl, Form.W, w, pattern, number, true, number * 25));
            }

            if (dbl)
            {
                for (int i = 0; i < numbers.Length; i++)
                {
                    long number = numbers[i];
                    ulong pattern = Enc(number, true);
                    list.Add(Make($"D_Move_D_{number}", Op.Move, true, Form.D, pattern, pattern, number, true, 7));
                    list.Add(Make($"D_Test_D_{number}", Op.Test, true, Form.D, pattern, pattern, number, true, 7));
                    for (int o = 0; o < arith.Length; o++)
                    {
                        list.Add(Make($"D_{arith[o]}_D_{number}", arith[o], true, Form.D, pattern, pattern, number, true, 100));
                    }

                    list.Add(Make($"D_Div_D_{number}", Op.Div, true, Form.D, pattern, pattern, number, true, number * 25));
                }

                // A double constant with a nonzero LOW half survives whole (NC).
                ulong withLow = Enc(5, true) | 0x12345UL;
                list.Add(Make("D_Move_D_lowHalfKept", Op.Move, true, Form.D, withLow, withLow, 0, false, 7));
            }

            // Arbitrary bit patterns: only MOVE, TEST and COMP against zero are decided by the
            // pattern alone. 0xAAAAAAAA has sign 1 and exponent field 0x0AA = 170 (not zero).
            // As an F constant (NC) that is a negative nonzero float. As a D constant (:W, 32LZ) it
            // is 0xAAAAAAAA00000000, also negative and nonzero. Z=0, S=1 in both.
            ulong aaaa = 0xAAAAAAAAUL;
            ulong aaaaBits = dbl ? aaaa << 32 : aaaa;
            list.Add(Make($"{t}_Test_W_AAAAAAAA", Op.Test, dbl, Form.W, aaaa, aaaaBits, 0, false, 7));
            list.Add(Make($"{t}_Move_W_AAAAAAAA", Op.Move, dbl, Form.W, aaaa, aaaaBits, 0, false, 7));

            // COMP of zero against that constant is 0 - c = -c: positive, nonzero. Z=0, S=0.
            Case comp = Make($"{t}_Comp_W_AAAAAAAA_against_zero", Op.Comp, dbl, Form.W, aaaa, aaaaBits, 0, false, 0);
            comp.Z = 0;
            comp.S = 0;
            list.Add(comp);

            // 0x00000001 as D :W is 0x0000000100000000: exponent field 0 -> exactly zero.
            list.Add(Make($"{t}_Test_W_00000001", Op.Test, dbl, Form.W, 1, dbl ? 1UL << 32 : 1UL, 0, false, 7));
        }

        /// <summary>6.5.1 DZ: the largest value with the sign of the dividend, 0 / 0 = 0.</summary>
        private static void AddDivideByZero(List<Case> list, bool dbl)
        {
            string t = dbl ? "D" : "F";
            ulong largestPositive = dbl ? 0x7FFFFFFFFFFFFFFFUL : 0x7FFFFFFFUL;   // exponent all ones, mantissa all ones
            ulong largestNegative = dbl ? 0xFFFFFFFFFFFFFFFFUL : 0xFFFFFFFFUL;

            // Divisor as a :S constant 0 (CF / CDF of 0 is 0).
            long[] dividends = { 7, -7, 0 };
            for (int i = 0; i < dividends.Length; i++)
            {
                long dividend = dividends[i];
                Case c = Make($"{t}_Div_S_0_dividend_{dividend}", Op.Div, dbl, Form.S, 0, 0, 0, false, dividend);
                c.RegisterOut = dividend > 0 ? largestPositive : dividend < 0 ? largestNegative : 0;
                c.Z = ZeroFlag(c.RegisterOut, dbl);
                c.S = SignFlag(c.RegisterOut, dbl);
                list.Add(c);
            }

            // Divisor as a :B constant 0.
            Case b = Make($"{t}_Div_B_0_dividend_9", Op.Div, dbl, Form.B, 0, 0, 0, false, 9);
            b.RegisterOut = largestPositive;
            b.Z = 0;
            b.S = 0;
            list.Add(b);

            // Divisor with a ZERO EXPONENT FIELD but a nonzero mantissa is exactly zero (7.2.5/7.2.6).
            // As a :W constant for F; for D the high word carries the exponent.
            Case e = Make($"{t}_Div_W_zeroExponentNonzeroMantissa_dividend_-3", Op.Div, dbl, Form.W, 1, dbl ? 1UL << 32 : 1UL, 0, false, -3);
            e.RegisterOut = largestNegative;
            e.Z = 0;
            e.S = 1;
            list.Add(e);
        }

        private static List<Case> Cases()
        {
            List<Case> list = new List<Case>();
            AddIntegerForms(list, false);
            AddIntegerForms(list, true);
            AddRawForms(list, false);
            AddRawForms(list, true);
            AddDivideByZero(list, false);
            AddDivideByZero(list, true);
            return list;
        }

        public static IEnumerable<TestCaseData> FunctionalCases()
        {
            List<Case> list = Cases();
            for (int i = 0; i < list.Count; i++)
            {
                yield return new TestCaseData(i).SetName("Table13_Functional_" + list[i].Name);
            }
        }

        public static IEnumerable<TestCaseData> MicrowordCases()
        {
            List<Case> list = Cases();
            for (int i = 0; i < list.Count; i++)
            {
                yield return new TestCaseData(i).SetName("Table13_Microword_" + list[i].Name);
            }
        }

        // ------------------------------------------------------------------------------------

        private static MacroOracleState SeedFor(Case c)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = 8192;
            if (c.Dbl)
            {
                seed.A[0] = (uint)(c.RegisterIn >> 32);
                seed.E[0] = (uint)c.RegisterIn;
            }
            else
            {
                seed.A[0] = (uint)c.RegisterIn;
            }

            return seed;
        }

        private static ulong RegisterOf(MacroOracleState s, bool dbl)
        {
            return dbl ? ((ulong)s.A[0] << 32) | s.E[0] : s.A[0];
        }

        private static void Check(Case c, MacroOracleState got, string lane)
        {
            ulong reg = RegisterOf(got, c.Dbl);
            string width = c.Dbl ? "X16" : "X8";
            Assert.That(reg, Is.EqualTo(c.RegisterOut),
                $"{lane}: register after {c.Name}: got 0x{reg.ToString(width)} manual 0x{c.RegisterOut.ToString(width)}");
            Assert.That(got.Zro, Is.EqualTo(c.Z), $"{lane}: Z after {c.Name}");
            Assert.That(got.Sgn, Is.EqualTo(c.S), $"{lane}: S after {c.Name}");
        }

        [TestCaseSource(nameof(FunctionalCases))]
        public void FunctionalCpu_MatchesTable13AndDz(int index)
        {
            Case c = Cases()[index];
            MacroOracleState got = MacroInstructionOracle.RunFunctionalOnly(c.Code, SeedFor(c), 8192, null, null);
            Check(c, got, "functional");
        }

        [TestCaseSource(nameof(MicrowordCases))]
        public void MicrowordCpu_MatchesTable13AndDz(int index)
        {
            Case c = Cases()[index];
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(c.Code, SeedFor(c), 8192, null, null);
            Check(c, r.Micro, "microword");
        }
    }
}
