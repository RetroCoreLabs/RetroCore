//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Field extractors for the 32-bit instruction formats.
    /// </summary>
    /// <remarks>
    /// Every helper is a single chain of shifts and masks, with no branches. Bit positions
    /// follow the ISA manual Vol I section 2.3, "Base Instruction Formats", literally.
    /// </remarks>
    internal static class FieldExtract
    {
        /// <summary>
        /// Major opcode, bits [6:0].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Opcode(uint ir) => ir & 0x7Fu;

        /// <summary>
        /// Destination register, bits [11:7].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Rd(uint ir) => (int)((ir >> 7) & 0x1Fu);

        /// <summary>
        /// funct3, bits [14:12].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Funct3(uint ir) => (int)((ir >> 12) & 0x7u);

        /// <summary>
        /// Source register 1, bits [19:15].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Rs1(uint ir) => (int)((ir >> 15) & 0x1Fu);

        /// <summary>
        /// Source register 2, bits [24:20].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Rs2(uint ir) => (int)((ir >> 20) & 0x1Fu);

        /// <summary>
        /// Source register 3 of the fused multiply-add instructions (R4-type), bits [31:27].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Rs3(uint ir) => (int)(ir >> 27);

        /// <summary>
        /// Rounding-mode field of a floating-point instruction, bits [14:12] (funct3); 7 means "use frm".
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Rm(uint ir) => (int)((ir >> 12) & 0x7u);

        /// <summary>
        /// funct7, bits [31:25].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Funct7(uint ir) => (int)((ir >> 25) & 0x7Fu);

        /// <summary>
        /// Shift amount of an immediate shift, bits [25:20].
        /// </summary>
        /// <remarks>
        /// Six bits wide so RV64 can use it. In RV32 the opcode pattern forces bit 25 to zero.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Shamt(uint ir) => (int)((ir >> 20) & 0x3Fu);

        /// <summary>
        /// I-type immediate: bits [31:20], sign-extended.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ImmI(uint ir) => (int)ir >> 20;

        /// <summary>
        /// S-type immediate: bits [31:25] (high) and [11:7] (low), sign-extended.
        /// </summary>
        /// <remarks>
        /// Layout per section 2.3: imm[11:5] = ir[31:25], imm[4:0] = ir[11:7].
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ImmS(uint ir)
        {
            // High 7 bits come from ir[31:25], arithmetic-shifted to sign-extend.
            int hi = (int)ir >> 25;        // sign-extended 7-bit field at bits [11:5]
            int lo = (int)((ir >> 7) & 0x1Fu);
            return (hi << 5) | lo;
        }

        /// <summary>
        /// B-type immediate: bits [31|7|30:25|11:8], shifted left 1 (always even), sign-extended.
        /// </summary>
        /// <remarks>
        /// Per section 2.3, the immediate variants figure.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ImmB(uint ir)
        {
            // bit 12 = ir[31] (sign), bit 11 = ir[7], bits 10:5 = ir[30:25], bits 4:1 = ir[11:8], bit 0 = 0
            int bit12 = ((int)ir >> 31) << 12;        // sign-extend bit 12 into bits 31..12
            int bit11 = (int)((ir >> 7) & 0x1u) << 11;
            int bits10_5 = (int)((ir >> 25) & 0x3Fu) << 5;
            int bits4_1 = (int)((ir >> 8) & 0xFu) << 1;
            return bit12 | bit11 | bits10_5 | bits4_1;
        }

        /// <summary>
        /// U-type immediate: bits [31:12] in the high 20, low 12 bits zero.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ImmU(uint ir) => (int)(ir & 0xFFFFF000u);

        /// <summary>
        /// J-type immediate: bits [31|19:12|20|30:21], shifted left 1, sign-extended.
        /// </summary>
        /// <remarks>
        /// Per section 2.3, the immediate variants figure.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ImmJ(uint ir)
        {
            // bit 20 = ir[31] sign, bits 19:12 = ir[19:12], bit 11 = ir[20], bits 10:1 = ir[30:21], bit 0 = 0
            int bit20 = ((int)ir >> 31) << 20;             // sign-extend bit 20 into bits 31..20
            int bits19_12 = (int)(ir & 0x000FF000u);       // already at the right shift (bits 19:12)
            int bit11 = (int)((ir >> 20) & 0x1u) << 11;
            int bits10_1 = (int)((ir >> 21) & 0x3FFu) << 1;
            return bit20 | bits19_12 | bit11 | bits10_1;
        }

        /// <summary>
        /// CSR address: the I-type immediate field, zero-extended 12 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int CsrAddr(uint ir) => (int)((ir >> 20) & 0xFFFu);
    }
}
