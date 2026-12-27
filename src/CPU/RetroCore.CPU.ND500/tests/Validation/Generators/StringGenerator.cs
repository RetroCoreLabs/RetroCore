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
    /// Generates test scenarios for STRING class instructions
    /// Covers: smove, sfill, smatch, sscan, sskip, sspan, scotr, smvtr, etc.
    ///
    /// String Instructions operate on:
    /// - Source address (typically in I1 or memory)
    /// - Destination address (typically in I2 or memory)
    /// - Length (typically in I3 or immediate)
    ///
    /// Note: String operations require memory setup for source/destination buffers
    /// </summary>
    public class StringGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "STRING";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "sfill":
                    scenarios.AddRange(GenerateSfillScenarios(spec));
                    break;
                case "smove":
                    scenarios.AddRange(GenerateSmoveScenarios(spec));
                    break;
                case "sscan":
                    scenarios.AddRange(GenerateSscanScenarios(spec));
                    break;
                case "sskip":
                    scenarios.AddRange(GenerateSskipScenarios(spec));
                    break;
                case "smatch":
                    scenarios.AddRange(GenerateSmatchScenarios(spec));
                    break;
                // Additional string operations - placeholders
                case "sspan":
                case "scotr":
                case "smvtr":
                case "smvtu":
                case "smvun":
                case "smvwh":
                case "smovn":
                case "sfilln":
                case "scopa":
                case "scopt":
                case "scpuno":
                case "schpar":
                case "sspar":
                    // Complex string ops need memory setup
                    break;
            }

            return scenarios;
        }

        #region SFILL Scenarios

        private List<InstructionTestScenario> GenerateSfillScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SFILL - String Fill
            // Fills a memory region with a character
            // Requires: destination address, length, fill character

            // Note: Full test would require memory validation
            // These are placeholder scenarios

            scenarios.Add(CreateScenario(
                "SFILL_Basic",
                "Fill string with character",
                "BY", "REGISTER",
                "SFILL",
                CreateStringInitialState(pc: 0x1000, destAddr: 0x2000, length: 10, fillChar: 0x20),
                CreateStringFinalState(pc: 0x1002)));

            return scenarios;
        }

        #endregion

        #region SMOVE Scenarios

        private List<InstructionTestScenario> GenerateSmoveScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SMOVE - String Move
            // Copies bytes from source to destination
            // Requires: source address, destination address, length

            scenarios.Add(CreateScenario(
                "SMOVE_Basic",
                "Move string from source to destination",
                "BY", "REGISTER",
                "SMOVE",
                CreateStringInitialState(pc: 0x1000, srcAddr: 0x2000, destAddr: 0x3000, length: 10),
                CreateStringFinalState(pc: 0x1002)));

            return scenarios;
        }

        #endregion

        #region SSCAN Scenarios

        private List<InstructionTestScenario> GenerateSscanScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SSCAN - String Scan
            // Scans string for a character
            // Returns position or sets flags if not found

            scenarios.Add(CreateScenario(
                "SSCAN_Basic",
                "Scan string for character",
                "BY", "REGISTER",
                "SSCAN",
                CreateStringInitialState(pc: 0x1000, srcAddr: 0x2000, length: 10, scanChar: 0x41),
                CreateStringFinalState(pc: 0x1002)));

            return scenarios;
        }

        #endregion

        #region SSKIP Scenarios

        private List<InstructionTestScenario> GenerateSskipScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SSKIP - String Skip
            // Skips characters matching a condition

            scenarios.Add(CreateScenario(
                "SSKIP_Basic",
                "Skip matching characters",
                "BY", "REGISTER",
                "SSKIP",
                CreateStringInitialState(pc: 0x1000, srcAddr: 0x2000, length: 10),
                CreateStringFinalState(pc: 0x1002)));

            return scenarios;
        }

        #endregion

        #region SMATCH Scenarios

        private List<InstructionTestScenario> GenerateSmatchScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SMATCH - String Match
            // Compares two strings
            // Sets ZERO flag if match, other flags for comparison result

            scenarios.Add(CreateScenario(
                "SMATCH_Basic",
                "Match two strings",
                "BY", "REGISTER",
                "SMATCH",
                CreateStringInitialState(pc: 0x1000, srcAddr: 0x2000, destAddr: 0x3000, length: 10),
                CreateStringFinalState(pc: 0x1002)));

            return scenarios;
        }

        #endregion

        #region Helper Methods

        private ND500State CreateStringInitialState(uint pc, uint? srcAddr = null, uint? destAddr = null,
            uint? length = null, uint? fillChar = null, uint? scanChar = null)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState { PC = pc },
                Ram = new int[0][]
            };

            // String operations typically use:
            // I1 = source address
            // I2 = destination address
            // I3 = length
            // I4 = character (for fill/scan)
            if (srcAddr.HasValue) state.Regs.I1 = srcAddr.Value;
            if (destAddr.HasValue) state.Regs.I2 = destAddr.Value;
            if (length.HasValue) state.Regs.I3 = length.Value;
            if (fillChar.HasValue || scanChar.HasValue)
                state.Regs.I4 = fillChar ?? scanChar ?? 0;

            return state;
        }

        private ND500State CreateStringFinalState(uint pc, uint? st = null)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState { PC = pc },
                Ram = new int[0][]
            };

            if (st.HasValue) state.Regs.ST = st.Value;

            return state;
        }

        #endregion
    }
}
