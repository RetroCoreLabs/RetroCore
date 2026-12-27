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
    /// Generates test scenarios for MOVE class instructions
    /// Covers: := (assignment), move, clr, clrk
    /// Format: w1 := $value (load immediate to register)
    /// </summary>
    public class MoveGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "MOVE";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case ":=":
                    scenarios.AddRange(GenerateAssignScenarios(spec));
                    break;
                case "move":
                    scenarios.AddRange(GenerateMoveScenarios(spec));
                    break;
                case "clr":
                    scenarios.AddRange(GenerateClrScenarios(spec));
                    break;
                case "clrk":
                    scenarios.AddRange(GenerateClrkScenarios(spec));
                    break;
            }

            return scenarios;
        }

        #region Assignment (:=) Scenarios

        private List<InstructionTestScenario> GenerateAssignScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Assignment of zero to register - 2 bytes (0C 00)
            // w1 := $0 sets I1 to 0
            scenarios.Add(CreateScenario(
                "ASSIGN_Zero",
                "Assign zero to register",
                "W", "CONSTANT",
                "w1 := $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // Assignment of small value - 2 bytes (small constant < 64)
            // w1 := $50 sets I1 to 50
            scenarios.Add(CreateScenario(
                "ASSIGN_Small",
                "Assign small constant to register",
                "W", "CONSTANT",
                "w1 := $50",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1002, i1: 50, st: 0)));

            // Assignment of medium value - 4 bytes (CE prefix for 16-bit constant)
            // $1234 decimal = 0x4D2
            scenarios.Add(CreateScenario(
                "ASSIGN_Medium",
                "Assign medium constant to register",
                "W", "CONSTANT",
                "w1 := $1234",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1004, i1: 1234, st: 0)));

            // Assignment of large value - 6 bytes (CF prefix for 32-bit constant)
            // $100000 decimal = 0x186A0
            scenarios.Add(CreateScenario(
                "ASSIGN_Large",
                "Assign large constant to register",
                "W", "CONSTANT",
                "w1 := $100000",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1006, i1: 100000, st: 0)));

            // Assignment of max 32-bit value - 6 bytes (CF prefix for 32-bit constant)
            scenarios.Add(CreateScenario(
                "ASSIGN_MaxValue",
                "Assign max 32-bit value",
                "W", "CONSTANT",
                "w1 := $4294967295",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1006, i1: 0xFFFFFFFF, st: TestValueSets.ST_SIGN)));

            // Assignment to I2 register
            scenarios.Add(CreateScenario(
                "ASSIGN_ToI2",
                "Assign constant to I2 register",
                "W", "CONSTANT",
                "w2 := $100",
                CreateInitialState(i2: 0),
                CreateFinalState(0x1003, i2: 100, st: 0)));

            return scenarios;
        }

        #endregion

        #region MOVE Scenarios

        private List<InstructionTestScenario> GenerateMoveScenarios(InstructionSpec spec)
        {
            // MOVE instruction moves data between operands
            // Syntax: W MOVE <source>, <dest>
            // This is more complex as it requires memory operands in many cases
            // Placeholder for now - requires different test setup

            return new List<InstructionTestScenario>();
        }

        #endregion

        #region CLR (Clear) Scenarios

        private List<InstructionTestScenario> GenerateClrScenarios(InstructionSpec spec)
        {
            // CLR instruction clears a register or memory location
            // Placeholder - need to verify syntax

            return new List<InstructionTestScenario>();
        }

        #endregion

        #region CLRK Scenarios

        private List<InstructionTestScenario> GenerateClrkScenarios(InstructionSpec spec)
        {
            // CLRK instruction - clear with key?
            // Placeholder - need to verify syntax

            return new List<InstructionTestScenario>();
        }

        #endregion
    }
}
