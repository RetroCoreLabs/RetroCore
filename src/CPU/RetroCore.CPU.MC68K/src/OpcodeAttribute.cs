// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Marks a static method as an instruction handler and provides opcode metadata.
    /// <c>DispatchTableBuilder</c> finds these by reflection when a CPU is made and builds the dispatch table.
    /// Multiple attributes may be applied to a single method for instructions with multiple variants.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class OpcodeAttribute : Attribute
    {
        /// <summary>
        /// Bitmask applied to the opcode before comparing with Match.
        /// Bits set to 1 are significant; bits set to 0 are don't-care.
        /// </summary>
        public ushort Mask { get; set; }

        /// <summary>
        /// Value that must match after applying the Mask.
        /// (opcode AND Mask) == Match identifies this instruction.
        /// </summary>
        public new ushort Match { get; set; }

        /// <summary>
        /// Human-readable instruction mnemonic (e.g., "ADD", "MOVE", "NOP").
        /// </summary>
        public string Mnemonic { get; set; } = string.Empty;

        /// <summary>
        /// Minimum CPU level required for this instruction.
        /// Instructions at level N are available on all CPUs >= N.
        /// </summary>
        public CpuLevel Cpu { get; set; } = CpuLevel.M68000;

        /// <summary>
        /// Base cycle count for the 68000. Actual cycles may vary by EA mode.
        /// </summary>
        public int BaseCycles { get; set; }

        /// <summary>
        /// Valid source EA modes. When set (non-zero), the source generator
        /// filters expanded opcodes: only opcodes whose source EA bits (5:0)
        /// map to a mode in this mask get dispatched to this handler.
        /// Opcodes with invalid source EA remain ILLEGAL.
        /// Default: None (no filtering — backward compatible).
        /// </summary>
        public ValidEA SourceEA { get; set; } = ValidEA.None;

        /// <summary>
        /// Valid destination EA modes (for MOVE-style instructions with dest EA in bits 11:6).
        /// When set (non-zero), the generator filters expanded opcodes by destination EA.
        /// Default: None (no filtering).
        /// </summary>
        public ValidEA DestEA { get; set; } = ValidEA.None;
    }
}
