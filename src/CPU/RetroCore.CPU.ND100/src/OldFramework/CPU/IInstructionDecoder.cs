//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    /// <summary>
    /// CPU-specific instruction decoder interface for code analysis.
    /// Abstracts instruction fetching and decoding details from the generic CodeAnalyzer.
    ///
    /// This interface enables CodeAnalyzer to work with ANY CPU architecture by delegating
    /// CPU-specific operations (instruction fetching, size calculation, effective address
    /// computation) to architecture-specific implementations.
    ///
    /// Implementation Pattern:
    /// - Each CPU creates a decoder wrapper implementing this interface
    /// - Decoder wraps the CPU's existing FetchInstruction() method
    /// - CodeAnalyzer uses decoder for all instruction-related operations
    /// - Zero additional overhead - just delegates to existing CPU logic
    ///
    /// Example Implementation:
    /// <code>
    /// public class ND100InstructionDecoder : IInstructionDecoder
    /// {
    ///     private readonly CpuND100 cpu;
    ///
    ///     public ND100InstructionDecoder(CpuND100 cpu)
    ///     {
    ///         this.cpu = cpu;
    ///     }
    ///
    ///     public FetchedInstructionBase FetchInstruction(uint address)
    ///     {
    ///         return cpu.FetchInstruction(address);  // Returns ND100-specific, but upcasts to base
    ///     }
    ///
    ///     public uint GetInstructionSize(FetchedInstructionBase fetched)
    ///     {
    ///         return fetched.InstructionSize;  // ND-100 always 1 word
    ///     }
    ///
    ///     public uint? GetEffectiveAddress(FetchedInstructionBase fetched)
    ///     {
    ///         return fetched.IsEffectiveAddressCalculated ?
    ///             (uint?)fetched.EffectiveAddress : null;
    ///     }
    ///
    ///     public int GetCycleCount(FetchedInstructionBase fetched)
    ///     {
    ///         return fetched.instruction?.Cycles ?? 0;
    ///     }
    /// }
    /// </code>
    /// </summary>
    public interface IInstructionDecoder
    {
        /// <summary>
        /// Fetch and decode instruction at specified address.
        /// Returns FetchedInstruction containing opcode, addressing mode, operands, and metadata.
        ///
        /// Implementation Note:
        /// - Delegates to CPU's existing FetchInstruction(address) method
        /// - No parsing needed - CPU already provides complete instruction info
        /// - Returns null if address is invalid or inaccessible
        /// </summary>
        /// <param name="address">Memory address of instruction to fetch</param>
        /// <returns>FetchedInstructionBase with complete instruction metadata, or null if invalid</returns>
        FetchedInstructionBase FetchInstruction(uint address);

        /// <summary>
        /// Get size of instruction in memory units (bytes or words depending on architecture).
        /// Used to advance PC to next instruction during sequential disassembly.
        ///
        /// Size Calculation:
        /// - Byte-based CPUs (x86, Z80, 6502): Size in bytes (1-15)
        /// - Word-based CPUs (ND-100, PDP-11): Size in words (usually 1)
        /// - Variable-length (x86): Includes prefixes + opcode + ModR/M + SIB + displacement + immediate
        /// - Fixed-length (ND-100): Always 1 word
        ///
        /// Performance Note: Should be AggressiveInlining for hot path
        /// </summary>
        /// <param name="fetched">Previously fetched instruction</param>
        /// <returns>Size in memory units (bytes/words)</returns>
        uint GetInstructionSize(FetchedInstructionBase fetched);

        /// <summary>
        /// Get computed effective address if available.
        /// Returns the actual memory address accessed by the instruction (for loads, stores, jumps, calls).
        ///
        /// Effective Address Scenarios:
        /// - Direct addressing: Address is in instruction operand
        /// - P-relative/PC-relative: Computed from PC + offset
        /// - B-relative/Base-relative: Computed from base register + offset
        /// - Indexed: Computed from base + index register
        /// - Indirect: Resolved pointer (may require memory read)
        /// - Unknown: Returns null if EA depends on runtime state (e.g., X register value)
        ///
        /// Implementation Note:
        /// - Return null if EA cannot be computed statically
        /// - Return null if instruction doesn't access memory
        /// - Some CPUs pre-calculate EA in FetchInstruction (ND-100, MC68K)
        /// - Others calculate on-demand (x86, RISC-V)
        /// </summary>
        /// <param name="fetched">Previously fetched instruction</param>
        /// <returns>Effective address if computable, null otherwise</returns>
        uint? GetEffectiveAddress(FetchedInstructionBase fetched);

        /// <summary>
        /// Get what the instruction does to the program flow and to memory (jump, call, return, reads,
        /// writes). It is asked for the whole instruction and not for its entry in the instruction
        /// table: one entry can cover a fixed and an indirect jump.
        /// </summary>
        /// <param name="fetched">Previously fetched instruction</param>
        /// <returns>The marks, none when the instruction is unknown</returns>
        InstructionFlags GetFlags(FetchedInstructionBase fetched);

        /// <summary>
        /// Add the places the instruction can go to, other than the next instruction. Nothing is added
        /// when the place is only known when the program runs.
        /// </summary>
        /// <param name="fetched">Previously fetched instruction</param>
        /// <param name="targets">The list the addresses are added to</param>
        void AddJumpTargets(FetchedInstructionBase fetched, System.Collections.Generic.List<uint> targets);

        /// <summary>
        /// Read what stands at one address of the program, as bytes in the order text is stored: one
        /// byte on a machine that counts its addresses in bytes, two on one that counts them in
        /// 16 bit words.
        /// </summary>
        /// <param name="address">Address as the program sees it</param>
        /// <param name="data">The list the bytes are added to</param>
        void ReadData(uint address, System.Collections.Generic.List<byte> data);

        /// <summary>
        /// Get cycle count for instruction execution.
        /// Returns number of clock cycles required to execute this instruction.
        ///
        /// Cycle Count Variations:
        /// - Fixed (most CPUs): Instruction always takes N cycles
        /// - Variable (6502, some x86): Base cycles + penalty for page crossing/branch taken
        /// - Conditional (x86): Different cycles for cache hit/miss
        /// - Zero (RISC-V): Some implementations don't track cycles
        ///
        /// Implementation Note:
        /// - Return 0 if CPU doesn't provide cycle information
        /// - Return base cycle count for variable-cycle instructions
        /// - Penalty cycles added at runtime, not in static analysis
        /// </summary>
        /// <param name="fetched">Previously fetched instruction</param>
        /// <returns>Base cycle count, or 0 if unknown</returns>
        int GetCycleCount(FetchedInstructionBase fetched);
    }
}
