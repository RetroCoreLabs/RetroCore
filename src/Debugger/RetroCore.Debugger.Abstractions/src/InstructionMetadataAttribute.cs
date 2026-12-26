//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Tags an instruction-handler method with metadata consumed by the call-stack
    /// tracker, code-analyzer, and reachability tools. The attribute sits on the
    /// <b>method body</b> of an instruction handler (e.g., <c>CALL</c>, <c>RET</c>,
    /// <c>BSR</c>, <c>BEQ</c>); tooling reads it via reflection once at table-build
    /// time so there is no per-execution cost.
    ///
    /// Example:
    /// <code>
    /// [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.UsesImmediate)]
    /// internal void OpCALL() { ... }
    ///
    /// [InstructionMetadata(InstructionFlags.IsReturnInstruction)]
    /// internal void OpRET() { ... }
    ///
    /// [InstructionMetadata(InstructionFlags.IsConditionalBranch | InstructionFlags.AffectsFlags)]
    /// internal void OpJZ() { ... }
    /// </code>
    ///
    /// Not to be confused with <c>InstructionBase.Flags</c> (in <c>RetroCore.CPU.Base</c>) — that field carries
    /// the same value at the <i>table-entry</i> level (one entry per opcode). This
    /// attribute is an <i>authoring convenience</i>: developers annotate method bodies
    /// once, the instructionset builder reads the attribute at init time and copies
    /// the flags onto the corresponding <c>InstructionBase</c> entry.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class InstructionMetadataAttribute : Attribute
    {
        /// <summary>Flags describing the instruction's behaviour (calls, returns, branches, memory access, etc.).</summary>
        public InstructionFlags Flags { get; }

        /// <summary>
        /// Construct an instruction-metadata annotation.
        /// </summary>
        /// <param name="flags">
        /// Bitwise combination of <see cref="InstructionFlags"/> values. Typical combos:
        /// <c>IsCallInstruction | UsesImmediate</c> for direct CALL,
        /// <c>IsReturnInstruction</c> for RET,
        /// <c>IsConditionalBranch | AffectsFlags</c> for conditional jumps.
        /// </param>
        public InstructionMetadataAttribute(InstructionFlags flags)
        {
            Flags = flags;
        }

        /// <summary>
        /// Resolve the flags attached to a method reference, or return
        /// <see cref="InstructionFlags.None"/> when the method is null or not annotated.
        /// Convenience wrapper used by instructionset builders.
        /// </summary>
        public static InstructionFlags GetFlags(Delegate? method)
        {
            if (method == null) return InstructionFlags.None;
            InstructionMetadataAttribute? attr =
                (InstructionMetadataAttribute?)Attribute.GetCustomAttribute(
                    method.Method, typeof(InstructionMetadataAttribute));
            return attr == null ? InstructionFlags.None : attr.Flags;
        }
    }
}
