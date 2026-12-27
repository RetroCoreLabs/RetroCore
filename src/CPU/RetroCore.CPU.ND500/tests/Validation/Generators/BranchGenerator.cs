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
    /// Generates test scenarios for BRANCH class instructions
    /// Covers: go (unconditional), if=go, if><go, if>go, if&lt;go, if>=go, if&lt;=go
    ///         if>>go, if>>=go, if&lt;&lt;go, if&lt;&lt;=go (unsigned comparisons)
    ///         ifkgo, if-kgo (key-based branches), jumpg, ifstgo
    /// Format: mnemonic $offset
    /// PC advancement per ND-500 reference manual:
    ///   - Branch taken: PC_start + displacement (relative to instruction START)
    ///   - Branch not taken: PC_start + instruction_size (advance past instruction)
    /// Note: jumpg uses ABSOLUTE addressing (jumps to $addr), not relative like go
    /// </summary>
    public class BranchGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "BRANCH";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "go":
                    scenarios.AddRange(GenerateGoScenarios(spec));
                    break;
                case "jumpg":
                    scenarios.AddRange(GenerateJumpgScenarios(spec));
                    break;
                case "if=go":
                    scenarios.AddRange(GenerateIfEqualGoScenarios(spec));
                    break;
                case "if><go":
                    scenarios.AddRange(GenerateIfNotEqualGoScenarios(spec));
                    break;
                case "if>go":
                    scenarios.AddRange(GenerateIfGreaterGoScenarios(spec));
                    break;
                case "if<go":
                    scenarios.AddRange(GenerateIfLessGoScenarios(spec));
                    break;
                case "if>=go":
                    scenarios.AddRange(GenerateIfGreaterEqualGoScenarios(spec));
                    break;
                case "if<=go":
                    scenarios.AddRange(GenerateIfLessEqualGoScenarios(spec));
                    break;
                // Unsigned comparisons
                case "if>>go":
                case "if>>=go":
                case "if<<go":
                case "if<<=go":
                    // Placeholder - unsigned comparisons need separate flag handling
                    break;
                // Key-based branches
                case "ifkgo":
                case "if-kgo":
                    // Placeholder - key-based branches need special setup
                    break;
                // Status-based branch
                case "ifstgo":
                    scenarios.AddRange(GenerateIfstgoScenarios(spec));
                    break;
            }

            return scenarios;
        }

        #region GO (Unconditional Branch) Scenarios

        private List<InstructionTestScenario> GenerateGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // go $4 - forward jump by 4 bytes
            // PC = 0x1000, displacement = 4
            // Final PC = 0x1000 + 4 = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "GO_Forward_Small",
                "Unconditional forward jump by 4",
                "W", "CONSTANT",
                "go $4",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1004, st: 0)));

            // go $16 - forward jump by 16 bytes
            // Final PC = 0x1000 + 16 = 0x1010
            scenarios.Add(CreateScenario(
                "GO_Forward_Medium",
                "Unconditional forward jump by 16",
                "W", "CONSTANT",
                "go $16",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1010, st: 0)));

            // go $0 - jump by 0 (jumps to instruction start = infinite loop)
            // Final PC = 0x1000 + 0 = 0x1000
            scenarios.Add(CreateScenario(
                "GO_Zero",
                "Jump by zero offset (infinite loop)",
                "W", "CONSTANT",
                "go $0",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1000, st: 0)));

            return scenarios;
        }

        #endregion

        #region JUMPG Scenarios

        private List<InstructionTestScenario> GenerateJumpgScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // jumpg $4 - appears to jump to ABSOLUTE address, not relative
            // Initial PC: 0x1000, jumpg $4 => Final PC: 0x0004 (absolute)
            scenarios.Add(CreateScenario(
                "JUMPG_Absolute",
                "Jump-go to absolute address 4",
                "W", "CONSTANT",
                "jumpg $4",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x0004, st: 0)));

            return scenarios;
        }

        #endregion

        #region IF=GO (Branch if Equal/Zero) Scenarios

        private List<InstructionTestScenario> GenerateIfEqualGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // if=go with ZERO flag set - should branch
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "IF_EQ_GO_Taken",
                "Branch if equal - ZERO flag set (taken)",
                "W", "CONSTANT",
                "if=go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1004, st: TestValueSets.ST_ZERO)));

            // if=go with ZERO flag NOT set - should NOT branch
            // PC = 0x1000, Final PC = 0x1002 (advances past instruction)
            scenarios.Add(CreateScenario(
                "IF_EQ_GO_NotTaken",
                "Branch if equal - ZERO flag not set (not taken)",
                "W", "CONSTANT",
                "if=go $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region IF><GO (Branch if Not Equal) Scenarios

        private List<InstructionTestScenario> GenerateIfNotEqualGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // if><go with ZERO flag NOT set - should branch
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "IF_NE_GO_Taken",
                "Branch if not equal - ZERO flag not set (taken)",
                "W", "CONSTANT",
                "if><go $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1004, st: 0)));

            // if><go with ZERO flag set - should NOT branch
            scenarios.Add(CreateScenario(
                "IF_NE_GO_NotTaken",
                "Branch if not equal - ZERO flag set (not taken)",
                "W", "CONSTANT",
                "if><go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1002, st: TestValueSets.ST_ZERO)));

            return scenarios;
        }

        #endregion

        #region IF>GO (Branch if Greater Than) Scenarios

        private List<InstructionTestScenario> GenerateIfGreaterGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // if>go with neither ZERO nor SIGN set - should branch (positive non-zero)
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "IF_GT_GO_Taken",
                "Branch if greater - positive non-zero (taken)",
                "W", "CONSTANT",
                "if>go $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1004, st: 0)));

            // if>go with ZERO set - should NOT branch
            scenarios.Add(CreateScenario(
                "IF_GT_GO_NotTaken_Zero",
                "Branch if greater - ZERO flag set (not taken)",
                "W", "CONSTANT",
                "if>go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1002, st: TestValueSets.ST_ZERO)));

            // if>go with SIGN set - should NOT branch (negative)
            scenarios.Add(CreateScenario(
                "IF_GT_GO_NotTaken_Negative",
                "Branch if greater - SIGN flag set (not taken)",
                "W", "CONSTANT",
                "if>go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_SIGN),
                CreateFinalState(0x1002, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region IF<GO (Branch if Less Than) Scenarios

        private List<InstructionTestScenario> GenerateIfLessGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // if<go with SIGN set and ZERO not set - should branch (negative)
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "IF_LT_GO_Taken",
                "Branch if less - SIGN flag set (taken)",
                "W", "CONSTANT",
                "if<go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_SIGN),
                CreateFinalState(0x1004, st: TestValueSets.ST_SIGN)));

            // if<go with SIGN not set - should NOT branch
            scenarios.Add(CreateScenario(
                "IF_LT_GO_NotTaken",
                "Branch if less - SIGN flag not set (not taken)",
                "W", "CONSTANT",
                "if<go $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region IF>=GO (Branch if Greater or Equal) Scenarios

        private List<InstructionTestScenario> GenerateIfGreaterEqualGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // if>=go with ZERO set - should branch
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "IF_GE_GO_Taken_Zero",
                "Branch if greater or equal - ZERO flag set (taken)",
                "W", "CONSTANT",
                "if>=go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1004, st: TestValueSets.ST_ZERO)));

            // if>=go with neither ZERO nor SIGN set - should branch (positive)
            scenarios.Add(CreateScenario(
                "IF_GE_GO_Taken_Positive",
                "Branch if greater or equal - positive (taken)",
                "W", "CONSTANT",
                "if>=go $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1004, st: 0)));

            // if>=go with SIGN set - should NOT branch (negative)
            scenarios.Add(CreateScenario(
                "IF_GE_GO_NotTaken",
                "Branch if greater or equal - SIGN flag set (not taken)",
                "W", "CONSTANT",
                "if>=go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_SIGN),
                CreateFinalState(0x1002, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region IF<=GO (Branch if Less or Equal) Scenarios

        private List<InstructionTestScenario> GenerateIfLessEqualGoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // if<=go with ZERO set - should branch
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)
            scenarios.Add(CreateScenario(
                "IF_LE_GO_Taken_Zero",
                "Branch if less or equal - ZERO flag set (taken)",
                "W", "CONSTANT",
                "if<=go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1004, st: TestValueSets.ST_ZERO)));

            // if<=go with SIGN set - should branch (negative)
            scenarios.Add(CreateScenario(
                "IF_LE_GO_Taken_Negative",
                "Branch if less or equal - SIGN flag set (taken)",
                "W", "CONSTANT",
                "if<=go $4",
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_SIGN),
                CreateFinalState(0x1004, st: TestValueSets.ST_SIGN)));

            // if<=go with neither ZERO nor SIGN set - should NOT branch (positive non-zero)
            scenarios.Add(CreateScenario(
                "IF_LE_GO_NotTaken",
                "Branch if less or equal - positive non-zero (not taken)",
                "W", "CONSTANT",
                "if<=go $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region IFSTGO (Branch if Status) Scenarios

        private List<InstructionTestScenario> GenerateIfstgoScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // IFSTGO $mask, $offset - branches if (ST AND mask) != 0
            // Takes two operands: status mask and branch offset
            // PC = 0x1000, displacement = 4, Final PC = 0x1004 (relative to instruction START)

            // IFSTGO with ZERO flag mask - branch if ZERO is set
            scenarios.Add(CreateScenario(
                "IFSTGO_ZeroSet_Taken",
                "Branch if ZERO flag set (taken)",
                "W", "CONSTANT",
                "ifstgo $32, $4",  // $32 = 0x20 = ST_ZERO
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1004, st: TestValueSets.ST_ZERO)));

            // IFSTGO with ZERO flag mask - not taken when ZERO not set
            scenarios.Add(CreateScenario(
                "IFSTGO_ZeroNotSet_NotTaken",
                "Branch if ZERO flag set (not taken)",
                "W", "CONSTANT",
                "ifstgo $32, $4",
                CreateInitialState(pc: 0x1000, st: 0),
                CreateFinalState(0x1002, st: 0)));

            // IFSTGO with SIGN flag mask - branch if SIGN is set
            scenarios.Add(CreateScenario(
                "IFSTGO_SignSet_Taken",
                "Branch if SIGN flag set (taken)",
                "W", "CONSTANT",
                "ifstgo $128, $4",  // $128 = 0x80 = ST_SIGN
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_SIGN),
                CreateFinalState(0x1004, st: TestValueSets.ST_SIGN)));

            // IFSTGO with CARRY flag mask - branch if CARRY is set
            scenarios.Add(CreateScenario(
                "IFSTGO_CarrySet_Taken",
                "Branch if CARRY flag set (taken)",
                "W", "CONSTANT",
                "ifstgo $64, $4",  // $64 = 0x40 = ST_CARRY
                CreateInitialState(pc: 0x1000, st: TestValueSets.ST_CARRY),
                CreateFinalState(0x1004, st: TestValueSets.ST_CARRY)));

            return scenarios;
        }

        #endregion
    }
}
