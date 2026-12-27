//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    public class TestND500_InstructionMetadata
    {
        private JObject _instructionsData;
        private List<JObject> _instructions;

        [OneTimeSetUp]
        public void LoadInstructionsMetadata()
        {
            string jsonPath = "E:\\Dev\\Repos\\Ronny\\RetroCore\\Emulated.HW\\ND\\CPU\\ND500\\Instructions\\instructions.json";

            Assert.That(File.Exists(jsonPath), Is.True, $"instructions.json not found at {jsonPath}");

            string jsonContent = File.ReadAllText(jsonPath);
            _instructionsData = JObject.Parse(jsonContent);
            _instructions = _instructionsData["instructions"].ToObject<List<JObject>>();

            Console.WriteLine($"Loaded {_instructions.Count} instruction variants from metadata");
        }

        [Test]
        public void All_Instructions_Have_Required_Fields()
        {
            var missingFields = new List<string>();

            foreach (var instr in _instructions)
            {
                string mnemonic = instr["mnemonic"]?.ToString() ?? "<unknown>";

                // Check required fields
                if (string.IsNullOrEmpty(instr["mnemonic"]?.ToString()))
                    missingFields.Add($"Instruction missing 'mnemonic'");

                if (string.IsNullOrEmpty(instr["opcode"]?.ToString()))
                    missingFields.Add($"{mnemonic}: missing 'opcode'");

                if (string.IsNullOrEmpty(instr["functionName"]?.ToString()))
                    missingFields.Add($"{mnemonic}: missing 'functionName'");

                if (string.IsNullOrEmpty(instr["class"]?.ToString()))
                    missingFields.Add($"{mnemonic}: missing 'class'");

                if (instr["operandCount"] == null)
                    missingFields.Add($"{mnemonic}: missing 'operandCount'");
            }

            if (missingFields.Count > 0)
            {
                Console.WriteLine($"Found {missingFields.Count} missing fields:");
                foreach (var msg in missingFields.Take(20))
                    Console.WriteLine($"  - {msg}");
                if (missingFields.Count > 20)
                    Console.WriteLine($"  ... and {missingFields.Count - 20} more");
            }

            Assert.That(missingFields, Is.Empty, $"{missingFields.Count} instructions have missing required fields");
        }

        /// <summary>
        /// Verifies that all instruction definitions are unique based on opcode + variantNumber.
        ///
        /// ND500 instructions can share the same opcode but differ in their variantNumber.
        /// The variantNumber distinguishes variants of the same instruction that handle
        /// different data types or operand sizes. For example:
        ///
        ///   opcode 0x0094 "neg" variantNumber=3  -> negates BY (byte) operand
        ///   opcode 0x0094 "neg" variantNumber=4  -> negates H (halfword) operand
        ///   opcode 0x0094 "neg" variantNumber=5  -> negates W (word) operand
        ///
        /// The CPU uses additional context (prefix bytes, operand encoding) to determine
        /// which variant to execute at runtime. In the instruction metadata, the combination
        /// of opcode + variantNumber must be unique to properly identify each variant.
        /// </summary>
        [Test]
        public void All_Opcode_Variant_Combinations_Are_Unique()
        {
            var duplicateGroups = _instructions
                .GroupBy(i => $"{i["opcode"]?.ToString()}_{i["variantNumber"]?.ToString() ?? "0"}")
                .Where(g => g.Count() > 1)
                .ToList();

            if (duplicateGroups.Count > 0)
            {
                Console.WriteLine($"Found {duplicateGroups.Count} duplicate opcode+variant combinations:");
                foreach (var group in duplicateGroups.Take(10))
                {
                    var mnemonics = string.Join(", ", group.Select(i => i["mnemonic"]?.ToString()));
                    Console.WriteLine($"  {group.Key}: {mnemonics}");
                }
            }

            Assert.That(duplicateGroups, Is.Empty, $"{duplicateGroups.Count} opcode+variant combinations are duplicated");
        }

        [Test]
        public void All_241_Instruction_Families_Are_Present()
        {
            // Group by family (class + mnemonic)
            var families = _instructions
                .GroupBy(i => $"{i["class"]?.ToString()}_{i["mnemonic"]?.ToString()}")
                .ToList();

            Console.WriteLine($"Found {families.Count} unique instruction families");

            // Log families by class
            var byClass = families.GroupBy(f => f.Key.Split('_')[0]);
            foreach (var classGroup in byClass.OrderBy(g => g.Key))
            {
                Console.WriteLine($"  {classGroup.Key}: {classGroup.Count()} families");
            }

            Assert.That(families.Count, Is.EqualTo(241),
                $"Expected 241 instruction families, found {families.Count}");
        }

        [Test]
        public void All_Instruction_Classes_Are_Valid()
        {
            var validClasses = new HashSet<string>
            {
                "MOVE", "ARITHMETIC", "LOGICAL", "SHIFT", "COMPARE",
                "BRANCH", "CALL", "CONTROL", "SYSTEM", "BITFIELD",
                "STRING", "FLOAT_MATH", "IO"
            };

            var invalidClasses = _instructions
                .Select(i => i["class"]?.ToString())
                .Where(c => !string.IsNullOrEmpty(c) && !validClasses.Contains(c))
                .Distinct()
                .ToList();

            if (invalidClasses.Count > 0)
            {
                Console.WriteLine($"Found {invalidClasses.Count} invalid classes:");
                foreach (var className in invalidClasses)
                    Console.WriteLine($"  - {className}");
            }

            Assert.That(invalidClasses, Is.Empty,
                $"Found {invalidClasses.Count} invalid instruction classes");
        }

        [Test]
        public void All_Instructions_Have_Valid_OperandCount()
        {
            var invalidOperandCounts = _instructions
                .Where(i =>
                {
                    var opCount = i["operandCount"]?.ToObject<int>() ?? -1;
                    return opCount < 0 || opCount > 4;
                })
                .ToList();

            if (invalidOperandCounts.Count > 0)
            {
                Console.WriteLine($"Found {invalidOperandCounts.Count} instructions with invalid operandCount:");
                foreach (var instr in invalidOperandCounts.Take(10))
                {
                    var mnemonic = instr["mnemonic"]?.ToString();
                    var opCount = instr["operandCount"];
                    Console.WriteLine($"  - {mnemonic}: {opCount}");
                }
            }

            Assert.That(invalidOperandCounts, Is.Empty,
                $"{invalidOperandCounts.Count} instructions have invalid operandCount (must be 0-4)");
        }

        [Test]
        public void Prefix_Notation_Is_Consistent()
        {
            // Instructions should have either NONE or explicit prefixes, not both
            var inconsistent = _instructions
                .Where(i =>
                {
                    var prefixes = i["prefixes"]?.ToString() ?? "";
                    return prefixes.Contains("NONE") &&
                           (prefixes.Contains("InstructionPrefixes.BY") ||
                            prefixes.Contains("InstructionPrefixes.H") ||
                            prefixes.Contains("InstructionPrefixes.W") ||
                            prefixes.Contains("InstructionPrefixes.F") ||
                            prefixes.Contains("InstructionPrefixes.D"));
                })
                .ToList();

            if (inconsistent.Count > 0)
            {
                Console.WriteLine($"Found {inconsistent.Count} instructions with inconsistent PREFIX notation:");
                foreach (var instr in inconsistent.Take(10))
                {
                    var mnemonic = instr["mnemonic"]?.ToString();
                    var prefixes = instr["prefixes"]?.ToString();
                    Console.WriteLine($"  - {mnemonic}: {prefixes}");
                }
            }

            Assert.That(inconsistent, Is.Empty,
                $"{inconsistent.Count} instructions have inconsistent PREFIX notation");
        }

        [Test]
        public void Generate_Coverage_Statistics()
        {
            // Group by class
            var byClass = _instructions
                .GroupBy(i => i["class"]?.ToString())
                .OrderBy(g => g.Key)
                .ToList();

            Console.WriteLine("\n=== Instruction Coverage by Class ===");
            Console.WriteLine($"{"Class",-15} | {"Variants",8} | {"Families",8}");
            Console.WriteLine(new string('-', 50));

            int totalVariants = 0;
            int totalFamilies = 0;

            foreach (var classGroup in byClass)
            {
                var variants = classGroup.Count();
                var families = classGroup.GroupBy(i => i["mnemonic"]?.ToString()).Count();

                totalVariants += variants;
                totalFamilies += families;

                Console.WriteLine($"{classGroup.Key,-15} | {variants,8} | {families,8}");
            }

            Console.WriteLine(new string('-', 50));
            Console.WriteLine($"{"TOTAL",-15} | {totalVariants,8} | {totalFamilies,8}");
            Console.WriteLine();

            Assert.Pass($"Metadata validation complete: {totalFamilies} families, {totalVariants} variants");
        }
    }
}
