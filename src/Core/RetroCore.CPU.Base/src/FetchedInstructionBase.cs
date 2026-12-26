//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Neutral POCO describing the result of decoding one instruction fetched from
    /// memory — opcode, length, operand, optional effective address. Concrete CPU
    /// packages subclass to add per-architecture operand fields (e.g., an MC68K EA
    /// extension word, a PPC instruction-form tag).
    ///
    /// Pooled + reused by the CPU's fetch loop to avoid per-instruction allocation.
    /// Always <see cref="Clear"/> before refilling.
    /// </summary>
    public class FetchedInstructionBase
    {
        /// <summary>Memory address where the instruction starts (PC before fetch).</summary>
        public uint StartAddress;

        /// <summary>
        /// Effective address computed for memory-access operations on this
        /// instruction. -1 indicates "no effective address calculated".
        /// </summary>
        public int EffectiveAddress = -1;

        /// <summary>True when <see cref="EffectiveAddress"/> has been populated.</summary>
        public bool IsEffectiveAddressCalculated;

        /// <summary>
        /// The actual fetched opcode word. Widths vary by CPU (8 / 16 / 32 bits);
        /// stored as <c>ushort</c> so 8- and 16-bit CPUs fit without boxing. CPUs
        /// with 32-bit opcodes subclass and add a <c>uint OpCode32</c> field.
        /// </summary>
        public ushort OpCode;

        /// <summary>
        /// Length of the fetched instruction measured in the CPU's native fetch units.
        /// 8-bit CPUs (i8080, 6502): bytes.
        /// 16-bit CPUs (PDP, ND): 16-bit words.
        /// 32-bit CPUs (RISC-V, PowerPC): typically always 1 unless a prefix is used.
        /// </summary>
        public byte InstructionSize;

        /// <summary>Pointer to the instruction metadata entry resolved from the fetched opcode.</summary>
        public InstructionBase? instruction;

        /// <summary>Reset every field for pool reuse. Subclasses MUST override to also clear their own fields.</summary>
        public virtual void Clear()
        {
            StartAddress = 0;
            EffectiveAddress = -1;
            IsEffectiveAddressCalculated = false;
            OpCode = 0;
            InstructionSize = 0;
            instruction = null;
        }
    }
}
