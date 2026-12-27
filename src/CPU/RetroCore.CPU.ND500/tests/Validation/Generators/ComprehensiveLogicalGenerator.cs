//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for LOGICAL instruction class
    /// Generates tests for AND, OR, XOR, INV, INVC with ALL edge cases
    /// </summary>
    public class ComprehensiveLogicalGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "LOGICAL";

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "and":
                    scenarios.AddRange(GenerateAndScenarios(variant, dataType));
                    break;
                case "or":
                    scenarios.AddRange(GenerateOrScenarios(variant, dataType));
                    break;
                case "xor":
                    scenarios.AddRange(GenerateXorScenarios(variant, dataType));
                    break;
                case "inv":
                    scenarios.AddRange(GenerateInvScenarios(variant, dataType));
                    break;
                case "invc":
                    scenarios.AddRange(GenerateInvcScenarios(variant, dataType));
                    break;
            }

            // Add POST-INDEXED addressing mode tests for binary logical operations
            if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
            {
                scenarios.AddRange(GenerateAddressingModeLogicalScenarios(variant, dataType, mnemonic));
            }

            return scenarios;
        }

        #region AND Scenarios

        private List<ComprehensiveTestScenario> GenerateAndScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test with ALL pairs of edge case values (comprehensive pairwise testing)
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    scenarios.Add(CreateAndScenario(variant, dataType, edgeCases[i], edgeCases[j]));
                }
            }

            // Special AND patterns
            uint mask = EdgeCaseValues.GetMaxUnsigned(dataType);
            scenarios.Add(CreateAndScenario(variant, dataType, mask, mask)); // All 1s AND all 1s
            scenarios.Add(CreateAndScenario(variant, dataType, mask, 0));    // All 1s AND 0 = 0
            scenarios.Add(CreateAndScenario(variant, dataType, 0x55, 0xAA)); // Alternating bits
            scenarios.Add(CreateAndScenario(variant, dataType, 0xFF, 0x0F)); // Mask operation

            // Additional bit pattern tests
            uint[] bitPatterns = { 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int p = 0; p < bitPatterns.Length; p++)
                {
                    scenarios.Add(CreateAndScenario(variant, dataType, edgeCases[i], bitPatterns[p]));
                }
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAndScenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 & val2, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            // Correct syntax: W1 AND I2 (accumulator is W1, operand is I2)
            string assembly = $"{prefix}1 AND I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"And_{val1:X}_{val2:X}",
                Category = "And",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "and",
                InstructionClass = "LOGICAL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("logical");
            scenario.Tags.Add("and");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region OR Scenarios

        private List<ComprehensiveTestScenario> GenerateOrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test with ALL pairs of edge case values
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    scenarios.Add(CreateOrScenario(variant, dataType, edgeCases[i], edgeCases[j]));
                }
            }

            // Special OR patterns
            scenarios.Add(CreateOrScenario(variant, dataType, 0, 0));        // 0 OR 0 = 0
            scenarios.Add(CreateOrScenario(variant, dataType, 0x55, 0xAA)); // Alternating = 0xFF
            scenarios.Add(CreateOrScenario(variant, dataType, 0xF0, 0x0F)); // Complementary nibbles

            // Additional bit pattern tests
            uint[] bitPatterns = { 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int p = 0; p < bitPatterns.Length; p++)
                {
                    scenarios.Add(CreateOrScenario(variant, dataType, edgeCases[i], bitPatterns[p]));
                }
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateOrScenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 | val2, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            // Correct syntax: W1 OR I2 (accumulator is W1, operand is I2)
            string assembly = $"{prefix}1 OR I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Or_{val1:X}_{val2:X}",
                Category = "Or",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "or",
                InstructionClass = "LOGICAL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("logical");
            scenario.Tags.Add("or");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region XOR Scenarios

        private List<ComprehensiveTestScenario> GenerateXorScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test with ALL pairs of edge case values
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    scenarios.Add(CreateXorScenario(variant, dataType, edgeCases[i], edgeCases[j]));
                }
            }

            // Special XOR patterns
            uint mask = EdgeCaseValues.GetMaxUnsigned(dataType);
            scenarios.Add(CreateXorScenario(variant, dataType, mask, mask)); // XOR self = 0
            scenarios.Add(CreateXorScenario(variant, dataType, 0x55, 0x55)); // XOR same = 0
            scenarios.Add(CreateXorScenario(variant, dataType, 0x55, 0xAA)); // XOR complement = 0xFF
            scenarios.Add(CreateXorScenario(variant, dataType, 0, mask));    // XOR with all 1s = complement

            // Additional bit pattern tests
            uint[] bitPatterns = { 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int p = 0; p < bitPatterns.Length; p++)
                {
                    scenarios.Add(CreateXorScenario(variant, dataType, edgeCases[i], bitPatterns[p]));
                }
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateXorScenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 ^ val2, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            // Correct syntax: W1 XOR I2 (accumulator is W1, operand is I2)
            string assembly = $"{prefix}1 XOR I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Xor_{val1:X}_{val2:X}",
                Category = "Xor",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "xor",
                InstructionClass = "LOGICAL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("logical");
            scenario.Tags.Add("xor");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INV Scenarios (Invert/NOT - 0 operands)

        private List<ComprehensiveTestScenario> GenerateInvScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test inversion of edge case values
            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateInvScenario(variant, dataType, edgeCases[i]));
            }

            // Special INV patterns
            uint mask = EdgeCaseValues.GetMaxUnsigned(dataType);
            scenarios.Add(CreateInvScenario(variant, dataType, 0));    // ~0 = all 1s
            scenarios.Add(CreateInvScenario(variant, dataType, mask)); // ~all 1s = 0
            scenarios.Add(CreateInvScenario(variant, dataType, 0x55)); // Alternating bits

            return scenarios;
        }

        private ComprehensiveTestScenario CreateInvScenario(InstructionSpec variant, string dataType, uint value)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(~value, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            // INV has 0 operands - operates on W1 register implicitly
            // Syntax: W1 INV (prefix and accumulator)
            string assembly = $"{prefix}1 INV";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Inv_{value:X}",
                Category = "Inv",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "inv",
                InstructionClass = "LOGICAL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = value;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("logical");
            scenario.Tags.Add("inv");
            scenario.Tags.Add("unary");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INVC Scenarios (Invert with Carry)

        private List<ComprehensiveTestScenario> GenerateInvcScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test with carry=0 and carry=1
            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                scenarios.Add(CreateInvcScenario(variant, dataType, edgeCases[i], false));
                scenarios.Add(CreateInvcScenario(variant, dataType, edgeCases[i], true));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateInvcScenario(InstructionSpec variant, string dataType, uint value, bool carryIn)
        {
            string prefix = dataType.ToUpperInvariant();
            // INVC: result = ~value + carry
            uint inverted = EdgeCaseValues.MaskToSize(~value, dataType);
            uint result = EdgeCaseValues.MaskToSize(inverted + (carryIn ? 1u : 0u), dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            // INVC syntax: W1 INVC (prefix and accumulator, 0 operands)
            string assembly = $"{prefix}1 INVC";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Invc_{value:X}_C{(carryIn ? 1 : 0)}",
                Category = "Invc",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "invc",
                InstructionClass = "LOGICAL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = value;
            scenario.InitialRegisters["st"] = carryIn ? FlagCalculator.ST_CARRY : 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;

            scenario.Tags.Add("logical");
            scenario.Tags.Add("invc");
            scenario.Tags.Add("unary");
            scenario.Tags.Add("carry");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region POST-INDEXED Addressing Mode Scenarios

        /// <summary>
        /// Generate test scenarios for logical operations with POST-INDEXED addressing.
        /// Format: w1 op b.N(r2) -- reads operand from memory using indexed addressing
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateAddressingModeLogicalScenarios(
            InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get POST-INDEXED modes
            var postIndexedModes = AddressingModeTestMatrix.GetPostIndexedModes();

            foreach (var mode in postIndexedModes)
            {
                // Get test values using stratified sampling
                var displacements = GetDisplacementsForTest(mode);
                var indexValues = GetIndexValuesForTest(dataType, mode);

                foreach (int disp in displacements.Take(2))
                {
                    foreach (int idx in indexValues.Take(3))
                    {
                        scenarios.Add(CreatePostIndexedLogicalScenario(
                            variant, dataType, mnemonic, mode, (uint)disp, idx));
                    }
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a POST-INDEXED logical scenario: w1 op mode(index)
        /// </summary>
        private ComprehensiveTestScenario CreatePostIndexedLogicalScenario(
            InstructionSpec variant,
            string dataType,
            string mnemonic,
            AddressingModeInfo mode,
            uint displacement,
            int indexValue)
        {
            string prefix = dataType.ToUpperInvariant();

            // Calculate effective address
            uint baseAddr = mode.Name.StartsWith("ABSOLUTE") ? DefaultAbsoluteAddress : DefaultBaseAddress;

            // Test values
            uint initialValue = 0x55AA55AA;  // Alternating pattern
            uint operandValue = 0xFF00FF00;  // Alternating blocks
            uint maskedInitial = EdgeCaseValues.MaskToSize(initialValue, dataType);
            uint maskedOperand = EdgeCaseValues.MaskToSize(operandValue, dataType);

            // Calculate expected result
            uint expectedResult = mnemonic switch
            {
                "and" => maskedInitial & maskedOperand,
                "or" => maskedInitial | maskedOperand,
                "xor" => maskedInitial ^ maskedOperand,
                _ => maskedInitial
            };
            expectedResult = EdgeCaseValues.MaskToSize(expectedResult, dataType);
            uint flags = FlagCalculator.ForResult(expectedResult, dataType);

            // Generate assembly - use register 2 so register 1 can be the post-index register
            // POST-INDEXED addressing uses implicit register 1 (I1) for the index
            string operand = GenerateModeOperand(mode, displacement, 1, baseAddr, 0);
            string assembly = $"{prefix}2 {mnemonic.ToUpperInvariant()} {operand}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{mode.Name}_Disp{displacement}_Idx{indexValue}",
                Category = $"{mnemonic}_{mode.Name}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "LOGICAL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            // For POST-INDEXED modes, I1 is the index register (encoded as D4-D7)
            // So we use I2 for the logical value and I1 for the index
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register for post-indexing
            scenario.InitialRegisters["i2"] = maskedInitial;  // Value to operate on
            scenario.InitialRegisters["st"] = 0;

            SetupModeRegisters(scenario, mode, baseAddr, indexValue, 1);

            // Set up memory with operand value
            SetupMemoryForLoad(scenario, mode, dataType, baseAddr, displacement, indexValue, operandValue);

            // Expected results
            uint instrSize = GetInstructionSizeForLogicalMode(mode, displacement);
            scenario.ExpectedRegisters["pc"] = DefaultPC + instrSize;
            scenario.ExpectedRegisters["i2"] = expectedResult;  // Result in I2 (destination)
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("logical");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add(mode.Name.ToLowerInvariant());
            scenario.Tags.Add(mnemonic);

            scenario.GenerateId();
            return scenario;
        }

        private uint GetInstructionSizeForLogicalMode(AddressingModeInfo mode, uint displacement)
        {
            return mode.Name switch
            {
                "LOCAL_SHORT" or "RECORD_SHORT" => 2,
                "LOCAL" or "RECORD" => (uint)(displacement <= 127 ? 3 : displacement <= 32767 ? 4 : 6),
                "LOCAL_PI" => (uint)(2 + (displacement <= 127 ? 1 : displacement <= 32767 ? 2 : 4)),
                "ABSOLUTE" => 6,
                "ABSOLUTE_PI" => 6,
                "LOCAL_IND" => (uint)(displacement <= 127 ? 3 : displacement <= 32767 ? 4 : 6),
                "LOCAL_IND_PI" => (uint)(3 + (displacement <= 127 ? 0 : displacement <= 32767 ? 1 : 3)),
                _ => 4
            };
        }

        #endregion
    }
}
