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
    /// Generates test scenarios for IO class instructions
    /// Covers: riom (Register I/O Move)
    ///
    /// IO Instructions:
    /// - RIOM: Register I/O Move - transfers data between registers and I/O devices
    ///
    /// Note: IO operations typically require:
    /// - Supervisor privilege
    /// - Device simulation/mocking
    /// - Specific device addresses and protocols
    /// </summary>
    public class IOGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "IO";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "riom":
                    scenarios.AddRange(GenerateRiomScenarios(spec));
                    break;
            }

            return scenarios;
        }

        #region RIOM Scenarios

        private List<InstructionTestScenario> GenerateRiomScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // RIOM - Register I/O Move
            // Performs I/O operations between registers and devices
            //
            // Note: RIOM requires:
            // - Supervisor mode (will trap in user mode)
            // - Valid device address
            // - Proper device simulation
            //
            // For testing, we can only verify:
            // - Instruction encoding
            // - User mode privilege violation (trap)

            // RIOM in supervisor mode - requires device setup
            // Placeholder test - actual I/O requires device simulation
            scenarios.Add(CreateScenario(
                "RIOM_Placeholder",
                "RIOM instruction (requires device simulation)",
                "W", "REGISTER",
                "RIOM $0",
                CreateInitialState(pc: 0x1000, i1: 0),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion
    }
}
