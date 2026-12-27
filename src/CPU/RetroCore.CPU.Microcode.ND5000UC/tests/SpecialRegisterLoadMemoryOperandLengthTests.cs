//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A special-register load with a MEMORY operand consumes exactly its own bytes: the next
    /// instruction starts right after the 4-byte absolute address, on both engines.
    /// </summary>
    /// <remarks>
    /// B31 cause 3 (ND5000UC BUGS.md, 2026-09-27). After d45f4ea1a gave `TOS:=` and its siblings
    /// data type W, CPU-STAT's `tos:= $0x8000D08` at 0x0800414C (`FD BD C4 08 00 0D 08`, 7 bytes)
    /// retired with P at 0x0800415A - FOURTEEN bytes on - so `tha=: r3`, `w4 =: r3.(0x6C)` and the
    /// `ret` at 0x08004159 never ran and execution fell into the trap handler's `entt` at
    /// 0x0800415A (harness boundary rows, RETROCORE_ND5000_UWWATCH=range). The register form
    /// (`FD BD D0`) and the constant form (`FD BD CF ..`) had the right length in the same run;
    /// only the memory form did not. <see cref="SpecialRegisterLoadMemoryOperandTests"/> only
    /// asserted "P past the opcode", which a double-consumed operand passes - this fixture asserts
    /// the LENGTH, by comparing P against the functional engine's P with the register form of the
    /// same instruction as the control for the microword engine's fixed prefetch offset.
    /// </remarks>
    [TestFixture]
    public class SpecialRegisterLoadMemoryOperandLengthTests
    {
        private const uint Base = 8192;

        private static MacroInstructionOracle.Result Run(byte[] op, uint cellValue)
        {
            MacroOracleState seed = new MacroOracleState { B = Base };
            var mem = new[] { new MacroInstructionOracle.MemCell(0x6000u, 4, cellValue) };
            return MacroInstructionOracle.RunBoth(op, seed, Base, mem, null);
        }

        /// <summary>
        /// The word the load reads. `LL:=` sets the LOWER limit: a value above the program's own
        /// address makes the next fetch a limit trap on both engines and the microword step never
        /// retires (parked at CS 7023) - so LL gets 0, which limits nothing. Every other load gets
        /// a plausible address.
        /// </summary>
        private static uint CellValueFor(int secondOpcodeByte) => secondOpcodeByte == 0x8B ? 0u : 0x08002AFDu;

        // Second opcode byte of each load (0xFD xx).
        [TestCase(0xBD, TestName = "tos_load_memory_operand_length")]
        [TestCase(0xCA, TestName = "tha_load_memory_operand_length")]
        [TestCase(0xBC, TestName = "ote2_load_memory_operand_length")]
        [TestCase(0xBB, TestName = "ote1_load_memory_operand_length")]
        [TestCase(0x7B, TestName = "hl_load_memory_operand_length")]
        [TestCase(0x8B, TestName = "ll_load_memory_operand_length")]
        [TestCase(0x3B, TestName = "l_load_memory_operand_length")]
        public void MemoryOperandForm_ConsumesSevenBytes(int secondOpcodeByte)
        {
            // Control: the register form (3 bytes). Whatever fixed offset the microword P carries
            // at its step boundary relative to the functional P, it carries here too.
            byte[] regForm = { 0xFD, (byte)secondOpcodeByte, 0xD0 };
            MacroInstructionOracle.Result control = Run(regForm, CellValueFor(secondOpcodeByte));
            long offset = (long)control.Micro.P - control.Functional.P;

            byte[] memForm = { 0xFD, (byte)secondOpcodeByte, 0xC4, 0x00, 0x00, 0x60, 0x00 };
            MacroInstructionOracle.Result r = Run(memForm, CellValueFor(secondOpcodeByte));

            TestContext.Out.WriteLine($"control: func P={control.Functional.P:X8} micro P={control.Micro.P:X8} (offset {offset}); memory form: func P={r.Functional.P:X8} micro P={r.Micro.P:X8}");
            Assert.That((long)r.Micro.P - r.Functional.P, Is.EqualTo(offset),
                $"the memory form must advance P by its 7 bytes like the functional engine (register-form offset {offset}); micro=0x{r.Micro.P:X8} func=0x{r.Functional.P:X8}");
        }
    }
}
