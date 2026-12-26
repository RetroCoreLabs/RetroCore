// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Marks a shift/rotate instruction for template-based code generation.
    /// The generator will create 7 specialized methods (Byte/Word/Long × Imm/Reg + Memory).
    /// Inspired by Musashi's M68KMAKE_OP macro system.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class ShiftRotateTemplateAttribute : Attribute
    {
        /// <summary>
        /// Instruction mnemonic (e.g., "ASL", "ROR", "ROXL")
        /// </summary>
        public string Mnemonic { get; set; } = "";

        /// <summary>
        /// Base opcode pattern for this instruction.
        /// Bits 15:12 = 1110 (shift/rotate group)
        /// Bits 4:3 = instruction type (00=AS, 01=LS, 10=ROX, 11=RO)
        /// Bit 8 = direction (0=right, 1=left)
        /// </summary>
        public ushort BaseMatch { get; set; }

        /// <summary>
        /// Shift type: Arithmetic or Logical (affects V flag and MSB fill for right shifts)
        /// </summary>
        public ShiftType Type { get; set; }

        /// <summary>
        /// Shift direction: Left or Right
        /// </summary>
        public ShiftDirection Direction { get; set; }

        /// <summary>
        /// For ROX variants: includes X flag in rotation
        /// </summary>
        public bool IncludesExtend { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ShiftRotateTemplateAttribute"/> class.
        /// </summary>
        public ShiftRotateTemplateAttribute()
        {
        }
    }

    /// <summary>
    /// Shift operation type
    /// </summary>
    public enum ShiftType
    {
        /// <summary>Arithmetic shift (sign-extends on right shift, sets V flag)</summary>
        Arithmetic,

        /// <summary>Logical shift (zero-fills, V always cleared)</summary>
        Logical
    }

    /// <summary>
    /// Shift direction
    /// </summary>
    public enum ShiftDirection
    {
        /// <summary>
        /// Shift/rotate towards the most significant bit.
        /// </summary>
        Left,

        /// <summary>
        /// Shift/rotate towards the least significant bit.
        /// </summary>
        Right
    }
}
