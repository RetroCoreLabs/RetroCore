//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Numerics;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Scenarios for the decimal instructions of ND-05.009.4 chapter 17: PADD PADDR PSUB PSUBR
    /// PMPY PMPYR PCOMP PSHIFT PSHIFTR PPACK PPACKR PUPACK PUPACKR PWCONV WPCONV.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every expectation is computed by <see cref="ND500Decimal"/> from the manual's rules, never
    /// by running an emulator. The descriptor is SGN bits 26-24, SC bits 23-16 (two's
    /// complement), FW bits 15-0; FW counts nibbles (packed) or bytes (ASCII) including the sign;
    /// a value is its digits times 10**(-SC).
    /// </para>
    /// <para>
    /// Only behaviour the manual states is pinned. An invalid operation (IVO) or a zero field
    /// width (DR) is checked as a trap condition only: the manual does not say what is stored or
    /// how Z and S end after it. Positive separate-sign output (two plus codes are legal) and
    /// the sign of an unsigned destination holding a negative value are not generated.
    /// </para>
    /// <para>
    /// The descriptors sit at 0x2000, 0x2008, 0x2010 and the fields at 0x2100, 0x2140, 0x2180.
    /// A destination field starts as 0xEE bytes so a missed write shows.
    /// </para>
    /// </remarks>
    public class ComprehensiveBcdGenerator : VariantDrivenGenerator
    {
        private readonly string _instructionClass;

        /// <summary>
        /// The decimal mnemonics are spread over four instruction classes in instructions.json
        /// (ARITHMETIC: padd psub pmpy ppack pupack and their rounded forms; COMPARE: pcomp;
        /// SHIFT: pshift pshiftr; FLOAT_MATH: pwconv wpconv), and the orchestrator hands a
        /// generator only its own class, so one instance is registered per class.
        /// </summary>
        public ComprehensiveBcdGenerator(string instructionClass)
        {
            _instructionClass = instructionClass;
        }

        public override string InstructionClass => _instructionClass;

        private const uint DescBase = 0x2000;
        private const uint DataBase = 0x2100;
        private const uint DataStride = 0x40;
        private const int AbsoluteOperandBytes = 5;

        private const int Plus = 0xC, Minus = 0xD, Unsigned = 0xF;

        /// <summary>One decimal operand: its descriptor fields and the bytes of its field.</summary>
        private sealed class Operand
        {
            public int Sgn, Sc, Fw;
            public byte[] Bytes = Array.Empty<byte>();
            public bool Ascii;
            public int FieldBytes => Ascii ? Fw : (Fw + 1) / 2;
        }

        private static Operand P(string digits, int sign, int fw, int sc = 0, int sgn = 0) =>
            new Operand { Sgn = sgn, Sc = sc, Fw = fw, Bytes = ND500Decimal.Packed(digits, sign, fw) };

        private static Operand PRaw(byte[] bytes, int fw, int sc = 0) =>
            new Operand { Sc = sc, Fw = fw, Bytes = bytes };

        /// <summary>A packed destination: unsigned sets bit 26 (SGN = 4).</summary>
        private static Operand PDest(int fw, int sc = 0, bool unsignedDest = false) =>
            new Operand { Sgn = unsignedDest ? ND500Decimal.SgnUnsigned : 0, Sc = sc, Fw = fw };

        private static Operand A(string text, int sgn, int sc = 0)
        {
            var b = new byte[text.Length];
            for (int i = 0; i < text.Length; i++) b[i] = (byte)text[i];
            return new Operand { Ascii = true, Sgn = sgn, Sc = sc, Fw = text.Length, Bytes = b };
        }

        private static Operand ADest(int fw, int sgn, int sc = 0) =>
            new Operand { Ascii = true, Sgn = sgn, Sc = sc, Fw = fw };

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            string m = variant.Mnemonic.ToLowerInvariant();
            switch (m)
            {
                case "padd": return Arith(variant, m, "+", false);
                case "paddr": return Arith(variant, m, "+", true);
                case "psub": return Arith(variant, m, "-", false);
                case "psubr": return Arith(variant, m, "-", true);
                case "pmpy": return Arith(variant, m, "*", false);
                case "pmpyr": return Arith(variant, m, "*", true);
                case "pcomp": return Compare(variant);
                case "pshift": return Shift(variant, m, false);
                case "pshiftr": return Shift(variant, m, true);
                case "ppack": return Pack(variant, m, false);
                case "ppackr": return Pack(variant, m, true);
                case "pupack": return Unpack(variant, m, false);
                case "pupackr": return Unpack(variant, m, true);
                case "pwconv": return ToWord(variant);
                case "wpconv": return FromWord(variant);
                default: return new List<ComprehensiveTestScenario>();
            }
        }

        // ---------------------------------------------------------------- PADD PSUB PMPY

        private List<ComprehensiveTestScenario> Arith(InstructionSpec v, string m, string op, bool round)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, Operand a, Operand b, Operand c) => list.Add(ArithCase(v, m, op, round, name, a, b, c));

            Add("Simple", P("123", Plus, 4), P("456", Plus, 4), PDest(6));
            Add("MixedSigns", P("100", Plus, 4), P("250", Minus, 4), PDest(6));
            Add("BothNegative", P("75", Minus, 3), P("25", Minus, 3), PDest(6));
            Add("ZeroResult", P("5", Plus, 2), P("5", op == "-" ? Plus : Minus, 2), PDest(4));
            Add("ZeroOperand", P("0", Plus, 2), P("42", Minus, 3), PDest(4));
            Add("NegativeZeroOperand", P("0", Minus, 2), P("7", Plus, 2), PDest(4));
            Add("SignCodesA_E_0_F", P("12", 0xA, 3), P("3", 0xE, 2), PDest(4));
            Add("SignCode0IsPlus", P("12", 0x0, 3), P("3", Unsigned, 2), PDest(4));
            Add("SignCodeB", P("12", 0xB, 3), P("3", Plus, 2), PDest(4));
            Add("OddDestWidth", P("9", Plus, 2), P("8", Plus, 2), PDest(5));
            Add("EvenDestWidth", P("9", Plus, 2), P("8", Plus, 2), PDest(4));
            Add("ScaleMixed", P("125", Plus, 4, 2), P("10", Plus, 3, 0), PDest(8, 2));
            Add("ScaleDownTruncOrRound", P("126", Plus, 4, 2), P("123", Plus, 4, 2), PDest(6, 1));
            Add("ScaleDownRoundBoundary4", P("14", Plus, 3, 2), P("0", Plus, 2, 2), PDest(4, 1));
            Add("ScaleDownRoundBoundary5", P("15", Plus, 3, 2), P("0", Plus, 2, 2), PDest(4, 1));
            Add("ScaleNegativeDest", P("12345", Plus, 6), P("5", Plus, 2), PDest(6, -2));
            Add("ScaleUpDest", P("12", Plus, 3), P("3", Plus, 2), PDest(8, 3));
            Add("Overflow", P("999", Plus, 4), P("1", Plus, 2), PDest(4));
            Add("OverflowNegativeZero", P("999", Minus, 4), P("1", op == "-" ? Plus : Minus, 2), PDest(4));
            Add("OverflowKeepsLowDigits", P("987", Plus, 4), P("456", Plus, 4), PDest(3));
            Add("UnsignedDest", P("12", Plus, 3), P("3", Plus, 2), PDest(4, 0, unsignedDest: true));
            Add("Wide30Digits", P(new string('4', 30), Plus, 31), P(new string('5', 30), Plus, 31), PDest(31));
            Add("Wide30DigitsOverflow", P(new string('9', 30), Plus, 31), P("1", Plus, 2), PDest(31));
            Add("SameOperandTwice", P("21", Minus, 3), P("21", Minus, 3), PDest(4));
            if (op == "*")
            {
                Add("FractionProduct", P("15", Plus, 3, 1), P("15", Plus, 3, 1), PDest(4, 1));
                Add("LongProduct", P("123456789012345", Plus, 16), P("987654321098765", Minus, 16), PDest(31));
            }

            // Invalid operation: a digit nibble above 9, or a sign nibble 1-9.
            list.Add(TrapCase(v, m, "InvalidDigit", new[] { PRaw(new byte[] { 0x1A, 0x3C }, 4), P("5", Plus, 2), PDest(4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            list.Add(TrapCase(v, m, "InvalidSign", new[] { P("12", Plus, 3), PRaw(new byte[] { 0x35 }, 2), PDest(4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            if (op == "*")
            {
                // "For PMPY/PMPYR, an operand with invalid digit * ZRO gives the result 0, not IVO."
                list.Add(ArithCase(v, m, op, round, "InvalidTimesZero",
                    PRaw(new byte[] { 0x1A, 0x3C }, 4), P("0", Plus, 2), PDest(4), invalidTimesZero: true));
            }
            else
            {
                // The scaling-difference restriction: here ((31+1)/2*2 - (-32)) - ((1+1)/2*2 - 31) = 93.
                list.Add(TrapCase(v, m, "ScaleDifferenceTooLarge", new[] { P("1", Plus, 31, -32), P("", Plus, 1, 31), PDest(4) },
                    ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            }
            // "A field width of zero will cause a descriptor-range trap condition."
            list.Add(TrapCase(v, m, "FieldWidthZero", new[] { new Operand { Fw = 0 }, P("5", Plus, 2), PDest(4) },
                0, TrapType.DescriptorRange, 1UL << 25));
            return list;
        }

        private ComprehensiveTestScenario ArithCase(InstructionSpec v, string m, string op, bool round, string name,
            Operand a, Operand b, Operand c, bool invalidTimesZero = false)
        {
            (BigInteger, int) va = invalidTimesZero ? (BigInteger.Zero, a.Sc) : ValueOf(a);
            (BigInteger, int) vb = ValueOf(b);
            (BigInteger, int) r = op == "*" ? ND500Decimal.Mul(va, vb)
                                : ND500Decimal.Add(va, vb, op == "-");
            bool unsignedDest = (c.Sgn & 4) != 0;
            ND500Decimal.Stored s = ND500Decimal.Fit(r, c.Sc, round, c.Fw - 1);
            c.Bytes = ND500Decimal.PackedResult(s, c.Fw, unsignedDest);
            return Build(v, m, name, new[] { a, b, c }, 2, ND500Decimal.Status(s, unsignedDest), null);
        }

        private static (BigInteger, int) ValueOf(Operand o)
        {
            // Decode the field bytes the way the manual defines them.
            int total = o.FieldBytes * 2;
            int first = total - o.Fw;
            int sign = o.Bytes[o.Bytes.Length - 1] & 0xF;
            string digits = "";
            for (int i = first; i < total - 1; i++)
            {
                int nib = (i & 1) == 0 ? o.Bytes[i / 2] >> 4 : o.Bytes[i / 2] & 0xF;
                digits += (char)('0' + nib);
            }
            return ND500Decimal.PackedValue(digits, sign, o.Sc);
        }

        // ---------------------------------------------------------------- PCOMP

        private List<ComprehensiveTestScenario> Compare(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, Operand a, Operand b)
            {
                int c = ND500Decimal.Add(ValueOf(a), ValueOf(b), true).Item1.Sign;
                uint st = c == 0 ? ND500Decimal.StZ : c < 0 ? ND500Decimal.StS : 0;
                list.Add(Build(v, "pcomp", name, new[] { a, b }, -1, st, null));
            }
            Add("Equal", P("123", Plus, 4), P("123", Plus, 4));
            Add("Greater", P("124", Plus, 4), P("123", Plus, 4));
            Add("Less", P("123", Plus, 4), P("124", Plus, 4));
            Add("NegativeLessPositive", P("500", Minus, 4), P("1", Plus, 2));
            Add("PositiveGreaterNegative", P("1", Plus, 2), P("500", Minus, 4));
            Add("BothNegative", P("5", Minus, 2), P("7", Minus, 2));
            Add("PlusZeroEqualsMinusZero", P("0", Plus, 2), P("0", Minus, 2));
            Add("UnsignedIsPositive", P("7", Unsigned, 2), P("7", Plus, 2));
            Add("SignCodesAreEqual", P("7", 0xA, 2), P("7", 0xE, 2));
            Add("DifferentScalesEqual", P("150", Plus, 4, 2), P("15", Plus, 3, 1));
            Add("DifferentScalesLess", P("149", Plus, 4, 2), P("15", Plus, 3, 1));
            Add("DifferentWidths", P("42", Plus, 3), P("42", Plus, 8));
            Add("Wide30Digits", P(new string('9', 30), Plus, 31), P(new string('9', 29) + "8", Plus, 31));
            list.Add(TrapCase(v, "pcomp", "InvalidDigit", new[] { PRaw(new byte[] { 0x1A, 0x3C }, 4), P("5", Plus, 2) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            list.Add(TrapCase(v, "pcomp", "ScaleDifferenceTooLarge", new[] { P("1", Plus, 31, -32), P("", Plus, 1, 31) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            list.Add(TrapCase(v, "pcomp", "FieldWidthZero", new[] { P("5", Plus, 2), new Operand { Fw = 0 } },
                0, TrapType.DescriptorRange, 1UL << 25));
            return list;
        }

        // ---------------------------------------------------------------- PSHIFT

        private List<ComprehensiveTestScenario> Shift(InstructionSpec v, string m, bool round)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, Operand src, Operand dest)
            {
                bool unsignedDest = (dest.Sgn & 4) != 0;
                ND500Decimal.Stored s = ND500Decimal.Fit(ValueOf(src), dest.Sc, round, dest.Fw - 1);
                dest.Bytes = ND500Decimal.PackedResult(s, dest.Fw, unsignedDest);
                list.Add(Build(v, m, name, new[] { src, dest }, 1, ND500Decimal.Status(s, unsignedDest), null));
            }
            Add("SameScaleMove", P("1234", Plus, 5), PDest(5));
            Add("SameScaleWider", P("1234", Minus, 5), PDest(8));
            Add("ScaleUp", P("12", Plus, 3), PDest(8, 3));
            Add("ScaleDownTruncOrRound", P("1249", Plus, 5, 2), PDest(4, 1));
            Add("ScaleDownRoundBoundary", P("1250", Minus, 5, 2), PDest(4, 0));
            Add("NegativeScale", P("98765", Plus, 6), PDest(6, -3));
            Add("UnsignedDest", P("321", Plus, 4), PDest(4, 0, unsignedDest: true));
            Add("Overflow", P("12345", Plus, 6), PDest(4));
            Add("OverflowNegativeZero", P("1000", Minus, 5), PDest(4));
            Add("ZeroFromNegativeZero", P("0", Minus, 2), PDest(4));
            Add("OddToEven", P("1", Plus, 2), PDest(3));
            list.Add(TrapCase(v, m, "InvalidSign", new[] { PRaw(new byte[] { 0x12, 0x39 }, 4), PDest(4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            return list;
        }

        // ---------------------------------------------------------------- PPACK

        private List<ComprehensiveTestScenario> Pack(InstructionSpec v, string m, bool round)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, Operand src, BigInteger value, Operand dest)
            {
                bool unsignedDest = (dest.Sgn & 4) != 0;
                ND500Decimal.Stored s = ND500Decimal.Fit((value, src.Sc), dest.Sc, round, dest.Fw - 1);
                dest.Bytes = ND500Decimal.PackedResult(s, dest.Fw, unsignedDest);
                list.Add(Build(v, m, name, new[] { src, dest }, 1, ND500Decimal.Status(s, unsignedDest), null));
            }
            const int ET = ND500Decimal.SgnEmbeddedTrailing, ST = ND500Decimal.SgnSeparateTrailing,
                      EL = ND500Decimal.SgnEmbeddedLeading, SL = ND500Decimal.SgnSeparateLeading,
                      UN = ND500Decimal.SgnUnsigned;
            Add("EmbeddedTrailingPlainDigit", A("123", ET), 123, PDest(6));
            Add("EmbeddedTrailingPlus", A("12C", ET), 123, PDest(6));          // 'C' = 043H = +3
            Add("EmbeddedTrailingPlusZero", A("12{", ET), 120, PDest(6));      // '{' = 07BH = +0
            Add("EmbeddedTrailingMinus", A("12L", ET), -123, PDest(6));        // 'L' = 04CH = -3
            Add("EmbeddedTrailingMinusZero", A("12}", ET), -120, PDest(6));    // '}' = 07DH = -0
            Add("EmbeddedLeadingMinus", A("R00", EL), -900, PDest(6));         // 'R' = 052H = -9
            Add("SeparateTrailingPlus", A("45+", ST), 45, PDest(6));
            Add("SeparateTrailingSpaceIsPlus", A("45 ", ST), 45, PDest(6));    // 040B (020H) is +
            Add("SeparateTrailingMinus", A("45-", ST), -45, PDest(6));
            Add("SeparateLeadingMinus", A("-678", SL), -678, PDest(6));
            Add("Unsigned", A("0042", UN), 42, PDest(6));
            Add("ScaleUp", A("12", UN, 0), 12, PDest(8, 2));
            Add("ScaleDownTruncOrRound", A("1257", UN, 2), 1257, PDest(6, 1));
            Add("UnsignedDest", A("45+", ST), 45, PDest(4, 0, unsignedDest: true));
            Add("Overflow", A("12345", UN), 12345, PDest(4));
            list.Add(TrapCase(v, m, "InvalidDigit", new[] { A("1X3", UN), PDest(4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            list.Add(TrapCase(v, m, "InvalidSeparateSign", new[] { A("12*", ST), PDest(4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            list.Add(TrapCase(v, m, "SignInUnsignedSource", new[] { A("12L", UN), PDest(4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            return list;
        }

        // ---------------------------------------------------------------- PUPACK

        private List<ComprehensiveTestScenario> Unpack(InstructionSpec v, string m, bool round)
        {
            var list = new List<ComprehensiveTestScenario>();
            void Add(string name, Operand src, Operand dest)
            {
                bool separate = dest.Sgn == ND500Decimal.SgnSeparateTrailing || dest.Sgn == ND500Decimal.SgnSeparateLeading;
                int cap = separate ? dest.Fw - 1 : dest.Fw;
                ND500Decimal.Stored s = ND500Decimal.Fit(ValueOf(src), dest.Sc, round, cap);
                string digits = s.Digits.ToString().PadLeft(cap, '0');
                var b = new byte[dest.Fw];
                int lo = dest.Sgn == ND500Decimal.SgnSeparateLeading ? 1 : 0;
                for (int i = 0; i < cap; i++) b[lo + i] = (byte)digits[i];
                switch (dest.Sgn)
                {
                    case ND500Decimal.SgnEmbeddedTrailing: b[dest.Fw - 1] = ND500Decimal.Overpunch(digits[cap - 1] - '0', s.Negative); break;
                    case ND500Decimal.SgnEmbeddedLeading: b[0] = ND500Decimal.Overpunch(digits[0] - '0', s.Negative); break;
                    case ND500Decimal.SgnSeparateTrailing: b[dest.Fw - 1] = 0x2D; break;   // negative only, see remarks
                    case ND500Decimal.SgnSeparateLeading: b[0] = 0x2D; break;
                }
                dest.Bytes = b;
                bool signless = dest.Sgn == ND500Decimal.SgnUnsigned;
                list.Add(Build(v, m, name, new[] { src, dest }, 1, ND500Decimal.Status(s, signless), null));
            }
            const int ET = ND500Decimal.SgnEmbeddedTrailing, ST = ND500Decimal.SgnSeparateTrailing,
                      EL = ND500Decimal.SgnEmbeddedLeading, SL = ND500Decimal.SgnSeparateLeading,
                      UN = ND500Decimal.SgnUnsigned;
            Add("EmbeddedTrailingPlus", P("123", Plus, 4), ADest(4, ET));
            Add("EmbeddedTrailingPlusZero", P("120", Plus, 4), ADest(3, ET));
            Add("EmbeddedTrailingMinus", P("123", Minus, 4), ADest(5, ET));
            Add("EmbeddedTrailingMinusZeroDigit", P("120", Minus, 4), ADest(3, ET));
            Add("EmbeddedLeadingMinus", P("900", Minus, 4), ADest(3, EL));
            Add("EmbeddedLeadingPlus", P("456", Plus, 4), ADest(4, EL));
            Add("SeparateTrailingMinus", P("45", Minus, 3), ADest(4, ST));
            Add("SeparateLeadingMinus", P("678", Minus, 4), ADest(5, SL));
            Add("Unsigned", P("42", Plus, 3), ADest(4, UN));
            Add("ZeroIsPlus", P("0", Minus, 2), ADest(3, ET));
            Add("ScaleUp", P("12", Plus, 3), ADest(5, UN, 2));
            Add("ScaleDownTruncOrRound", P("1257", Plus, 5, 2), ADest(4, UN, 1));
            Add("Overflow", P("12345", Plus, 6), ADest(3, UN));
            list.Add(TrapCase(v, m, "InvalidDigit", new[] { PRaw(new byte[] { 0x1A, 0x3C }, 4), ADest(4, UN) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11));
            return list;
        }

        // ---------------------------------------------------------------- PWCONV WPCONV

        private List<ComprehensiveTestScenario> ToWord(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            int n = RegisterOf(v);
            void Add(string name, Operand src)
            {
                // "The fractional part of <source> is lost; no rounding is performed ... On
                // integer overflow the result is the least significant 32 bits."
                (BigInteger mant, int sc) = ValueOf(src);
                BigInteger whole = sc >= 0 ? BigInteger.Divide(mant, BigInteger.Pow(10, sc))
                                           : mant * BigInteger.Pow(10, -sc);
                // The recorded cases are those of the ND-500, which tests the positive sum before it turns the sign (007253B, 007255B):
                // -2147483648 is the right word with O and K. On the ND-5000 that number fits; see TestND500_PartialRegistersAndGeneration.
                bool overflow = BigInteger.Abs(whole) > int.MaxValue;
                uint value = (uint)(ulong)(whole & uint.MaxValue);
                uint st = 0;
                if (value == 0) st |= ND500Decimal.StZ;
                if ((value & 0x80000000u) != 0) st |= ND500Decimal.StS;
                if (overflow) st |= ND500Decimal.StO | ND500Decimal.StK;
                var regs = new Dictionary<string, uint> { [$"i{n}"] = value };
                list.Add(Build(v, "pwconv", $"{name}_Reg{n}", new[] { src }, -1, st, regs, register: n));
            }
            Add("Zero", P("0", Plus, 2));
            Add("One", P("1", Plus, 2));
            Add("Negative", P("12345678", Minus, 9));
            Add("FractionDropped", P("12345", Plus, 6, 2));
            Add("NegativeFractionDropped", P("12399", Minus, 6, 2));
            Add("NegativeScaleAppendsZeros", P("123", Plus, 4, -2));
            Add("MaxInt32", P("2147483647", Plus, 11));
            Add("MinInt32", P("2147483648", Minus, 11));
            Add("OverflowPositive", P("2147483648", Plus, 11));
            Add("OverflowWide", P("12345678901", Minus, 12));
            Add("UnsignedSign", P("99", Unsigned, 3));
            Add("MinusZero", P("0", Minus, 2));
            list.Add(TrapCase(v, "pwconv", $"InvalidDigit_Reg{n}", new[] { PRaw(new byte[] { 0x1A, 0x3C }, 4) },
                ND500Decimal.StIvo, TrapType.InvalidOperation, 1UL << 11, register: n));
            return list;
        }

        private List<ComprehensiveTestScenario> FromWord(InstructionSpec v)
        {
            var list = new List<ComprehensiveTestScenario>();
            int n = RegisterOf(v);
            void Add(string name, int value, Operand dest)
            {
                // "If the scaling factor of <dest> is negative, the least significant digits are
                // lost" - truncated, no rounding.
                bool unsignedDest = (dest.Sgn & 4) != 0;
                ND500Decimal.Stored s = ND500Decimal.Fit((value, 0), dest.Sc, false, dest.Fw - 1);
                dest.Bytes = ND500Decimal.PackedResult(s, dest.Fw, unsignedDest);
                var init = new Dictionary<string, uint> { [$"i{n}"] = (uint)value };
                list.Add(Build(v, "wpconv", $"{name}_Reg{n}", new[] { dest }, 0, ND500Decimal.Status(s, unsignedDest),
                    null, register: n, initialRegs: init));
            }
            Add("Zero", 0, PDest(4));
            Add("Positive", 123, PDest(4));
            Add("Negative", -123, PDest(5));
            Add("ScalePositive", 123, PDest(8, 2));
            Add("ScaleNegativeTruncates", 12399, PDest(6, -2));
            Add("MaxInt32", int.MaxValue, PDest(11));
            Add("MinInt32", int.MinValue, PDest(11));
            Add("Overflow", 12345, PDest(4));
            Add("OverflowNegativeZero", -1000, PDest(4));
            Add("UnsignedDest", 77, PDest(4, 0, unsignedDest: true));
            Add("OddWidth", 5, PDest(3));
            return list;
        }

        private static int RegisterOf(InstructionSpec v)
        {
            // Wn PWCONV 0FEBCH+(n-1), Wn WPCONV 0FEB8H+(n-1) (manual 17.9, 17.10; octal 177274B/177270B).
            int op = Convert.ToInt32(v.Opcode.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? v.Opcode.Substring(2) : v.Opcode, 16);
            int baseOp = v.Mnemonic.ToLowerInvariant() == "pwconv" ? 0xFEBC : 0xFEB8;
            return op - baseOp + 1;
        }

        // ---------------------------------------------------------------- scenario assembly

        private ComprehensiveTestScenario TrapCase(InstructionSpec v, string m, string name, Operand[] ops,
            uint unusedStatus, TrapType trap, ulong bits, int register = 0)
        {
            foreach (Operand o in ops)
                if (o.Bytes.Length == 0 && o.Fw > 0) o.Bytes = new byte[o.FieldBytes];
            ComprehensiveTestScenario s = Build(v, m, name, ops, -1, 0, null, register: register, trap: trap);
            s.ExpectedTrapBits = bits;
            s.ExpectedRegisters.Remove("st");
            return s;
        }

        private ComprehensiveTestScenario Build(InstructionSpec v, string m, string name, Operand[] ops, int dest,
            uint st, Dictionary<string, uint>? regs, int register = 0, TrapType trap = TrapType.None,
            Dictionary<string, uint>? initialRegs = null)
        {
            var operands = new List<string>();
            for (int i = 0; i < ops.Length; i++) operands.Add($"0x{DescBase + 8 * (uint)i:X}");
            string prefix = register > 0 ? $"W{register} " : "";
            string assembly = $"{prefix}{m.ToUpperInvariant()} {string.Join(", ", operands)}";

            var s = new ComprehensiveTestScenario
            {
                Name = $"{char.ToUpperInvariant(m[0])}{m.Substring(1)}_{name}",
                Category = m,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = m,
                InstructionClass = "FLOAT_MATH",
                VariantNumber = v.VariantNumber,
                Opcode = v.Opcode,
                ExpectedFlags = st,
                ExpectedTrap = trap,
                ValidateNoTrap = trap == TrapType.None,
            };
            s.InitialRegisters["pc"] = DefaultPC;
            s.InitialRegisters["st"] = 0;
            if (initialRegs != null)
                foreach (var kv in initialRegs) s.InitialRegisters[kv.Key] = kv.Value;

            for (int i = 0; i < ops.Length; i++)
            {
                Operand o = ops[i];
                uint descAddr = DescBase + 8 * (uint)i;
                uint dataAddr = DataBase + DataStride * (uint)i;
                uint w0 = ND500Decimal.DescriptorWord(o.Sgn, o.Sc, o.Fw);
                WriteWord(s.InitialMemory, descAddr, w0);
                WriteWord(s.InitialMemory, descAddr + 4, dataAddr);
                for (int k = 0; k < o.FieldBytes; k++)
                {
                    s.InitialMemory[dataAddr + (uint)k] = i == dest ? 0xEEu : (k < o.Bytes.Length ? o.Bytes[k] : 0u);
                    if (i == dest) s.ExpectedMemory[dataAddr + (uint)k] = o.Bytes[k];
                }
            }

            s.ExpectedRegisters["pc"] = DefaultPC + 2 + (uint)(AbsoluteOperandBytes * ops.Length);
            if (trap == TrapType.None) s.ExpectedRegisters["st"] = st;
            if (regs != null)
                foreach (var kv in regs) s.ExpectedRegisters[kv.Key] = kv.Value;

            s.Tags.Add("bcd");
            s.Tags.Add(m);
            s.GenerateId();
            return s;
        }

        private static void WriteWord(Dictionary<uint, uint> mem, uint addr, uint w)
        {
            mem[addr] = (w >> 24) & 0xFF;
            mem[addr + 1] = (w >> 16) & 0xFF;
            mem[addr + 2] = (w >> 8) & 0xFF;
            mem[addr + 3] = w & 0xFF;
        }
    }
}
