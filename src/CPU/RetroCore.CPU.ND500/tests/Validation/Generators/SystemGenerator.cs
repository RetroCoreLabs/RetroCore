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
    /// Generates test scenarios for SYSTEM class instructions
    /// Covers: intr, laddr, cind, lcntxt, scntxt, lregbl, sregbl, etc.
    ///
    /// System Instructions (most require supervisor privilege):
    /// - INTR: Software interrupt
    /// - LADDR: Load address
    /// - CIND: Call indirect
    /// - LCNTXT/SCNTXT: Load/Store context
    /// - LREGBL/SREGBL: Load/Store register block
    /// - Various MMU and privilege operations
    /// </summary>
    public class SystemGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "SYSTEM";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "laddr":
                    scenarios.AddRange(GenerateLaddrScenarios(spec));
                    break;
                case "bladdr":
                    scenarios.AddRange(GenerateBladdrScenarios(spec));
                    break;
                case "rladdr":
                    scenarios.AddRange(GenerateRladdrScenarios(spec));
                    break;
                case "intr":
                    scenarios.AddRange(GenerateIntrScenarios(spec));
                    break;
                case "rdus":
                    scenarios.AddRange(GenerateRdusScenarios(spec));
                    break;
                case "wdus":
                    scenarios.AddRange(GenerateWdusScenarios(spec));
                    break;
                // Many system instructions require supervisor mode
                // Placeholder for others
                case "cind":
                case "lind":
                case "lcntxt":
                case "scntxt":
                case "lregbl":
                case "sregbl":
                case "phyladr":
                case "sloca":
                case "svers":
                case "pcc":
                case "dcc":
                case "pctsb":
                case "dctsb":
                case "pmon":
                case "dmon":
                case "pmof":
                case "dmof":
                case "rpgu":
                case "cpgu":
                case "zpgu":
                case "rwip":
                case "cwip":
                case "zwip":
                case "rphs":
                case "wphs":
                case "freeb":
                case "ddirt":
                case "tutti":
                case "int":
                    // These require supervisor privilege or special setup
                    break;
            }

            return scenarios;
        }

        #region LADDR Scenarios

        private List<InstructionTestScenario> GenerateLaddrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // LADDR - Load Address
            // Loads an effective address into a register
            // Useful for getting pointers without dereferencing

            scenarios.Add(CreateScenario(
                "LADDR_Constant",
                "Load constant address",
                "W", "CONSTANT",
                "W1 LADDR $4096",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1004, i1: 4096, st: 0)));

            return scenarios;
        }

        #endregion

        #region BLADDR Scenarios

        private List<InstructionTestScenario> GenerateBladdrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // BLADDR - Base Load Address
            // Loads address using base register

            scenarios.Add(CreateScenario(
                "BLADDR_Basic",
                "Load base-relative address",
                "W", "REGISTER",
                "W1 BLADDR",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region RLADDR Scenarios

        private List<InstructionTestScenario> GenerateRladdrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // RLADDR - Register Load Address
            // Loads address from register

            scenarios.Add(CreateScenario(
                "RLADDR_Basic",
                "Load address from register",
                "W", "REGISTER",
                "W1 RLADDR",
                CreateInitialState(pc: 0x1000, i1: 0x2000),
                CreateFinalState(0x1002, i1: 0x2000, st: 0)));

            return scenarios;
        }

        #endregion

        #region INTR Scenarios

        private List<InstructionTestScenario> GenerateIntrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // INTR - Software Interrupt
            // Triggers a software interrupt
            // Note: This causes a trap, needs special test handling

            // Placeholder - interrupt handling requires trap vector setup
            scenarios.Add(CreateScenario(
                "INTR_Basic",
                "Software interrupt",
                "W", "CONSTANT",
                "INTR $0",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region RDUS Scenarios

        private List<InstructionTestScenario> GenerateRdusScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // RDUS - Read User Status
            // Reads user-accessible status information

            scenarios.Add(CreateScenario(
                "RDUS_Basic",
                "Read user status",
                "W", "REGISTER",
                "RDUS",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region WDUS Scenarios

        private List<InstructionTestScenario> GenerateWdusScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // WDUS - Write User Status
            // Writes user-accessible status information

            scenarios.Add(CreateScenario(
                "WDUS_Basic",
                "Write user status",
                "W", "REGISTER",
                "WDUS",
                CreateInitialState(pc: 0x1000, i1: 0),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion
    }
}
