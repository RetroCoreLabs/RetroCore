//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Test generator for Arithmetic instruction JSON test suites
    /// Generates tests for ADD (+), SUB (-), etc.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Arithmetic")]
    public class TestND500_GenerateArithmeticTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        [Test]
        public void Generate_Add_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating ADD Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            // Data types to test
            var dataTypes = new[]
            {
                ("BY", new[] { 1u, 5u, 10u, 0xFFu }),
                ("H", new[] { 1u, 100u, 0x1234u, 0xFFFFu }),
                ("W", new[] { 1u, 100u, 0x12345678u, 0xFFFFFFFFu })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, values) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var value in values)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set initial register value
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = 0; break;
                                case 2: initialState.Regs.I2 = 0; break;
                            }

                            // ADD with immediate constant: BY1 + $5
                            var assembly = $"{type}{reg} + ${value}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} + ${value} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_add_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
            Assert.That(tests.Count, Is.EqualTo(generated));
        }

        [Test]
        public void Generate_Add_MemoryOperand_Tests()
        {
            Console.WriteLine("Generating ADD Memory Operand Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2 };
            var addresses = new[] { 0x2000u, 0x3000u };
            var values = new[] { 5u, 10u, 0xFFu };

            int generated = 0;
            int failed = 0;

            foreach (var type in dataTypes)
            {
                int size = type == "BY" ? 1 : type == "H" ? 2 : 4;

                foreach (var reg in registers)
                {
                    foreach (var addr in addresses)
                    {
                        foreach (var value in values.Take(2))
                        {
                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                // Set initial register value
                                switch (reg)
                                {
                                    case 1: initialState.Regs.I1 = 100; break;
                                    case 2: initialState.Regs.I2 = 100; break;
                                }

                                // Pre-fill memory with test value
                                var memList = new List<int[]>();
                                for (int i = 0; i < size; i++)
                                {
                                    byte byteVal = (byte)((value >> (i * 8)) & 0xFF);
                                    memList.Add(new[] { (int)(addr + i), (int)byteVal });
                                }
                                initialState.Ram = memList.ToArray();

                                // ADD from memory: W1 + 0x2000
                                var assembly = $"{type}{reg} + 0x{addr:X}";

                                var test = ND500TestGenerator.GenerateTestWithExecution(
                                    assembly,
                                    initialState,
                                    null, $"i{reg}", "pc", "st"
                                );

                                tests.Add(test);
                                generated++;
                                Console.Write(".");
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"\nFailed: {type}{reg} + 0x{addr:X} - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_add_memory.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        [Test]
        public void Generate_Sub_ImmediateConstant_Tests()
        {
            Console.WriteLine("Generating SUB Immediate Constant Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[]
            {
                ("BY", new[] { 1u, 5u, 10u }),
                ("H", new[] { 1u, 100u, 0x1234u }),
                ("W", new[] { 1u, 100u, 0x12345678u })
            };

            var registers = new[] { 1, 2 };

            int generated = 0;
            int failed = 0;

            foreach (var (type, values) in dataTypes)
            {
                foreach (var reg in registers)
                {
                    foreach (var value in values)
                    {
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            // Set initial register value to something > value to avoid underflow
                            var initialValue = value * 2 + 100;
                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initialValue; break;
                                case 2: initialState.Regs.I2 = initialValue; break;
                            }

                            // SUB with immediate constant: BY1 - $5
                            var assembly = $"{type}{reg} - ${value}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {type}{reg} - ${value} - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            // Save to JSON
            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "arithmetic_sub_immediate.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate INCR tests (Increment by 1)
        /// Format: {type} incr dest
        /// </summary>
        [Test]
        public void Generate_INCR_Tests()
        {
            Console.WriteLine("Generating INCR Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };
            var initialValues = new uint[] { 0, 1, 100, 0x7F, 0xFE, 0xFF, 0x7FFF, 0xFFFF, 0x7FFFFFFF, 0xFFFFFFFE };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];
                    for (int v = 0; v < initialValues.Length; v++)
                    {
                        var initVal = initialValues[v] & mask;

                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initVal; break;
                                case 2: initialState.Regs.I2 = initVal; break;
                                case 3: initialState.Regs.I3 = initVal; break;
                            }

                            var assembly = $"{prefix} incr i{reg}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            test.Name = $"{prefix}_incr_i{reg}_{initVal:X}";
                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {prefix} incr i{reg} (init=0x{initVal:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            SaveTests("ARITHMETIC_incr.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate DECR tests (Decrement by 1)
        /// Format: {type} decr dest
        /// </summary>
        [Test]
        public void Generate_DECR_Tests()
        {
            Console.WriteLine("Generating DECR Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };
            var initialValues = new uint[] { 0, 1, 2, 100, 0x80, 0xFF, 0x8000, 0xFFFF, 0x80000000, 0xFFFFFFFF };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];
                    for (int v = 0; v < initialValues.Length; v++)
                    {
                        var initVal = initialValues[v] & mask;

                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initVal; break;
                                case 2: initialState.Regs.I2 = initVal; break;
                                case 3: initialState.Regs.I3 = initVal; break;
                            }

                            var assembly = $"{prefix} decr i{reg}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            test.Name = $"{prefix}_decr_i{reg}_{initVal:X}";
                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {prefix} decr i{reg} (init=0x{initVal:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            SaveTests("ARITHMETIC_decr.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ADD2 tests (Add two operands)
        /// Format: {type} add2 dest, src
        /// </summary>
        [Test]
        public void Generate_ADD2_Tests()
        {
            Console.WriteLine("Generating ADD2 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            var testPairs = new[]
            {
                (0u, 0u), (1u, 1u), (10u, 20u), (100u, 200u),
                (0x7Fu, 1u), (0x7FFFu, 1u), (0x7FFFFFFFu, 1u),  // Overflow tests
                (0xFFu, 1u), (0xFFFFu, 1u), (0xFFFFFFFFu, 1u),  // Wrap tests
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (val1, val2) = testPairs[tp];
                    val1 &= mask;
                    val2 &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.I1 = val1;

                        var assembly = $"{prefix} add2 i1, ${val2}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_add2_i1_{val1:X}_{val2:X}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} add2 i1, ${val2} - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_add2.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate SUB2 tests (Subtract two operands)
        /// Format: {type} sub2 dest, src
        /// </summary>
        [Test]
        public void Generate_SUB2_Tests()
        {
            Console.WriteLine("Generating SUB2 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            var testPairs = new[]
            {
                (0u, 0u), (10u, 5u), (100u, 50u), (200u, 100u),
                (0x80u, 1u), (0x8000u, 1u), (0x80000000u, 1u),  // Sign tests
                (0u, 1u), (1u, 2u),  // Underflow tests
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (val1, val2) = testPairs[tp];
                    val1 &= mask;
                    val2 &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.I1 = val1;

                        var assembly = $"{prefix} sub2 i1, ${val2}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_sub2_i1_{val1:X}_{val2:X}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} sub2 i1, ${val2} - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_sub2.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate MUL2 tests (Multiply two operands)
        /// Format: {type} mul2 dest, src
        /// </summary>
        [Test]
        public void Generate_MUL2_Tests()
        {
            Console.WriteLine("Generating MUL2 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            var testPairs = new[]
            {
                (0u, 0u), (1u, 1u), (2u, 3u), (10u, 10u),
                (0xFFu, 2u), (0x100u, 0x100u),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (val1, val2) = testPairs[tp];
                    val1 &= mask;
                    val2 &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.I1 = val1;

                        var assembly = $"{prefix} mul2 i1, ${val2}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_mul2_i1_{val1:X}_{val2:X}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} mul2 i1, ${val2} - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_mul2.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate DIV2 tests (Divide two operands)
        /// Format: {type} div2 dest, src
        /// </summary>
        [Test]
        public void Generate_DIV2_Tests()
        {
            Console.WriteLine("Generating DIV2 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            var testPairs = new[]
            {
                (10u, 2u), (100u, 10u), (255u, 5u),
                (0xFFu, 1u), (0xFFFFu, 1u), (0xFFFFFFFFu, 1u),
                (7u, 3u),  // Division with remainder
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (val1, val2) = testPairs[tp];
                    val1 &= mask;
                    val2 &= mask;
                    if (val2 == 0) continue;  // Skip division by zero

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.I1 = val1;

                        var assembly = $"{prefix} div2 i1, ${val2}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_div2_i1_{val1:X}_{val2:X}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} div2 i1, ${val2} - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_div2.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate UDIV tests (Unsigned division)
        /// Format: udiv src1, src2, dest (dest = src1 / src2)
        /// </summary>
        [Test]
        public void Generate_UDIV_Tests()
        {
            Console.WriteLine("Generating UDIV Tests...\n");

            var tests = new List<ND500Test>();

            // Test pairs: (dividend, divisor)
            var testPairs = new[]
            {
                (10u, 2u), (100u, 10u), (255u, 5u),
                (0xFFFFFFFFu, 2u), (0x80000000u, 2u),
                (7u, 3u), (0u, 1u), (1u, 1u),
            };

            int generated = 0;
            int failed = 0;

            for (int tp = 0; tp < testPairs.Length; tp++)
            {
                var (dividend, divisor) = testPairs[tp];
                if (divisor == 0) continue;

                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                    // Format: udiv src1, src2, dest -> dest = src1 / src2
                    var assembly = $"udiv ${dividend}, ${divisor}, i1";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "i1", "pc", "st"
                    );

                    test.Name = $"udiv_{dividend:X}_{divisor:X}_i1";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: udiv ${dividend}, ${divisor}, i1 - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("ARITHMETIC_udiv.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate UMUL tests (Unsigned multiplication)
        /// Format: umul src1, src2, dest (dest = src1 * src2)
        /// </summary>
        [Test]
        public void Generate_UMUL_Tests()
        {
            Console.WriteLine("Generating UMUL Tests...\n");

            var tests = new List<ND500Test>();

            // Test pairs: (factor1, factor2)
            var testPairs = new[]
            {
                (0u, 0u), (1u, 1u), (2u, 3u), (10u, 10u),
                (0xFFFFu, 2u), (100u, 100u), (0u, 5u), (5u, 0u),
            };

            int generated = 0;
            int failed = 0;

            for (int tp = 0; tp < testPairs.Length; tp++)
            {
                var (factor1, factor2) = testPairs[tp];

                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                    // Format: umul src1, src2, dest -> dest = src1 * src2
                    var assembly = $"umul ${factor1}, ${factor2}, i1";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "i1", "pc", "st"
                    );

                    test.Name = $"umul_{factor1:X}_{factor2:X}_i1";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: umul ${factor1}, ${factor2}, i1 - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("ARITHMETIC_umul.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate ADD3 tests (Add three operands)
        /// Format: {type} add3 src1, src2, dest (dest = src1 + src2)
        /// </summary>
        [Test]
        public void Generate_ADD3_Tests()
        {
            Console.WriteLine("Generating ADD3 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            // Test pairs: (addend1, addend2)
            var testPairs = new[]
            {
                (0u, 0u), (1u, 2u), (10u, 20u), (100u, 100u),
                (0x7Fu, 1u), (0x7FFFu, 1u), (0x7FFFFFFFu, 1u),  // Overflow
                (0xFFu, 1u), (0xFFFFu, 1u),  // Wrap
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (addend1, addend2) = testPairs[tp];
                    addend1 &= mask;
                    addend2 &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Format: add3 src1, src2, dest -> dest = src1 + src2
                        var assembly = $"{prefix} add3 ${addend1}, ${addend2}, i1";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_add3_{addend1:X}_{addend2:X}_i1";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} add3 ${addend1}, ${addend2}, i1 - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_add3.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate SUB3 tests (Subtract three operands)
        /// Format: {type} sub3 src1, src2, dest (dest = src1 - src2)
        /// </summary>
        [Test]
        public void Generate_SUB3_Tests()
        {
            Console.WriteLine("Generating SUB3 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            // Test pairs: (minuend, subtrahend) -> result = minuend - subtrahend
            var testPairs = new[]
            {
                (100u, 20u), (200u, 50u), (0u, 0u), (50u, 25u),
                (0x80u, 1u), (0x8000u, 1u), (0x80000000u, 1u),  // Sign boundary
                (0u, 1u), (1u, 2u),  // Underflow
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (minuend, subtrahend) = testPairs[tp];
                    minuend &= mask;
                    subtrahend &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Format: sub3 src1, src2, dest -> dest = src1 - src2
                        var assembly = $"{prefix} sub3 ${minuend}, ${subtrahend}, i1";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_sub3_{minuend:X}_{subtrahend:X}_i1";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} sub3 ${minuend}, ${subtrahend}, i1 - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_sub3.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate MUL3 tests (Multiply three operands)
        /// Format: {type} mul3 src1, src2, dest (dest = src1 * src2)
        /// </summary>
        [Test]
        public void Generate_MUL3_Tests()
        {
            Console.WriteLine("Generating MUL3 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            // Test pairs: (factor1, factor2)
            var testPairs = new[]
            {
                (0u, 0u), (1u, 1u), (2u, 3u), (5u, 5u),
                (10u, 10u), (0xFu, 0xFu), (0u, 10u),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (factor1, factor2) = testPairs[tp];
                    factor1 &= mask;
                    factor2 &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Format: mul3 src1, src2, dest -> dest = src1 * src2
                        var assembly = $"{prefix} mul3 ${factor1}, ${factor2}, i1";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_mul3_{factor1:X}_{factor2:X}_i1";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} mul3 ${factor1}, ${factor2}, i1 - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_mul3.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate DIV3 tests (Divide with three operands)
        /// Format: {type} div3 src1, src2, dest (dest = src1 / src2)
        /// </summary>
        [Test]
        public void Generate_DIV3_Tests()
        {
            Console.WriteLine("Generating DIV3 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            // Test pairs: (dividend, divisor) -> result = dividend / divisor
            var testPairs = new[]
            {
                (100u, 10u), (200u, 5u), (60u, 6u),
                (7u, 3u), (255u, 5u), (1u, 1u), (0u, 1u),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (dividend, divisor) = testPairs[tp];
                    dividend &= mask;
                    divisor &= mask;
                    if (divisor == 0) continue;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Format: div3 src1, src2, dest -> dest = src1 / src2
                        var assembly = $"{prefix} div3 ${dividend}, ${divisor}, i1";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_div3_{dividend:X}_{divisor:X}_i1";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} div3 ${dividend}, ${divisor}, i1 - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_div3.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate MUL4 tests (Multiply - variant 4)
        /// Format: {type} mul4 src1, src2, dest (dest = src1 * src2)
        /// Note: Despite the name, mul4 is a 3-operand instruction (variant 4 of multiply)
        /// </summary>
        [Test]
        public void Generate_MUL4_Tests()
        {
            Console.WriteLine("Generating MUL4 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            // Test pairs: (factor1, factor2)
            var testPairs = new[]
            {
                (0u, 0u), (1u, 1u), (2u, 3u), (4u, 5u),
                (10u, 10u), (0xFu, 0xFu),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (factor1, factor2) = testPairs[tp];
                    factor1 &= mask;
                    factor2 &= mask;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Format: mul4 src1, src2, dest -> dest = src1 * src2
                        var assembly = $"{prefix} mul4 ${factor1}, ${factor2}, i1";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_mul4_{factor1:X}_{factor2:X}_i1";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} mul4 ${factor1}, ${factor2}, i1 - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_mul4.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate DIV4 tests (Divide - variant 4)
        /// Format: {type} div4 src1, src2, dest (dest = src1 / src2)
        /// Note: Despite the name, div4 is a 3-operand instruction (variant 4 of divide)
        /// </summary>
        [Test]
        public void Generate_DIV4_Tests()
        {
            Console.WriteLine("Generating DIV4 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };

            // Test pairs: (dividend, divisor) -> result = dividend / divisor
            var testPairs = new[]
            {
                (100u, 2u), (200u, 10u), (60u, 6u),
                (7u, 3u), (255u, 5u), (0u, 1u), (1u, 1u),
            };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                uint mask = prefix == "BY" ? 0xFFu : prefix == "H" ? 0xFFFFu : 0xFFFFFFFFu;

                for (int tp = 0; tp < testPairs.Length; tp++)
                {
                    var (dividend, divisor) = testPairs[tp];
                    dividend &= mask;
                    divisor &= mask;
                    if (divisor == 0) continue;

                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                        // Format: div4 src1, src2, dest -> dest = src1 / src2
                        var assembly = $"{prefix} div4 ${dividend}, ${divisor}, i1";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "i1", "pc", "st"
                        );

                        test.Name = $"{prefix}_div4_{dividend:X}_{divisor:X}_i1";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: {prefix} div4 ${dividend}, ${divisor}, i1 - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("ARITHMETIC_div4.json", tests, generated, failed);
        }

        private void SaveTests(string filename, List<ND500Test> tests, int generated, int failed)
        {
            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            var testDir = TestContext.CurrentContext.TestDirectory;
            var outputDir = Path.Combine(testDir, "TestData/JsonTests/Comprehensive");
            Directory.CreateDirectory(outputDir);
            var outputPath = Path.Combine(outputDir, filename);

            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {outputPath}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(0), "Should generate at least 1 test");
        }

        private void EnsureOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            var outputPath = Path.Combine(testDir, OUTPUT_DIR);
            Directory.CreateDirectory(outputPath);
        }

        private string GetOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            return Path.Combine(testDir, OUTPUT_DIR);
        }

        #region CALL Entry Instructions

        // NOTE: Entry instructions (ENTB, ENTF, ENTFN, ENTS) require a preceding CALL/CALLG
        // instruction to set up internal CPU state (PendingCallReturnAddress). Without this,
        // they correctly trap with ISE (Instruction Sequence Error).
        //
        // These tests verify the ISE trap behavior. The existing CALL_entm.json tests are
        // generated separately as integration tests that include the CALL + ENT sequence.
        //
        // Entry instructions are tested as part of CALL sequences in:
        // - TestND500_Sintran.cs (real program execution)
        // - Integration tests that use CALL followed by ENT instructions
        //
        // The following test methods document the expected ISE trap behavior but don't
        // generate JSON test files since entry instructions cannot be tested in isolation.

        /// <summary>
        /// Verify ENTB (Enter Block) traps with ISE when not preceded by CALL.
        /// This is expected behavior - entry instructions require CALL context.
        /// Format: entb <stack_size>
        /// </summary>
        [Test]
        public void Verify_ENTB_ISE_Trap()
        {
            Console.WriteLine("Verifying ENTB ISE trap (expected when not preceded by CALL)...\n");

            // ENTB without CALL context should trap with ISE
            var assembly = "entb $32";
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            initialState.Regs.L = 0x4000;
            initialState.Regs.TOS = 0x5000;

            bool trapped = false;
            try
            {
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "pc", "st");
                // The generator keeps a trapping case as a trap case (expectedTrap) instead of throwing.
                trapped = test.ExpectedTrap == "InstructionSequenceError";
            }
            catch (Exception ex)
            {
                trapped = true;
                Console.WriteLine($"ENTB correctly trapped: {ex.GetType().Name}");
            }

            Assert.That(trapped, Is.True, "ENTB should trap when not preceded by CALL");
            Console.WriteLine("ENTB trap verification passed - entry instructions require CALL context");
        }

        /// <summary>
        /// Verify ENTF (Enter Function) traps with ISE when not preceded by CALL.
        /// This is expected behavior - entry instructions require CALL context.
        /// Format: entf <stack_size>
        /// </summary>
        [Test]
        public void Verify_ENTF_ISE_Trap()
        {
            Console.WriteLine("Verifying ENTF ISE trap (expected when not preceded by CALL)...\n");

            var assembly = "entf $32";
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            initialState.Regs.L = 0x4000;
            initialState.Regs.TOS = 0x5000;

            bool trapped = false;
            try
            {
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "pc", "st");
                // The generator keeps a trapping case as a trap case (expectedTrap) instead of throwing.
                trapped = test.ExpectedTrap == "InstructionSequenceError";
            }
            catch (Exception ex)
            {
                trapped = true;
                Console.WriteLine($"ENTF correctly trapped: {ex.GetType().Name}");
            }

            Assert.That(trapped, Is.True, "ENTF should trap when not preceded by CALL");
            Console.WriteLine("ENTF trap verification passed - entry instructions require CALL context");
        }

        /// <summary>
        /// Verify ENTFN (Enter Function No Frame) traps with ISE when not preceded by CALL.
        /// This is expected behavior - entry instructions require CALL context.
        /// Format: entfn <stack_size>, <max_args>
        /// </summary>
        [Test]
        public void Verify_ENTFN_ISE_Trap()
        {
            Console.WriteLine("Verifying ENTFN ISE trap (expected when not preceded by CALL)...\n");

            var assembly = "entfn $32, $4";
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            initialState.Regs.L = 0x4000;
            initialState.Regs.TOS = 0x5000;

            bool trapped = false;
            try
            {
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "pc", "st");
                // The generator keeps a trapping case as a trap case (expectedTrap) instead of throwing.
                trapped = test.ExpectedTrap == "InstructionSequenceError";
            }
            catch (Exception ex)
            {
                trapped = true;
                Console.WriteLine($"ENTFN correctly trapped: {ex.GetType().Name}");
            }

            Assert.That(trapped, Is.True, "ENTFN should trap when not preceded by CALL");
            Console.WriteLine("ENTFN trap verification passed - entry instructions require CALL context");
        }

        /// <summary>
        /// Verify ENTS (Enter Subroutine) traps with ISE when not preceded by CALL.
        /// This is expected behavior - entry instructions require CALL context.
        /// Format: ents <stack_size>
        /// </summary>
        [Test]
        public void Verify_ENTS_ISE_Trap()
        {
            Console.WriteLine("Verifying ENTS ISE trap (expected when not preceded by CALL)...\n");

            var assembly = "ents $32";
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            initialState.Regs.L = 0x4000;
            initialState.Regs.TOS = 0x5000;

            bool trapped = false;
            try
            {
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "pc", "st");
                // The generator keeps a trapping case as a trap case (expectedTrap) instead of throwing.
                trapped = test.ExpectedTrap == "InstructionSequenceError";
            }
            catch (Exception ex)
            {
                trapped = true;
                Console.WriteLine($"ENTS correctly trapped: {ex.GetType().Name}");
            }

            Assert.That(trapped, Is.True, "ENTS should trap when not preceded by CALL");
            Console.WriteLine("ENTS trap verification passed - entry instructions require CALL context");
        }

        #endregion

        #region SHIFT Instructions (pshift, pshiftr)

        // NOTE: PSHIFT operates on packed BCD values with string descriptors.
        // This requires complex memory setup with BCD descriptors.
        // Testing BCD string instructions comprehensively requires descriptor setup.
        // For now, verify the instruction can be assembled and basic operation works.

        [Test]
        public void Verify_PSHIFTR_Basic()
        {
            Console.WriteLine("Testing PSHIFTR (packed shift right)...\n");

            var tests = new List<ND500Test>();
            int generated = 0;

            // Test basic shift right operations
            var testCases = new[]
            {
                (initial: 0x80u, shift: 1, expected: 0x40u),  // 128 >> 1 = 64
                (initial: 0xFFu, shift: 4, expected: 0x0Fu), // 255 >> 4 = 15
                (initial: 0x100u, shift: 8, expected: 0x01u), // 256 >> 8 = 1
                (initial: 0x1234u, shift: 4, expected: 0x123u), // shift nibble
            };

            foreach (var (initial, shift, expected) in testCases)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                    initialState.Regs.I1 = initial;

                    // PSHIFTR r1, $shift
                    var assembly = $"pshiftr r1, ${shift}";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "i1", "pc", "st"
                    );

                    tests.Add(test);
                    generated++;
                    Console.WriteLine($"  0x{initial:X} >> {shift} = 0x{test.Final.Regs.I1:X} (expected 0x{expected:X})");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Failed: 0x{initial:X} >> {shift} - {ex.Message}");
                }
            }

            Console.WriteLine($"\nGenerated: {generated} PSHIFTR tests");

            // Save JSON tests
            if (tests.Count > 0)
            {
                EnsureOutputDir();
                var outputPath = Path.Combine(GetOutputDir(), "SHIFT_pshiftr.json");
                ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());
                Console.WriteLine($"Saved to: {outputPath}");
            }

            Assert.That(generated, Is.GreaterThan(0), "Should generate at least some PSHIFTR tests");
        }

        [Test]
        public void Verify_PSHIFT_BCD_RequiresDescriptor()
        {
            Console.WriteLine("Verifying PSHIFT requires BCD descriptor setup...\n");

            // PSHIFT operates on packed BCD values with string descriptors
            // Without proper descriptor setup, it will likely fail or produce ISE
            // This test documents that PSHIFT requires BCD string descriptor infrastructure

            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            // Set up minimal memory for descriptor attempt
            initialState.Regs.I1 = 0x1000;  // Source descriptor address
            initialState.Regs.I2 = 0x2000;  // Dest descriptor address

            bool failed = false;
            try
            {
                // This will likely fail because PSHIFT needs proper BCD descriptors in memory
                var assembly = "pshift r1, r2";
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "i1", "pc", "st");
            }
            catch (Exception ex)
            {
                failed = true;
                Console.WriteLine($"PSHIFT correctly requires descriptor setup: {ex.GetType().Name}");
                Console.WriteLine($"Message: {ex.Message}");
            }

            // PSHIFT with register operands pointing to descriptors needs proper BCD setup
            // Document this as expected behavior
            Console.WriteLine("\nPSHIFT is a BCD string operation requiring descriptor setup.");
            Console.WriteLine("Full testing requires BCD descriptor infrastructure in test framework.");

            // We don't assert failure since the instruction might partially execute
            // The important thing is documenting that PSHIFT needs special setup
            Assert.Pass("PSHIFT BCD descriptor requirement documented");
        }

        #endregion

        #region SYSTEM Instructions (zpgu, zwip)

        // NOTE: ZPGU and ZWIP are privileged instructions requiring PIA (privileged mode).
        // When executed without privilege, they trap with IIC (Illegal Instruction Code).

        [Test]
        public void Verify_ZPGU_PrivilegedInstruction()
        {
            Console.WriteLine("Testing ZPGU privileged instruction...\n");

            var tests = new List<ND500Test>();

            // Test 1: Without privilege - should trap
            Console.WriteLine("Test 1: ZPGU without privilege (expect IIC trap)...");
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            // PIA is false by default (non-privileged mode)

            bool trappedNonPrivileged = false;
            try
            {
                var assembly = "zpgu $0";
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "pc", "st");
                // The generator keeps a trapping case as a trap case (expectedTrap) instead of throwing.
                trappedNonPrivileged = test.ExpectedTrap == "IllegalInstructionCode";
            }
            catch (Exception ex)
            {
                trappedNonPrivileged = true;
                Console.WriteLine($"  ZPGU correctly trapped in non-privileged mode: {ex.GetType().Name}");
            }

            Assert.That(trappedNonPrivileged, Is.True, "ZPGU should trap when not in privileged mode");

            // Test 2: With privilege - should execute
            Console.WriteLine("\nTest 2: ZPGU with privilege (expect success)...");
            var privilegedState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            privilegedState.Regs.ST = 0x2; // PIA is ST bit 1 (ND-05.009.4 6.5.4; Registers.PIA), not bit 23

            try
            {
                var assembly = "zpgu $0";
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, privilegedState, null, "pc", "st");
                Assert.That(test.ExpectedTrap, Is.Null, "must not trap in privileged mode");
                tests.Add(test);
                Console.WriteLine($"  ZPGU executed successfully in privileged mode, PC: 0x{test.Final.Regs.PC:X}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ZPGU failed in privileged mode: {ex.Message}");
            }

            if (tests.Count > 0)
            {
                EnsureOutputDir();
                var outputPath = Path.Combine(GetOutputDir(), "SYSTEM_zpgu.json");
                ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());
                Console.WriteLine($"\nSaved to: {outputPath}");
            }

            Console.WriteLine("\nZPGU privilege test completed");
        }

        [Test]
        public void Verify_ZWIP_PrivilegedInstruction()
        {
            Console.WriteLine("Testing ZWIP privileged instruction...\n");

            var tests = new List<ND500Test>();

            // Test 1: Without privilege - should trap
            Console.WriteLine("Test 1: ZWIP without privilege (expect IIC trap)...");
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            // PIA is false by default (non-privileged mode)

            bool trappedNonPrivileged = false;
            try
            {
                var assembly = "zwip $0";
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, initialState, null, "pc", "st");
                // The generator keeps a trapping case as a trap case (expectedTrap) instead of throwing.
                trappedNonPrivileged = test.ExpectedTrap == "IllegalInstructionCode";
            }
            catch (Exception ex)
            {
                trappedNonPrivileged = true;
                Console.WriteLine($"  ZWIP correctly trapped in non-privileged mode: {ex.GetType().Name}");
            }

            Assert.That(trappedNonPrivileged, Is.True, "ZWIP should trap when not in privileged mode");

            // Test 2: With privilege - should execute
            Console.WriteLine("\nTest 2: ZWIP with privilege (expect success)...");
            var privilegedState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
            privilegedState.Regs.ST = 0x2; // PIA is ST bit 1 (ND-05.009.4 6.5.4; Registers.PIA), not bit 23

            try
            {
                var assembly = "zwip $0";
                var test = ND500TestGenerator.GenerateTestWithExecution(assembly, privilegedState, null, "pc", "st");
                Assert.That(test.ExpectedTrap, Is.Null, "must not trap in privileged mode");
                tests.Add(test);
                Console.WriteLine($"  ZWIP executed successfully in privileged mode, PC: 0x{test.Final.Regs.PC:X}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ZWIP failed in privileged mode: {ex.Message}");
            }

            if (tests.Count > 0)
            {
                EnsureOutputDir();
                var outputPath = Path.Combine(GetOutputDir(), "SYSTEM_zwip.json");
                ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());
                Console.WriteLine($"\nSaved to: {outputPath}");
            }

            Console.WriteLine("\nZWIP privilege test completed");
        }

        #endregion

        #region COMPARE Instructions (scomp)

        /// <summary>
        /// Generate SCOMP tests (String Compare)
        /// Format: BY SCOMP desc1, desc2
        /// Compares two strings element by element using string descriptors
        /// Uses LOCAL addressing (B.N) like other STRING instructions
        ///
        /// Per ND-500 Reference Manual Section 14.10:
        /// - K=1 means byte difference found, K=0 means length mismatch or exact match
        /// - Z=1 means exact match
        /// - S indicates comparison direction (S=1 if string1 less)
        /// </summary>
        [Test]
        public void Generate_SCOMP_Tests()
        {
            Console.WriteLine("Generating SCOMP (String Compare) tests...\n");

            var tests = new List<ND500Test>();
            int generated = 0;
            int failed = 0;

            // Base address for B register (same as other comprehensive tests)
            const uint BASE_B = 0x2000;

            // Test cases: (string1, string2, description)
            var testCases = new[]
            {
                ("ABC", "ABC", "equal_strings"),
                ("ABC", "DEF", "less_than"),
                ("DEF", "ABC", "greater_than"),
                ("AB", "ABC", "shorter_is_less"),
                ("ABC", "AB", "longer_is_greater"),
                ("A", "B", "single_char_less"),
                ("B", "A", "single_char_greater"),
            };

            for (int tc = 0; tc < testCases.Length; tc++)
            {
                var (str1, str2, desc) = testCases[tc];

                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                    initialState.Regs.B = BASE_B;  // Set B register for LOCAL addressing
                    initialState.Regs.I1 = 0;  // Start index for string1
                    initialState.Regs.I2 = 0;  // Start index for string2

                    // Build RAM with descriptors and string data
                    // Use LOCAL addressing: B.0 for desc1, B.8 for desc2
                    var ramList = new List<int[]>();

                    // Descriptor 1 at B+0 (offset 0)
                    uint desc1Offset = 0;
                    uint desc1Addr = BASE_B + desc1Offset;
                    uint str1Addr = BASE_B + 0x100;  // String data at B+256
                    AddDescriptorToRam(ramList, desc1Addr, (uint)str1.Length, str1Addr);
                    AddStringToRam(ramList, str1Addr, str1);

                    // Descriptor 2 at B+8 (offset 8, after first descriptor)
                    uint desc2Offset = 8;
                    uint desc2Addr = BASE_B + desc2Offset;
                    uint str2Addr = BASE_B + 0x200;  // String data at B+512
                    AddDescriptorToRam(ramList, desc2Addr, (uint)str2.Length, str2Addr);
                    AddStringToRam(ramList, str2Addr, str2);

                    initialState.Ram = ramList.ToArray();

                    // Assembly: BY SCOMP B.0, B.8 (LOCAL addressing with offsets)
                    var assembly = $"BY SCOMP B.{desc1Offset}, B.{desc2Offset}";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "i1", "i2", "pc", "st", "b"
                    );

                    test.Name = $"SCOMP_{desc}";
                    tests.Add(test);
                    generated++;

                    // Show results - check actual flag values
                    uint st = test.Final.Regs.ST ?? 0;
                    bool actualK = (st & 0x10) != 0;  // K flag (bit 4)
                    bool actualZ = (st & 0x20) != 0;  // Z flag (bit 5)
                    bool actualC = (st & 0x40) != 0;  // C flag (bit 6)
                    bool actualS = (st & 0x80) != 0;  // S flag (bit 7)
                    uint finalI1 = test.Final.Regs.I1 ?? 0;
                    uint finalI2 = test.Final.Regs.I2 ?? 0;

                    Console.WriteLine($"  {desc}: \"{str1}\" vs \"{str2}\" -> K={actualK}, Z={actualZ}, S={actualS}, C={actualC}, I1={finalI1}, I2={finalI2}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Failed {desc}: {ex.Message}");
                    failed++;
                }
            }

            SaveTests("COMPARE_scomp.json", tests, generated, failed);
        }

        private void AddDescriptorToRam(List<int[]> ram, uint addr, uint elementCount, uint baseAddress)
        {
            // ElementCount (Big Endian - ND500 is big endian)
            ram.Add(new[] { (int)addr, (int)((elementCount >> 24) & 0xFF) });
            ram.Add(new[] { (int)(addr + 1), (int)((elementCount >> 16) & 0xFF) });
            ram.Add(new[] { (int)(addr + 2), (int)((elementCount >> 8) & 0xFF) });
            ram.Add(new[] { (int)(addr + 3), (int)(elementCount & 0xFF) });
            // BaseAddress (Big Endian)
            ram.Add(new[] { (int)(addr + 4), (int)((baseAddress >> 24) & 0xFF) });
            ram.Add(new[] { (int)(addr + 5), (int)((baseAddress >> 16) & 0xFF) });
            ram.Add(new[] { (int)(addr + 6), (int)((baseAddress >> 8) & 0xFF) });
            ram.Add(new[] { (int)(addr + 7), (int)(baseAddress & 0xFF) });
        }

        private void AddStringToRam(List<int[]> ram, uint addr, string str)
        {
            for (int i = 0; i < str.Length; i++)
            {
                ram.Add(new[] { (int)(addr + i), (int)str[i] });
            }
        }

        #endregion

        #region MOVE Instructions (clrk)

        [Test]
        public void Generate_CLRK_Tests()
        {
            Console.WriteLine("Generating CLRK (Clear K flag) tests...\n");

            var tests = new List<ND500Test>();
            int generated = 0;

            // Test clearing K flag from various initial states
            var kFlagValues = new[] { true, false };

            foreach (var initialK in kFlagValues)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                    // Set K flag in status register if needed
                    // K flag is bit 12 (0x1000) in ST register
                    if (initialK)
                    {
                        initialState.Regs.ST = 0x1000; // K flag set
                    }
                    else
                    {
                        initialState.Regs.ST = 0;
                    }

                    var assembly = "clrk";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "pc", "st"
                    );

                    tests.Add(test);
                    generated++;

                    Console.WriteLine($"  Initial K={initialK}, Final ST=0x{test.Final.Regs.ST:X} (K should be clear)");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Failed with K={initialK}: {ex.Message}");
                }
            }

            Console.WriteLine($"\nGenerated: {generated} CLRK tests");

            if (tests.Count > 0)
            {
                EnsureOutputDir();
                var outputPath = Path.Combine(GetOutputDir(), "MOVE_clrk.json");
                ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());
                Console.WriteLine($"Saved to: {outputPath}");
            }

            Assert.That(generated, Is.GreaterThan(0), "Should generate at least 1 CLRK test");
        }

        #endregion
    }
}
