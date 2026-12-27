//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Generates test scenarios for LOGICAL class instructions
    /// Covers: and, or, xor, inv, invc
    /// Format: w1 and/or/xor $constant, W1 INV, W1 INVC
    /// </summary>
    public class LogicalGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "LOGICAL";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "and":
                    scenarios.AddRange(GenerateAndScenarios(spec));
                    break;
                case "or":
                    scenarios.AddRange(GenerateOrScenarios(spec));
                    break;
                case "xor":
                    scenarios.AddRange(GenerateXorScenarios(spec));
                    break;
                case "inv":
                    scenarios.AddRange(GenerateInvScenarios(spec));
                    break;
                case "invc":
                    scenarios.AddRange(GenerateInvcScenarios(spec));
                    break;
            }

            return scenarios;
        }

        #region AND Scenarios

        private List<InstructionTestScenario> GenerateAndScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Instruction sizes for AND:
            // w1 and $0: 2 bytes (small constant < 64)
            // w1 and $255: 3 bytes (CD prefix for 64-255)
            // w1 and $65535: 4 bytes (CE prefix for 256-65535)
            // w1 and $4294967295: 6 bytes (CF prefix for 32-bit)

            // AND with zero (clear) - 2 bytes
            scenarios.Add(CreateScenario(
                "AND_Zero",
                "AND with zero (clears all bits)",
                "W", "CONSTANT",
                "w1 and $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // AND with small constant - 2 bytes
            scenarios.Add(CreateScenario(
                "AND_SmallConstant",
                "AND with small constant",
                "W", "CONSTANT",
                "w1 and $63",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0x38, st: 0))); // 0x12345678 AND 0x3F = 0x38

            // AND mask lower byte - 3 bytes (CD prefix)
            scenarios.Add(CreateScenario(
                "AND_MaskLowerByte",
                "AND to mask lower byte (255)",
                "W", "CONSTANT",
                "w1 and $255",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1003, i1: 0x78, st: 0))); // 0x12345678 AND 0xFF = 0x78

            // AND mask lower half - 4 bytes (CE prefix)
            scenarios.Add(CreateScenario(
                "AND_MaskLowerHalf",
                "AND to mask lower 16 bits",
                "W", "CONSTANT",
                "w1 and $65535",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1004, i1: 0x5678, st: 0))); // 0x12345678 AND 0xFFFF = 0x5678

            // AND with all ones (identity) - 6 bytes (CF prefix)
            scenarios.Add(CreateScenario(
                "AND_AllOnes",
                "AND with all ones (no change)",
                "W", "CONSTANT",
                "w1 and $4294967295",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1006, i1: 0x12345678, st: 0)));

            return scenarios;
        }

        #endregion

        #region OR Scenarios

        private List<InstructionTestScenario> GenerateOrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Instruction sizes for OR:
            // w1 or $0: 2 bytes (small constant < 64)
            // w1 or $255: 3 bytes (CD prefix)
            // w1 or $65535: 4 bytes (CE prefix)
            // w1 or $4294967295: 6 bytes (CF prefix)

            // OR with zero (identity) - 2 bytes
            scenarios.Add(CreateScenario(
                "OR_Identity",
                "OR with zero (no change)",
                "W", "CONSTANT",
                "w1 or $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0x12345678, st: 0)));

            // OR with small constant - 2 bytes
            scenarios.Add(CreateScenario(
                "OR_SmallConstant",
                "OR with small constant (sets lower bits)",
                "W", "CONSTANT",
                "w1 or $63",
                CreateInitialState(i1: 0x12345600),
                CreateFinalState(0x1002, i1: 0x1234563F, st: 0)));

            // OR set specific bit - 2 bytes
            scenarios.Add(CreateScenario(
                "OR_SetBit",
                "OR to set bit 0",
                "W", "CONSTANT",
                "w1 or $1",
                CreateInitialState(i1: 0x12345670),
                CreateFinalState(0x1002, i1: 0x12345671, st: 0)));

            // OR with 255 - 3 bytes (CD prefix)
            scenarios.Add(CreateScenario(
                "OR_SetLowerByte",
                "OR to set lower byte",
                "W", "CONSTANT",
                "w1 or $255",
                CreateInitialState(i1: 0x12345600),
                CreateFinalState(0x1003, i1: 0x123456FF, st: 0)));

            // OR with 65535 - 4 bytes (CE prefix)
            scenarios.Add(CreateScenario(
                "OR_SetLowerHalf",
                "OR to set lower 16 bits",
                "W", "CONSTANT",
                "w1 or $65535",
                CreateInitialState(i1: 0x12340000),
                CreateFinalState(0x1004, i1: 0x1234FFFF, st: 0)));

            // OR with all ones - 6 bytes (CF prefix)
            scenarios.Add(CreateScenario(
                "OR_AllOnes",
                "OR with all ones (sets all bits)",
                "W", "CONSTANT",
                "w1 or $4294967295",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1006, i1: 0xFFFFFFFF, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region XOR Scenarios

        private List<InstructionTestScenario> GenerateXorScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Instruction sizes for XOR:
            // w1 xor $0: 2 bytes (small constant < 64)
            // w1 xor $255: 3 bytes (CD prefix)
            // w1 xor $65535: 4 bytes (CE prefix)
            // w1 xor $4294967295: 6 bytes (CF prefix)

            // XOR with zero (identity) - 2 bytes
            scenarios.Add(CreateScenario(
                "XOR_Identity",
                "XOR with zero (no change)",
                "W", "CONSTANT",
                "w1 xor $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0x12345678, st: 0)));

            // XOR with small constant - 2 bytes
            scenarios.Add(CreateScenario(
                "XOR_SmallConstant",
                "XOR with small constant (toggles lower bits)",
                "W", "CONSTANT",
                "w1 xor $63",
                CreateInitialState(i1: 0x12345600),
                CreateFinalState(0x1002, i1: 0x1234563F, st: 0)));

            // XOR with value to clear bits - 2 bytes
            scenarios.Add(CreateScenario(
                "XOR_ClearBits",
                "XOR with same value clears bits",
                "W", "CONSTANT",
                "w1 xor $50",
                CreateInitialState(i1: 50),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // XOR with 255 to toggle lower byte - 3 bytes (CD prefix)
            scenarios.Add(CreateScenario(
                "XOR_ToggleLowerByte",
                "XOR to toggle lower byte",
                "W", "CONSTANT",
                "w1 xor $255",
                CreateInitialState(i1: 0x12345600),
                CreateFinalState(0x1003, i1: 0x123456FF, st: 0)));

            // XOR with 65535 to toggle lower half - 4 bytes (CE prefix)
            scenarios.Add(CreateScenario(
                "XOR_ToggleLowerHalf",
                "XOR to toggle lower 16 bits",
                "W", "CONSTANT",
                "w1 xor $65535",
                CreateInitialState(i1: 0x12340000),
                CreateFinalState(0x1004, i1: 0x1234FFFF, st: 0)));

            // XOR with all ones (invert) - 6 bytes (CF prefix)
            scenarios.Add(CreateScenario(
                "XOR_Invert",
                "XOR with all ones (inverts all bits)",
                "W", "CONSTANT",
                "w1 xor $4294967295",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1006, i1: 0xEDCBA987, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region INV Scenarios

        private List<InstructionTestScenario> GenerateInvScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // INV zero becomes all ones
            scenarios.Add(CreateScenario(
                "INV_Zero",
                "Invert zero (all ones)",
                "W", "REGISTER",
                "W1 INV",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1001, i1: 0xFFFFFFFF, st: TestValueSets.ST_SIGN)));

            // INV all ones becomes zero
            scenarios.Add(CreateScenario(
                "INV_AllOnes",
                "Invert all ones (zero)",
                "W", "REGISTER",
                "W1 INV",
                CreateInitialState(i1: 0xFFFFFFFF),
                CreateFinalState(0x1001, i1: 0, st: TestValueSets.ST_ZERO)));

            // INV alternating pattern
            scenarios.Add(CreateScenario(
                "INV_Alternating",
                "Invert alternating pattern",
                "W", "REGISTER",
                "W1 INV",
                CreateInitialState(i1: 0x55555555),
                CreateFinalState(0x1001, i1: 0xAAAAAAAA, st: TestValueSets.ST_SIGN)));

            // INV arbitrary value
            scenarios.Add(CreateScenario(
                "INV_Arbitrary",
                "Invert arbitrary value",
                "W", "REGISTER",
                "W1 INV",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1001, i1: 0xEDCBA987, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region INVC Scenarios

        private List<InstructionTestScenario> GenerateInvcScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // INVC = Invert with Carry (one's complement + carry)
            // Result = ~value + carry_in
            // Encoding: W1 INVC => 2 bytes

            // INVC zero becomes all ones (assuming no carry in)
            scenarios.Add(CreateScenario(
                "INVC_Zero",
                "Invert with carry zero (all ones)",
                "W", "REGISTER",
                "W1 INVC",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1002, i1: 0xFFFFFFFF, st: TestValueSets.ST_SIGN)));

            // INVC all ones becomes zero (assuming no carry in)
            scenarios.Add(CreateScenario(
                "INVC_AllOnes",
                "Invert with carry all ones (zero)",
                "W", "REGISTER",
                "W1 INVC",
                CreateInitialState(i1: 0xFFFFFFFF),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // INVC arbitrary value
            // ~0x12345678 = 0xEDCBA987
            scenarios.Add(CreateScenario(
                "INVC_Arbitrary",
                "Invert with carry arbitrary value",
                "W", "REGISTER",
                "W1 INVC",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0xEDCBA987, st: TestValueSets.ST_SIGN)));

            // INVC positive value
            // ~100 = 0xFFFFFF9B
            scenarios.Add(CreateScenario(
                "INVC_Positive",
                "Invert with carry positive value",
                "W", "REGISTER",
                "W1 INVC",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 0xFFFFFF9B, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion
    }
}
