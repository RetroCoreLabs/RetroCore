//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>Generic behavioural metadata for an instruction, used by call-stack tracking, code analysis, and CFG construction.</summary>
    /// <remarks>
    /// <para>
    /// Each CPU architecture either extends this enum or sets these alongside architecture-specific flags. Bit positions are stable; do not renumber.
    /// </para>
    /// <para>
    /// Lives in <c>Debugger.Abstractions</c> so the debugger / symbol / call-stack tier can reference it without taking a dependency on the CPU layer. CPU packages reference <c>Debugger.Abstractions</c> for this enum + <see cref="InstructionMetadataAttribute"/>.
    /// </para>
    /// </remarks>
    [Flags]
    public enum InstructionFlags
    {
        /// <summary>No special properties — basic instruction with default behaviour.</summary>
        None = 0,

        /// <summary>Subroutine call — transfers control and sets up the architecture's return mechanism (bit 0).</summary>
        /// <remarks>
        /// Enables automatic call-stack tracking for STEP OUT. Mechanism varies by architecture: stack-based
        /// (x86, 8080) pushes the return address; link-register (ND-100, RISC-V) stores it in a register.
        /// Examples: CALL (x86), JPL (ND-100), JAL (RISC-V), BSR (MC68K), JSR (6502).
        /// </remarks>
        IsCallInstruction = 1 << 0,

        /// <summary>Subroutine return — restores PC from the architecture's return mechanism (bit 1).</summary>
        /// <remarks>
        /// Pops a stack-based return address (x86, 8080) or jumps via the link register (ND-100, RISC-V).
        /// CallStackTracker pops the call stack on this. Examples: RET (x86), JPL L (ND-100), JALR ra (RISC-V), RTS (MC68K, 6502).
        /// </remarks>
        IsReturnInstruction = 1 << 1,

        /// <summary>Conditional call — taken only when the architecture's condition is satisfied (bit 2).</summary>
        /// <remarks>Combine with <see cref="IsCallInstruction"/>. Examples: CALL cc (x86), BL cc (ARM).</remarks>
        IsConditionalCall = 1 << 2,

        /// <summary>Conditional return — taken only when the architecture's condition is satisfied (bit 3).</summary>
        /// <remarks>Combine with <see cref="IsReturnInstruction"/>. Examples: RET cc (x86), BX cc (ARM).</remarks>
        IsConditionalReturn = 1 << 3,

        /// <summary>Updates the processor flags / condition-code register (bit 4).</summary>
        /// <remarks>Affects evaluation of subsequent conditional calls / returns / branches. Examples: ADD, SUB, CMP, TEST, BIT.</remarks>
        AffectsFlags = 1 << 4,

        /// <summary>Pushes to or pops from the stack (bit 5).</summary>
        /// <remarks>Distinguishes call/return-style stack use from explicit PUSH/POP. Examples: PUSH, POP, CALL, RET, JSR, RTS.</remarks>
        IsStackInstruction = 1 << 5,

        /// <summary>Changes program flow without being a call or return (bit 6).</summary>
        /// <remarks>Jumps, unconditional branches, loops, software interrupts. Tracked for debugging but does not affect the call stack. Examples: JMP, LOOP, INT (x86), BRA (MC68K).</remarks>
        IsControlInstruction = 1 << 6,

        /// <summary>Encodes immediate operand bytes after the opcode in the instruction stream (bit 7).</summary>
        /// <remarks>May carry a call target. Examples: CALL imm, MOV reg, imm, ADD reg, imm.</remarks>
        UsesImmediate = 1 << 7,

        /// <summary>Uses an indirect addressing mode that may compute the target dynamically (bit 8).</summary>
        /// <remarks>Identifies indirect calls / jumps that are harder for static analysis to follow. Examples: CALL [reg], JMP [reg+offset].</remarks>
        UsesIndirectAddressing = 1 << 8,

        /// <summary>Reads from memory (bit 9) — load instructions, source-side string ops, indirect fetches.</summary>
        /// <remarks>Code analyzer tracks memory-read references for data-flow analysis and code-vs-data segmentation. Examples: LDA / LDD / LDT / LDX (ND-100), MOV r,[m] (x86), LD (Z80), LDA (6502).</remarks>
        ReadsMemory = 1 << 9,

        /// <summary>Writes to memory (bit 10) — store instructions, destination-side string ops, indirect stores.</summary>
        /// <remarks>Code analyzer tracks memory-write references for data-flow analysis, write-protection analysis, and code-vs-data segmentation. Examples: STA / STD / STT / STX (ND-100), MOV [m],r (x86), ST (Z80), STA (6502).</remarks>
        WritesMemory = 1 << 10,

        /// <summary>Conditional branch (bit 11) — control-flow change with both taken and not-taken edges.</summary>
        /// <remarks>
        /// Critical for control-flow-graph construction (two edges per node). Mechanism varies by architecture:
        /// flag-based (x86 Jcc), compare-and-branch (RISC BEQ/BNE), skip-next (ND-100 SKIP), decrement-and-branch (6502).
        /// Should NOT be combined with <see cref="IsControlInstruction"/>; that flag is for unconditional control transfer.
        /// </remarks>
        IsConditionalBranch = 1 << 11,

        /// <summary>References a data address (not code) (bit 12).</summary>
        /// <remarks>
        /// Marks memory operations that access data structures, not executable code. Used by static analysis to
        /// segment memory regions as Data vs Code, discover symbols, detect constant tables. Counter-example:
        /// JMP subroutine references code and is NOT a data reference.
        /// </remarks>
        IsDataReference = 1 << 12
    }

    /// <summary>Helpers for testing combinations of <see cref="InstructionFlags"/>.</summary>
    /// <remarks>Used by call-stack trackers, control-flow analyzers, and trace formatters across CPU architectures.</remarks>
    public static class InstructionFlagsHelper
    {
        /// <summary>Indicates whether the flags include any call-instruction marker.</summary>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when <see cref="InstructionFlags.IsCallInstruction"/> is set.</returns>
        public static bool IsAnyCall(InstructionFlags flags)
        {
            return flags.HasFlag(InstructionFlags.IsCallInstruction);
        }

        /// <summary>Indicates whether the flags include any return-instruction marker.</summary>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when <see cref="InstructionFlags.IsReturnInstruction"/> is set.</returns>
        public static bool IsAnyReturn(InstructionFlags flags)
        {
            return flags.HasFlag(InstructionFlags.IsReturnInstruction);
        }

        /// <summary>Indicates whether the instruction affects the call stack — i.e. is a call or return.</summary>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when either call or return is set.</returns>
        public static bool AffectsCallStack(InstructionFlags flags)
        {
            return IsAnyCall(flags) || IsAnyReturn(flags);
        }

        /// <summary>Indicates whether the instruction is a conditional call or conditional return.</summary>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when either conditional flag is set.</returns>
        public static bool IsConditional(InstructionFlags flags)
        {
            return flags.HasFlag(InstructionFlags.IsConditionalCall) ||
                   flags.HasFlag(InstructionFlags.IsConditionalReturn);
        }

        /// <summary>Returns a human-readable description of the instruction's call-stack behaviour.</summary>
        /// <param name="flags">Instruction flags to describe.</param>
        /// <returns>One of "Call", "Conditional Call", "Return", "Conditional Return", "Control Flow", or "No Call Stack Impact".</returns>
        public static string GetCallStackDescription(InstructionFlags flags)
        {
            if (IsAnyCall(flags))
            {
                return flags.HasFlag(InstructionFlags.IsConditionalCall) ? "Conditional Call" : "Call";
            }
            else if (IsAnyReturn(flags))
            {
                return flags.HasFlag(InstructionFlags.IsConditionalReturn) ? "Conditional Return" : "Return";
            }
            else if (flags.HasFlag(InstructionFlags.IsControlInstruction))
            {
                return "Control Flow";
            }
            else
            {
                return "No Call Stack Impact";
            }
        }

        /// <summary>Indicates whether the instruction reads or writes memory.</summary>
        /// <remarks>Used by data-flow analysis and cross-reference tracking.</remarks>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when either <see cref="InstructionFlags.ReadsMemory"/> or <see cref="InstructionFlags.WritesMemory"/> is set.</returns>
        public static bool AccessesMemory(InstructionFlags flags)
        {
            return flags.HasFlag(InstructionFlags.ReadsMemory) ||
                   flags.HasFlag(InstructionFlags.WritesMemory);
        }

        /// <summary>Indicates whether the instruction is a conditional branch (CFG construction needs both taken and not-taken edges).</summary>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when <see cref="InstructionFlags.IsConditionalBranch"/> is set.</returns>
        public static bool IsConditionalBranchInstruction(InstructionFlags flags)
        {
            return flags.HasFlag(InstructionFlags.IsConditionalBranch);
        }

        /// <summary>Indicates whether the instruction references data (not code) for code-vs-data segmentation.</summary>
        /// <param name="flags">Instruction flags to test.</param>
        /// <returns><see langword="true"/> when <see cref="InstructionFlags.IsDataReference"/> is set.</returns>
        public static bool ReferencesData(InstructionFlags flags)
        {
            return flags.HasFlag(InstructionFlags.IsDataReference);
        }

        /// <summary>Returns a human-readable description of the instruction's memory-access behaviour.</summary>
        /// <param name="flags">Instruction flags to describe.</param>
        /// <returns>One of "Read/Write Data", "Read/Write Memory", "Read Data", "Read Memory", "Write Data", "Write Memory", or "No Memory Access".</returns>
        public static string GetMemoryAccessDescription(InstructionFlags flags)
        {
            bool reads = flags.HasFlag(InstructionFlags.ReadsMemory);
            bool writes = flags.HasFlag(InstructionFlags.WritesMemory);
            bool isData = flags.HasFlag(InstructionFlags.IsDataReference);

            if (reads && writes)
                return isData ? "Read/Write Data" : "Read/Write Memory";
            else if (reads)
                return isData ? "Read Data" : "Read Memory";
            else if (writes)
                return isData ? "Write Data" : "Write Memory";
            else
                return "No Memory Access";
        }
    }
}
