//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The functions of ND-05.009.4, chapter 12, over their whole range: every quadrant, every interval that the microprogram divides the argument into, and the limits where the manual asks for
    /// "invalid operation" and a fixed result.
    /// </summary>
    /// <remarks>
    /// The right value comes from the mathematics library of the host. The manual gives no accuracy. The bound is worked out from the number format: 2 units of the last place in 32 bits. In 64 bits
    /// the host has 53 bits and the ND-500 55, so the bound there is 4 units of the 53rd bit, plus what one rounding of pi or ln 2 to the 64-bit format does to the argument when a multiple
    /// of it is taken away (the size of the argument divided by 2 to the 54th).
    /// The status after ASIN, ACOS and ATAN in 64 bits is in <see cref="ConversionAndFunctionManualTests"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class MathFunctionRangeTests
    {
        private const uint InvalidOperation = 1u << 11;
        private const double Largest = double.PositiveInfinity;     // stands for the largest number of the format

        private delegate double Function(double argument);

        // First byte after FF of the 32-bit form; the 64-bit form is 2C higher
        private static byte Code(string name)
        {
            return name switch
            {
                "SIN" => 0x58,
                "ASIN" => 0x5C,
                "COS" => 0x60,
                "ACOS" => 0x64,
                "TAN" => 0x68,
                "ATAN" => 0x6C,
                "ATAN2" => 0x70,
                "EXP" => 0x74,
                "ALOG" => 0x78,
                "ALOG2" => 0x7C,
                _ => 0x80,
            };
        }

        private static Function Exact(string name)
        {
            return name switch
            {
                "SIN" => Math.Sin,
                "ASIN" => Math.Asin,
                "COS" => Math.Cos,
                "ACOS" => Math.Acos,
                "TAN" => Math.Tan,
                "ATAN" => Math.Atan,
                "EXP" => Math.Exp,
                "ALOG" => Math.Log,
                "ALOG2" => Math.Log2,
                _ => Math.Log10,
            };
        }

        // How much the result moves when the argument is reduced with a rounded pi or ln 2
        private static double Reduction(string name, double argument, double exact)
        {
            double part = Math.Abs(argument) * Math.ScaleB(1, -54);
            return name switch
            {
                "SIN" or "COS" => part,
                "TAN" => part * (1 + exact * exact),
                "EXP" => part * exact,
                _ => 0,
            };
        }

        // ND-500 number: sign, 9 bits of exponent (256 is 0), 54 bits after the hidden one; the 32-bit form is the upper half
        private static ulong Encode(double value, bool wide)
        {
            if (value == 0)
            {
                return 0;
            }

            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(value);
            ulong exponent = ((bits >> 52) & 0x7FF) - 1022 + 256;
            ulong result = (bits & 0x8000000000000000) | (exponent << 54) | ((bits & 0xFFFFFFFFFFFFF) << 2);
            return wide ? result : result & 0xFFFFFFFF00000000;
        }

        private static double Decode(ulong bits)
        {
            if ((bits & 0x7FFFFFFFFFFFFFFF) == 0)
            {
                return 0;
            }

            double value = Math.ScaleB(1 + (bits & 0x3FFFFFFFFFFFFF) * Math.ScaleB(1, -54), (int)((bits >> 54) & 0x1FF) - 257);
            return (bits >> 63) != 0 ? -value : value;
        }

        private static ulong Run(string name, bool wide, ulong first, ulong second, bool ordinary, out OracleState end, out uint status)
        {
            OracleState seed = new OracleState { Zro = 1, Cry = 1, Sgn = 1, Ovfl = 1 };
            seed.A[1] = (uint)(first >> 32);
            seed.E[1] = (uint)first;
            seed.A[2] = (uint)(second >> 32);
            seed.E[2] = (uint)second;
            byte code = (byte)(Code(name) + (wide ? 0x2C : 0));
            byte[] bytes = name == "ATAN2" ? [0xFF, code, 0xD1, 0xD2] : [0xFF, code, 0xD1];
            uint found = 0;
            end = ordinary
                ? OracleRunner.RunFunctionalOnly(bytes, seed, null, null, out _)
                : OracleRunner.RunMicroOnly(bytes, seed, null, null, out _, budgetOverride: 5000, microInspect: cpu => found = cpu.Regs.S1);
            status = found;
            return ((ulong)end.A[0] << 32) | (wide ? end.E[0] : 0);
        }

        // An empty text when the result and the status are right
        private static string Judge(string name, bool wide, bool ordinary, double argument, double second, double exact)
        {
            ulong result = Run(name, wide, Encode(argument, wide), Encode(second, wide), ordinary, out OracleState end, out uint status);
            double found = Decode(result);
            double bound = Math.Abs(exact) * Math.ScaleB(1, wide ? -50 : -22) + (wide ? Reduction(name, argument, exact) : 0);
            bool arc = wide && !ordinary && (name is "ASIN" or "ACOS" or "ATAN" or "ATAN2");
            bool flags = arc || (end.Zro != 0 == (result == 0) && end.Sgn != 0 == (result >> 63 != 0));
            bool right = Math.Abs(found - exact) <= bound && flags && end.Cry == 0 && end.Ovfl == 0 && (status & InvalidOperation) == 0;
            return right ? "" : $"{name} {argument:R} {second:R}: {found:R} ({result:X16}), exact {exact:R}, bound {bound:E2}, Z {end.Zro} C {end.Cry} S {end.Sgn} O {end.Ovfl}, S1 {status:X8}\n";
        }

        /// <summary>
        /// 200 arguments and their negatives, spread over the range by even steps and by even factors.
        /// </summary>
        /// <param name="name">
        /// The function.
        /// </param>
        /// <param name="wide">
        /// True for 64 bits.
        /// </param>
        /// <param name="ordinary">
        /// True to run the ordinary processor.
        /// </param>
        [Test]
        [Combinatorial]
        public void Range([Values("SIN", "COS", "TAN", "ASIN", "ACOS", "ATAN", "EXP", "ALOG", "ALOG2", "ALOG10")] string name, [Values] bool wide, [Values] bool ordinary)
        {
            double high = name switch
            {
                "SIN" or "COS" or "TAN" => 20,
                "ASIN" or "ACOS" => 1,
                "ATAN" => 12,
                "EXP" => 176.5,
                _ => 5,
            };
            Function exact = Exact(name);
            bool positive = name.StartsWith("ALOG", StringComparison.Ordinal);
            StringBuilder wrong = new StringBuilder();
            for (int i = 1; i <= 200; i++)
            {
                double argument = i <= 100 ? high * i / 100 : high * Math.Pow(2, (100 - i) / 8.0);
                argument = Decode(Encode(argument, wide));
                wrong.Append(Judge(name, wide, ordinary, argument, 0, exact(argument)));
                if (!positive)
                {
                    wrong.Append(Judge(name, wide, ordinary, -argument, 0, exact(-argument)));
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }

        /// <summary>
        /// ATAN2 in all four quadrants and on the axes: the angle from -pi to pi.
        /// </summary>
        /// <param name="wide">
        /// True for 64 bits.
        /// </param>
        /// <param name="ordinary">
        /// True to run the ordinary processor.
        /// </param>
        [Test]
        public void Quadrants([Values] bool wide, [Values] bool ordinary)
        {
            StringBuilder wrong = new StringBuilder();
            for (int i = 0; i < 48; i++)
            {
                double y = i % 24 == 0 ? 0 : i % 24 == 12 ? 3 : 3 * Math.Sin(i * Math.PI / 24);
                double x = i == 24 ? -5 : i is 12 or 36 ? 0 : 5 * Math.Cos(i * Math.PI / 24);
                y = Decode(Encode(i == 36 ? -3 : y, wide));
                x = Decode(Encode(x, wide));
                wrong.Append(Judge("ATAN2", wide, ordinary, y, x, Math.Atan2(y, x)));
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }

        /// <summary>
        /// ATAN2 and ATAN when one side is much longer than the other, by factors of 2 from 2**-120 to 2**120.
        /// </summary>
        /// <param name="wide">
        /// True for 64 bits.
        /// </param>
        /// <param name="ordinary">
        /// True to run the ordinary processor.
        /// </param>
        [Test]
        public void ArcTangentOfFarRatios([Values] bool wide, [Values] bool ordinary)
        {
            StringBuilder wrong = new StringBuilder();
            for (int i = -120; i <= 120; i += 3)
            {
                double y = Decode(Encode(1.3 * Math.Pow(2, i), wide));
                double x = Decode(Encode(1.1, wide));
                wrong.Append(Judge("ATAN", wide, ordinary, y, 0, Math.Atan(y)));
                wrong.Append(Judge("ATAN2", wide, ordinary, y, x, Math.Atan2(y, x)));
                wrong.Append(Judge("ATAN2", wide, ordinary, -y, x, Math.Atan2(-y, x)));
                wrong.Append(Judge("ATAN2", wide, ordinary, y, -x, Math.Atan2(y, -x)));
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }

        /// <summary>
        /// The limits of the manual: the last argument that is allowed, the first that is not, and one far outside.
        /// </summary>
        /// <param name="name">
        /// The function.
        /// </param>
        /// <param name="argument">
        /// The argument, or the numerator.
        /// </param>
        /// <param name="invalid">
        /// True when "invalid operation" is set.
        /// </param>
        /// <param name="result">
        /// The result when it is a fixed one: 0, or infinity for the largest number of the format.
        /// </param>
        [TestCase("SIN", 65537.0, true, 0.0)]
        [TestCase("SIN", -65537.0, true, 0.0)]
        [TestCase("SIN", 1e70, true, 0.0)]
        [TestCase("COS", 65537.0, true, 0.0)]
        [TestCase("COS", -1e70, true, 0.0)]
        [TestCase("TAN", 65537.0, true, 0.0)]
        [TestCase("TAN", -1e70, true, 0.0)]
        [TestCase("ASIN", 1.0001, true, 0.0)]
        [TestCase("ASIN", -1e70, true, 0.0)]
        [TestCase("ACOS", -1.0001, true, 0.0)]
        [TestCase("ACOS", 1e70, true, 0.0)]
        [TestCase("ATAN2", 0.0, true, 0.0)]
        [TestCase("EXP", 176.76, true, Largest)]
        [TestCase("EXP", 1e70, true, Largest)]
        [TestCase("EXP", -176.76, false, 0.0)]
        [TestCase("EXP", -1e70, false, 0.0)]
        [TestCase("ALOG", 0.0, true, -Largest)]
        [TestCase("ALOG", -1.0, true, -Largest)]
        [TestCase("ALOG2", 0.0, true, -Largest)]
        [TestCase("ALOG2", -1e70, true, -Largest)]
        [TestCase("ALOG10", 0.0, true, -Largest)]
        [TestCase("ALOG10", -1e-70, true, -Largest)]
        public void OutsideTheLimits(string name, double argument, bool invalid, double result)
        {
            for (int form = 0; form < 4; form++)
            {
                bool wide = (form & 1) != 0;
                bool ordinary = (form & 2) != 0;
                ulong expected = result == 0 ? 0 : result > 0 ? 0x7FFFFFFFFFFFFFFF : 0xFFFFFFFFFFFFFFFF;
                if (!wide)
                {
                    expected &= 0xFFFFFFFF00000000;
                }

                ulong found = Run(name, wide, Encode(argument, wide), 0, ordinary, out OracleState end, out uint status);
                // The harness does not give the invalid operation bit of the ordinary processor
                bool noted = ordinary ? invalid : (status & InvalidOperation) != 0;
                Assert.That((found, end.Zro, end.Sgn, end.Cry, end.Ovfl, noted), Is.EqualTo((expected, result == 0 ? 1 : 0, result < 0 ? 1 : 0, 0, 0, invalid)), $"{(wide ? "D" : "F")} {(ordinary ? "ordinary" : "microcode")}");
            }
        }

        /// <summary>
        /// The largest argument the manual allows still gives a value.
        /// </summary>
        /// <param name="name">
        /// The function.
        /// </param>
        /// <param name="argument">
        /// The argument.
        /// </param>
        [TestCase("SIN", 65536.0)]
        [TestCase("SIN", -65536.0)]
        [TestCase("COS", 65536.0)]
        [TestCase("COS", -65536.0)]
        [TestCase("TAN", 65536.0)]
        [TestCase("TAN", -65536.0)]
        [TestCase("ASIN", 1.0)]
        [TestCase("ASIN", -1.0)]
        [TestCase("ACOS", 1.0)]
        [TestCase("ACOS", -1.0)]
        [TestCase("EXP", 176.75)]
        [TestCase("EXP", -176.75)]
        [TestCase("ATAN", 5e76)]
        [TestCase("ALOG", 5e76)]
        [TestCase("ALOG", 1e-76)]
        public void AtTheLimit(string name, double argument)
        {
            StringBuilder wrong = new StringBuilder();
            for (int form = 0; form < 4; form++)
            {
                bool wide = (form & 1) != 0;
                double used = Decode(Encode(argument, wide));
                wrong.Append(Judge(name, wide, (form & 2) != 0, used, 0, Exact(name)(used)));
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }
    }
}
