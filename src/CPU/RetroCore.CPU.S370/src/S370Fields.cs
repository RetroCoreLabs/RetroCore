//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Pulls the fields out of an instruction held as one 48-bit value.
    /// </summary>
    /// <remarks>
    /// <para>The fetch places the instruction with its FIRST byte at bits 47-40 of a
    /// <c>ulong</c>, whatever its length, and zero below the last byte. So every field has
    /// one fixed position for all formats, and each getter is one shift and one mask:</para>
    /// Field positions, instruction bits counted from 0 at the left as in the manuals:
    ///  - operation code: instruction bits 0-7, value bits 47-40.
    ///  - R1 / M1 / I2 high nibble: bits 8-11, value bits 39-36.
    ///  - R2 / X2 / R3 / M3: bits 12-15, value bits 35-32.
    ///  - I2 (SI) and L (SS1): bits 8-15, value bits 39-32.
    ///  - B (B2 in RX/RS/S, B1 in SI/SS): bits 16-19, value bits 31-28.
    ///  - D (D2 in RX/RS/S, D1 in SI/SS): bits 20-31, value bits 27-16.
    ///  - SS second base B2: bits 32-35, value bits 15-12.
    ///  - SS second displacement D2: bits 36-47, value bits 11-0.
    /// <para>Source: the format diagrams in GA22-6821-8 "Instruction Format" and GA22-7000-4
    /// Appendix D.</para>
    /// </remarks>
    public static class S370Fields
    {
        /// <summary>
        /// First byte of the operation code.
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// Instruction bits 0-7.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Opcode(ulong instruction) => (int)(instruction >> 40) & 0xFF;

        /// <summary>
        /// Second byte (bits 8-15): the B2xx extended operation code, the SI immediate, the SS1 length code.
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// Instruction bits 8-15.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Byte1(ulong instruction) => (int)(instruction >> 32) & 0xFF;

        /// <summary>
        /// R1, M1 or L1 (bits 8-11).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// A number 0-15.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int R1(ulong instruction) => (int)(instruction >> 36) & 0xF;

        /// <summary>
        /// R2, X2, R3, M3 or L2 (bits 12-15).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// A number 0-15.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int R2(ulong instruction) => (int)(instruction >> 32) & 0xF;

        /// <summary>
        /// The first base register field (bits 16-19).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// A register number 0-15; 0 means "no base".
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int B1(ulong instruction) => (int)(instruction >> 28) & 0xF;

        /// <summary>
        /// The first displacement field (bits 20-31).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// 0-4095.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint D1(ulong instruction) => (uint)(instruction >> 16) & 0xFFF;

        /// <summary>
        /// The SS second base register field (bits 32-35).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// A register number 0-15; 0 means "no base".
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int SsB2(ulong instruction) => (int)(instruction >> 12) & 0xF;

        /// <summary>
        /// The SS second displacement field (bits 36-47).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// 0-4095.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint SsD2(ulong instruction) => (uint)instruction & 0xFFF;

        // ------------------------------------------------------------ later formats
        // The formats ESA/390 and z/Architecture added (SA22-7832-13 pages 5-5 to 5-8). The same
        // rule holds: instruction bit k sits at value bit 47-k.

        /// <summary>
        /// The 16-bit immediate or relative field of RI, RSI and RIE (bits 16-31), sign-extended.
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>-32768 to 32767.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int I16(ulong instruction) => (short)(instruction >> 16);

        /// <summary>
        /// The 16-bit immediate of RI (bits 16-31), unsigned.
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-65535.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint U16(ulong instruction) => (uint)(instruction >> 16) & 0xFFFF;

        /// <summary>
        /// The 32-bit immediate or relative field of RIL (bits 16-47).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>The 32 bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint I32(ulong instruction) => (uint)instruction;

        /// <summary>
        /// The 16-bit immediate of SIL (bits 32-47).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-65535.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint SilI2(ulong instruction) => (uint)instruction & 0xFFFF;

        /// <summary>
        /// R1 of RRE and RRF (bits 24-27).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-15.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int RreR1(ulong instruction) => (int)(instruction >> 20) & 0xF;

        /// <summary>
        /// R2 of RRE and RRF (bits 28-31).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-15.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int RreR2(ulong instruction) => (int)(instruction >> 16) & 0xF;

        /// <summary>
        /// R3 or M3 of RRF (bits 16-19); also B4 of RRS/RIS.
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-15.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int RrfR3(ulong instruction) => (int)(instruction >> 28) & 0xF;

        /// <summary>
        /// The 20-bit signed displacement of RXY, RSY and SIY: DL in bits 20-31, DH in bits
        /// 32-39; DH is the high part (SA22-7832-13 page 5-11).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>-524288 to 524287.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int LongDisplacement(ulong instruction)
        {
            int dl = (int)(instruction >> 16) & 0xFFF;
            int dh = (sbyte)(instruction >> 8);
            return (dh << 12) | dl;
        }

        /// <summary>
        /// The 4-bit field in bits 32-35: M3 of RIE-b/RRS and of compare-and-branch forms.
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-15.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Bits32To35(ulong instruction) => (int)(instruction >> 12) & 0xF;

        /// <summary>
        /// The 8-bit signed immediate in bits 32-39 (RIE-c, RIS).
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>-128 to 127.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int I8At32(ulong instruction) => (sbyte)(instruction >> 8);

        /// <summary>
        /// The last byte (bits 40-47): the second half of the operation code of the 6-byte E3,
        /// EB, EC and ED groups.
        /// </summary>
        /// <param name="instruction">The instruction value.</param>
        /// <returns>0-255.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int LastByte(ulong instruction) => (int)instruction & 0xFF;
    }
}
