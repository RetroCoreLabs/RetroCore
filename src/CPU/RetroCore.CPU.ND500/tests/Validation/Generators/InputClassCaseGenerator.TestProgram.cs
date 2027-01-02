//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2027 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using global::Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    public static partial class InputClassCaseGenerator
    {
        /// <summary>
        /// The rare cases where the ND-500 does not do what ND-05.009.4 says, but what its microprogram and Norsk Data's own test program N500-VERIFY say.
        /// </summary>
        /// <remarks>
        /// Each group names the section of the manual, the words of the microprogram and the module of the test program. The values marked with a place in DSEG are in the tables of the
        /// test program; the others are worked out from the same words.
        /// </remarks>
        private static void AddTestProgramCases(List<JObject> cases)
        {
            AddNegatedZeroCases(cases);
            AddTooLargePowerCases(cases);
            AddLargeDoubleCases(cases);
            AddExponentZeroCases(cases);
        }

        /// <summary>
        /// NEG of a floating 0: C is on. The manual has carry for a whole 0 only (10.12); MC 001143B and 001144B, and the module FLOAT-COMP.
        /// </summary>
        /// <remarks>
        /// The machine looks at the upper word alone: with 0 there the register stays as it is.
        /// </remarks>
        private static void AddNegatedZeroCases(List<JObject> cases)
        {
            ulong[] lower = { 0, 0x12345678 };
            for (int register = 0; register < 4; register++)
            {
                for (int l = 0; l < lower.Length; l++)
                {
                    var row = new Row
                    {
                        Name = $"TestProgram_NEG_D{register + 1}_{lower[l]:X16}",
                        Assembly = $"D{register + 1} NEG",
                        Bytes = Code(0x94 + register),
                        On = Z | C,
                    };
                    SetOperandBits(row, register + 1, lower[l], 4, false);
                    SetResultBits(row, register + 1, lower[l], 4);
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// IXI with a result that does not fit: the largest number and O, or the lowest number when the number is negative and the power odd.
        /// </summary>
        /// <remarks>
        /// The manual has the lowest bits of the result (6.5.1, O). MC 001703B to 001706B; module FLOAT-FUNC, which has 7F, 7FFF and 7FFFFFFF with O in its tables for the ND-500/I.
        /// </remarks>
        private static void AddTooLargePowerCases(List<JObject> cases)
        {
            int[,] powers = { { 2, 31 }, { 10, 10 }, { -10, 10 }, { -10, 11 }, { -2, 31 }, { 3, 21 } };
            for (int type = 0; type < 3; type++)
            {
                for (int p = 0; p < powers.GetLength(0); p++)
                {
                    int number = powers[p, 0];
                    int power = powers[p, 1];
                    BigInteger exact = BigInteger.Pow(number, power);
                    BigInteger limit = BigInteger.One << ((8 << type) - 1);
                    if (exact >= -limit && exact < limit)
                    {
                        continue;
                    }
                    long result = (long)(exact.Sign < 0 ? -limit : limit - 1);
                    var row = new Row
                    {
                        Name = $"TestProgram_IXI_{s_integerTypes[type]}_{NameOf(number)}_To{NameOf(power)}",
                        Assembly = $"{s_integerTypes[type]}1 IXI I2,${power}",
                        Bytes = Code(0xFCC8 + 4 * type, FloatConstCaseGenerator.Cat(new[] { CodeR2 }, Constant(power))),
                        Decided = Data | IOV,
                        On = (result < 0 ? S : 0) | O,
                    };
                    SetOperand(row, 2, number, type, true);
                    SetResult(row, 1, result, type);
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// D BYCONV, HCONV, WCONV, BYCONR, HCONR and WCONR of numbers that do not fit, and of the last number below one that does.
        /// </summary>
        /// <remarks>
        /// Modules FLOAT-CONV-F and FLOAT-CONR: 5FDCE0E9A53831E4 to H gives E500 cut and E400 rounded, to W 3831E500 and 3831E400. The cut ones add 1 to the last bit first (MC
        /// 002744B to 002751B, 002760B), and a number from 2 to the power 63 on is not moved any more. The manual (15.2, 15.3) has neither.
        /// </remarks>
        private static void AddLargeDoubleCases(List<JObject> cases)
        {
            ulong[] numbers = { 0x5FDCE0E9A53831E4, 0xDFDCE0E9A53831E4, 0x43FFFFFFFFFFFFFF, 0x43FFFFFFFFFFFFFE, 0x407FFFFFFFFFFFFF, 0x4FFFFFFFFFFFFFFF };
            string[] names = { "HCONV", "HCONR", "WCONV", "WCONR" };
            int[] codes = { 0xFD5F, 0xFE73, 0xFD60, 0xFE75 };
            uint[,] results =
            {
                { 0xE500, 0xE400, 0x3831E500, 0x3831E400 },
                { 0x1B00, 0x1C00, 0xC7CE1B00, 0xC7CE1C00 },
                { 0x8000, 0x8000, 0x00008000, 0x00008000 },
                { 0x7FFF, 0x8000, 0x00007FFF, 0x00008000 },
                { 0x0002, 0x0002, 0x00000002, 0x00000002 },
                { 0x0000, 0xFF00, 0x00000000, 0xFFFFFF00 },
            };
            bool[,] fits =
            {
                { false, false, false, false },
                { false, false, false, false },
                { false, false, true, true },
                { true, false, true, true },
                { true, true, true, true },
                { false, false, false, false },
            };
            for (int n = 0; n < numbers.Length; n++)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    var row = new Row
                    {
                        Name = $"TestProgram_D_{names[i]}_{numbers[n]:X16}",
                        Assembly = $"D {names[i]} A2,I1",
                        Bytes = Code(codes[i], CodeR2, CodeR1),
                        On = FlagsOf(results[n, i], i < 2 ? 16 : 32) | (fits[n, i] ? 0 : O),
                    };
                    SetOperandBits(row, 2, numbers[n], 4, false);
                    row.Changed.Set("i1", results[n, i]);
                    Add(cases, row);
                }
            }
        }

        /// <summary>
        /// Numbers with exponent 0 and other bits set: too small (FU without Z, a zero with the sign), not zero.
        /// </summary>
        /// <remarks>
        /// The manual has such a number as "exactly zero, with no respect to the sign nor the mantissa" (7.2.5). Module FLOAT-CONR: D FCONR of 0000000000000001 gives status 2000 on the
        /// ND-500 (table at DSEG 2DC0) and 0020 on the ND-5000 (2E08). The adder leaves only the leading 1 out, so the same goes for add, subtract, TEST and the conversions between F
        /// and D (MC 000050B to 000056B, 000424B, 002754B, 002767B). A divide by zero looks at the upper word of the dividend alone (MC 001261B, 001277B, 001312B).
        /// </remarks>
        private static void AddExponentZeroCases(List<JObject> cases)
        {
            ulong[] small = { 0x0000000000000001, 0x8000000000000001, 0x003FFFFFFFFFFFFF, 0x8020000000000000 };
            for (int n = 0; n < small.Length; n++)
            {
                for (int type = 3; type < 5; type++)
                {
                    bool dbl = type == 4;
                    ulong number = dbl ? small[n] : small[n] >> 32 | small[n] & 1;
                    string text = number.ToString(dbl ? "X16" : "X8", CultureInfo.InvariantCulture);
                    bool minus = n % 2 != 0;
                    ulong zero = minus ? (dbl ? 1ul << 63 : 1ul << 31) : 0;
                    ulong oppositeZero = minus ? 0 : (dbl ? 1ul << 63 : 1ul << 31);
                    uint status = FU | (minus ? S : 0);
                    string letter = dbl ? "D" : "F";

                    // ADD3: 0 and the number. SUB3: the number from 0, which turns the sign.
                    for (int subtract = 0; subtract < 2; subtract++)
                    {
                        string operation = subtract == 0 ? "ADD3" : "SUB3";
                        var sum = new Row
                        {
                            Name = $"TestProgram_{letter}_{operation}_0_{text}",
                            Assembly = $"{letter} {operation} A2,A3,A1",
                            Bytes = Code((subtract == 0 ? 0xFC6A : 0xFC6F) + (dbl ? 1 : 0), CodeR2, CodeR3, CodeR1),
                            On = subtract == 0 ? status : FU | (minus ? 0 : S),
                        };
                        SetOperandBits(sum, 2, 0, type, false);
                        SetOperandBits(sum, 3, number, type, false);
                        SetOperandBits(sum, 1, dbl ? 0x4040000012345678ul : 0x40400000ul, type, false);
                        SetResultBits(sum, 1, subtract == 0 ? zero : oppositeZero, type);
                        Add(cases, sum);
                    }

                    var test = new Row
                    {
                        Name = $"TestProgram_{letter}_TEST_{text}",
                        Assembly = $"{letter} TEST A2",
                        Bytes = Code(0x45 + (dbl ? 1 : 0), CodeR2),
                        On = status,
                    };
                    SetOperandBits(test, 2, number, type, false);
                    Add(cases, test);

                    // Divided by 0: the largest number with the sign, unless the upper word is 0.
                    bool upperZero = (uint)(dbl ? number >> 32 : number) == 0;
                    ulong largest = upperZero ? 0 : FloatConstCaseGenerator.Largest(minus ? 1ul : 0ul, dbl);
                    var divide = new Row
                    {
                        Name = $"TestProgram_{letter}_DIV3_{text}_0",
                        Assembly = $"{letter} DIV3 A2,A3,A1",
                        Bytes = Code(0xFC79 + (dbl ? 1 : 0), CodeR2, CodeR3, CodeR1),
                        On = DZ | (upperZero ? Z : minus ? S : 0),
                        // What C and O are after a floating divide by 0 is not in the manual.
                        Open = C | O,
                    };
                    SetOperandBits(divide, 2, number, type, false);
                    SetOperandBits(divide, 3, 0, type, false);
                    SetOperandBits(divide, 1, dbl ? 0x4040000012345678ul : 0x40400000ul, type, false);
                    SetResultBits(divide, 1, largest, type);
                    Add(cases, divide);

                    // To the other float type.
                    int targets = dbl ? 2 : 1;
                    for (int rounded = 0; rounded < targets; rounded++)
                    {
                        string conversion = dbl ? (rounded == 0 ? "FCONV" : "FCONR") : "DCONV";
                        // D FCONV adds 1 to the last bit first (MC 002756B), which makes 003FFFFFFFFFFFFF the smallest number there is.
                        bool smallest = dbl && rounded == 0 && number == 0x003FFFFFFFFFFFFF;
                        var convert = new Row
                        {
                            Name = $"TestProgram_{letter}_{conversion}_{text}",
                            Assembly = $"{letter} {conversion} A2,A1",
                            Bytes = Code(dbl ? (rounded == 0 ? 0xFD61 : 0xFE84) : 0xFD5C, CodeR2, CodeR1),
                            On = smallest ? 0 : status,
                        };
                        SetOperandBits(convert, 2, number, type, false);
                        SetOperandBits(convert, 1, 0x4040000012345678ul, 4, false);
                        SetResultBits(convert, 1, smallest ? 0x00400000ul : dbl ? zero >> 32 : zero << 32, dbl ? 3 : 4);
                        Add(cases, convert);
                    }
                }
            }
        }
    }
}
