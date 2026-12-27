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
    /// Test generator for CONTROL instruction JSON test suites
    /// Generates tests for NOOP, SETK, CLTE, SETE, etc.
    /// These are simple zero-operand instructions
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Control")]
    public class TestND500_GenerateControlTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";

        /// <summary>
        /// Generate SET1 tests (Set operand to 1)
        /// Format: {prefix} set1 operand
        /// Prefixes: BY, H, W, F, D
        /// </summary>
        [Test]
        public void Generate_SET1_Tests()
        {
            Console.WriteLine("Generating SET1 Tests...\n");

            var tests = new List<ND500Test>();
            var prefixes = new[] { "BY", "H", "W" };
            var registers = new[] { 1, 2, 3 };
            var initialValues = new uint[] { 0x00000000, 0xFFFFFFFF, 0x12345678, 0xAAAAAAAA };

            int generated = 0;
            int failed = 0;

            for (int p = 0; p < prefixes.Length; p++)
            {
                var prefix = prefixes[p];
                for (int r = 0; r < registers.Length; r++)
                {
                    var reg = registers[r];
                    for (int v = 0; v < initialValues.Length; v++)
                    {
                        var initVal = initialValues[v];
                        try
                        {
                            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                            switch (reg)
                            {
                                case 1: initialState.Regs.I1 = initVal; break;
                                case 2: initialState.Regs.I2 = initVal; break;
                                case 3: initialState.Regs.I3 = initVal; break;
                            }

                            var assembly = $"{prefix} set1 i{reg}";

                            var test = ND500TestGenerator.GenerateTestWithExecution(
                                assembly,
                                initialState,
                                null, $"i{reg}", "pc", "st"
                            );

                            test.Name = $"{prefix}_set1_i{reg}_init{initVal:X8}";
                            tests.Add(test);
                            generated++;
                            Console.Write(".");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"\nFailed: {prefix} set1 i{reg} (init=0x{initVal:X}) - {ex.Message}");
                            failed++;
                        }
                    }
                }
            }

            SaveTests("CONTROL_set1.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate TSET tests (Test and Set)
        /// Format: BY tset operand
        /// Atomically tests byte and sets to 0xFF
        /// </summary>
        [Test]
        public void Generate_TSET_Tests()
        {
            Console.WriteLine("Generating TSET Tests...\n");

            // TSET is a MEMORY-only instruction. ND-500 Reference Manual §16.3:
            // "Register and constant operands are illegal, and will cause an illegal operand
            // specifier trap condition." So the corpus exercises the LEGAL byte-in-memory form
            // (B-relative addressing, "BY tset b.<off>"). The illegal register form is covered
            // by a dedicated IOS-trap unit test, not the differential sweep (which has no
            // trap-outcome model). [TSET memory-form corpus 2026-07-25]
            //
            // Semantics validated: lock -> read old byte, set Z from (old==0), set S from
            // old bit7 -> store 0xFF to the byte -> unlock. C/O unaffected.
            var tests = new List<ND500Test>();
            var initialValues = new uint[] { 0x00, 0x01, 0x7F, 0x80, 0xFE, 0xFF };
            // A few distinct B-relative offsets so the effective-address arithmetic is exercised
            // (not just base+0). Base sits well above the instruction bytes at 0x1000.
            var offsets = new uint[] { 0, 4, 16 };
            const uint baseAddress = 0x10000;

            int generated = 0;
            int failed = 0;

            for (int o = 0; o < offsets.Length; o++)
            {
                uint off = offsets[o];
                for (int v = 0; v < initialValues.Length; v++)
                {
                    var initVal = initialValues[v];
                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.B = baseAddress;
                        // Seed the target byte in memory at B+off with the initial lock value.
                        initialState.Ram = new int[][] { new int[] { (int)(baseAddress + off), (int)initVal } };

                        var assembly = $"BY tset b.{off}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            new uint[] { baseAddress + off }, "pc", "st"
                        );

                        test.Name = $"BY_tset_b{off}_init{initVal:X2}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: BY tset b.{off} (init=0x{initVal:X}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            SaveTests("CONTROL_tset.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate SETE tests (Set Trap Enable)
        /// Format: sete bit_number
        /// Sets specified bit in OTE (Own Trap Enable) register
        /// Tests multiple variants:
        /// - OTE1 bits (0-31)
        /// - OTE2 bits (32-63)
        /// - Setting bits with OTE initially clear
        /// - Setting bits with OTE already having some bits set
        /// </summary>
        [Test]
        public void Generate_SETE_Tests()
        {
            Console.WriteLine("Generating SETE Tests...\n");

            var tests = new List<ND500Test>();

            // Test bits in OTE1 (0-31) and OTE2 (32-63)
            var bitNumbers = new uint[] { 0, 1, 7, 11, 15, 16, 20, 31, 32, 40, 48, 63 };
            // Initial OTE values to test
            var initialOteValues = new (uint ote1, uint ote2)[]
            {
                (0x00000000, 0x00000000),  // All clear
                (0xFFFFFFFF, 0x00000000),  // OTE1 all set
                (0x00000000, 0xFFFFFFFF),  // OTE2 all set
                (0x55555555, 0xAAAAAAAA),  // Alternating pattern
            };

            int generated = 0;
            int failed = 0;

            foreach (var bitNum in bitNumbers)
            {
                foreach (var (initOte1, initOte2) in initialOteValues)
                {
                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.OTE1 = initOte1;
                        // ND-05.009.4 16.5/16.6: the bit must be set in TEMM or the instruction
                        // traps IOV; these cases are for the set/clear itself, so TEMM allows every bit.
                        initialState.Regs.TEMM1 = 0xFFFFFFFFu;
                        initialState.Regs.TEMM2 = 0xFFFFFFFFu;
                        initialState.Regs.OTE2 = initOte2;

                        var assembly = $"sete ${bitNum}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "pc", "st", "ote1", "ote2"
                        );

                        test.Name = $"sete_bit{bitNum}_ote1_{initOte1:X8}_ote2_{initOte2:X8}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: sete ${bitNum} (OTE1=0x{initOte1:X8}, OTE2=0x{initOte2:X8}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            // Test using register operand (I1)
            var regBitNumbers = new uint[] { 0, 5, 15, 31, 32, 63 };
            foreach (var bitNum in regBitNumbers)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                    initialState.Regs.I1 = bitNum;
                    initialState.Regs.TEMM1 = 0xFFFFFFFFu; // ND-05.009.4 16.5/16.6, as above
                    initialState.Regs.TEMM2 = 0xFFFFFFFFu;
                    initialState.Regs.OTE1 = 0;
                    initialState.Regs.OTE2 = 0;

                    var assembly = "sete i1";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "pc", "st", "ote1", "ote2", "i1"
                    );

                    test.Name = $"sete_reg_i1_bit{bitNum}";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: sete i1 (bit={bitNum}) - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("CONTROL_sete.json", tests, generated, failed);
        }

        /// <summary>
        /// Generate CLTE tests (Clear Trap Enable)
        /// Format: clte bit_number
        /// Clears specified bit in OTE (Own Trap Enable) register
        /// Tests multiple variants:
        /// - OTE1 bits (0-31)
        /// - OTE2 bits (32-63)
        /// - Clearing bits with OTE initially all set
        /// - Clearing bits with OTE having specific patterns
        /// </summary>
        [Test]
        public void Generate_CLTE_Tests()
        {
            Console.WriteLine("Generating CLTE Tests...\n");

            var tests = new List<ND500Test>();

            // Test bits in OTE1 (0-31) and OTE2 (32-63)
            var bitNumbers = new uint[] { 0, 1, 7, 11, 15, 16, 20, 31, 32, 40, 48, 63 };
            // Initial OTE values to test
            var initialOteValues = new (uint ote1, uint ote2)[]
            {
                (0xFFFFFFFF, 0xFFFFFFFF),  // All set
                (0xFFFFFFFF, 0x00000000),  // OTE1 all set
                (0x00000000, 0xFFFFFFFF),  // OTE2 all set
                (0xAAAAAAAA, 0x55555555),  // Alternating pattern
                (0x00000001, 0x00000000),  // Only bit 0 set
                (0x00000000, 0x00000001),  // Only bit 32 set
            };

            int generated = 0;
            int failed = 0;

            foreach (var bitNum in bitNumbers)
            {
                foreach (var (initOte1, initOte2) in initialOteValues)
                {
                    try
                    {
                        var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                        initialState.Regs.OTE1 = initOte1;
                        // ND-05.009.4 16.5/16.6: the bit must be set in TEMM or the instruction
                        // traps IOV; these cases are for the set/clear itself, so TEMM allows every bit.
                        initialState.Regs.TEMM1 = 0xFFFFFFFFu;
                        initialState.Regs.TEMM2 = 0xFFFFFFFFu;
                        initialState.Regs.OTE2 = initOte2;

                        var assembly = $"clte ${bitNum}";

                        var test = ND500TestGenerator.GenerateTestWithExecution(
                            assembly,
                            initialState,
                            null, "pc", "st", "ote1", "ote2"
                        );

                        test.Name = $"clte_bit{bitNum}_ote1_{initOte1:X8}_ote2_{initOte2:X8}";
                        tests.Add(test);
                        generated++;
                        Console.Write(".");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"\nFailed: clte ${bitNum} (OTE1=0x{initOte1:X8}, OTE2=0x{initOte2:X8}) - {ex.Message}");
                        failed++;
                    }
                }
            }

            // Test using register operand (I1)
            var regBitNumbers = new uint[] { 0, 5, 15, 31, 32, 63 };
            foreach (var bitNum in regBitNumbers)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                    initialState.Regs.I1 = bitNum;
                    initialState.Regs.TEMM1 = 0xFFFFFFFFu; // ND-05.009.4 16.5/16.6, as above
                    initialState.Regs.TEMM2 = 0xFFFFFFFFu;
                    initialState.Regs.OTE1 = 0xFFFFFFFF;
                    initialState.Regs.OTE2 = 0xFFFFFFFF;

                    var assembly = "clte i1";

                    var test = ND500TestGenerator.GenerateTestWithExecution(
                        assembly,
                        initialState,
                        null, "pc", "st", "ote1", "ote2", "i1"
                    );

                    test.Name = $"clte_reg_i1_bit{bitNum}";
                    tests.Add(test);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: clte i1 (bit={bitNum}) - {ex.Message}");
                    failed++;
                }
            }

            // Test SETE then CLTE sequence (set bit, then clear it)
            var sequenceBits = new uint[] { 0, 15, 31, 32, 63 };
            foreach (var bitNum in sequenceBits)
            {
                try
                {
                    var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                    initialState.Regs.OTE1 = 0;
                    initialState.Regs.OTE2 = 0;

                    // First set the bit
                    var seteTest = ND500TestGenerator.GenerateTestWithExecution(
                        $"sete ${bitNum}",
                        initialState,
                        null, "pc", "st", "ote1", "ote2"
                    );
                    seteTest.Name = $"sete_clte_sequence_set_bit{bitNum}";
                    tests.Add(seteTest);
                    generated++;

                    // Then clear the bit (using expected final state from SETE as initial)
                    var clteInitState = ND500TestGenerator.CreateInitialState(pc: 0x1000);
                    if (bitNum < 32)
                        clteInitState.Regs.OTE1 = 1U << (int)bitNum;
                    else
                        clteInitState.Regs.OTE2 = 1U << (int)(bitNum - 32);

                    var clteTest = ND500TestGenerator.GenerateTestWithExecution(
                        $"clte ${bitNum}",
                        clteInitState,
                        null, "pc", "st", "ote1", "ote2"
                    );
                    clteTest.Name = $"sete_clte_sequence_clear_bit{bitNum}";
                    tests.Add(clteTest);
                    generated++;
                    Console.Write(".");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\nFailed: sete/clte sequence bit{bitNum} - {ex.Message}");
                    failed++;
                }
            }

            SaveTests("CONTROL_clte.json", tests, generated, failed);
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
    }
}
