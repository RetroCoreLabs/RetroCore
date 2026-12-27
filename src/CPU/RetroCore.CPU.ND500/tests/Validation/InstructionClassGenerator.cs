//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Base class for instruction class-specific test generators
    /// Each instruction class (ARITHMETIC, LOGICAL, etc.) has a derived generator
    /// </summary>
    public abstract class InstructionClassGenerator
    {
        /// <summary>
        /// The instruction class this generator handles (e.g., "ARITHMETIC")
        /// </summary>
        public abstract string InstructionClass { get; }

        /// <summary>
        /// Default PC address for generated tests
        /// </summary>
        protected const uint DefaultPC = 0x1000;

        /// <summary>
        /// Generate test scenarios for a specific instruction
        /// </summary>
        /// <param name="spec">Instruction specification from instructions.json</param>
        /// <returns>List of test scenarios for this instruction</returns>
        public abstract List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec);

        /// <summary>
        /// Generate test scenarios for a mnemonic (may have multiple specs)
        /// </summary>
        /// <param name="specs">All instruction specs for this mnemonic</param>
        /// <returns>List of test scenarios</returns>
        public virtual List<InstructionTestScenario> GenerateScenariosForMnemonic(List<InstructionSpec> specs)
        {
            var scenarios = new List<InstructionTestScenario>();

            if (specs == null || specs.Count == 0)
                return scenarios;

            // Use the first spec as representative for the mnemonic
            // Most mnemonics have the same behavior across variants
            scenarios.AddRange(GenerateScenarios(specs[0]));

            return scenarios;
        }

        /// <summary>
        /// Create a basic test scenario with initial and expected state
        /// </summary>
        protected InstructionTestScenario CreateScenario(
            string name,
            string description,
            string dataType,
            string addressingMode,
            string assembly,
            ND500State initialState,
            ND500State expectedFinalState)
        {
            return new InstructionTestScenario
            {
                Name = name,
                Description = description,
                DataType = dataType,
                AddressingMode = addressingMode,
                Assembly = assembly,
                InitialState = initialState,
                ExpectedFinalState = expectedFinalState
            };
        }

        /// <summary>
        /// Create initial state with PC and optional register values
        /// </summary>
        protected ND500State CreateInitialState(uint pc = DefaultPC, uint? i1 = null, uint? i2 = null, uint? i3 = null, uint? i4 = null, uint? st = null)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState { PC = pc },
                Ram = new int[0][]
            };

            if (i1.HasValue) state.Regs.I1 = i1.Value;
            if (i2.HasValue) state.Regs.I2 = i2.Value;
            if (i3.HasValue) state.Regs.I3 = i3.Value;
            if (i4.HasValue) state.Regs.I4 = i4.Value;
            if (st.HasValue) state.Regs.ST = st.Value;

            return state;
        }

        /// <summary>
        /// Create expected final state
        /// </summary>
        protected ND500State CreateFinalState(uint pc, uint? i1 = null, uint? i2 = null, uint? st = null)
        {
            var state = new ND500State
            {
                Regs = new ND500RegisterState { PC = pc },
                Ram = new int[0][]
            };

            if (i1.HasValue) state.Regs.I1 = i1.Value;
            if (i2.HasValue) state.Regs.I2 = i2.Value;
            if (st.HasValue) state.Regs.ST = st.Value;

            return state;
        }

        /// <summary>
        /// Calculate expected PC after instruction execution
        /// </summary>
        /// <param name="instructionSize">Size of instruction in bytes</param>
        /// <param name="initialPC">Starting PC value</param>
        protected uint CalculateNextPC(int instructionSize, uint initialPC = DefaultPC)
        {
            return initialPC + (uint)instructionSize;
        }

        /// <summary>
        /// Get typical instruction sizes for different instruction formats
        /// </summary>
        protected int GetTypicalInstructionSize(InstructionSpec spec)
        {
            // Most ND-500 instructions are 2-4 bytes
            // Simple register ops: 1-2 bytes
            // With constant operand: 2-4 bytes
            // Extended addressing: 3-6 bytes

            if (spec.OperandCount == 0)
                return 1; // No operands, likely 1 byte

            if (spec.OperandCount == 1)
                return 2; // Single operand, typically 2 bytes

            return 3; // Multiple operands, typically 3+ bytes
        }

        /// <summary>
        /// Generate a unique scenario name
        /// </summary>
        protected string GenerateScenarioName(string baseName, string dataType, string variant)
        {
            return $"{baseName}_{dataType}_{variant}";
        }

        /// <summary>
        /// Format assembly instruction with data type prefix
        /// </summary>
        protected string FormatAssembly(string mnemonic, string dataType, string operand)
        {
            string prefix = TestValueSets.GetTypePrefix(dataType);
            return $"{prefix}1 {mnemonic} {operand}";
        }

        /// <summary>
        /// Format assembly for two-operand instructions
        /// </summary>
        protected string FormatAssembly2Op(string mnemonic, string dataType, string op1, string op2)
        {
            string prefix = TestValueSets.GetTypePrefix(dataType);
            return $"{prefix}1 {mnemonic} {op1},{op2}";
        }
    }

    /// <summary>
    /// Generator statistics for reporting
    /// </summary>
    public class GeneratorStats
    {
        public string InstructionClass { get; set; }
        public int MnemonicsProcessed { get; set; }
        public int ScenariosGenerated { get; set; }
        public int Errors { get; set; }
        public List<string> ErrorMessages { get; set; } = new List<string>();
    }
}
