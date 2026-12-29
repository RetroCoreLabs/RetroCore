//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// ND-100 instruction decoder implementing IInstructionDecoder interface.
    /// Wraps existing CpuND100 instruction fetching functionality for CodeAnalyzer integration.
    ///
    /// ND-100 Architecture Characteristics:
    /// - 16-bit word-based architecture (not byte-based)
    /// - Fixed 1-word instruction size (always 16 bits)
    /// - Octal numeric presentation (traditional for ND/PDP systems)
    /// - Big endian byte order
    /// - Quote-terminated strings (SINTRAN convention)
    /// - Jump-over-data pattern for embedded data
    /// </summary>
    [ArchitectureMetadata(
        WordSize = 16,                              // ND-100 uses 16-bit words
        DefaultNumericBase = NumericBase.Octal,     // Octal is traditional for ND/PDP
        HasPrefixBytes = false,                     // No prefix instructions
        StringTerminator = '\'',                    // Quote-terminated strings (SINTRAN)
        MaxInstructionSize = 1,                     // Always 1 word (16 bits)
        EmbeddedDataPattern = EmbeddedDataPattern.JumpOverData,  // Common in ND-100 code
        ByteOrder = Endianness.BigEndian            // MSB first
    )]
    public class ND100InstructionDecoder : IInstructionDecoder
    {
        private readonly CpuND100 _cpu;

        /// <summary>
        /// Create ND-100 instruction decoder for specified CPU instance.
        /// </summary>
        /// <param name="cpu">ND-100 CPU instance to use for instruction fetching</param>
        public ND100InstructionDecoder(CpuND100 cpu)
        {
            _cpu = cpu ?? throw new System.ArgumentNullException(nameof(cpu));
        }

        /// <summary>
        /// Fetch instruction at specified address.
        /// Delegates to existing CpuND100.FetchInstruction() method.
        /// </summary>
        /// <param name="address">Virtual memory address to fetch from</param>
        /// <returns>Fetched instruction with decoded metadata</returns>
        public FetchedInstructionBase FetchInstruction(uint address)
        {
            // Use existing CPU fetch logic
            return _cpu.FetchInstruction(address);
        }

        /// <summary>
        /// Get instruction size in memory units (words for ND-100).
        /// ND-100 instructions are always 1 word (16 bits).
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>Size in words (always 1 for ND-100)</returns>
        public uint GetInstructionSize(FetchedInstructionBase fetched)
        {
            // ND-100 instructions are always 1 word
            return 1;
        }

        /// <summary>
        /// Get effective address for memory operations.
        /// Returns calculated effective address if instruction performs memory access.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>Effective address or null if not applicable</returns>
        public uint? GetEffectiveAddress(FetchedInstructionBase fetched)
        {
            if (fetched == null)
                return null;

            // An address made from the B or X register is whatever that register holds just now, not
            // what it holds when the analysed program gets there: that is "not known".
            if (fetched is not FetchedInstruction nd100 || !ND100InstructionMarks.AddressIsFixed(nd100))
                return null;

            // ND-100 stores calculated effective address in EffectiveAddress field
            // -1 indicates no effective address calculated
            if (fetched.IsEffectiveAddressCalculated && fetched.EffectiveAddress >= 0)
                return (uint)fetched.EffectiveAddress;

            return null;
        }

        /// <summary>
        /// Get what the instruction does to the program flow and to memory.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>The marks, none when the instruction is unknown</returns>
        public InstructionFlags GetFlags(FetchedInstructionBase fetched)
        {
            return fetched is FetchedInstruction nd100 ? ND100InstructionMarks.Of(nd100) : InstructionFlags.None;
        }

        /// <summary>
        /// Add the places the instruction can go to, other than the next instruction.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <param name="targets">The list the addresses are added to</param>
        public void AddJumpTargets(FetchedInstructionBase fetched, System.Collections.Generic.List<uint> targets)
        {
            if (fetched is FetchedInstruction nd100)
                ND100InstructionMarks.AddJumpTargets(nd100, GetEffectiveAddress(fetched), targets);
        }

        /// <summary>
        /// Read the word at an address as two bytes, the upper half first: that is where the first
        /// letter of a text stands.
        /// </summary>
        /// <param name="address">Word address</param>
        /// <param name="data">The list the bytes are added to</param>
        public void ReadData(uint address, System.Collections.Generic.List<byte> data)
        {
            ushort word = _cpu.FetchInstruction(address).OpCode;
            data.Add((byte)(word >> 8));
            data.Add((byte)word);
        }

        /// <summary>
        /// Get cycle count for instruction execution.
        /// Returns CPU cycles required to execute this instruction.
        /// </summary>
        /// <param name="fetched">Fetched instruction</param>
        /// <returns>Cycle count or 0 if unknown</returns>
        public int GetCycleCount(FetchedInstructionBase fetched)
        {
            if (fetched?.instruction == null)
                return 0;

            return fetched.instruction.Cycles;
        }
    }
}
