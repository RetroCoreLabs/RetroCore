// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Container for all instruction handlers.
    /// Each instruction is in a separate partial file (e.g., Instructions.OpADD.cs).
    /// Handlers are static methods with [Opcode] attributes discovered by the source generator.
    /// </summary>
    internal static partial class Instructions
    {
        /// <summary>
        /// Default handler for unimplemented/illegal opcodes.
        /// All 65536 dispatch table entries default to this until a real handler is registered.
        /// Differentiates Line-A (0xAxxx), Line-F (0xFxxx), and true illegal instructions
        /// by checking the top 4 bits of the opcode — matching how the old CPU handled it.
        /// </summary>
        [Opcode(Mask = 0x0000, Match = 0x0000, Mnemonic = "ILLEGAL", Cpu = CpuLevel.M68000, BaseCycles = 34)]
        internal static void OpILLEGAL(ref CpuState cpu, ushort opcode)
        {
            // Back up PC to point at the faulting instruction (FetchWord already advanced it).
            // The OS trap dispatcher (especially Mac Toolbox) reads the opcode at the saved PC.
            cpu.PC = cpu.PPC;

            int group = opcode >> 12;
            if (group == 0x0A)
            {
                throw new Cpu68KTrapException(TrapVector.LineA, cpu.PC, cpu.PPC);
            }
            if (group == 0x0F)
            {
                throw new Cpu68KTrapException(TrapVector.LineF, cpu.PC, cpu.PPC);
            }

            throw new Cpu68KTrapException(TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
        }
    }
}
