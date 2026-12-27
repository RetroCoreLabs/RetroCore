//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Test generator for FLOAT_MATH instruction JSON test suites.
    /// Generates comprehensive tests for transcendental functions.
    ///
    /// CRITICAL: Uses ND-500 float format (NOT IEEE 754!)
    /// - Exponent bias: 256 (not 127/1023)
    /// - Mantissa range: [0.5, 1.0) with implicit 0.1 prefix
    /// - Zero: exponent = 0 means exactly zero
    ///
    /// TRAP CONDITIONS per ND-500 Reference Manual Chapter 12:
    /// - IVO (Invalid Operation): sqrt(negative), log(non-positive), asin/acos(|x|>1)
    /// - FO (Floating Overflow): exp(large), result too large
    /// - FU (Floating Underflow): result too small
    ///
    /// Assembly Format: f1 sqrt a1 (lowercase prefix + mnemonic + register operand)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Float")]
    public class TestND500_GenerateFloatMathTests
    {
        private const string OUTPUT_DIR = "TestData/JsonTests/FloatMath";

        /// <summary>
        /// Generate SQRT tests
        /// sqrt(x) where x >= 0, IVO trap if x < 0
        /// Reference: ND-500 Reference Manual 12.4
        /// </summary>
        [Test]
        public void Generate_Sqrt_Tests()
        {
            Console.WriteLine("Generating SQRT Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (input value, description, expect IVO trap)
            var testCases = new (double input, string desc, bool expectIVO)[]
            {
                (0.0, "zero", false),           // sqrt(0) = 0
                (1.0, "one", false),            // sqrt(1) = 1
                (4.0, "four", false),           // sqrt(4) = 2
                (9.0, "nine", false),           // sqrt(9) = 3
                (0.25, "quarter", false),       // sqrt(0.25) = 0.5
                (100.0, "hundred", false),      // sqrt(100) = 10
                (-1.0, "negative_one_IVO", true), // sqrt(-1) -> IVO trap, result = 0
                (-100.0, "negative_hundred_IVO", true), // sqrt(-100) -> IVO trap
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc, expectIVO) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("sqrt", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} sqrt ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_sqrt.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate SIN tests
        /// sin(x) in radians, IVO if |x| > 65536 radians
        /// Reference: ND-500 Reference Manual 12.5
        /// </summary>
        [Test]
        public void Generate_Sin_Tests()
        {
            Console.WriteLine("Generating SIN Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (input value in radians, description)
            var testCases = new (double input, string desc)[]
            {
                (0.0, "zero"),                  // sin(0) = 0
                (Math.PI / 6, "pi_over_6"),     // sin(30 deg) = 0.5
                (Math.PI / 4, "pi_over_4"),     // sin(45 deg) ~ 0.707
                (Math.PI / 2, "pi_over_2"),     // sin(90 deg) = 1
                (Math.PI, "pi"),                // sin(180 deg) = 0
                (3 * Math.PI / 2, "three_pi_over_2"), // sin(270 deg) = -1
                (-Math.PI / 2, "neg_pi_over_2"), // sin(-90 deg) = -1
                (1.0, "one_radian"),            // sin(1)
                (2.0, "two_radians"),           // sin(2)
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("sin", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} sin ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_sin.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate COS tests
        /// cos(x) in radians, IVO if |x| > 65536 radians
        /// Reference: ND-500 Reference Manual 12.7
        /// </summary>
        [Test]
        public void Generate_Cos_Tests()
        {
            Console.WriteLine("Generating COS Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc)[]
            {
                (0.0, "zero"),                  // cos(0) = 1
                (Math.PI / 6, "pi_over_6"),     // cos(30 deg) ~ 0.866
                (Math.PI / 4, "pi_over_4"),     // cos(45 deg) ~ 0.707
                (Math.PI / 2, "pi_over_2"),     // cos(90 deg) = 0
                (Math.PI, "pi"),                // cos(180 deg) = -1
                (3 * Math.PI / 2, "three_pi_over_2"), // cos(270 deg) = 0
                (-Math.PI, "neg_pi"),           // cos(-180 deg) = -1
                (1.0, "one_radian"),            // cos(1)
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("cos", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} cos ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_cos.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate TAN tests
        /// tan(x) in radians, IVO if |x| > 65536 radians
        /// Reference: ND-500 Reference Manual 12.9
        /// </summary>
        [Test]
        public void Generate_Tan_Tests()
        {
            Console.WriteLine("Generating TAN Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc)[]
            {
                (0.0, "zero"),                  // tan(0) = 0
                (Math.PI / 6, "pi_over_6"),     // tan(30 deg) ~ 0.577
                (Math.PI / 4, "pi_over_4"),     // tan(45 deg) = 1
                (Math.PI, "pi"),                // tan(180 deg) = 0
                (1.0, "one_radian"),            // tan(1)
                (-Math.PI / 4, "neg_pi_over_4"), // tan(-45 deg) = -1
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("tan", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} tan ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_tan.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ASIN tests (arcsin)
        /// asin(x) returns radians, IVO if |x| > 1
        /// Reference: ND-500 Reference Manual 12.6
        /// </summary>
        [Test]
        public void Generate_Asin_Tests()
        {
            Console.WriteLine("Generating ASIN Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, bool expectIVO)[]
            {
                (0.0, "zero", false),           // asin(0) = 0
                (0.5, "half", false),           // asin(0.5) = PI/6
                (1.0, "one", false),            // asin(1) = PI/2
                (-1.0, "neg_one", false),       // asin(-1) = -PI/2
                (0.707, "sqrt2_over_2", false), // asin(sqrt(2)/2) ~ PI/4
                (1.5, "greater_than_one_IVO", true),  // IVO: |x| > 1
                (-1.5, "less_than_neg_one_IVO", true), // IVO: |x| > 1
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc, expectIVO) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("asin", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} asin ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_asin.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ACOS tests (arccos)
        /// acos(x) returns radians, IVO if |x| > 1
        /// Reference: ND-500 Reference Manual 12.8
        /// </summary>
        [Test]
        public void Generate_Acos_Tests()
        {
            Console.WriteLine("Generating ACOS Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, bool expectIVO)[]
            {
                (0.0, "zero", false),           // acos(0) = PI/2
                (0.5, "half", false),           // acos(0.5) = PI/3
                (1.0, "one", false),            // acos(1) = 0
                (-1.0, "neg_one", false),       // acos(-1) = PI
                (0.707, "sqrt2_over_2", false), // acos(sqrt(2)/2) ~ PI/4
                (1.5, "greater_than_one_IVO", true),  // IVO: |x| > 1
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc, expectIVO) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("acos", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} acos ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_acos.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ATAN tests (arctan)
        /// atan(x) returns radians, no IVO conditions
        /// Reference: ND-500 Reference Manual 12.10
        /// </summary>
        [Test]
        public void Generate_Atan_Tests()
        {
            Console.WriteLine("Generating ATAN Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc)[]
            {
                (0.0, "zero"),                  // atan(0) = 0
                (1.0, "one"),                   // atan(1) = PI/4
                (-1.0, "neg_one"),              // atan(-1) = -PI/4
                (0.577, "tan_30_deg"),          // atan(tan(30)) ~ PI/6
                (100.0, "large_positive"),      // atan(large) ~ PI/2
                (-100.0, "large_negative"),     // atan(large neg) ~ -PI/2
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("atan", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} atan ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_atan.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate EXP tests (e^x)
        /// exp(x), IVO if x > 176.75 (result = max float), underflow if x < -176.75 (result = 0)
        /// Reference: ND-500 Reference Manual 12.12
        /// </summary>
        [Test]
        public void Generate_Exp_Tests()
        {
            Console.WriteLine("Generating EXP Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc)[]
            {
                (0.0, "zero"),                  // exp(0) = 1
                (1.0, "one"),                   // exp(1) = e ~ 2.718
                (-1.0, "neg_one"),              // exp(-1) = 1/e ~ 0.368
                (2.0, "two"),                   // exp(2) ~ 7.389
                (-2.0, "neg_two"),              // exp(-2) ~ 0.135
                (10.0, "ten"),                  // exp(10) ~ 22026
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("exp", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} exp ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_exp.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ALOG tests (natural logarithm ln)
        /// alog(x) = ln(x), IVO if x <= 0 (result = -5.8E76)
        /// Reference: ND-500 Reference Manual 12.13
        /// </summary>
        [Test]
        public void Generate_Alog_Tests()
        {
            Console.WriteLine("Generating ALOG Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, bool expectIVO)[]
            {
                (1.0, "one", false),            // ln(1) = 0
                (Math.E, "e", false),           // ln(e) = 1
                (Math.E * Math.E, "e_squared", false), // ln(e^2) = 2
                (10.0, "ten", false),           // ln(10) ~ 2.303
                (0.5, "half", false),           // ln(0.5) ~ -0.693
                (100.0, "hundred", false),      // ln(100) ~ 4.605
                (0.0, "zero_IVO", true),        // ln(0) -> IVO
                (-1.0, "negative_IVO", true),   // ln(-1) -> IVO
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc, expectIVO) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("alog", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} alog ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_alog.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ALOG2 tests (base-2 logarithm)
        /// alog2(x) = log2(x), IVO if x <= 0
        /// Reference: ND-500 Reference Manual 12.14
        /// </summary>
        [Test]
        public void Generate_Alog2_Tests()
        {
            Console.WriteLine("Generating ALOG2 Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, bool expectIVO)[]
            {
                (1.0, "one", false),            // log2(1) = 0
                (2.0, "two", false),            // log2(2) = 1
                (4.0, "four", false),           // log2(4) = 2
                (8.0, "eight", false),          // log2(8) = 3
                (0.5, "half", false),           // log2(0.5) = -1
                (0.25, "quarter", false),       // log2(0.25) = -2
                (0.0, "zero_IVO", true),        // log2(0) -> IVO
                (-1.0, "negative_IVO", true),   // log2(-1) -> IVO
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc, expectIVO) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("alog2", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} alog2 ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_alog2.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ALOG10 tests (base-10 logarithm)
        /// alog10(x) = log10(x), IVO if x <= 0
        /// Reference: ND-500 Reference Manual 12.15
        /// </summary>
        [Test]
        public void Generate_Alog10_Tests()
        {
            Console.WriteLine("Generating ALOG10 Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, bool expectIVO)[]
            {
                (1.0, "one", false),            // log10(1) = 0
                (10.0, "ten", false),           // log10(10) = 1
                (100.0, "hundred", false),      // log10(100) = 2
                (1000.0, "thousand", false),    // log10(1000) = 3
                (0.1, "tenth", false),          // log10(0.1) = -1
                (0.01, "hundredth", false),     // log10(0.01) = -2
                (0.0, "zero_IVO", true),        // log10(0) -> IVO
                (-1.0, "negative_IVO", true),   // log10(-1) -> IVO
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc, expectIVO) in testCases)
                {
                    try
                    {
                        var test = GenerateFloatMathTest("alog10", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} alog10 ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_alog10.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ATAN2 tests (two-argument arctangent)
        /// atan2(y, x) = arctan(y/x) with proper quadrant handling
        /// IVO if both x and y are 0
        /// Reference: ND-500 Reference Manual 12.11
        /// </summary>
        [Test]
        public void Generate_Atan2_Tests()
        {
            Console.WriteLine("Generating ATAN2 Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (y, x, description)
            var testCases = new (double y, double x, string desc)[]
            {
                (1.0, 1.0, "quadrant1"),           // atan2(1,1) = PI/4
                (1.0, 0.0, "positive_y_axis"),     // atan2(1,0) = PI/2
                (0.0, 1.0, "positive_x_axis"),     // atan2(0,1) = 0
                (-1.0, 1.0, "quadrant4"),          // atan2(-1,1) = -PI/4
                (1.0, -1.0, "quadrant2"),          // atan2(1,-1) = 3PI/4
                (-1.0, -1.0, "quadrant3"),         // atan2(-1,-1) = -3PI/4
                (0.0, -1.0, "negative_x_axis"),    // atan2(0,-1) = PI
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (y, x, desc) in testCases)
                {
                    try
                    {
                        var test = GenerateAtan2Test(reg, y, x, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: f{reg} atan2 ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_atan2.json", tests, generated, failed);
        }

        // POLY tests are skipped - POLY requires coefficient table in memory (complex setup)
        // Format: f1 poly <coeff_table>, <degree>
        // Would need memory setup with coefficient array

        /// <summary>
        /// Generate WCONV tests (convert to word/integer)
        /// Converts float/double to 32-bit integer (truncated)
        /// </summary>
        [Test]
        public void Generate_Wconv_Tests()
        {
            Console.WriteLine("Generating WCONV Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (float value, expected int, source type prefix)
            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.0, "one", "F"),
                (1.5, "one_point_five", "F"),      // truncates to 1
                (1.9, "one_point_nine", "F"),      // truncates to 1
                (-1.5, "neg_one_point_five", "F"), // truncates to -1
                (100.7, "hundred", "F"),
                (0.0, "zero_double", "D"),
                (1.0, "one_double", "D"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("wconv", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} wconv ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_wconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate FCONV tests (convert to float)
        /// Converts integer types to single precision float
        /// </summary>
        [Test]
        public void Generate_Fconv_Tests()
        {
            Console.WriteLine("Generating FCONV Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: (integer value, description, source type prefix)
            var testCases = new (int input, string desc, string srcType)[]
            {
                (0, "zero", "W"),
                (1, "one", "W"),
                (-1, "neg_one", "W"),
                (100, "hundred", "W"),
                (-100, "neg_hundred", "W"),
                (1000000, "million", "W"),
                (0, "zero_half", "H"),
                (100, "hundred_half", "H"),
                (0, "zero_byte", "BY"),
                (127, "max_byte", "BY"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateIntToFloatConversionTest("fconv", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} fconv ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_fconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate DCONV tests (convert to double)
        /// Converts integer types to double precision float
        /// </summary>
        [Test]
        public void Generate_Dconv_Tests()
        {
            Console.WriteLine("Generating DCONV Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (int input, string desc, string srcType)[]
            {
                (0, "zero", "W"),
                (1, "one", "W"),
                (-1, "neg_one", "W"),
                (1000000, "million", "W"),
                (0, "zero_float", "F"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateIntToFloatConversionTest("dconv", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} dconv ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_dconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate BICONV tests (convert to bit/integer)
        /// </summary>
        [Test]
        public void Generate_Biconv_Tests()
        {
            Console.WriteLine("Generating BICONV Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.0, "one", "F"),
                (-1.0, "neg_one", "F"),
                (0.0, "zero_double", "D"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("biconv", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} biconv ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_biconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate BYCONV tests (convert to byte)
        /// </summary>
        [Test]
        public void Generate_Byconv_Tests()
        {
            Console.WriteLine("Generating BYCONV Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.0, "one", "F"),
                (127.0, "max", "F"),
                (0.0, "zero_double", "D"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("byconv", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} byconv ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_byconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate HCONV tests (convert to halfword)
        /// </summary>
        [Test]
        public void Generate_Hconv_Tests()
        {
            Console.WriteLine("Generating HCONV Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.0, "one", "F"),
                (32767.0, "max", "F"),
                (-32768.0, "min", "F"),
                (0.0, "zero_double", "D"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("hconv", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} hconv ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_hconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate WCONR tests (convert to word with rounding)
        /// </summary>
        [Test]
        public void Generate_Wconr_Tests()
        {
            Console.WriteLine("Generating WCONR Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.4, "round_down", "F"),      // rounds to 1
                (1.5, "round_up", "F"),        // rounds to 2
                (1.6, "round_up2", "F"),       // rounds to 2
                (-1.5, "neg_round", "F"),      // rounds to -2
                (100.5, "hundred", "F"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("wconr", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} wconr ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_wconr.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate FCONR tests (convert to float with rounding)
        /// </summary>
        [Test]
        public void Generate_Fconr_Tests()
        {
            Console.WriteLine("Generating FCONR Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (int input, string desc, string srcType)[]
            {
                (0, "zero", "W"),
                (1, "one", "W"),
                (16777217, "large", "W"),  // Tests precision loss rounding
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateIntToFloatConversionTest("fconr", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} fconr ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_fconr.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate BYCONR tests (convert to byte with rounding)
        /// </summary>
        [Test]
        public void Generate_Byconr_Tests()
        {
            Console.WriteLine("Generating BYCONR Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.4, "round_down", "F"),
                (1.5, "round_up", "F"),
                (127.0, "max", "F"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("byconr", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} byconr ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_byconr.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate HCONR tests (convert to halfword with rounding)
        /// </summary>
        [Test]
        public void Generate_Hconr_Tests()
        {
            Console.WriteLine("Generating HCONR Tests...\n");

            var tests = new List<ND500Test>();

            var testCases = new (double input, string desc, string srcType)[]
            {
                (0.0, "zero", "F"),
                (1.4, "round_down", "F"),
                (1.5, "round_up", "F"),
                (32767.0, "max", "F"),
            };

            int generated = 0;
            int failed = 0;

            foreach (var (input, desc, srcType) in testCases)
            {
                try
                {
                    var test = GenerateConversionTest("hconr", srcType, input, desc);
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: {srcType} hconr ({desc}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("FLOAT_MATH_hconr.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate PWCONV tests (ND-05.009.4 17.9, convert packed to binary word)
        /// Format: W{reg} PWCONV B.100 - the BCD field described at B.100 to W{reg}
        /// </summary>
        [Test]
        public void Generate_Pwconv_Tests()
        {
            Console.WriteLine("Generating PWCONV Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: packed word values (32-bit integers with special encoding)
            var testCases = new (int input, string desc)[]
            {
                (0, "zero"),
                (1, "one"),
                (-1, "neg_one"),
                (100, "hundred"),
                (-100, "neg_hundred"),
                (32767, "max_short"),
                (-32768, "min_short"),
                (1000000, "million"),
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GeneratePackedConversionTest("pwconv", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: W{reg} pwconv ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_pwconv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate WPCONV tests (ND-05.009.4 17.10, convert binary word to packed)
        /// Format: W{reg} WPCONV B.100 - W{reg} to the BCD field described at B.100
        /// </summary>
        [Test]
        public void Generate_Wpconv_Tests()
        {
            Console.WriteLine("Generating WPCONV Tests...\n");

            var tests = new List<ND500Test>();

            // Test cases: word values to convert to packed float
            var testCases = new (int input, string desc)[]
            {
                (0, "zero"),
                (1, "one"),
                (-1, "neg_one"),
                (100, "hundred"),
                (-100, "neg_hundred"),
                (32767, "max_short"),
                (-32768, "min_short"),
                (1000000, "million"),
            };

            int generated = 0;
            int failed = 0;

            for (int reg = 1; reg <= 2; reg++)
            {
                foreach (var (input, desc) in testCases)
                {
                    try
                    {
                        var test = GeneratePackedConversionTest("wpconv", reg, input, desc);
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: W{reg} wpconv ({desc}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("FLOAT_MATH_wpconv.json", tests, generated, failed);
        }

        // ====================================================================
        // Helper Methods
        // ====================================================================

        /// <summary>
        /// Generate a single float math test using CPU execution
        /// </summary>
        private ND500Test GenerateFloatMathTest(string mnemonic, int reg, double inputValue, string description)
        {
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // Convert double to ND-500 float bits
            uint inputBits = ND500Float.FromIeee754Single((float)inputValue).Bits;

            // Set source register A1 with input value
            initialState.Regs.A1 = inputBits;

            // Assembly format: f{reg} {mnemonic} a1
            var assembly = $"f{reg} {mnemonic} a1";

            // Generate test by executing the instruction
            var test = ND500TestGenerator.GenerateTestWithExecution(
                assembly,
                initialState,
                null,
                $"a{reg}", "pc", "st"
            );

            test.Name = $"f{reg}_{mnemonic}_{description}";
            return test;
        }

        /// <summary>
        /// Generate an ATAN2 test (two-argument arctangent)
        /// Assembly format: f{reg} atan2 a1, a2 (y in a1, x in a2)
        /// </summary>
        private ND500Test GenerateAtan2Test(int reg, double y, double x, string description)
        {
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // Convert to ND-500 float bits
            uint yBits = ND500Float.FromIeee754Single((float)y).Bits;
            uint xBits = ND500Float.FromIeee754Single((float)x).Bits;

            // a1 = y (numerator), a2 = x (denominator)
            initialState.Regs.A1 = yBits;
            initialState.Regs.A2 = xBits;

            // Assembly format: f{reg} atan2 a1, a2
            var assembly = $"f{reg} atan2 a1, a2";

            var test = ND500TestGenerator.GenerateTestWithExecution(
                assembly,
                initialState,
                null,
                $"a{reg}", "pc", "st"
            );

            test.Name = $"f{reg}_atan2_{description}";
            return test;
        }

        /// <summary>
        /// Generate a float-to-integer conversion test: {srcType} {mnemonic} R1, R2.
        /// A register operand (address code 0D0H+y, Appendix A) names register y+1 of the
        /// operand's own type: the source R1 is the F register A1 (or the D register A1:E1),
        /// the destination R2 is the integer register I2, since the destination type of
        /// BICONV/BYCONV/HCONV/WCONV (and the ...CONR forms) is an integer type (15.2).
        /// Until 2026-11-23 these cases captured A2, which the instruction never writes, so
        /// they did not check the result at all.
        /// </summary>
        private ND500Test GenerateConversionTest(string mnemonic, string srcType, double input, string description)
        {
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // The F bits of the input. For a D source the same bits are the high word and E1 is
            // zero: F and D share the sign and the 9-bit exponent in the top bits (7.2.5,
            // 7.2.6), so A1:E1 with E1 = 0 is exactly the same value as the float.
            initialState.Regs.A1 = ND500Float.FromIeee754Single((float)input).Bits;
            if (srcType == "D")
            {
                initialState.Regs.E1 = 0;
            }

            // The assembler emits 0D0H / 0D1H for both operands whatever register name is used.
            var assembly = $"{srcType} {mnemonic} a1, a2";

            var test = ND500TestGenerator.GenerateTestWithExecution(
                assembly,
                initialState,
                null,
                "i2", "pc", "st"
            );

            test.Name = $"{srcType}_{mnemonic}_{description}";
            return test;
        }

        /// <summary>
        /// Generate a conversion test to F or D: {srcType} {mnemonic} R1, R2. The source R1 is
        /// register 1 of the source type (I1 for BY/H/W, A1 for F), the destination R2 is A2
        /// (F) or A2:E2 (D). Until 2026-11-23 an integer source was put in A1, which the
        /// instruction never reads (it reads I1, which was zero), so every case converted 0.
        /// </summary>
        private ND500Test GenerateIntToFloatConversionTest(string mnemonic, string srcType, int input, string description)
        {
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            if (srcType == "F")
            {
                initialState.Regs.A1 = ND500Float.FromIeee754Single(input).Bits;
            }
            else
            {
                initialState.Regs.I1 = (uint)input;
            }

            // The assembler emits 0D0H / 0D1H for both operands whatever register name is used.
            var assembly = $"{srcType} {mnemonic} a1, a2";

            string[] capture = mnemonic == "dconv"
                ? new[] { "a2", "e2", "pc", "st" }
                : new[] { "a2", "pc", "st" };
            var test = ND500TestGenerator.GenerateTestWithExecution(
                assembly,
                initialState,
                null,
                capture
            );

            test.Name = $"{srcType}_{mnemonic}_{description}";
            return test;
        }

        /// <summary>
        /// Save tests to JSON file
        /// </summary>
        private void SaveTests(string filename, List<ND500Test> tests, int generated, int failed)
        {
            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), filename);
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");

            var fileInfo = new FileInfo(outputPath);
            Console.WriteLine($"File size: {fileInfo.Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(0), $"Should generate at least 1 test for {filename}");
        }

        private void EnsureOutputDir()
        {
            var outputDir = GetOutputDir();
            if (!Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }
        }

        private string GetOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            return Path.Combine(testDir, OUTPUT_DIR);
        }

        /// <summary>
        /// Generate a PWCONV / WPCONV test. ND-05.009.4 17.1: "Decimal operands are never
        /// loaded into registers; both descriptors and numeric fields are always found in
        /// memory." The operand is B.100, which holds a two-word BCD descriptor (word 0: SGN
        /// bits 26..24, SC bits 23..16, FW bits 15..0; word 1: the address of the leftmost byte
        /// of the field). The field is 11 nibbles (FW = 11: ten digits and the sign), right
        /// justified in (FW+1)/2 = 6 bytes, the leftmost nibble not significant.
        /// PWCONV (17.9): the field holds the input, the result goes to Wn (In).
        /// WPCONV (17.10): In holds the input, the field and the two bytes after it are
        /// captured.
        /// Until 2026-11-23 these cases used a register operand as the decimal operand and put
        /// the input in A1, so they tested no conversion.
        /// </summary>
        private ND500Test GeneratePackedConversionTest(string mnemonic, int reg, int input, string description)
        {
            const uint B = 0x2000;
            const uint DescriptorAddress = B + 100;
            const uint FieldAddress = B + 0x190;
            const int FieldWidth = 11;
            const int FieldBytes = (FieldWidth + 1) / 2;

            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            initialState.Regs.B = B;
            initialState.AddRamWord(DescriptorAddress, (uint)FieldWidth);   // SGN 0, SC 0, FW 11
            initialState.AddRamWord(DescriptorAddress + 4, FieldAddress);

            if (mnemonic == "pwconv")
            {
                // Packed field: a leading 0 nibble, ten digits, then the sign: 1100 plus,
                // 1101 minus (17.1, the codes the arithmetic instructions produce).
                long magnitude = Math.Abs((long)input);
                string digits = magnitude.ToString("D10");
                var nibbles = new int[FieldBytes * 2];
                for (int i = 0; i < 10; i++)
                {
                    nibbles[1 + i] = digits[i] - '0';
                }

                nibbles[11] = input < 0 ? 0xD : 0xC;
                for (int i = 0; i < FieldBytes; i++)
                {
                    initialState.AddRamByte(FieldAddress + (uint)i, (byte)((nibbles[2 * i] << 4) | nibbles[2 * i + 1]));
                }
            }
            else
            {
                switch (reg)
                {
                    case 1: initialState.Regs.I1 = (uint)input; break;
                    case 2: initialState.Regs.I2 = (uint)input; break;
                    case 3: initialState.Regs.I3 = (uint)input; break;
                    default: initialState.Regs.I4 = (uint)input; break;
                }

                // The field starts as all ones so a byte the instruction does not write shows.
                for (int i = 0; i < FieldBytes; i++)
                {
                    initialState.AddRamByte(FieldAddress + (uint)i, 0xFF);
                }
            }

            var assembly = $"W{reg} {mnemonic} B.100";

            uint[] captureMemory = null;
            string[] captureRegs = { $"i{reg}", "pc", "st" };
            if (mnemonic == "wpconv")
            {
                // The generator captures a word (four bytes) at each address: two words cover
                // the six field bytes and the two bytes after it, which must stay unchanged.
                captureMemory = new[] { FieldAddress, FieldAddress + 4 };

                captureRegs = new[] { "pc", "st" };
            }

            var test = ND500TestGenerator.GenerateTestWithExecution(
                assembly,
                initialState,
                captureMemory,
                captureRegs
            );

            test.Name = $"W{reg}_{mnemonic}_{description}";
            return test;
        }
    }
}
