//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Test generator for BITFIELD instruction JSON test suites
    /// Generates tests for GETB, PUTB, GETBI, PUTBI, SETBI, CLEBI, GETBF, PUTBF
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Bitfield")]
    public class TestND500_GenerateBitfieldTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate tests for GETBI instruction (Get Bit Indexed)
        /// Syntax: BYn getbi source, bit_position
        /// Extracts a single bit from source at bit_position and stores in destination
        /// </summary>
        [Test]
        public void Generate_GETBI_Tests()
        {
            Console.WriteLine("Generating GETBI (Get Bit Indexed) Tests...\n");

            var tests = new List<ND500Test>();

            // Test different data types
            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };

            // Test various bit positions
            var bitPositions = new[] { 0u, 1u, 7u, 15u, 31u };

            // Test values with different bit patterns
            var testValues = new[] { 0x00u, 0xFFu, 0xAAu, 0x55u, 0x0Fu, 0xF0u };

            int generated = 0;
            int failed = 0;

            for (int t = 0; t < dataTypes.Length; t++)
            {
                var type = dataTypes[t];
                var typeAsm = type; // Assembler expects uppercase
                int maxBits = type == "BY" ? 8 : type == "H" ? 16 : 32;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];

                    for (int v = 0; v < testValues.Length; v++)
                    {
                        var value = testValues[v];

                        for (int b = 0; b < bitPositions.Length; b++)
                        {
                            var bitPos = bitPositions[b];

                            // Skip bit positions that exceed data type size
                            if (bitPos >= maxBits)
                                continue;

                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                // Set source register with test value
                                switch (reg)
                                {
                                    case 1: initialState.Regs.I1 = value; break;
                                    case 2: initialState.Regs.I2 = value; break;
                                    case 3: initialState.Regs.I3 = value; break;
                                }

                                // GETBI: BY1 getbi i1, bit_position (type+reg prefix, register operand for source)
                                var assembly = $"{typeAsm}{reg} getbi i{reg}, ${bitPos}";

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
                                Console.WriteLine($"\nFailed: {type}{reg} getbi {type}{reg}, ${bitPos} (value=0x{value:X}) - {ex.Message}");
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
            var outputPath = Path.Combine(GetOutputDir(), "bitfield_getbi.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {Path.GetFullPath(outputPath)}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
            Assert.That(tests.Count, Is.EqualTo(generated));
        }

        /// <summary>
        /// Generate tests for PUTBI instruction (Put Bit Indexed)
        /// Syntax: BYn putbi bit_value, bit_position
        /// Sets a single bit in destination at bit_position to bit_value
        /// </summary>
        [Test]
        public void Generate_PUTBI_Tests()
        {
            Console.WriteLine("Generating PUTBI (Put Bit Indexed) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };
            var bitPositions = new[] { 0u, 1u, 7u, 15u, 31u };
            var bitValues = new[] { 0u, 1u }; // 0 = clear bit, 1 = set bit

            // Initial register values with various patterns
            var initialValues = new[] { 0x00u, 0xFFu, 0xAAu, 0x55u };

            int generated = 0;
            int failed = 0;

            for (int t = 0; t < dataTypes.Length; t++)
            {
                var type = dataTypes[t];
                var typeAsm = type; // Assembler expects uppercase
                int maxBits = type == "BY" ? 8 : type == "H" ? 16 : 32;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];

                    for (int iv = 0; iv < initialValues.Length; iv++)
                    {
                        var initVal = initialValues[iv];

                        for (int bv = 0; bv < bitValues.Length; bv++)
                        {
                            var bitVal = bitValues[bv];

                            for (int bp = 0; bp < bitPositions.Length; bp++)
                            {
                                var bitPos = bitPositions[bp];

                                if (bitPos >= maxBits)
                                    continue;

                                try
                                {
                                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                    // Set initial register value
                                    // PUTBI uses bit 0 of the register as the bit value to put
                                    switch (reg)
                                    {
                                        case 1: initialState.Regs.I1 = initVal | bitVal; break;
                                        case 2: initialState.Regs.I2 = initVal | bitVal; break;
                                        case 3: initialState.Regs.I3 = initVal | bitVal; break;
                                    }

                                    // PUTBI: BY1 putbi i1, bit_position (type+reg prefix, register operand for dest)
                                    var assembly = $"{typeAsm}{reg} putbi i{reg}, ${bitPos}";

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
                                    Console.WriteLine($"\nFailed: {type}{reg} putbi {type}{reg}, ${bitPos} (init=0x{initVal:X}, bit={bitVal}) - {ex.Message}");
                                    failed++;
                                }
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "bitfield_putbi.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {Path.GetFullPath(outputPath)}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate tests for SETBI instruction (Set Bit Indexed)
        /// Syntax: BYn setbi bit_position
        /// Sets (to 1) a single bit at bit_position
        /// </summary>
        [Test]
        public void Generate_SETBI_Tests()
        {
            Console.WriteLine("Generating SETBI (Set Bit Indexed) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };
            var bitPositions = new[] { 0u, 1u, 7u, 15u, 31u };
            var initialValues = new[] { 0x00u, 0xFFu, 0xAAu, 0x55u };

            int generated = 0;
            int failed = 0;

            for (int t = 0; t < dataTypes.Length; t++)
            {
                var type = dataTypes[t];
                var typeAsm = type; // Assembler expects uppercase
                int maxBits = type == "BY" ? 8 : type == "H" ? 16 : 32;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];

                    for (int iv = 0; iv < initialValues.Length; iv++)
                    {
                        var initVal = initialValues[iv];

                        for (int bp = 0; bp < bitPositions.Length; bp++)
                        {
                            var bitPos = bitPositions[bp];

                            if (bitPos >= maxBits)
                                continue;

                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                switch (reg)
                                {
                                    case 1: initialState.Regs.I1 = initVal; break;
                                    case 2: initialState.Regs.I2 = initVal; break;
                                    case 3: initialState.Regs.I3 = initVal; break;
                                }

                                // SETBI: BY setbi i1, bit_position (type prefix only, register as operand)
                                var assembly = $"{typeAsm} setbi i{reg}, ${bitPos}";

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
                                Console.WriteLine($"\nFailed: {type}{reg} setbi ${bitPos} (init=0x{initVal:X}) - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "bitfield_setbi.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {Path.GetFullPath(outputPath)}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate tests for CLEBI instruction (Clear Bit Indexed)
        /// Syntax: BYn clebi bit_position
        /// Clears (to 0) a single bit at bit_position
        /// </summary>
        [Test]
        public void Generate_CLEBI_Tests()
        {
            Console.WriteLine("Generating CLEBI (Clear Bit Indexed) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };
            var bitPositions = new[] { 0u, 1u, 7u, 15u, 31u };
            var initialValues = new[] { 0x00u, 0xFFu, 0xAAu, 0x55u };

            int generated = 0;
            int failed = 0;

            for (int t = 0; t < dataTypes.Length; t++)
            {
                var type = dataTypes[t];
                var typeAsm = type; // Assembler expects uppercase
                int maxBits = type == "BY" ? 8 : type == "H" ? 16 : 32;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];

                    for (int iv = 0; iv < initialValues.Length; iv++)
                    {
                        var initVal = initialValues[iv];

                        for (int bp = 0; bp < bitPositions.Length; bp++)
                        {
                            var bitPos = bitPositions[bp];

                            if (bitPos >= maxBits)
                                continue;

                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                switch (reg)
                                {
                                    case 1: initialState.Regs.I1 = initVal; break;
                                    case 2: initialState.Regs.I2 = initVal; break;
                                    case 3: initialState.Regs.I3 = initVal; break;
                                }

                                // CLEBI: BY clebi i1, bit_position (type prefix only, register as operand)
                                var assembly = $"{typeAsm} clebi i{reg}, ${bitPos}";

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
                                Console.WriteLine($"\nFailed: {type}{reg} clebi ${bitPos} (init=0x{initVal:X}) - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "bitfield_clebi.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {Path.GetFullPath(outputPath)}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate tests for GETBF instruction (Get Bit Field)
        /// Syntax: BYn getbf source, start_bit, width
        /// Extracts a bit field from source starting at start_bit with given width
        /// </summary>
        [Test]
        public void Generate_GETBF_Tests()
        {
            Console.WriteLine("Generating GETBF (Get Bit Field) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2 };

            // Test various bit field positions and widths
            var bitFieldSpecs = new[]
            {
                (start: 0u, width: 1u),
                (start: 0u, width: 4u),
                (start: 0u, width: 8u),
                (start: 4u, width: 4u),
                (start: 8u, width: 8u),
                (start: 12u, width: 4u),
                (start: 16u, width: 8u),
                (start: 24u, width: 8u)
            };

            var testValues = new[] { 0x00u, 0xFFu, 0x12345678u, 0xAAAAAAAAu, 0x55555555u };

            int generated = 0;
            int failed = 0;

            for (int t = 0; t < dataTypes.Length; t++)
            {
                var type = dataTypes[t];
                var typeAsm = type; // Assembler expects uppercase
                int maxBits = type == "BY" ? 8 : type == "H" ? 16 : 32;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];

                    for (int v = 0; v < testValues.Length; v++)
                    {
                        var value = testValues[v];

                        for (int s = 0; s < bitFieldSpecs.Length; s++)
                        {
                            var (start, width) = bitFieldSpecs[s];

                            // Skip if bit field exceeds data type size
                            if (start + width > maxBits)
                                continue;

                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                switch (reg)
                                {
                                    case 1: initialState.Regs.I1 = value; break;
                                    case 2: initialState.Regs.I2 = value; break;
                                }

                                // GETBF: BY1 getbf i1, start_bit, width (type+reg prefix, register operand for source)
                                var assembly = $"{typeAsm}{reg} getbf i{reg}, ${start}, ${width}";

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
                                Console.WriteLine($"\nFailed: {type}{reg} getbf {type}{reg}, ${start}, ${width} (value=0x{value:X}) - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "bitfield_getbf.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {Path.GetFullPath(outputPath)}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
        }

        /// <summary>
        /// Generate tests for PUTBF instruction (Put Bit Field)
        /// Syntax: BYn putbf value, start_bit, width
        /// Inserts a bit field value into destination starting at start_bit with given width
        /// </summary>
        [Test]
        public void Generate_PUTBF_Tests()
        {
            Console.WriteLine("Generating PUTBF (Put Bit Field) Tests...\n");

            var tests = new List<ND500Test>();

            var dataTypes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2 };

            var bitFieldSpecs = new[]
            {
                (start: 0u, width: 1u, value: 0x1u),
                (start: 0u, width: 4u, value: 0xFu),
                (start: 4u, width: 4u, value: 0xAu),
                (start: 8u, width: 8u, value: 0x55u),
                (start: 12u, width: 4u, value: 0x5u),
                (start: 16u, width: 8u, value: 0xAAu),
                (start: 24u, width: 8u, value: 0xFFu)
            };

            var initialValues = new[] { 0x00u, 0xFFFFFFFFu, 0xAAAAAAAAu };

            int generated = 0;
            int failed = 0;

            for (int t = 0; t < dataTypes.Length; t++)
            {
                var type = dataTypes[t];
                var typeAsm = type; // Assembler expects uppercase
                int maxBits = type == "BY" ? 8 : type == "H" ? 16 : 32;

                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];

                    for (int iv = 0; iv < initialValues.Length; iv++)
                    {
                        var initVal = initialValues[iv];

                        for (int s = 0; s < bitFieldSpecs.Length; s++)
                        {
                            var (start, width, value) = bitFieldSpecs[s];

                            if (start + width > maxBits)
                                continue;

                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                // PUTBF: Prefix register contains VALUE to insert
                                // First operand is DESTINATION (writable register)
                                // Use different register for destination than prefix
                                var destReg = reg == 1 ? 2 : 1;

                                switch (reg)
                                {
                                    case 1:
                                        initialState.Regs.I1 = value;    // Source: value to insert
                                        initialState.Regs.I2 = initVal;  // Destination: initial value
                                        break;
                                    case 2:
                                        initialState.Regs.I2 = value;    // Source: value to insert
                                        initialState.Regs.I1 = initVal;  // Destination: initial value
                                        break;
                                }

                                // PUTBF: tn PUTBF <dest>,<startBit>,<width>
                                var assembly = $"{typeAsm}{reg} putbf I{destReg},${start},${width}";

                                var test = ND500TestGenerator.GenerateTestWithExecution(
                                    assembly,
                                    initialState,
                                    null, $"i{destReg}", "pc", "st"
                                );

                                tests.Add(test);
                                generated++;
                                Console.Write(".");
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"\nFailed: {type}{reg} putbf ${value}, ${start}, ${width} (init=0x{initVal:X}) - {ex.Message}");
                                failed++;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"\n\nGenerated: {generated} tests");
            Console.WriteLine($"Failed: {failed} tests");

            EnsureOutputDir();
            var outputPath = Path.Combine(GetOutputDir(), "bitfield_putbf.json");
            ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

            Console.WriteLine($"Saved to: {Path.GetFullPath(outputPath)}");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / 1024} KB");

            Assert.That(generated, Is.GreaterThan(10), "Should generate at least 10 tests");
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
    }
}
