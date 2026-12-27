//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for STRING instruction class
    /// SMOVE - String move
    /// SMOVN - String move numeric
    /// SFILL - String fill
    /// SCOMP - String compare
    /// SSUBST - Substring
    /// SMVWH, SMVUN, SMVTR, SMVTU - String move variants
    /// </summary>
    public class ComprehensiveStringGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "STRING";

        private const int SIZE_STRING = 2;

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "smove":
                    scenarios.AddRange(GenerateSmoveScenarios(variant, dataType));
                    break;
                case "smovn":
                    scenarios.AddRange(GenerateSmovnScenarios(variant, dataType));
                    break;
                case "sfill":
                    scenarios.AddRange(GenerateSfillScenarios(variant, dataType));
                    break;
                case "scomp":
                    scenarios.AddRange(GenerateScompScenarios(variant, dataType));
                    break;
                case "smvwh":
                case "smvun":
                case "smvtr":
                case "smvtu":
                    scenarios.AddRange(GenerateSmvVariantScenarios(variant, dataType, mnemonic));
                    break;
                case "ssubst":
                    scenarios.AddRange(GenerateSsubstScenarios(variant, dataType));
                    break;

                // Additional string instructions
                case "sfilln":
                    scenarios.AddRange(GenerateSfillnScenarios(variant, dataType));
                    break;
                case "sscan":
                    scenarios.AddRange(GenerateSscanScenarios(variant, dataType));
                    break;
                case "sskip":
                    scenarios.AddRange(GenerateSskipScenarios(variant, dataType));
                    break;
                case "sspan":
                    scenarios.AddRange(GenerateSspanScenarios(variant, dataType));
                    break;
                case "sspar":
                    scenarios.AddRange(GenerateSsparScenarios(variant, dataType));
                    break;
                case "smatch":
                    scenarios.AddRange(GenerateSmatchScenarios(variant, dataType));
                    break;
                case "schpar":
                    scenarios.AddRange(GenerateSchparScenarios(variant, dataType));
                    break;
                case "scopa":
                    scenarios.AddRange(GenerateScopaScenarios(variant, dataType));
                    break;
                case "scopt":
                case "scotr":
                case "scpuno":
                    scenarios.AddRange(GenerateScopVariantScenarios(variant, dataType, mnemonic));
                    break;

                default:
                    // Generic string instruction scenario
                    scenarios.Add(CreateGenericStringScenario(variant, dataType, mnemonic));
                    break;
            }

            return scenarios;
        }

        #region SMOVE Scenarios

        private List<ComprehensiveTestScenario> GenerateSmoveScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SMOVE: Copy from source to destination descriptor
            // Takes two descriptor operands (source, dest)

            uint srcDescAddr = 0x2000;
            uint srcDataAddr = 0x2100;
            uint dstDescAddr = 0x2008;
            uint dstDataAddr = 0x2200;
            uint elementCount = 4;
            byte[] testData = { 0x48, 0x45, 0x4C, 0x4F }; // "HELO"

            // Instruction size: opcode(2) + 2 ABSOLUTE operands (5 each)
            int instrSize = 2 + 5 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Smove_{dataType}_Copy4Elements",
                Category = "Smove",
                Assembly = $"{dataType} smove 0x{srcDescAddr:X}, 0x{dstDescAddr:X}",
                DataType = dataType,
                Mnemonic = "smove",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Setup source descriptor
            WriteDescriptorToMemory(scenario.InitialMemory, srcDescAddr, elementCount, srcDataAddr);
            // Setup destination descriptor
            WriteDescriptorToMemory(scenario.InitialMemory, dstDescAddr, elementCount, dstDataAddr);

            // Setup source data
            for (int i = 0; i < testData.Length; i++)
            {
                scenario.InitialMemory[srcDataAddr + (uint)i] = testData[i];
            }

            // Initialize destination with pattern
            for (uint i = 0; i < elementCount + 4; i++)
            {
                scenario.InitialMemory[dstDataAddr + i] = 0xDE;
            }

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0; // Source index
            scenario.InitialRegisters["i2"] = 0; // Dest index

            // Expected: destination contains copied data
            for (int i = 0; i < testData.Length; i++)
            {
                scenario.ExpectedMemory[dstDataAddr + (uint)i] = testData[i];
            }

            // Expected registers
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = elementCount;
            scenario.ExpectedRegisters["i2"] = elementCount;

            scenario.Tags.Add("string");
            scenario.Tags.Add("move");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SMOVN Scenarios

        private List<ComprehensiveTestScenario> GenerateSmovnScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SMOVN: Move exactly N elements
            // Format: t SMOVN <source_desc>, <dest_desc>, <count>
            // Moves count elements from source to dest, updating I1 and I2

            uint srcDescAddr = 0x2000;
            uint srcDataAddr = 0x2100;
            uint dstDescAddr = 0x2008;
            uint dstDataAddr = 0x2200;
            uint srcCount = 8;
            uint dstCount = 8;
            uint moveCount = 4;
            // Elements are of the instruction's data type; the descriptor lengths and I1/I2
            // count elements, not bytes (manual 7.2.8), so the buffers are elementCount *
            // elementSize bytes. Source byte k holds 0x41 + k.
            int elementSize = GetBytesForDataType(dataType);
            uint srcBytes = srcCount * (uint)elementSize;
            uint dstBytes = dstCount * (uint)elementSize;

            // Instruction size: opcode(2) + 3 operands
            int instrSize = 2 + 5 + 5 + 2; // 2 ABSOLUTE + SHORT CONSTANT

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Smovn_{dataType}_Move4",
                Category = "Smovn",
                Assembly = $"{dataType} smovn 0x{srcDescAddr:X}, 0x{dstDescAddr:X}, ${moveCount}",
                DataType = dataType,
                Mnemonic = "smovn",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = FlagCalculator.ST_ZERO, // m items moved: K=0 Z=1 (manual 14.7)
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, srcDescAddr, srcCount, srcDataAddr);
            WriteDescriptorToMemory(scenario.InitialMemory, dstDescAddr, dstCount, dstDataAddr);

            for (uint i = 0; i < srcBytes; i++)
                scenario.InitialMemory[srcDataAddr + i] = 0x41 + i;

            // Initialize destination with pattern
            for (uint i = 0; i < dstBytes; i++)
                scenario.InitialMemory[dstDataAddr + i] = 0xDE;

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["i2"] = 0;

            // Expected: the first moveCount elements copied, the rest of dest unchanged.
            uint movedBytes = moveCount * (uint)elementSize;
            for (uint i = 0; i < dstBytes; i++)
                scenario.ExpectedMemory[dstDataAddr + i] = i < movedBytes ? 0x41 + i : 0xDEu;

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = moveCount;
            scenario.ExpectedRegisters["i2"] = moveCount;
            // m items moved: K=0 Z=1 (manual 14.7; B30 SMOVNBY_F67 @007440 ALU,FZRO ST,SAVA).
            // S, C and O are not named, so they are reset.
            scenario.ExpectedRegisters["st"] = FlagCalculator.ST_ZERO;

            scenario.Tags.Add("string");
            scenario.Tags.Add("move");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SFILL Scenarios

        private List<ComprehensiveTestScenario> GenerateSfillScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SFILL: Fill string buffer with value from register
            // Uses R_N encoding: BY1/W1/etc specifies register containing fill value
            // Descriptor: 8 bytes (element_count + base_address)

            uint descAddr = 0x2000;
            uint bufferAddr = 0x2100;
            uint elementCount = 4;
            byte fillValue = 0x41; // 'A'

            // Calculate instruction size based on operand
            int instrSize = 2 + 5; // opcode(2) + ABSOLUTE operand(5)

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sfill_{dataType}_Fill4Elements",
                Category = "Sfill",
                Assembly = $"{dataType}1 sfill 0x{descAddr:X}",
                DataType = dataType,
                Mnemonic = "sfill",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Setup descriptor in memory (big-endian)
            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, bufferAddr);

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = fillValue;  // Fill value in I1
            scenario.InitialRegisters["i2"] = 0;          // Start index

            // Initialize buffer with known pattern (to detect partial fills)
            for (uint i = 0; i < elementCount + 4; i++)
            {
                scenario.InitialMemory[bufferAddr + i] = 0xDE;
            }

            // Expected: buffer filled with fill value
            int elementSize = GetBytesForDataType(dataType);
            for (uint i = 0; i < elementCount; i++)
            {
                for (int b = 0; b < elementSize; b++)
                {
                    int shift = (elementSize - 1 - b) * 8;
                    scenario.ExpectedMemory[bufferAddr + (i * (uint)elementSize) + (uint)b] = (uint)((fillValue >> shift) & 0xFF);
                }
            }

            // Expected registers after fill
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i2"] = elementCount; // Index advanced to end

            scenario.Tags.Add("string");
            scenario.Tags.Add("fill");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SCOMP Scenarios

        /// <summary>
        /// Generate comprehensive SCOMP (String Compare) scenarios.
        ///
        /// SCOMP Flag Behavior (ND-500 Reference Manual Page 240, 244):
        ///
        /// | Condition                    | K | Z | S | Result              |
        /// |------------------------------|---|---|---|---------------------|
        /// | exact match                  | 0 | 1 | 0 | strings equal       |
        /// | source-1 longer              | 0 | 0 | 0 | source-1 > source-2 |
        /// | source-2 longer              | 0 | 0 | 1 | source-1 < source-2 |
        /// | smaller byte in source-1     | 1 | 0 | 1 | source-1 < source-2 |
        /// | greater byte in source-1     | 1 | 0 | 0 | source-1 > source-2 |
        ///
        /// C and O flags are ALWAYS CLEARED for string operations.
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateScompScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // === Exact Match Cases (K=0, Z=1, S=0) ===
            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43 }, // ABC
                new byte[] { 0x41, 0x42, 0x43 }, // ABC
                false, true, false, // K=0, Z=1, S=0
                "ExactMatch_ABC"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { }, // empty
                new byte[] { }, // empty
                false, true, false, // K=0, Z=1, S=0
                "ExactMatch_Empty"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41 }, // A
                new byte[] { 0x41 }, // A
                false, true, false, // K=0, Z=1, S=0
                "ExactMatch_SingleByte"));

            // === source-1 Longer Cases (K=0, Z=0, S=0) ===
            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43, 0x44 }, // ABCD
                new byte[] { 0x41, 0x42, 0x43 },       // ABC
                false, false, false, // K=0, Z=0, S=0
                "Source1Longer_ABCD_ABC"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41 }, // A
                new byte[] { },      // empty
                false, false, false, // K=0, Z=0, S=0
                "Source1Longer_A_Empty"));

            // === source-2 Longer Cases (K=0, Z=0, S=1) ===
            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43 },       // ABC
                new byte[] { 0x41, 0x42, 0x43, 0x44 }, // ABCD
                false, false, true, // K=0, Z=0, S=1
                "Source2Longer_ABC_ABCD"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { },      // empty
                new byte[] { 0x41 }, // A
                false, false, true, // K=0, Z=0, S=1
                "Source2Longer_Empty_A"));

            // === Smaller Byte in source-1 Cases (K=1, Z=0, S=0) ===
            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43 }, // ABC
                new byte[] { 0x41, 0x42, 0x44 }, // ABD (D > C)
                true, false, true, // K=1, Z=0, S=1 (source-1 < source-2, corrected 2026-07-14)
                "SmallerByteS1_ABC_ABD"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41 }, // A
                new byte[] { 0x42 }, // B (B > A)
                true, false, true, // K=1, Z=0, S=1 (source-1 < source-2, corrected 2026-07-14)
                "SmallerByteS1_A_B"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x00 }, // 0x00
                new byte[] { 0xFF }, // 0xFF (unsigned: 255 > 0)
                true, false, true, // K=1, Z=0, S=1 (source-1 < source-2, corrected 2026-07-14)
                "SmallerByteS1_00_FF"));

            // === Greater Byte in source-1 Cases (K=1, Z=0, S=1) ===
            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x44 }, // ABD
                new byte[] { 0x41, 0x42, 0x43 }, // ABC (C < D)
                true, false, false, // K=1, Z=0, S=0 (source-1 > source-2, corrected 2026-07-14)
                "GreaterByteS1_ABD_ABC"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x42 }, // B
                new byte[] { 0x41 }, // A (A < B)
                true, false, false, // K=1, Z=0, S=0 (source-1 > source-2, corrected 2026-07-14)
                "GreaterByteS1_B_A"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0xFF }, // 0xFF
                new byte[] { 0x00 }, // 0x00 (unsigned: 0 < 255)
                true, false, false, // K=1, Z=0, S=0 (source-1 > source-2, corrected 2026-07-14)
                "GreaterByteS1_FF_00"));

            // === First Byte Differs ===
            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43 }, // ABC
                new byte[] { 0x42, 0x42, 0x43 }, // BBC (first byte differs)
                true, false, true, // K=1, Z=0, S=1 (A < B => source-1 < source-2, corrected 2026-07-14)
                "FirstByteDiff_ABC_BBC"));

            scenarios.Add(CreateScompFlagScenario(variant, dataType,
                new byte[] { 0x42, 0x42, 0x43 }, // BBC
                new byte[] { 0x41, 0x42, 0x43 }, // ABC (first byte differs)
                true, false, false, // K=1, Z=0, S=0 (B > A => source-1 > source-2, corrected 2026-07-14)
                "FirstByteDiff_BBC_ABC"));

            return scenarios;
        }

        /// <summary>
        /// Create an SCOMP scenario with explicit K, Z, S flag expectations.
        /// Verifies C and O are cleared (string operation).
        /// </summary>
        private ComprehensiveTestScenario CreateScompFlagScenario(
            InstructionSpec variant, string dataType,
            byte[] data1, byte[] data2,
            bool expectK, bool expectZ, bool expectS,
            string testName)
        {
            uint desc1Addr = 0x2000;
            uint data1Addr = 0x2100;
            uint desc2Addr = 0x2008;
            uint data2Addr = 0x2200;
            uint elementCount1 = (uint)data1.Length;
            uint elementCount2 = (uint)data2.Length;

            // Instruction size: opcode(2) + 2 ABSOLUTE operands (5 each)
            int instrSize = 2 + 5 + 5;

            // Build expected flags: K, Z, S set as specified; C and O cleared
            uint flags = 0;
            if (expectK) flags |= FlagCalculator.ST_K;
            if (expectZ) flags |= FlagCalculator.ST_ZERO;
            if (expectS) flags |= FlagCalculator.ST_SIGN;
            // C and O are CLEARED for string operations - they must be 0

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Scomp_{dataType}_{testName}",
                Category = "Scomp_Flags",
                Assembly = $"{dataType} scomp 0x{desc1Addr:X}, 0x{desc2Addr:X}",
                DataType = dataType,
                Mnemonic = "scomp",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Setup descriptors
            WriteDescriptorToMemory(scenario.InitialMemory, desc1Addr, elementCount1, data1Addr);
            WriteDescriptorToMemory(scenario.InitialMemory, desc2Addr, elementCount2, data2Addr);

            // Setup data
            for (int i = 0; i < data1.Length; i++)
            {
                scenario.InitialMemory[data1Addr + (uint)i] = data1[i];
            }
            for (int i = 0; i < data2.Length; i++)
            {
                scenario.InitialMemory[data2Addr + (uint)i] = data2[i];
            }

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW; // Set C and O initially to verify they get cleared
            scenario.InitialRegisters["i1"] = 0; // Index 1
            scenario.InitialRegisters["i2"] = 0; // Index 2

            // Expected registers
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["st"] = flags; // C and O must be cleared

            // Calculate expected I1, I2 values
            // For byte difference: indices point to differing elements
            // For length mismatch or equal: indices point to next element (end of shorter string)
            uint expectedI1, expectedI2;
            if (expectK)
            {
                // Byte difference found - find position where they differ
                uint diffPos = 0;
                for (uint i = 0; i < Math.Min(data1.Length, data2.Length); i++)
                {
                    if (data1[i] != data2[i])
                    {
                        diffPos = i;
                        break;
                    }
                }
                expectedI1 = diffPos;
                expectedI2 = diffPos;
            }
            else
            {
                // Length mismatch or equal - point to end of shorter string
                expectedI1 = Math.Min(elementCount1, elementCount2);
                expectedI2 = Math.Min(elementCount1, elementCount2);
            }
            scenario.ExpectedRegisters["i1"] = expectedI1;
            scenario.ExpectedRegisters["i2"] = expectedI2;

            scenario.Tags.Add("string");
            scenario.Tags.Add("compare");
            scenario.Tags.Add("scomp_flags");

            // Add tags for flag combination
            if (expectK) scenario.Tags.Add("k_set");
            else scenario.Tags.Add("k_clear");

            if (expectZ) scenario.Tags.Add("equal");
            else if (expectS) scenario.Tags.Add("source1_less");
            else scenario.Tags.Add("source1_greater");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SMV Variant Scenarios

        private List<ComprehensiveTestScenario> GenerateSmvVariantScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SMV variants: Move with transformations
            // SMVWH - Move with widening/narrowing (halfword)
            // SMVUN - Move unsigned/numeric
            // SMVTR - Move with translation
            // SMVTU - Move with translation (unsigned)
            // These follow similar pattern to SMOVE but with transformations

            uint srcDescAddr = 0x2000;
            uint srcDataAddr = 0x2100;
            uint dstDescAddr = 0x2008;
            uint dstDataAddr = 0x2200;
            uint elementCount = 4;
            byte[] srcData = { 0x41, 0x42, 0x43, 0x44 }; // ABCD

            int instrSize = 2 + 5 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{dataType}_Move4",
                Category = mnemonic,
                Assembly = $"{dataType} {mnemonic} 0x{srcDescAddr:X}, 0x{dstDescAddr:X}",
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, srcDescAddr, elementCount, srcDataAddr);
            WriteDescriptorToMemory(scenario.InitialMemory, dstDescAddr, elementCount, dstDataAddr);

            for (int i = 0; i < srcData.Length; i++)
                scenario.InitialMemory[srcDataAddr + (uint)i] = srcData[i];

            for (uint i = 0; i < elementCount; i++)
                scenario.InitialMemory[dstDataAddr + i] = 0xDE;

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["i2"] = 0;

            // For basic move variants, expect copied data
            for (int i = 0; i < srcData.Length; i++)
                scenario.ExpectedMemory[dstDataAddr + (uint)i] = srcData[i];

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = elementCount;
            scenario.ExpectedRegisters["i2"] = elementCount;

            scenario.Tags.Add("string");
            scenario.Tags.Add("move");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SSUBST Scenarios

        private List<ComprehensiveTestScenario> GenerateSsubstScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SSUBST: Substring extraction
            // Format: t SSUBST <source_desc>, <dest_desc>, <length>
            // Extract substring of given length

            uint srcDescAddr = 0x2000;
            uint srcDataAddr = 0x2100;
            uint dstDescAddr = 0x2008;
            uint dstDataAddr = 0x2200;
            uint srcCount = 8;
            uint dstCount = 8;
            uint substLen = 3;
            byte[] srcData = { 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48 }; // ABCDEFGH

            int instrSize = 2 + 5 + 5 + 2;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Ssubst_{dataType}_Extract3",
                Category = "Ssubst",
                Assembly = $"{dataType} ssubst 0x{srcDescAddr:X}, 0x{dstDescAddr:X}, ${substLen}",
                DataType = dataType,
                Mnemonic = "ssubst",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, srcDescAddr, srcCount, srcDataAddr);
            WriteDescriptorToMemory(scenario.InitialMemory, dstDescAddr, dstCount, dstDataAddr);

            for (int i = 0; i < srcData.Length; i++)
                scenario.InitialMemory[srcDataAddr + (uint)i] = srcData[i];

            for (uint i = 0; i < dstCount; i++)
                scenario.InitialMemory[dstDataAddr + i] = 0xDE;

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["i2"] = 0;

            // Expected: first substLen elements copied
            for (uint i = 0; i < substLen; i++)
                scenario.ExpectedMemory[dstDataAddr + i] = srcData[i];

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = substLen;
            scenario.ExpectedRegisters["i2"] = substLen;

            scenario.Tags.Add("string");
            scenario.Tags.Add("substring");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SFILLN Scenarios (String Fill N)

        private List<ComprehensiveTestScenario> GenerateSfillnScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SFILLN: Fill N elements starting at I2
            // Format: tn SFILLN <dest_desc>, <count>
            // Fill value comes from target register (BY1 = I1)

            uint descAddr = 0x2000;
            uint bufferAddr = 0x2100;
            uint elementCount = 8;
            uint fillCount = 4;
            byte fillValue = 0x42; // 'B'
            uint startIndex = 2;   // Start filling from index 2
            // Elements are of the instruction's data type (manual 7.2.8): element i starts at
            // bufferAddr + i * elementSize and holds the fill value big-endian.
            int elementSize = GetBytesForDataType(dataType);
            uint bufferBytes = elementCount * (uint)elementSize;

            // Instruction size: opcode(2) + 2 operands (ABSOLUTE + CONSTANT)
            int instrSize = 2 + 5 + 2; // ABSOLUTE(5) + SHORT CONSTANT(2)

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sfilln_{dataType}_Fill4At2",
                Category = "Sfilln",
                Assembly = $"{dataType}1 sfilln 0x{descAddr:X}, ${fillCount}",
                DataType = dataType,
                Mnemonic = "sfilln",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = FlagCalculator.ST_ZERO, // m elements filled: K=0 Z=1 (manual 14.9)
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Setup descriptor
            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, bufferAddr);

            // Initialize buffer with known pattern
            for (uint i = 0; i < bufferBytes; i++)
            {
                scenario.InitialMemory[bufferAddr + i] = 0xDE;
            }

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = fillValue;  // Fill value in I1 (BY1)
            scenario.InitialRegisters["i2"] = startIndex; // Start index

            // Expected: elements startIndex .. startIndex+fillCount-1 filled, the rest unchanged.
            for (uint e = 0; e < elementCount; e++)
            {
                bool filled = e >= startIndex && e < startIndex + fillCount;
                for (int b = 0; b < elementSize; b++)
                {
                    int shift = (elementSize - 1 - b) * 8;
                    scenario.ExpectedMemory[bufferAddr + e * (uint)elementSize + (uint)b] =
                        filled ? (uint)((fillValue >> shift) & 0xFF) : 0xDEu;
                }
            }

            // Expected registers
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i2"] = startIndex + fillCount; // Index advanced
            // m elements filled: K=0 Z=1 (manual 14.9; B30 SFILNBY @007101 ALU,FZRO ST,SAVA,
            // @007102 K,ZRO). S, C and O are not named, so they are reset.
            scenario.ExpectedRegisters["st"] = FlagCalculator.ST_ZERO;

            scenario.Tags.Add("string");
            scenario.Tags.Add("fill");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SSCAN Scenarios (String Scan)

        private List<ComprehensiveTestScenario> GenerateSscanScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SSCAN "String Scan" (ND-500 Reference Manual section 14.16, opcode
            // 176661B). Three operands:
            //   operand[0] = source string descriptor (ABSOLUTE address)
            //   operand[1] = mask (BYTE short-constant)
            //   operand[2] = 256-byte translate table (ABSOLUTE address)
            // Loop (oracle src/cpu/instructions/STRING/Sscan.c):
            //   while I1 < count and (table[src[I1]] AND mask) == 0: I1++
            //   found (masked bit set) -> Z=0 (flags 0); end reached -> Z=1 (ST_ZERO)
            //   K/S/C/O all cleared; I1 = found index or elementCount.
            // These scenarios use an IDENTITY translate table (table[b] = b), so the
            // test reduces to (src[I1] AND mask). This REPLACES the old 2-operand
            // equal-byte "sscan 0x.., $val" scenario, which modelled a wrong op.

            // Found: 0x41,0x42,0x43 have bit2 (mask 0x04) clear; 0x44 has bit2 set
            //        -> found at I1=3, flags=0 (Z=0).
            scenarios.Add(CreateSscanScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48 }, 0x04,
                3u, 0u, "Found"));

            // NotFound: none of these bytes have bit2 set under mask 0x04
            //        -> I1=8 (count), flags=ST_ZERO (Z=1).
            scenarios.Add(CreateSscanScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43, 0x48, 0x41, 0x42, 0x43, 0x48 }, 0x04,
                8u, FlagCalculator.ST_ZERO, "NotFound"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSscanScenario(
            InstructionSpec variant, string dataType,
            byte[] data, byte mask, uint expectedI1, uint expectedFlags, string suffix)
        {
            uint descAddr = 0x2000;
            uint bufferAddr = 0x2100;
            uint tableAddr = 0x3000;
            uint elementCount = (uint)data.Length;

            // Instruction size: opcode(2) + source desc ABSOLUTE(5) + mask short-const(2)
            //                   + table ABSOLUTE(5)
            int instrSize = 2 + 5 + 2 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sscan_{dataType}_{suffix}",
                Category = "Sscan",
                Assembly = $"{dataType} sscan 0x{descAddr:X}, ${mask}, 0x{tableAddr:X}",
                DataType = dataType,
                Mnemonic = "sscan",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Setup source descriptor
            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, bufferAddr);

            // Setup source data
            for (int i = 0; i < data.Length; i++)
                scenario.InitialMemory[bufferAddr + (uint)i] = data[i];

            // Identity translate table: table[b] = b for b in 0..255
            WriteIdentityTable(scenario.InitialMemory, tableAddr);

            // Initial registers - set C and O so we can prove they get cleared
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW;
            scenario.InitialRegisters["i1"] = 0;

            // Expected registers
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = expectedI1;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("string");
            scenario.Tags.Add("scan");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SSKIP Scenarios (String Skip)

        private List<ComprehensiveTestScenario> GenerateSskipScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SSKIP: Skip elements matching test value
            // Format: BY SSKIP <source_desc>, <test_value>
            // Skips elements equal to test, stops at first different or end

            uint descAddr = 0x2000;
            uint bufferAddr = 0x2100;
            uint elementCount = 8;
            byte[] testData = { 0x41, 0x41, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46 }; // AAABCDEF
            byte skipValue = 0x41; // Skip 'A's
            uint expectedI1 = 3; // First non-'A' position

            int instrSize = 2 + 5 + 2;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sskip_{dataType}_Skip3",
                Category = "Sskip",
                Assembly = $"{dataType} sskip 0x{descAddr:X}, ${skipValue}",
                DataType = dataType,
                Mnemonic = "sskip",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                // ND-05.009.4 14.14: byte > <test> (0x42 > 0x41) ends with K=0 Z=0 S=0 (nd-lang BUGS.md P17).
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, bufferAddr);
            for (int i = 0; i < testData.Length; i++)
            {
                scenario.InitialMemory[bufferAddr + (uint)i] = testData[i];
            }

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = expectedI1;
            scenario.ExpectedRegisters["st"] = 0;

            scenario.Tags.Add("string");
            scenario.Tags.Add("skip");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SSPAN Scenarios (String Span)

        private List<ComprehensiveTestScenario> GenerateSspanScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SSPAN "String Span" (ND-500 Reference Manual section 14.17, opcode
            // 176662B). Same three operands as SSCAN:
            //   operand[0] = source descriptor (ABSOLUTE), operand[1] = mask (BYTE),
            //   operand[2] = 256-byte translate table (ABSOLUTE).
            // Complement of SSCAN (oracle src/cpu/instructions/STRING/Sspan.c):
            //   while I1 < count and (table[src[I1]] AND mask) != 0: I1++
            //   stopped on masked-zero element -> Z=1 (ST_ZERO)
            //   source exhausted            -> Z=0 (flags 0)
            //   K/S/C/O cleared; I1 = stopping index or elementCount.
            // Identity translate table (table[b] = b). REPLACES the old 2-descriptor
            // "span over a character set" scenario, which modelled a wrong op.

            // StopOnZero: 0x44,0x45 have bit2 (mask 0x04) set (span); 0x41 has bit2
            //             clear -> stop at I1=2, flags=ST_ZERO (Z=1).
            scenarios.Add(CreateSspanScenario(variant, dataType,
                new byte[] { 0x44, 0x45, 0x41, 0x42 }, 0x04,
                2u, FlagCalculator.ST_ZERO, "StopOnZero"));

            // Exhausted: all bytes have bit2 set under mask 0x04 -> I1=4 (count),
            //            flags=0 (Z=0).
            scenarios.Add(CreateSspanScenario(variant, dataType,
                new byte[] { 0x44, 0x45, 0x44, 0x45 }, 0x04,
                4u, 0u, "Exhausted"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSspanScenario(
            InstructionSpec variant, string dataType,
            byte[] data, byte mask, uint expectedI1, uint expectedFlags, string suffix)
        {
            uint descAddr = 0x2000;
            uint bufferAddr = 0x2100;
            uint tableAddr = 0x3000;
            uint elementCount = (uint)data.Length;

            // Instruction size: opcode(2) + source desc ABSOLUTE(5) + mask short-const(2)
            //                   + table ABSOLUTE(5)
            int instrSize = 2 + 5 + 2 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sspan_{dataType}_{suffix}",
                Category = "Sspan",
                Assembly = $"{dataType} sspan 0x{descAddr:X}, ${mask}, 0x{tableAddr:X}",
                DataType = dataType,
                Mnemonic = "sspan",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, bufferAddr);

            for (int i = 0; i < data.Length; i++)
                scenario.InitialMemory[bufferAddr + (uint)i] = data[i];

            WriteIdentityTable(scenario.InitialMemory, tableAddr);

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW;
            scenario.InitialRegisters["i1"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = expectedI1;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("string");
            scenario.Tags.Add("span");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SSPAR Scenarios (Set parity in string - manual 14.19)

        private List<ComprehensiveTestScenario> GenerateSsparScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SSPAR "Set parity in string" (ND-05.009.4 EN section 14.19, opcode
            // 176664B): for each byte S(I1..end) set bit 7 per <mode> (a SCALAR
            // byte value, NOT a descriptor):
            //   0 = clear, 1 = set, 2 = even, 3 = odd; I1 -> end; K = 1.
            // (The prior generator modelled a NON-EXISTENT "String Span Reverse"
            //  and asserted i1=0 / Z=1 - that produced the bogus
            //  Sspar_BY_ReverseSpan regression on BOTH emulators. These scenarios
            //  match nd500x Sspar.c and RetroCore Sspar.cs.)

            uint strDescAddr = 0x2000;
            uint strDataAddr = 0x2100;
            uint count = 4;
            byte[] baseBytes = { 0x41, 0x42, 0x43, 0x44 }; // A B C D (bit 7 clear)

            // <mode> and its expected per-byte bit-7 transform.
            var modes = new (uint mode, string tag, Func<byte, byte> xf)[]
            {
                (1u, "SetParity",   b => (byte)(b | 0x80)),   // 1 = set bit 7
                (0u, "ClearParity", b => (byte)(b & 0x7F)),   // 0 = clear bit 7
                // 3 = odd parity: bit 7 makes the total number of 1-bits odd
                (3u, "OddParity",   b => {
                    int lo = b & 0x7F;
                    int ones = System.Numerics.BitOperations.PopCount((uint)lo);
                    return (byte)((ones & 1) != 0 ? lo : (lo | 0x80));
                }),
            };

            foreach (var m in modes)
            {
                var scenario = new ComprehensiveTestScenario
                {
                    Name = $"Sspar_{dataType}_{m.tag}",
                    Category = "Sspar",
                    // <mode> is a constant scalar operand (manual: "BY SSPAR B.OUT, 2").
                    Assembly = $"{dataType} sspar 0x{strDescAddr:X}, ${m.mode}",
                    DataType = dataType,
                    Mnemonic = "sspar",
                    InstructionClass = "STRING",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = FlagCalculator.ST_K,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                };

                WriteDescriptorToMemory(scenario.InitialMemory, strDescAddr, count, strDataAddr);
                for (uint i = 0; i < count; i++)
                    scenario.InitialMemory[strDataAddr + i] = baseBytes[i];

                scenario.InitialRegisters["pc"] = DefaultPC;
                scenario.InitialRegisters["st"] = 0;
                scenario.InitialRegisters["i1"] = 0;

                // Terminating condition (manual 14.19): I1 advanced to end, K = 1.
                scenario.ExpectedRegisters["i1"] = count;
                scenario.ExpectedRegisters["st"] = FlagCalculator.ST_K;

                // Every byte has bit 7 set according to <mode>.
                for (uint i = 0; i < count; i++)
                    scenario.ExpectedMemory[strDataAddr + i] = m.xf(baseBytes[i]);

                scenario.Tags.Add("string");
                scenario.Tags.Add("parity");

                scenario.GenerateId();
                scenarios.Add(scenario);
            }

            return scenarios;
        }

        #endregion

        #region SCOPA Scenarios (String compare with pad - manual 14.12)

        private List<ComprehensiveTestScenario> GenerateScopaScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SCOPA "String compare with pad" (ND-05.009.4 EN section 14.12, opcode
            // 176676B): compare source-1 (I1) vs source-2 (I2); the SHORTER string
            // is padded with <pad> (a SCALAR byte, 3rd operand) and the comparison
            // CONTINUES. Bytes are UNSIGNED. Exactly three terminations (p256):
            //   exact match (incl pad):   K=0 Z=1 S=0
            //   greater byte in source-1: K=1 Z=0 S=0
            //   smaller byte in source-1: K=1 Z=0 S=1
            // There is NO "source-1/2 longer" case - that was the padding bug we
            // fixed. Matches nd500x Scopa.c and RetroCore Scopa.cs.

            uint d1Addr = 0x2000, d1Data = 0x2100;
            uint d2Addr = 0x2008, d2Data = 0x2200;
            byte pad = 0x20; // ASCII space

            uint ST_MATCH = FlagCalculator.ST_ZERO;                       // K=0 Z=1 S=0
            uint ST_GT    = FlagCalculator.ST_K;                          // K=1 Z=0 S=0
            uint ST_LT    = FlagCalculator.ST_K | FlagCalculator.ST_SIGN; // K=1 Z=0 S=1

            var cases = new (string name, byte[] s1, byte[] s2, uint i1, uint i2, uint st)[]
            {
                // "AB" vs "AB" -> both exhaust equal -> exact match
                ("ExactMatch",        new byte[]{0x41,0x42},      new byte[]{0x41,0x42},      2, 2, ST_MATCH),
                // "AC" vs "AB" -> differ at idx1, C(0x43) > B(0x42) -> greater
                ("Source1Greater",    new byte[]{0x41,0x43},      new byte[]{0x41,0x42},      1, 1, ST_GT),
                // "AB" vs "AC" -> differ at idx1, B(0x42) < C(0x43) -> smaller
                ("Source1Smaller",    new byte[]{0x41,0x42},      new byte[]{0x41,0x43},      1, 1, ST_LT),
                // "AB" vs "ABC", pad=0x20: after AB matches, pad(0x20) < C(0x43) ->
                //  smaller via pad. Proves the shorter string is padded and compared.
                ("PadShorterSmaller", new byte[]{0x41,0x42},      new byte[]{0x41,0x42,0x43}, 2, 2, ST_LT),
            };

            foreach (var c in cases)
            {
                var scenario = new ComprehensiveTestScenario
                {
                    Name = $"Scopa_{dataType}_{c.name}",
                    Category = "Scopa",
                    Assembly = $"{dataType} scopa 0x{d1Addr:X}, 0x{d2Addr:X}, ${pad}",
                    DataType = dataType,
                    Mnemonic = "scopa",
                    InstructionClass = "STRING",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = c.st,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                };

                WriteDescriptorToMemory(scenario.InitialMemory, d1Addr, (uint)c.s1.Length, d1Data);
                WriteDescriptorToMemory(scenario.InitialMemory, d2Addr, (uint)c.s2.Length, d2Data);
                for (uint i = 0; i < (uint)c.s1.Length; i++) scenario.InitialMemory[d1Data + i] = c.s1[i];
                for (uint i = 0; i < (uint)c.s2.Length; i++) scenario.InitialMemory[d2Data + i] = c.s2[i];

                scenario.InitialRegisters["pc"] = DefaultPC;
                scenario.InitialRegisters["st"] = 0;
                scenario.InitialRegisters["i1"] = 0;
                scenario.InitialRegisters["i2"] = 0;

                scenario.ExpectedRegisters["i1"] = c.i1;
                scenario.ExpectedRegisters["i2"] = c.i2;
                scenario.ExpectedRegisters["st"] = c.st;

                scenario.Tags.Add("string");
                scenario.Tags.Add("compare");
                scenario.Tags.Add("pad");

                scenario.GenerateId();
                scenarios.Add(scenario);
            }

            return scenarios;
        }

        #endregion

        #region SMATCH Scenarios (String Match)

        private List<ComprehensiveTestScenario> GenerateSmatchScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SMATCH "String Match" (ND-500 Reference Manual section 14.18, opcode
            // 176663B). TWO operands:
            //   operand[0] = substring descriptor (indexed by I1, which is KEPT)
            //   operand[1] = string descriptor    (indexed by I2, which ADVANCES)
            // Oracle src/cpu/instructions/STRING/Smatch.c:
            //   sublen = substr.count - I1 (start; use I1=0). Naive substring search
            //   of substring within string; I1 is NEVER modified.
            //   found      -> Z=1 (ST_ZERO); I2 = first matching byte
            //   not found  -> Z=0 (flags 0); I2 = string.elementCount
            //   K/S/C/O cleared.
            // NOTE: the destination index that advances is I2, NOT I1. The old
            // scenario asserted I1 = match position - wrong for the corrected op.

            // Found: substring DEF within ABC...L (12 bytes) -> match at I2=3;
            //        I1 stays 0; flags=ST_ZERO.
            scenarios.Add(CreateSmatchScenario(variant, dataType,
                new byte[] { 0x44, 0x45, 0x46 }, // DEF (substring, operand[0])
                new byte[] { 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x4B, 0x4C }, // ABC..L
                0u, 3u, FlagCalculator.ST_ZERO, "FoundDEF"));

            // NotFound: substring XY not present in ABCD -> I2=4 (count); I1 stays 0;
            //           flags=0 (Z=0).
            scenarios.Add(CreateSmatchScenario(variant, dataType,
                new byte[] { 0x58, 0x59 }, // XY (substring, operand[0])
                new byte[] { 0x41, 0x42, 0x43, 0x44 }, // ABCD
                0u, 4u, 0u, "NotFound"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSmatchScenario(
            InstructionSpec variant, string dataType,
            byte[] substr, byte[] str, uint expectedI1, uint expectedI2, uint expectedFlags, string suffix)
        {
            // operand[0] = substring descriptor, operand[1] = string descriptor
            uint substrDescAddr = 0x2000;
            uint substrDataAddr = 0x2100;
            uint strDescAddr = 0x2008;
            uint strDataAddr = 0x2200;

            // Instruction size: opcode(2) + 2 ABSOLUTE descriptor operands (5 each)
            int instrSize = 2 + 5 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Smatch_{dataType}_{suffix}",
                Category = "Smatch",
                Assembly = $"{dataType} smatch 0x{substrDescAddr:X}, 0x{strDescAddr:X}",
                DataType = dataType,
                Mnemonic = "smatch",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, substrDescAddr, (uint)substr.Length, substrDataAddr);
            WriteDescriptorToMemory(scenario.InitialMemory, strDescAddr, (uint)str.Length, strDataAddr);

            for (int i = 0; i < substr.Length; i++)
                scenario.InitialMemory[substrDataAddr + (uint)i] = substr[i];
            for (int i = 0; i < str.Length; i++)
                scenario.InitialMemory[strDataAddr + (uint)i] = str[i];

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW;
            scenario.InitialRegisters["i1"] = 0; // substring start (kept)
            scenario.InitialRegisters["i2"] = 0; // string search index (advances)

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = expectedI1; // unchanged
            scenario.ExpectedRegisters["i2"] = expectedI2;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("string");
            scenario.Tags.Add("match");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SCHPAR Scenarios (Check Parity in String)

        private List<ComprehensiveTestScenario> GenerateSchparScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SCHPAR: Check parity bit (bit 7) in byte string (ND-500 Manual Section 14.20)
            // Format: BY SCHPAR <string/r/BY/I1=>, <mode/r/BY>
            // Mode values: 0=clear parity, 1=set parity, 2=even parity, 3=odd parity
            // Operation: Checks bit 7 of each byte according to mode
            // Terminating conditions:
            //   - string empty or outside: K=0 Z=0
            //   - parity error found: K=0 Z=1, I1 points to element with wrong parity

            // Test: Check for clear parity (mode=0) - all bytes should have bit 7 = 0
            // String descriptor at 0x2000, data at 0x2100
            uint descAddr = 0x2000;
            uint dataAddr = 0x2100;
            uint elementCount = 4;
            byte mode = 0; // Clear parity - expect bit 7 = 0

            // Test data: bytes with bit 7 clear (0x41='A', 0x42='B', etc.)
            byte[] testData = { 0x41, 0x42, 0x43, 0x44 }; // All have bit 7 = 0, so no parity error

            int instrSize = 2 + 5 + 1; // opcode + absolute desc + constant mode

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Schpar_{dataType}_ClearParity",
                Category = "Schpar",
                Assembly = $"{dataType}1 schpar $0x{descAddr:X}, ${mode}",
                DataType = dataType,
                Mnemonic = "schpar",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0, // No parity error, Z=0
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, dataAddr);

            for (int i = 0; i < testData.Length; i++)
                scenario.InitialMemory[dataAddr + (uint)i] = testData[i];

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0; // Starting index

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            // After checking all 4 bytes without error, I1 should be at end of string
            scenario.ExpectedRegisters["i1"] = elementCount;
            scenario.ExpectedRegisters["st"] = 0; // Z=0 means no parity error

            scenario.Tags.Add("string");
            scenario.Tags.Add("parity");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SCOP Variant Scenarios (Copy variants)

        private List<ComprehensiveTestScenario> GenerateScopVariantScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            // SCOPT is now a COMPARE-with-pad-and-translate (NOT a copy). It gets its
            // own oracle-correct scenarios. SCOTR and SCPUNO stay on the generic path
            // below, unchanged.
            if (mnemonic == "scopt")
                return GenerateScoptScenarios(variant, dataType);

            var scenarios = new List<ComprehensiveTestScenario>();

            // SCOP variants: String copy with transformations
            // SCOTR - Copy with truncation
            // SCPUNO - Copy packed unsigned numeric output (now a separate 1-operand
            //          store-CPU-number op; left on the generic copy scenario here)

            uint srcDescAddr = 0x2000;
            uint srcDataAddr = 0x2100;
            uint dstDescAddr = 0x2008;
            uint dstDataAddr = 0x2200;
            uint elementCount = 4;
            byte[] srcData = { 0x41, 0x42, 0x43, 0x44 }; // ABCD

            int instrSize = 2 + 5 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{dataType}_Copy4",
                Category = mnemonic,
                Assembly = $"{dataType} {mnemonic} 0x{srcDescAddr:X}, 0x{dstDescAddr:X}",
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, srcDescAddr, elementCount, srcDataAddr);
            WriteDescriptorToMemory(scenario.InitialMemory, dstDescAddr, elementCount, dstDataAddr);

            for (int i = 0; i < srcData.Length; i++)
                scenario.InitialMemory[srcDataAddr + (uint)i] = srcData[i];

            for (uint i = 0; i < elementCount; i++)
                scenario.InitialMemory[dstDataAddr + i] = 0xDE;

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["i2"] = 0;

            // Expected: copied data (for basic copy operations)
            for (int i = 0; i < srcData.Length; i++)
                scenario.ExpectedMemory[dstDataAddr + (uint)i] = srcData[i];

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = elementCount;
            scenario.ExpectedRegisters["i2"] = elementCount;

            scenario.Tags.Add("string");
            scenario.Tags.Add("copy");

            scenario.GenerateId();
            scenarios.Add(scenario);

            return scenarios;
        }

        #endregion

        #region SCOPT Scenarios (String compare translated with pad - manual 14.13)

        private List<ComprehensiveTestScenario> GenerateScoptScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SCOPT "String COmpare Translated with PAd" (ND-500 Reference Manual
            // section 14.13, opcode 176677B). FOUR operands:
            //   operand[0] = source-1 descriptor (I1), operand[1] = source-2 desc (I2),
            //   operand[2] = 256-byte translate table (ABSOLUTE), operand[3] = pad (BYTE)
            // Oracle src/cpu/instructions/STRING/Scopt.c: SCOPA (compare-with-pad) but
            // every compared byte - including the pad substituted past a string's end -
            // is passed through the translate table. It COMPARES; it writes nothing.
            //   a = table[(I1<L1)? S(I1) : pad];  b = table[(I2<L2)? D(I2) : pad]
            //   equal (incl pad):    K=0 Z=1 S=0  -> flags ST_ZERO
            //   greater byte in s1:  K=1 Z=0 S=0  -> flags ST_K
            //   smaller byte in s1:  K=1 Z=0 S=1  -> flags ST_K|ST_SIGN
            //   C/O cleared. Each index advances only while inside its own string.
            // Identity translate table so results equal SCOPA. This REPLACES the old
            // "copy-translate" scenario, which modelled a wrong instruction.

            uint ST_MATCH = FlagCalculator.ST_ZERO;                       // K=0 Z=1 S=0
            uint ST_GT    = FlagCalculator.ST_K;                          // K=1 Z=0 S=0
            uint ST_LT    = FlagCalculator.ST_K | FlagCalculator.ST_SIGN; // K=1 Z=0 S=1

            byte pad = 0x20; // ASCII space (identity table so tpad = 0x20)

            // Equal: identical strings -> both exhaust equal -> match; I1=I2=3.
            scenarios.Add(CreateScoptScenario(variant, dataType,
                new byte[] { 0x41, 0x42, 0x43 }, new byte[] { 0x41, 0x42, 0x43 }, pad,
                3u, 3u, ST_MATCH, "Equal"));

            // Src1Less: at index1, 0x42 < 0x43 -> source1 smaller; I1=I2=1.
            scenarios.Add(CreateScoptScenario(variant, dataType,
                new byte[] { 0x41, 0x42 }, new byte[] { 0x41, 0x43 }, pad,
                1u, 1u, ST_LT, "Src1Less"));

            // Src1Greater: at index1, 0x44 > 0x43 -> source1 greater; I1=I2=1.
            scenarios.Add(CreateScoptScenario(variant, dataType,
                new byte[] { 0x41, 0x44 }, new byte[] { 0x41, 0x43 }, pad,
                1u, 1u, ST_GT, "Src1Greater"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateScoptScenario(
            InstructionSpec variant, string dataType,
            byte[] s1, byte[] s2, byte pad,
            uint expectedI1, uint expectedI2, uint expectedFlags, string suffix)
        {
            uint d1Addr = 0x2000, d1Data = 0x2100;
            uint d2Addr = 0x2008, d2Data = 0x2200;
            uint tableAddr = 0x3000;

            // Instruction size: opcode(2) + src1 ABSOLUTE(5) + src2 ABSOLUTE(5)
            //                   + table ABSOLUTE(5) + pad short-const(2)
            int instrSize = 2 + 5 + 5 + 5 + 2;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Scopt_{dataType}_{suffix}",
                Category = "Scopt",
                Assembly = $"{dataType} scopt 0x{d1Addr:X}, 0x{d2Addr:X}, 0x{tableAddr:X}, ${pad}",
                DataType = dataType,
                Mnemonic = "scopt",
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            WriteDescriptorToMemory(scenario.InitialMemory, d1Addr, (uint)s1.Length, d1Data);
            WriteDescriptorToMemory(scenario.InitialMemory, d2Addr, (uint)s2.Length, d2Data);
            for (uint i = 0; i < (uint)s1.Length; i++) scenario.InitialMemory[d1Data + i] = s1[i];
            for (uint i = 0; i < (uint)s2.Length; i++) scenario.InitialMemory[d2Data + i] = s2[i];

            // Identity translate table so SCOPT results equal SCOPA.
            WriteIdentityTable(scenario.InitialMemory, tableAddr);

            // Set C and O initially to prove they get cleared.
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["i2"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;
            scenario.ExpectedRegisters["i1"] = expectedI1;
            scenario.ExpectedRegisters["i2"] = expectedI2;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("string");
            scenario.Tags.Add("compare");
            scenario.Tags.Add("translate");
            scenario.Tags.Add("pad");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// Write a 256-byte IDENTITY translate table (memory[tableAddr + b] = b)
        /// for b in 0..255. Used by SSCAN/SSPAN/SCOPT so the translate step is a
        /// no-op and expected values match the plain-byte oracle behavior.
        /// </summary>
        private void WriteIdentityTable(Dictionary<uint, uint> memory, uint tableAddr)
        {
            for (uint b = 0; b < 256; b++)
                memory[tableAddr + b] = b;
        }


        /// <summary>
        /// Write an 8-byte string descriptor to memory (big-endian).
        /// Descriptor format: [element_count (4 bytes)] [base_address (4 bytes)]
        /// </summary>
        private void WriteDescriptorToMemory(Dictionary<uint, uint> memory, uint descAddr, uint elementCount, uint baseAddr)
        {
            // Element count (big-endian 32-bit)
            memory[descAddr + 0] = (elementCount >> 24) & 0xFF;
            memory[descAddr + 1] = (elementCount >> 16) & 0xFF;
            memory[descAddr + 2] = (elementCount >> 8) & 0xFF;
            memory[descAddr + 3] = elementCount & 0xFF;

            // Base address (big-endian 32-bit)
            memory[descAddr + 4] = (baseAddr >> 24) & 0xFF;
            memory[descAddr + 5] = (baseAddr >> 16) & 0xFF;
            memory[descAddr + 6] = (baseAddr >> 8) & 0xFF;
            memory[descAddr + 7] = baseAddr & 0xFF;
        }

        /// <summary>
        /// Create a generic string instruction scenario with minimal setup.
        /// Used for instructions that don't need complex descriptor setup.
        /// </summary>
        private ComprehensiveTestScenario CreateGenericStringScenario(InstructionSpec variant, string dataType, string mnemonic)
        {
            // For generic scenarios, use descriptor at 0x2000 pointing to buffer at 0x2100
            uint descAddr = 0x2000;
            uint bufferAddr = 0x2100;
            uint elementCount = 4;

            // Instruction size: opcode(2) + ABSOLUTE operand(5) = 7 bytes
            int instrSize = 2 + 5;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{dataType}_Default",
                Category = mnemonic,
                Assembly = $"{dataType} {mnemonic} 0x{descAddr:X}",
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "STRING",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Setup descriptor
            WriteDescriptorToMemory(scenario.InitialMemory, descAddr, elementCount, bufferAddr);

            // Initialize buffer
            for (uint i = 0; i < elementCount * 4; i++)
            {
                scenario.InitialMemory[bufferAddr + i] = 0x00;
            }

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["i2"] = 0;

            // Expected PC advancement
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)instrSize;

            scenario.Tags.Add("string");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
