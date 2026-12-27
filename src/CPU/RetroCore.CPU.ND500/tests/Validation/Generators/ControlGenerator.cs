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
    /// Generates test scenarios for CONTROL class instructions
    /// Covers: noop, bp (breakpoint), setk, set1, sete, clte, solo, tset, init
    ///
    /// Control Instructions:
    /// - NOOP: No operation (advances PC only)
    /// - BP: Breakpoint (causes trap for debugging)
    /// - SETK: Set key register
    /// - SET1: Set bit in register
    /// - SETE: Set enable flag
    /// - CLTE: Clear trap enable
    /// - SOLO: Solo mode (single-step)
    /// - TSET: Test and set (atomic)
    /// - INIT: Initialize
    /// </summary>
    public class ControlGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "CONTROL";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "noop":
                    scenarios.AddRange(GenerateNoopScenarios(spec));
                    break;
                case "setk":
                    scenarios.AddRange(GenerateSetkScenarios(spec));
                    break;
                case "set1":
                    scenarios.AddRange(GenerateSet1Scenarios(spec));
                    break;
                case "tset":
                    scenarios.AddRange(GenerateTsetScenarios(spec));
                    break;
                case "sete":
                    scenarios.AddRange(GenerateSeteScenarios(spec));
                    break;
                case "clte":
                    scenarios.AddRange(GenerateClteScenarios(spec));
                    break;
                case "solo":
                    scenarios.AddRange(GenerateSoloScenarios(spec));
                    break;
                case "init":
                    scenarios.AddRange(GenerateInitScenarios(spec));
                    break;
                case "bp":
                    // BP causes a trap - needs special handling
                    // Placeholder - trap handling tests need different setup
                    break;
            }

            return scenarios;
        }

        #region NOOP Scenarios

        private List<InstructionTestScenario> GenerateNoopScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // NOOP - No Operation
            // - Does nothing except advance PC
            // - Encoding: 1 byte (0x00)

            scenarios.Add(CreateScenario(
                "NOOP_Basic",
                "No operation - PC advances by 1",
                "W", "REGISTER",
                "noop",
                CreateInitialState(pc: 0x1000, i1: 0x12345678),
                CreateFinalState(0x1001, i1: 0x12345678, st: 0)));

            // NOOP preserves all registers
            scenarios.Add(CreateScenario(
                "NOOP_PreservesState",
                "No operation preserves all state",
                "W", "REGISTER",
                "noop",
                CreateInitialState(pc: 0x1000, i1: 100, i2: 200, st: TestValueSets.ST_ZERO),
                CreateFinalState(0x1001, i1: 100, i2: 200, st: TestValueSets.ST_ZERO)));

            return scenarios;
        }

        #endregion

        #region SETK Scenarios

        private List<InstructionTestScenario> GenerateSetkScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SETK - Set Key register
            // Used for setting a key value (for keyed operations)
            // Encoding: setk $value

            scenarios.Add(CreateScenario(
                "SETK_Zero",
                "Set key to zero",
                "W", "CONSTANT",
                "setk $0",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            scenarios.Add(CreateScenario(
                "SETK_Small",
                "Set key to small value",
                "W", "CONSTANT",
                "setk $42",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region SET1 Scenarios

        private List<InstructionTestScenario> GenerateSet1Scenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SET1 - Set bit to 1
            // Sets a specific bit in a register or memory location
            // Encoding: BY1 SET1 $bit (sets bit in BY1)

            // Set bit 0 in BY1
            scenarios.Add(CreateScenario(
                "SET1_Bit0",
                "Set bit 0 to 1",
                "BY", "CONSTANT",
                "BY1 SET1 $0",
                CreateInitialState(pc: 0x1000, i1: 0),
                CreateFinalState(0x1002, i1: 1, st: 0)));

            // Set bit 7 in BY1
            scenarios.Add(CreateScenario(
                "SET1_Bit7",
                "Set bit 7 to 1",
                "BY", "CONSTANT",
                "BY1 SET1 $7",
                CreateInitialState(pc: 0x1000, i1: 0),
                CreateFinalState(0x1002, i1: 0x80, st: TestValueSets.ST_SIGN)));

            // Set bit in non-zero value
            scenarios.Add(CreateScenario(
                "SET1_NonZero",
                "Set bit in non-zero value",
                "BY", "CONSTANT",
                "BY1 SET1 $4",
                CreateInitialState(pc: 0x1000, i1: 0x03),
                CreateFinalState(0x1002, i1: 0x13, st: 0)));

            return scenarios;
        }

        #endregion

        #region TSET Scenarios

        private List<InstructionTestScenario> GenerateTsetScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // TSET - Test and Set (atomic operation)
            // Tests a bit and sets it atomically
            // Used for synchronization/locking
            // Sets ZERO flag if bit was already set

            scenarios.Add(CreateScenario(
                "TSET_BitClear",
                "Test and set on clear bit",
                "BY", "CONSTANT",
                "BY1 TSET $0",
                CreateInitialState(pc: 0x1000, i1: 0),
                CreateFinalState(0x1002, i1: 1, st: 0)));

            scenarios.Add(CreateScenario(
                "TSET_BitSet",
                "Test and set on already set bit",
                "BY", "CONSTANT",
                "BY1 TSET $0",
                CreateInitialState(pc: 0x1000, i1: 1),
                CreateFinalState(0x1002, i1: 1, st: TestValueSets.ST_ZERO)));

            return scenarios;
        }

        #endregion

        #region SETE Scenarios

        private List<InstructionTestScenario> GenerateSeteScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SETE - Set Enable
            // Enables specific interrupt or trap handling
            // Encoding: sete $mask

            scenarios.Add(CreateScenario(
                "SETE_Basic",
                "Set enable flags",
                "W", "CONSTANT",
                "sete $1",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region CLTE Scenarios

        private List<InstructionTestScenario> GenerateClteScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // CLTE - Clear Trap Enable
            // Clears specific trap enable bits
            // Encoding: clte $mask

            scenarios.Add(CreateScenario(
                "CLTE_Basic",
                "Clear trap enable flags",
                "W", "CONSTANT",
                "clte $1",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region SOLO Scenarios

        private List<InstructionTestScenario> GenerateSoloScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SOLO - Solo mode (single-step execution)
            // Enables single-step debugging mode
            // Encoding: solo

            scenarios.Add(CreateScenario(
                "SOLO_Enable",
                "Enable solo (single-step) mode",
                "W", "REGISTER",
                "solo",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion

        #region INIT Scenarios

        private List<InstructionTestScenario> GenerateInitScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // INIT - Initialize
            // Initialization instruction
            // Encoding: init

            scenarios.Add(CreateScenario(
                "INIT_Basic",
                "Initialize",
                "W", "REGISTER",
                "init",
                CreateInitialState(pc: 0x1000),
                CreateFinalState(0x1002, st: 0)));

            return scenarios;
        }

        #endregion
    }
}
