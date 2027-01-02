//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    // Float instructions that take more than one step, results that need more bits than a double has, and conversions between all types.
    public static partial class InputClassCaseGenerator
    {
        /// <summary>
        /// Numbers without a pattern that are the same in every run.
        /// </summary>
        private sealed class Numbers
        {
            private ulong _state;

            public Numbers(ulong seed)
            {
                _state = seed;
            }

            public ulong Next()
            {
                _state = unchecked(_state * 6364136223846793005ul + 1442695040888963407ul);
                return _state >> 8;
            }

            public int Next(int from, int to)
            {
                return from + (int)(Next() % (ulong)(to - from + 1));
            }

            /// <summary>
            /// A float number with all bits of the mantissa in use and a value of 2 to the power <paramref name="power"/> or a little more.
            /// </summary>
            public ulong Float(bool dbl, int power)
            {
                int mantissa = FloatConstCaseGenerator.MantBits(dbl);
                ulong bits = (Next() << 28 ^ Next()) & ((1ul << mantissa) - 1) | 1;
                return ((Next() >> 7) & 1) << (mantissa + 9) | (ulong)(power + 257) << mantissa | bits;
            }
        }

        /// <summary>
        /// One rounding by 7.2.7, with the results of 6.5.1 for a number that is too large or too small.
        /// </summary>
        private static ulong Rounded(Fraction value, bool dbl, ref uint traps)
        {
            if (value.IsZero)
            {
                return 0;
            }
            Fraction size = value.Abs();
            if (Fraction.Compare(size, Fraction.Pow2(255)) >= 0)
            {
                traps |= FO;
                return FloatConstCaseGenerator.Largest(value.Sign < 0 ? 1ul : 0, dbl);
            }
            if (Fraction.Compare(size, Fraction.Pow2(-256)) < 0)
            {
                traps |= FU;
                return 0;
            }
            return FloatConstCaseGenerator.Encode(value, dbl);
        }

        private static ulong Rounded(Fraction value, bool dbl)
        {
            uint traps = 0;
            ulong bits = Rounded(value, dbl, ref traps);
            if (traps != 0)
            {
                throw new InvalidOperationException("the number does not fit");
            }
            return bits;
        }

        /// <summary>
        /// x * y + z with the product rounded and then the sum, as 11.19 and 11.20 give the operation: two float operations.
        /// </summary>
        private static ulong ProductAndSum(ulong x, ulong y, ulong z, bool dbl, out uint traps)
        {
            traps = 0;
            ulong product = Rounded(FloatConstCaseGenerator.Decode(x, dbl) * FloatConstCaseGenerator.Decode(y, dbl), dbl, ref traps);
            return Rounded(FloatConstCaseGenerator.Decode(product, dbl) + FloatConstCaseGenerator.Decode(z, dbl), dbl, ref traps);
        }

        private static ulong FloatOf(long numerator, long denominator, bool dbl)
        {
            return FloatConstCaseGenerator.Encode(new Fraction(numerator, denominator), dbl);
        }

        private static ulong PowerOf2(int power, bool dbl)
        {
            return FloatConstCaseGenerator.Encode(Fraction.Pow2(power), dbl);
        }

        /// <summary>
        /// F and D MULAD and PSUM: Rn * op1 + op2 (11.19) and Rn + op1 * op2 (11.20).
        /// </summary>
        /// <remarks>
        /// The kinds of input:
        ///  - Twice: the two roundings give another number than one rounding of the exact value;
        ///  - Tie: the product lies exactly between two numbers, so that the last bit decides (7.2.7);
        ///  - Cancel: the sum is the rounded product less itself, which is 0; the exact value is not;
        ///  - Small: the product is too small. The product counts as 0, FU is on and the sum is the other operand. Z comes from the sum on the ND-500
        ///    (MC 002133B, 002153B, 005222B); the ND-5000 collects the bits (ST,ACCF) and its Z is not proved, so Z is not compared;
        ///  - Large and LargeSum: the product, or the sum, is too large: the largest number with the sign, and FO (6.5.1).
        /// </remarks>
        private static void AddFloatSumCases(List<JObject> cases)
        {
            for (int d = 0; d < 2; d++)
            {
                bool dbl = d != 0;
                int mantissa = FloatConstCaseGenerator.MantBits(dbl);
                var numbers = new Numbers(dbl ? 0x5EED0002ul : 0x5EED0001ul);
                int found = 0;
                while (found < 24)
                {
                    int power = numbers.Next(-20, 20);
                    ulong x = numbers.Float(dbl, power);
                    ulong y = numbers.Float(dbl, numbers.Next(-20, 20));
                    ulong z = numbers.Float(dbl, power + numbers.Next(-24, 24));
                    ulong result = ProductAndSum(x, y, z, dbl, out uint traps);
                    ulong once = Rounded(FloatConstCaseGenerator.Decode(x, dbl) * FloatConstCaseGenerator.Decode(y, dbl) + FloatConstCaseGenerator.Decode(z, dbl), dbl);
                    if (result == once || traps != 0)
                    {
                        continue;
                    }
                    AddFloatSum(cases, $"Twice{found:D2}", x, y, z, dbl, 0);
                    found++;
                }

                // Two odd whole numbers whose product has one bit more than the mantissa holds.
                found = 0;
                while (found < 12)
                {
                    int half = (mantissa + 2) / 2;
                    long a = (long)(numbers.Next() & ((1ul << half) - 1)) | 1;
                    long b = (long)(numbers.Next() & ((1ul << half) - 1)) | 1;
                    BigInteger product = (BigInteger)a * b;
                    if (product.GetBitLength() != mantissa + 2)
                    {
                        continue;
                    }
                    ulong x = FloatOf(found % 2 == 0 ? a : -a, 1, dbl);
                    ulong y = FloatOf(b, 1, dbl);
                    ulong z = found % 3 == 0 ? 0 : FloatOf(numbers.Next(1, 1000) * 2, 1, dbl);
                    AddFloatSum(cases, $"Tie{found:D2}", x, y, z, dbl, 0);
                    found++;
                }

                for (int i = 0; i < 6; i++)
                {
                    ulong x = numbers.Float(dbl, i);
                    ulong y = numbers.Float(dbl, -2 * i);
                    ulong product = ProductAndSum(x, y, 0, dbl, out _);
                    AddFloatSum(cases, $"Cancel{i}", x, y, product ^ 1ul << (mantissa + 9), dbl, 0);
                }

                ulong minus = 1ul << (mantissa + 9);
                ulong one = FloatOf(1, 1, dbl);
                ulong many = numbers.Float(dbl, 7) & ~minus;
                AddFloatSum(cases, "Small0", PowerOf2(-200, dbl), PowerOf2(-100, dbl), one, dbl, Z);
                AddFloatSum(cases, "Small1", PowerOf2(-200, dbl) | minus, PowerOf2(-100, dbl), one | minus, dbl, Z);
                AddFloatSum(cases, "Small2", PowerOf2(-200, dbl) | minus, PowerOf2(-60, dbl), many, dbl, Z);
                AddFloatSum(cases, "Small3", PowerOf2(-250, dbl), PowerOf2(-250, dbl), many | minus, dbl, Z);
                AddFloatSum(cases, "Large0", PowerOf2(200, dbl), PowerOf2(100, dbl), one, dbl, 0);
                AddFloatSum(cases, "Large1", PowerOf2(200, dbl) | minus, PowerOf2(100, dbl), one, dbl, 0);
                AddFloatSum(cases, "Large2", PowerOf2(200, dbl), PowerOf2(100, dbl) | minus, many | minus, dbl, 0);
                AddFloatSum(cases, "LargeSum0", PowerOf2(200, dbl), PowerOf2(54, dbl), PowerOf2(254, dbl), dbl, 0);
                AddFloatSum(cases, "LargeSum1", PowerOf2(200, dbl) | minus, PowerOf2(54, dbl), PowerOf2(254, dbl) | minus, dbl, 0);
                AddFloatSum(cases, "Zero0", 0, many, many | minus, dbl, 0);
                AddFloatSum(cases, "Zero1", many, one | minus, 0, dbl, 0);
                AddFloatSum(cases, "Zero2", 0, 0, 0, dbl, 0);
            }
        }

        private static void AddFloatSum(List<JObject> cases, string kind, ulong x, ulong y, ulong z, bool dbl, uint open)
        {
            string type = dbl ? "D" : "F";
            int number = dbl ? 4 : 3;
            ulong result = ProductAndSum(x, y, z, dbl, out uint traps);
            for (int sum = 0; sum < 2; sum++)
            {
                ulong register = sum == 0 ? x : z;
                ulong first = sum == 0 ? y : x;
                ulong second = sum == 0 ? z : y;
                var row = new Row
                {
                    Name = $"FloatSum_{(sum == 0 ? "MULAD" : "PSUM")}_{type}_{kind}",
                    Assembly = $"{type}1 {(sum == 0 ? "MULAD" : "PSUM")} A2,B.8",
                    Bytes = Code((sum == 0 ? 0xFCF0 : 0xFD04) + (dbl ? 4 : 0), CodeR2, CodeB8),
                    On = FloatFlags(result, dbl) | traps,
                    Open = open,
                };
                SetOperandBits(row, 1, register, number, false);
                SetOperandBits(row, 2, first, number, false);
                row.Memory(Memory8, second, dbl ? 8 : 4);
                SetResultBits(row, 1, result, number);
                Add(cases, row);
            }
        }

        private static uint FloatFlags(ulong bits, bool dbl)
        {
            return (uint)FloatConstCaseGenerator.FlagsZS(bits, dbl);
        }

        /// <summary>
        /// F and D INCR and DECR, 10.19 and 10.20: small numbers, numbers where the result has to be rounded, and results of 0.
        /// </summary>
        private static void AddFloatStepCases(List<JObject> cases)
        {
            for (int d = 0; d < 2; d++)
            {
                bool dbl = d != 0;
                int mantissa = FloatConstCaseGenerator.MantBits(dbl);
                var numbers = new Numbers(dbl ? 0x5EED0012ul : 0x5EED0011ul);
                var values = new List<ulong>();
                long[] whole = { 0, 1, -1, 2, -2, 7, -100 };
                for (int i = 0; i < whole.Length; i++)
                {
                    values.Add(FloatOf(whole[i], 1, dbl));
                }
                values.Add(FloatOf(1, 2, dbl));
                values.Add(FloatOf(-1, 2, dbl));
                values.Add(FloatOf(3, 2, dbl));
                // From far below one to where adding one changes nothing any more.
                for (int power = -mantissa - 3; power <= mantissa + 2; power += dbl ? 4 : 2)
                {
                    values.Add(numbers.Float(dbl, power));
                }
                // Around the number where one is the last bit, and half of it.
                for (int power = mantissa - 1; power <= mantissa + 1; power++)
                {
                    ulong exponent = (ulong)(power + 257) << mantissa;
                    values.Add(exponent);
                    values.Add(exponent | 1);
                    values.Add(exponent | (1ul << mantissa) - 1);
                    values.Add(1ul << (mantissa + 9) | exponent);
                    values.Add(1ul << (mantissa + 9) | exponent | 1);
                    values.Add(1ul << (mantissa + 9) | exponent | (1ul << mantissa) - 1);
                }
                int[] codes = dbl ? new[] { 0xFC8B, 0xFC8F } : new[] { 0x50, 0xFC8E };
                int number = dbl ? 4 : 3;
                for (int down = 0; down < 2; down++)
                {
                    for (int v = 0; v < values.Count; v++)
                    {
                        ulong before = values[v];
                        ulong after = Rounded(FloatConstCaseGenerator.Decode(before, dbl) + (down == 0 ? 1 : -1), dbl);
                        bool memory = v % 2 != 0;
                        string type = dbl ? "D" : "F";
                        var row = new Row
                        {
                            Name = $"FloatStep_{(down == 0 ? "INCR" : "DECR")}_{type}_{before.ToString(dbl ? "X16" : "X8", CultureInfo.InvariantCulture)}",
                            Assembly = $"{type} {(down == 0 ? "INCR" : "DECR")} {(memory ? "B.8" : "A1")}",
                            Bytes = Code(codes[down], memory ? CodeB8 : CodeR1),
                            On = FloatFlags(after, dbl),
                        };
                        if (memory)
                        {
                            row.Memory(Memory8, before, dbl ? 8 : 4);
                            Surround(row, Memory8, dbl ? 8 : 4);
                            row.MemoryChanged(Memory8, after, dbl ? 8 : 4);
                        }
                        else
                        {
                            SetOperandBits(row, 1, before, number, false);
                            SetResultBits(row, 1, after, number);
                        }
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// F and D NEG and ABS, 10.12 and 10.15. One instruction serves both: it changes the sign of the upper half.
        /// </summary>
        /// <remarks>
        /// NEG of 0 is not tried: the ND-500 sets C there (MC 001144B), and for the ND-5000 it is not proved.
        /// </remarks>
        private static void AddFloatSignCases(List<JObject> cases)
        {
            for (int register = 0; register < 4; register++)
            {
                for (int minus = 0; minus < 2; minus++)
                {
                    for (int large = 0; large < 3; large++)
                    {
                        for (int absolute = 0; absolute < 2; absolute++)
                        {
                            ulong size = large == 0 ? 0x4040000012345678ul : large == 1 ? 0x00400000FFFFFFFFul : 0x7FFFFFFFFFFFFFFFul;
                            ulong before = size | (minus != 0 ? 1ul << 63 : 0);
                            ulong after = absolute != 0 ? size : before ^ 1ul << 63;
                            string name = absolute != 0 ? "ABS" : "NEG";
                            var row = new Row
                            {
                                Name = $"FloatSign_{name}_D{register + 1}_{before:X16}",
                                Assembly = $"D{register + 1} {name}",
                                Bytes = Code((absolute != 0 ? 0xFF0C : 0x94) + register),
                                On = after >> 63 != 0 ? S : 0,
                            };
                            SetOperandBits(row, register + 1, before, 4, false);
                            SetResultBits(row, register + 1, after, 4);
                            Add(cases, row);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// F and D REM, 10.33: the quotient without its fraction and the remainder.
        /// </summary>
        /// <remarks>
        /// The numbers are small enough that every step is exact, so that the way the steps are rounded does not come into it. A divisor of 0 is not tried:
        /// what the remainder and Z are then is not settled between the manual and the microprogram.
        /// </remarks>
        private static void AddRemainderCases(List<JObject> cases)
        {
            int[,] values = { { 7, 3 }, { -7, 3 }, { 7, -3 }, { -7, -3 }, { 6, 3 }, { -6, 3 }, { 2, 3 }, { -2, 3 }, { 0, 3 }, { 1000, 7 }, { -1000, 7 }, { 1023, 1022 }, { 1, 1000 }, { 11, 4 }, { -13, 8 } };
            for (int type = 3; type < 5; type++)
            {
                bool dbl = type == 4;
                for (int v = 0; v < values.GetLength(0); v++)
                {
                    for (int quarter = 0; quarter < 2; quarter++)
                    {
                        // The second round has the numbers divided by 4, so that the remainder has a fraction.
                        long x = values[v, 0];
                        long y = values[v, 1];
                        long quotient = x / y;
                        long remainder = x % y;
                        int part = quarter == 0 ? 1 : 4;
                        string name = dbl ? "D" : "F";
                        ulong result = FloatOf(remainder, part, dbl);
                        var row = new Row
                        {
                            Name = $"Remainder_{name}_{NameOf(x)}_By{NameOf(y)}{(quarter == 0 ? "" : "_Quarters")}",
                            Assembly = $"{name}1 rem A2,B.8,A3",
                            Bytes = Code(dbl ? 0xFE5C : 0xFE58, CodeR2, CodeB8, CodeR3),
                            On = FloatFlags(result, dbl),
                        };
                        SetOperandBits(row, 2, FloatOf(x, part, dbl), type, false);
                        row.Memory(Memory8, FloatOf(y, part, dbl), dbl ? 8 : 4);
                        SetResultBits(row, 1, result, type);
                        SetResultBits(row, 3, FloatOf(quotient, 1, dbl), type);
                        Add(cases, row);
                    }
                }
            }
        }

        /// <summary>
        /// F and D POLY, 12.3, of degree 0 to 4.
        /// </summary>
        /// <remarks>
        /// Only numbers for which one rounding of the exact value and a rounding after each step give the same: the processors here round once, the microprograms
        /// round every step (MC5000 027322B to 027336B).
        /// </remarks>
        private static void AddPolynomialCases(List<JObject> cases)
        {
            long[][] coefficients = { new long[] { 7 }, new long[] { -7 }, new long[] { 0 }, new long[] { 3, -5 }, new long[] { 2, 6 }, new long[] { 1, -2, 1 }, new long[] { -1, 0, 4, 9 }, new long[] { 5, -4, 3, -2, 1 } };
            int[] arguments = { 0, 2, -3 };
            for (int type = 3; type < 5; type++)
            {
                bool dbl = type == 4;
                int bytes = BytesOf(type);
                for (int c = 0; c < coefficients.Length; c++)
                {
                    for (int a = 0; a < arguments.Length; a++)
                    {
                        long value = 0;
                        var operands = new List<int> { CodeR2, coefficients[c].Length - 1 };
                        string name = dbl ? "D" : "F";
                        string text = "";
                        var row = new Row();
                        for (int i = 0; i < coefficients[c].Length; i++)
                        {
                            value = value * arguments[a] + coefficients[c][i];
                            operands.Add(0x42 + i * bytes / 4);     // B.8 and on
                            text += $",B.{8 + i * bytes}";
                            row.Memory(Memory8 + i * bytes, FloatOf(coefficients[c][i], 1, dbl), bytes);
                        }
                        row.Name = $"Polynomial_{name}_Degree{coefficients[c].Length - 1}_{c}_Of{NameOf(arguments[a])}";
                        row.Assembly = $"{name}1 poly A2,${coefficients[c].Length - 1}{text}";
                        row.Bytes = Code(dbl ? 0xFCE4 : 0xFCE0, operands.ToArray());
                        row.On = (value == 0 ? Z : 0) | (value < 0 ? S : 0);
                        SetOperandBits(row, 2, FloatOf(arguments[a], 1, dbl), type, false);
                        SetResultBits(row, 1, FloatOf(value, 1, dbl), type);
                        Add(cases, row);
                    }
                }
            }
        }

        // ------------------------------------------------------------ conversions

        // In the conversions the types are numbered as the table of 15.2: 0 BI, 1 BY, 2 H, 3 W, 4 F, 5 D.
        private static readonly string[] s_allTypes = { "BI", "BY", "H", "W", "F", "D" };
        private static readonly int[] s_typeBits = { 1, 8, 16, 32, 32, 64 };

        /// <summary>
        /// The values that a type is converted from.
        /// </summary>
        private static ulong[] SourcesOf(int type)
        {
            switch (type)
            {
                case 0: return new ulong[] { 0, 1 };
                case 1: return new ulong[] { 0, 1, 0x7F, 0x80, 0xFF, 0x55 };
                case 2: return new ulong[] { 0, 1, 0x7F, 0x80, 0xFF, 0x100, 0xFF80, 0xFF7F, 0x7FFF, 0x8000, 0xFFFF, 0x1234 };
                case 3: return new ulong[] { 0, 1, 0x80, 0xFF80, 0x8000, 0x10000, 0xFFFF8000, 0xFFFF7FFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0x00800001, 0x01000001, 0x01000002, 0x01000003, 0x01000006, 0xFEFFFFFD, 0x12345678 };
            }
            bool dbl = type == 5;
            int[,] parts = { { 0, 1 }, { 1, 4 }, { 1, 2 }, { 3, 4 }, { 1, 1 }, { 3, 2 }, { 5, 2 }, { 7, 2 }, { -1, 4 }, { -1, 2 }, { -3, 4 }, { -1, 1 }, { -3, 2 }, { -5, 2 }, { 253, 2 }, { 509, 4 }, { -128, 1 }, { -257, 2 }, { 200, 1 }, { 65533, 2 }, { -32768, 1 }, { -65537, 2 }, { 40000, 1 }, { 8388607, 2 }, { 0x40000000, 1 }, { int.MinValue, 1 } };
            var values = new List<ulong>();
            for (int i = 0; i < parts.GetLength(0); i++)
            {
                values.Add(FloatOf(parts[i, 0], parts[i, 1], dbl));
            }
            if (dbl)
            {
                values.Add(FloatOf(0x7FFFFFFFL * 4 + 1, 4, true));      // the largest word and a quarter
                values.Add(FloatOf(0x7FFFFFFFL * 4 - 1, 4, true));
                values.Add(FloatOf(-0x7FFFFFFFL * 4 - 1, 4, true));
                values.Add(FloatOf(123456789L * 2 + 1, 2, true));
                values.Add(0x4040000000000001ul);                       // one and its last bit
                values.Add(0x4040000080000000ul);                       // between two floats, the lower one even
                values.Add(0x4040000180000000ul);                       // the same, the lower one odd
                values.Add(0x4040000080000001ul);
                values.Add(0xC04000017FFFFFFFul);
            }
            else
            {
                values.Add(0x40400001);
                values.Add(0xC0400001);
            }

            // Whole numbers above the largest word, some with a low part that is not 0.
            values.Add(FloatOf(0x80000000L, 1, dbl));
            values.Add(FloatOf(-0x80000100L, 1, dbl));
            values.Add(FloatOf(0xFFFFFF00L, 1, dbl));
            values.Add(FloatOf(0x100000000L, 1, dbl));
            values.Add(FloatOf(0x12345600000L >> 8, 1, dbl));
            values.Add(FloatOf(-0x12345600000L >> 8, 1, dbl));
            values.Add(FloatOf(0x12345600000L >> 2, 1, dbl));
            values.Add(FloatOf(long.MinValue, 1, dbl));
            if (dbl)
            {
                values.Add(FloatOf(0x1234567_89ABCDL, 1, true));
                values.Add(FloatOf(-0x1234567_89ABCDL, 1, true));
                values.Add(FloatOf(0x80000000L * 2 + 1, 2, true));      // the largest word, one and a half above it
            }

            // Two of them can be the same number in 32 bits: each value makes one case.
            List<ulong> once = new List<ulong>(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                if (!once.Contains(values[i]))
                {
                    once.Add(values[i]);
                }
            }
            return once.ToArray();
        }

        private static Fraction ValueOf(ulong bits, int type)
        {
            if (type >= 4)
            {
                return FloatConstCaseGenerator.Decode(bits, type == 5);
            }
            if (type == 0)
            {
                return (long)(bits & 1);
            }
            int unused = 64 - s_typeBits[type];
            return (long)(bits << unused) >> unused;
        }

        /// <summary>
        /// The whole number next to the value: towards zero, or the nearest with a tie away from zero.
        /// </summary>
        /// <remarks>
        /// The tie is that of the ND-500, whose cases these are: it adds one at the bit below the last one and cuts off (ND-500 binder with drawings,
        /// pages 121 and 137 to 141; owner decision 2027-01-01). The ND-5000 takes the even one (7.2.7); that is tested in TestND500_PartialRegistersAndGeneration.
        /// </remarks>
        private static BigInteger WholeOf(Fraction value, bool rounded)
        {
            Fraction size = value.Abs();
            BigInteger whole = size.Floor();
            if (rounded)
            {
                int compared = Fraction.Compare(size - new Fraction(whole, 1), new Fraction(1, 2));
                if (compared >= 0)
                {
                    whole += 1;
                }
            }
            return value.Sign < 0 ? -whole : whole;
        }

        /// <summary>
        /// A float of the value without the bits that do not fit.
        /// </summary>
        private static ulong CutToFloat(Fraction value)
        {
            if (value.IsZero)
            {
                return 0;
            }
            Fraction size = value.Abs();
            int power = 0;
            while (Fraction.Compare(size / Fraction.Pow2(power), Fraction.Pow2(23)) >= 0)
            {
                power++;
            }
            while (Fraction.Compare(size / Fraction.Pow2(power), Fraction.Pow2(22)) < 0)
            {
                power--;
            }
            var cut = new Fraction((size / Fraction.Pow2(power)).Floor(), 1);
            return FloatConstCaseGenerator.Encode(value.Sign < 0 ? -(cut * Fraction.Pow2(power)) : cut * Fraction.Pow2(power), false);
        }

        /// <summary>
        /// The 30 conversions of 15.2, from every type to every other.
        /// </summary>
        /// <remarks>
        /// "The result is not rounded." Integers lose their upper bits, and O tells that the number did not fit; Z and S follow the bits that are stored (6.5.1, O).
        ///
        /// Not tried:
        ///  - a float number that does not fit in a word: what is stored then is not in the manual (<see cref="AddLargeDoubleCases"/> has those of Norsk Data's test program);
        ///  - D FCONV when the lower half is all ones: the ND-500 adds one to the last bit there (MC 002756B), the manual does not.
        /// A float number that fits in a word but not in the byte or halfword loses its upper bits as a word does, and O tells it: ND-500 MC 002726B to 002735B,
        /// ND-5000 MC5000 027550B to 027552B and 027573B to 027575B.
        /// Z after a float to a bit in memory follows the whole byte on the ND-500 (MC 002725B, 005217B) and the bit in the manual, so the other bits of that byte are 0.
        /// </remarks>
        private static void AddConversionCases(List<JObject> cases)
        {
            int opcode = 0xFD44;
            string[] targets = { "BICONV", "BYCONV", "HCONV", "WCONV", "FCONV", "DCONV" };
            for (int from = 0; from < 6; from++)
            {
                for (int to = 0; to < 6; to++)
                {
                    if (from == to)
                    {
                        continue;
                    }
                    AddConversion(cases, opcode, from, to, targets[to], false);
                    opcode++;
                }
            }
        }

        /// <summary>
        /// The 8 conversions with rounding, 15.3: the nearest number. Of two that are as near, a float result is the even one (7.2.7) and a whole number the one away from zero (<see cref="WholeOf"/>).
        /// </summary>
        private static void AddRoundingConversionCases(List<JObject> cases)
        {
            AddConversion(cases, 0xFE70, 4, 1, "BYCONR", true);
            AddConversion(cases, 0xFE71, 5, 1, "BYCONR", true);
            AddConversion(cases, 0xFE72, 4, 2, "HCONR", true);
            AddConversion(cases, 0xFE73, 5, 2, "HCONR", true);
            AddConversion(cases, 0xFE74, 4, 3, "WCONR", true);
            AddConversion(cases, 0xFE75, 5, 3, "WCONR", true);
            AddConversion(cases, 0xFE83, 3, 4, "FCONR", true);
            AddConversion(cases, 0xFE84, 5, 4, "FCONR", true);
        }

        private static void AddConversion(List<JObject> cases, int opcode, int from, int to, string name, bool rounded)
        {
            ulong[] sources = SourcesOf(from);
            for (int s = 0; s < sources.Length; s++)
            {
                ulong source = sources[s];
                Fraction value = ValueOf(source, from);
                ulong result;
                uint on;
                if (to >= 4)
                {
                    if (to == 4 && from == 5 && !rounded && (source & 0xFFFFFFFF) == 0xFFFFFFFF)
                    {
                        continue;
                    }
                    result = to == 5 || rounded ? FloatConstCaseGenerator.Encode(value, to == 5) : CutToFloat(value);
                    on = FloatFlags(result, to == 5);
                }
                else if (to == 0)
                {
                    result = value.IsZero ? 0ul : 1ul;
                    on = result == 0 ? Z : 0;
                }
                else
                {
                    // D without rounding: the ND-500 adds 1 to the last bit first (MC 002744B to 002751B; N500-VERIFY, module FLOAT-CONV-F). From exponent 320 on the
                    // number is not moved any more, so its low bits are stored as they stand.
                    ulong used = from == 5 && !rounded ? source + 1 : source;
                    BigInteger whole = from == 5 && ((used >> 54) & 0x1FF) > 319
                        ? ((used & 0x003FFFFFFFFFFFFF) | 1ul << 54) * (BigInteger)256 * (used >> 63 != 0 ? -1 : 1)
                        : WholeOf(from == 5 ? ValueOf(used, from) : value, rounded);
                    BigInteger limit = BigInteger.One << (s_typeBits[to] - 1);
                    bool fits = whole >= -limit && whole < limit;
                    // A number that does not fit: the low part is stored and O is set (ND500: MC 002726B, 002732B, 002736B; MC5000 023636B to 023736B, 027542B to 027616B).
                    result = (ulong)(whole & MaskOf(s_typeBits[to]));
                    on = FlagsOf(result, s_typeBits[to]) | (fits ? 0 : O);
                }

                for (int place = 0; place < 3; place++)
                {
                    // 0: register to register. 1: register to memory. 2: memory to register.
                    bool fromMemory = place == 2;
                    bool toMemory = place == 1;
                    string sourceText = fromMemory ? "B.8" : from >= 4 ? "A2" : "I2";
                    string targetText = toMemory ? "B.24" : to >= 4 ? "A1" : "I1";
                    var row = new Row
                    {
                        Name = $"Convert_{s_allTypes[from]}_{name}_{source.ToString("X" + Math.Max(1, s_typeBits[from] / 4).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)}{(place == 0 ? "" : toMemory ? "_ToMemory" : "_FromMemory")}",
                        Assembly = $"{s_allTypes[from]} {name} {sourceText},{targetText}",
                        Bytes = Code(opcode, fromMemory ? CodeB8 : CodeR2, toMemory ? 0x46 : CodeR1),
                        On = on,
                        // A bit that is 1: S is 0 on the ND-500 (MC 002761B, and 005217B for memory). On the ND-5000 it is the bit itself in a register
                        // (MC5000 003172B) and the sign of the source for memory (003173B).
                        Open = to == 0 && result != 0 ? S : 0,
                    };

                    int sourceBytes = Math.Max(1, s_typeBits[from] / 8);
                    if (fromMemory)
                    {
                        // A bit in memory is the lowest one of its byte; the others are not looked at.
                        row.Memory(Memory8, from == 0 ? 0xA6 | source : source, sourceBytes);
                        Surround(row, Memory8, sourceBytes);
                    }
                    else if (from >= 4)
                    {
                        SetOperandBits(row, 2, source, from == 5 ? 4 : 3, false);
                    }
                    else
                    {
                        row.Before.Set("i2", from == 0 ? 0xA5C30F96 | (long)source : InRegister(source, s_typeBits[from]));
                    }

                    if (toMemory)
                    {
                        long address = Base + 24;
                        int bytes = Math.Max(1, s_typeBits[to] / 8);
                        ulong before = to != 0 ? 0x5A5A5A5A5A5A5A5Aul & MaskOf(8 * bytes) : (from >= 4 ? 0ul : 0xA6ul) | (result ^ 1);
                        row.Memory(address, before, bytes);
                        Surround(row, address, bytes);
                        row.MemoryChanged(address, to != 0 ? result : before & ~1ul | result, bytes);
                    }
                    else if (to >= 4)
                    {
                        SetResultBits(row, 1, result, to == 5 ? 4 : 3);
                    }
                    else
                    {
                        // The upper part of the register is 0 before it: what happens to other bits there is not what is tried here.
                        row.Before.Set("i1", 0x5A5A5A5A & (long)MaskOf(s_typeBits[to]));
                        row.Changed.Set("i1", (long)result);
                    }
                    Add(cases, row);
                }
            }
        }
    }
}
