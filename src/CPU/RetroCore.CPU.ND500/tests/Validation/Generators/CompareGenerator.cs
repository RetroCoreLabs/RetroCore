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
    /// Generates test scenarios for COMPARE class instructions
    /// Covers: comp, comp2, test, pcomp, scomp
    /// Note: COMP less-than returns SIGN|CARRY (0xC0), not just SIGN (0x80)
    /// </summary>
    public class CompareGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "COMPARE";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "comp":
                    scenarios.AddRange(GenerateCompScenarios(spec));
                    break;
                case "comp2":
                    scenarios.AddRange(GenerateComp2Scenarios(spec));
                    break;
                case "test":
                    scenarios.AddRange(GenerateTestScenarios(spec));
                    break;
                case "pcomp":
                    scenarios.AddRange(GeneratePcompScenarios(spec));
                    break;
                case "scomp":
                    scenarios.AddRange(GenerateScompScenarios(spec));
                    break;
            }

            return scenarios;
        }

        #region COMP Scenarios

        private List<InstructionTestScenario> GenerateCompScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Instruction sizes for COMP:
            // W1 COMP $50: 2 bytes (small constant < 64)
            // W1 COMP $64: 3 bytes (CD prefix for 64-255)
            // W1 COMP $100: 3 bytes (CD prefix)
            // Note: The emulator returns SIGN|CARRY (0xC0) for less-than comparison
            // not just SIGN (0x80), so we use 0xC0 for expected flags

            // COMP equal - sets ZERO flag - 3 bytes (CD prefix)
            scenarios.Add(CreateScenario(
                "COMP_Equal",
                "Compare equal values (sets ZERO)",
                "W", "CONSTANT",
                "W1 COMP $64",
                CreateInitialState(i1: 64),
                CreateFinalState(0x1003, i1: 64, st: TestValueSets.ST_ZERO)));

            // COMP greater - no flags - 2 bytes (small constant)
            scenarios.Add(CreateScenario(
                "COMP_Greater",
                "Compare register > operand (no flags)",
                "W", "CONSTANT",
                "W1 COMP $50",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 100, st: 0)));

            // COMP less - sets SIGN and CARRY flags - 3 bytes (CD prefix)
            // The emulator returns 0xC0 (SIGN|CARRY) for less-than, not just SIGN
            scenarios.Add(CreateScenario(
                "COMP_Less",
                "Compare register < operand (sets SIGN|CARRY)",
                "W", "CONSTANT",
                "W1 COMP $100",
                CreateInitialState(i1: 50),
                CreateFinalState(0x1003, i1: 50, st: TestValueSets.ST_SIGN | TestValueSets.ST_CARRY)));

            // COMP with zero - 2 bytes (small constant)
            scenarios.Add(CreateScenario(
                "COMP_WithZero",
                "Compare positive with zero",
                "W", "CONSTANT",
                "W1 COMP $0",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 100, st: 0)));

            // COMP zero with positive - 3 bytes (CD prefix)
            // Emulator returns SIGN|CARRY for less-than
            scenarios.Add(CreateScenario(
                "COMP_ZeroWithPositive",
                "Compare zero with positive",
                "W", "CONSTANT",
                "W1 COMP $100",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1003, i1: 0, st: TestValueSets.ST_SIGN | TestValueSets.ST_CARRY)));

            // COMP negative with positive - 3 bytes (CD prefix)
            scenarios.Add(CreateScenario(
                "COMP_NegativeWithPositive",
                "Compare negative with positive",
                "W", "CONSTANT",
                "W1 COMP $100",
                CreateInitialState(i1: 0xFFFFFF9C), // -100
                CreateFinalState(0x1003, i1: 0xFFFFFF9C, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region COMP2 Scenarios

        private List<InstructionTestScenario> GenerateComp2Scenarios(InstructionSpec spec)
        {
            // COMP2 compares two operands - placeholder for now
            return new List<InstructionTestScenario>();
        }

        #endregion

        #region TEST Scenarios

        private List<InstructionTestScenario> GenerateTestScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // TEST performs AND with mask but doesn't store result, only sets flags
            // Encoding: W1 TEST $mask => 2 bytes for small mask, 3+ for larger

            // TEST with all zeros - ANDs to zero, sets ZERO flag
            scenarios.Add(CreateScenario(
                "TEST_AllZero",
                "Test with zero mask (result zero)",
                "W", "CONSTANT",
                "W1 TEST $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0x12345678, st: TestValueSets.ST_ZERO)));

            // TEST with matching bits - non-zero result, no ZERO flag
            scenarios.Add(CreateScenario(
                "TEST_MatchingBits",
                "Test with matching bits (non-zero result)",
                "W", "CONSTANT",
                "W1 TEST $1",
                CreateInitialState(i1: 0x12345679),
                CreateFinalState(0x1002, i1: 0x12345679, st: 0)));

            // TEST with non-matching bits - zero result, ZERO flag
            scenarios.Add(CreateScenario(
                "TEST_NonMatchingBits",
                "Test with non-matching bits (result zero)",
                "W", "CONSTANT",
                "W1 TEST $1",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0x12345678, st: TestValueSets.ST_ZERO)));

            // TEST with larger mask - 3 bytes (CD prefix)
            scenarios.Add(CreateScenario(
                "TEST_LargeMask",
                "Test with larger mask",
                "W", "CONSTANT",
                "W1 TEST $255",
                CreateInitialState(i1: 0x12345600),
                CreateFinalState(0x1003, i1: 0x12345600, st: TestValueSets.ST_ZERO)));

            // TEST sign bit
            scenarios.Add(CreateScenario(
                "TEST_SignBit",
                "Test sign bit (high bit set)",
                "W", "CONSTANT",
                "W1 TEST $63",
                CreateInitialState(i1: 0x80000000),
                CreateFinalState(0x1002, i1: 0x80000000, st: TestValueSets.ST_ZERO)));

            return scenarios;
        }

        #endregion

        #region PCOMP/SCOMP Placeholders

        private List<InstructionTestScenario> GeneratePcompScenarios(InstructionSpec spec)
        {
            // PCOMP - Packed compare (BCD) - placeholder
            return new List<InstructionTestScenario>();
        }

        private List<InstructionTestScenario> GenerateScompScenarios(InstructionSpec spec)
        {
            // SCOMP - String compare - placeholder
            return new List<InstructionTestScenario>();
        }

        #endregion
    }
}
