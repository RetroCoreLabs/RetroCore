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
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Comprehensive test generator for ALL ND-500 instructions
    /// Reads instructions.json and generates tests for every instruction
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("AllInstructions")]
    public class TestND500_GenerateAllTests
    {
        private const string OUTPUT_DIR = "Instructions/JsonTests";
        private const string INSTRUCTIONS_JSON = "E:\\Dev\\Repos\\Ronny\\RetroCore\\Emulated.HW\\ND\\CPU\\ND500\\Instructions\\instructions.json";

        [Test]
        public void Generate_All_Instruction_Tests()
        {
            Console.WriteLine("Generating tests for ALL ND-500 instructions from instructions.json...\n");

            // Read instructions.json
            string jsonContent = File.ReadAllText(INSTRUCTIONS_JSON);
            var root = JObject.Parse(jsonContent);
            var instructions = root["instructions"] as JArray;

            // Group by mnemonic
            var byMnemonic = new Dictionary<string, List<JObject>>();

            foreach (var instr in instructions)
            {
                var mnemonic = instr["mnemonic"]?.ToString();
                if (string.IsNullOrEmpty(mnemonic)) continue;

                if (!byMnemonic.ContainsKey(mnemonic))
                    byMnemonic[mnemonic] = new List<JObject>();

                byMnemonic[mnemonic].Add((JObject)instr);
            }

            Console.WriteLine($"Found {byMnemonic.Count} unique mnemonics");
            Console.WriteLine($"Total instruction variants: {instructions.Count}\n");

            // Generate tests for each mnemonic
            int totalGenerated = 0;
            int totalFailed = 0;
            int filesCreated = 0;

            var dataTypes = new[] { "by", "h", "w" };
            var registers = new[] { 1, 2, 3 };
            var testValues = new[] { 0u, 1u, 5u, 10u, 0xFFu, 0x1234u };

            foreach (var kvp in byMnemonic)
            {
                string mnemonic = kvp.Key;
                var variants = kvp.Value;
                var firstVariant = variants[0];

                string category = firstVariant["class"]?.ToString() ?? "UNKNOWN";
                int operandCount = firstVariant["operandCount"]?.Value<int>() ?? 0;

                // Skip FLOAT_MATH for now as requested
                if (category == "FLOAT_MATH")
                {
                    Console.WriteLine($"Skipping {mnemonic} (FLOAT_MATH - low priority)");
                    continue;
                }

                Console.Write($"Generating {mnemonic} ({category}, {operandCount} operands)... ");

                var tests = new List<ND500Test>();
                int generated = 0;
                int failed = 0;

                // Generate basic test cases based on operand count
                for (int dt = 0; dt < dataTypes.Length; dt++)
                {
                    string dataType = dataTypes[dt];

                    for (int r = 0; r < registers.Length && r < 2; r++) // Limit to 2 registers per type
                    {
                        int reg = registers[r];

                        for (int v = 0; v < testValues.Length && v < 3; v++) // Limit to 3 values
                        {
                            uint value = testValues[v];

                            try
                            {
                                var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

                                // Set initial register values
                                initialState.Regs.I1 = 100;
                                initialState.Regs.I2 = 200;
                                initialState.Regs.I3 = 300;

                                string assembly = GenerateAssembly(mnemonic, dataType, reg, value, operandCount);

                                if (string.IsNullOrEmpty(assembly))
                                {
                                    failed++;
                                    continue;
                                }

                                var test = ND500TestGenerator.GenerateTestWithExecution(
                                    assembly,
                                    initialState,
                                    null, "i1", "i2", "i3", "pc", "st"
                                );

                                tests.Add(test);
                                generated++;
                            }
                            catch (Exception ex)
                            {
                                // Silently count failures
                                failed++;
                            }
                        }
                    }
                }

                Console.WriteLine($"{generated} tests, {failed} failed");

                // Save to JSON
                if (tests.Count > 0)
                {
                    EnsureOutputDir();
                    // Sanitize filename - remove invalid characters
                    string safeMnemonic = mnemonic.Replace("<", "lt").Replace(">", "gt").Replace(":", "_").Replace("/", "_div_").Replace("*", "_mul_").Replace("+", "_add_").Replace("-", "_sub_");
                    string fileName = $"{category.ToLower()}_{safeMnemonic}.json";
                    var outputPath = Path.Combine(GetOutputDir(), fileName);
                    ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());
                    filesCreated++;
                }

                totalGenerated += generated;
                totalFailed += failed;
            }

            Console.WriteLine($"\n========================================");
            Console.WriteLine($"SUMMARY:");
            Console.WriteLine($"  Mnemonics processed: {byMnemonic.Count}");
            Console.WriteLine($"  JSON files created: {filesCreated}");
            Console.WriteLine($"  Total tests generated: {totalGenerated}");
            Console.WriteLine($"  Total failures: {totalFailed}");
            Console.WriteLine($"  Success rate: {(totalGenerated * 100.0 / Math.Max(totalGenerated + totalFailed, 1)):F1}%");
            Console.WriteLine($"========================================\n");

            Assert.That(filesCreated, Is.GreaterThan(0), "Should create at least 1 JSON file");
            Assert.That(totalGenerated, Is.GreaterThan(0), "Should generate at least 1 test");
        }

        private string GenerateAssembly(string mnemonic, string dataType, int reg, uint value, int operandCount)
        {
            // Generate assembly based on instruction pattern
            string regName = $"{dataType}{reg}";

            switch (operandCount)
            {
                case 0:
                    // No operands (e.g., ret, nop)
                    return mnemonic;

                case 1:
                    // Single operand instructions
                    if (mnemonic == ":=")
                        return $"{regName} := ${value}";
                    else if (mnemonic == "inv" || mnemonic == "invc" || mnemonic == "clr")
                        return $"{regName} {mnemonic}";
                    else if (mnemonic.StartsWith("if"))
                        return $"{mnemonic} 0x1100"; // Branch with target
                    else if (mnemonic == "go")
                        return "go 0x1100";
                    else if (mnemonic == "call")
                        return "call 0x2000";
                    else
                        return $"{mnemonic} {regName}";

                case 2:
                    // Two operand instructions
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{regName} {mnemonic} ${value}";
                    else if (mnemonic == "*" || mnemonic == "/")
                        return $"{regName} {mnemonic} ${value}";
                    else if (mnemonic == "shl" || mnemonic == "shr" || mnemonic == "sha")
                        return $"{regName} {mnemonic} {regName}, $1";
                    else if (mnemonic == "getbi" || mnemonic == "getbf")
                        return $"{regName} {mnemonic} {regName}, $1";
                    else if (mnemonic == "setbi" || mnemonic == "clebi")
                        return $"{regName} {mnemonic} {regName}, $1";
                    else if (mnemonic == "putbi")
                        return $"{regName} {mnemonic} {regName}, $1";
                    else if (mnemonic.StartsWith("smove") || mnemonic.StartsWith("scmp"))
                        return $"{mnemonic} {regName}, {regName}";
                    else
                        return $"{regName} {mnemonic} ${value}";

                case 3:
                    // Three operand instructions
                    if (mnemonic == "getbf")
                        return $"{regName} {mnemonic} {regName}, $0, $8";
                    else if (mnemonic == "putbf")
                        // PUTBF: prefix register contains VALUE, first operand is DESTINATION (writable)
                        // Use I2 as destination when prefix is reg 1, I1 when prefix is other
                        return $"{regName} {mnemonic} I{(reg == 1 ? 2 : 1)}, $0, $8";
                    else
                        return $"{mnemonic} {regName}, ${value}, ${value}";

                default:
                    return null;
            }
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
