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
    /// Generates test scenarios for BITFIELD class instructions
    /// Covers: getbi, putbi, setbi, clebi, getbf, putbf, etc.
    ///
    /// Bitfield Instructions:
    /// - GETBI: Get bit (extract single bit)
    /// - PUTBI: Put bit (set single bit to value)
    /// - SETBI: Set bit to 1
    /// - CLEBI: Clear bit to 0
    /// - GETBF: Get bitfield (extract multiple bits)
    /// - PUTBF: Put bitfield (set multiple bits)
    /// </summary>
    public class BitfieldGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "BITFIELD";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "getbi":
                    scenarios.AddRange(GenerateGetbiScenarios(spec));
                    break;
                case "setbi":
                    scenarios.AddRange(GenerateSetbiScenarios(spec));
                    break;
                case "clebi":
                    scenarios.AddRange(GenerateClebiScenarios(spec));
                    break;
                case "getbf":
                    scenarios.AddRange(GenerateGetbfScenarios(spec));
                    break;
                case "putbf":
                    scenarios.AddRange(GeneratePutbfScenarios(spec));
                    break;
                case "getb":
                    scenarios.AddRange(GenerateGetbScenarios(spec));
                    break;
                case "putbi":
                    // Placeholder
                    break;
            }

            return scenarios;
        }

        #region GETBI Scenarios

        private List<InstructionTestScenario> GenerateGetbiScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // GETBI - Get Bit
            // Extracts a single bit from a register
            // Result is 0 or 1

            // Get bit 0 (set)
            scenarios.Add(CreateScenario(
                "GETBI_Bit0_Set",
                "Get bit 0 when set",
                "W", "CONSTANT",
                "W1 GETBI $0",
                CreateInitialState(pc: 0x1000, i1: 0x00000001),
                CreateFinalState(0x1002, i1: 1, st: 0)));

            // Get bit 0 (clear)
            scenarios.Add(CreateScenario(
                "GETBI_Bit0_Clear",
                "Get bit 0 when clear",
                "W", "CONSTANT",
                "W1 GETBI $0",
                CreateInitialState(pc: 0x1000, i1: 0x00000002),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // Get bit 31 (sign bit)
            scenarios.Add(CreateScenario(
                "GETBI_Bit31",
                "Get bit 31 (sign bit)",
                "W", "CONSTANT",
                "W1 GETBI $31",
                CreateInitialState(pc: 0x1000, i1: 0x80000000),
                CreateFinalState(0x1002, i1: 1, st: 0)));

            return scenarios;
        }

        #endregion

        #region SETBI Scenarios

        private List<InstructionTestScenario> GenerateSetbiScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SETBI - Set Bit
            // Sets a specific bit to 1

            // Set bit 0
            scenarios.Add(CreateScenario(
                "SETBI_Bit0",
                "Set bit 0 to 1",
                "W", "CONSTANT",
                "W1 SETBI $0",
                CreateInitialState(pc: 0x1000, i1: 0x00000000),
                CreateFinalState(0x1002, i1: 0x00000001, st: 0)));

            // Set bit 7
            scenarios.Add(CreateScenario(
                "SETBI_Bit7",
                "Set bit 7 to 1",
                "W", "CONSTANT",
                "W1 SETBI $7",
                CreateInitialState(pc: 0x1000, i1: 0x00000000),
                CreateFinalState(0x1002, i1: 0x00000080, st: 0)));

            // Set bit 31 (sign bit)
            scenarios.Add(CreateScenario(
                "SETBI_Bit31",
                "Set bit 31 (sign bit)",
                "W", "CONSTANT",
                "W1 SETBI $31",
                CreateInitialState(pc: 0x1000, i1: 0x00000000),
                CreateFinalState(0x1002, i1: 0x80000000, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region CLEBI Scenarios

        private List<InstructionTestScenario> GenerateClebiScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // CLEBI - Clear Bit
            // Clears a specific bit to 0

            // Clear bit 0
            scenarios.Add(CreateScenario(
                "CLEBI_Bit0",
                "Clear bit 0 to 0",
                "W", "CONSTANT",
                "W1 CLEBI $0",
                CreateInitialState(pc: 0x1000, i1: 0x00000001),
                CreateFinalState(0x1002, i1: 0x00000000, st: TestValueSets.ST_ZERO)));

            // Clear bit 31 (sign bit)
            scenarios.Add(CreateScenario(
                "CLEBI_Bit31",
                "Clear bit 31 (sign bit)",
                "W", "CONSTANT",
                "W1 CLEBI $31",
                CreateInitialState(pc: 0x1000, i1: 0x80000001),
                CreateFinalState(0x1002, i1: 0x00000001, st: 0)));

            return scenarios;
        }

        #endregion

        #region GETBF Scenarios

        private List<InstructionTestScenario> GenerateGetbfScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // GETBF - Get Bitfield
            // Extracts multiple bits from a register
            // Parameters: start bit, length

            scenarios.Add(CreateScenario(
                "GETBF_LowerNibble",
                "Get lower 4 bits (nibble)",
                "W", "CONSTANT",
                "W1 GETBF $0,$4",
                CreateInitialState(pc: 0x1000, i1: 0x12345678),
                CreateFinalState(0x1004, i1: 0x00000008, st: 0)));

            return scenarios;
        }

        #endregion

        #region PUTBF Scenarios

        private List<InstructionTestScenario> GeneratePutbfScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // PUTBF - Put Bitfield
            // Prefix register contains VALUE to insert
            // First operand is DESTINATION (writable register/memory)
            // Format: tn PUTBF <dest>,<startBit>,<width>
            // W1 PUTBF I2,$0,$4 = insert lower 4 bits of I1 into I2 at bit 0

            scenarios.Add(CreateScenario(
                "PUTBF_LowerNibble",
                "Set lower 4 bits",
                "W", "REGISTER",
                "W1 PUTBF I2,$0,$4",
                CreateInitialState(pc: 0x1000, i1: 0x0000000F, i2: 0x12345670),
                CreateFinalState(0x1004, i1: 0x0000000F, i2: 0x1234567F, st: 0)));

            return scenarios;
        }

        #endregion

        #region GETB Scenarios

        private List<InstructionTestScenario> GenerateGetbScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // GETB - Get Byte/Bits
            // Variant of bitfield extraction

            scenarios.Add(CreateScenario(
                "GETB_Basic",
                "Get bits",
                "W", "CONSTANT",
                "W1 GETB $0",
                CreateInitialState(pc: 0x1000, i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0x00000078, st: 0)));

            return scenarios;
        }

        #endregion
    }
}
