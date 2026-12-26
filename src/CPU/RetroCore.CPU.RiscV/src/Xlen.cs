//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Register width (XLEN) as a type, so one handler body serves every width.
    /// </summary>
    /// <remarks>
    /// Handlers are generic over a struct that implements this interface. The JIT builds
    /// a separate copy per struct, so every call below is inlined and the width costs
    /// no branch at run time. The decode table picks the copy when it is built.
    /// Registers are 64 bits wide in storage; in RV32 every value is kept sign-extended
    /// from bit 31, as the ISA manual Vol I section 2.1 describes for a 32-bit hart.
    /// </remarks>
    public interface IXlen
    {
        /// <summary>
        /// Register width in bits.
        /// </summary>
        static abstract int Bits { get; }

        /// <summary>
        /// Mask for a shift amount taken from a register (5 bits in RV32).
        /// </summary>
        static abstract int ShiftMask { get; }

        /// <summary>
        /// Brings a computed result to the register's legal form.
        /// </summary>
        /// <param name="value">
        /// The full 64-bit result.
        /// </param>
        /// <returns>
        /// In RV32 the low 32 bits sign-extended; in RV64 the value unchanged.
        /// </returns>
        static abstract ulong Fix(ulong value);

        /// <summary>
        /// Reads a register value as an unsigned number of XLEN bits.
        /// </summary>
        /// <param name="value">
        /// A register value in its legal form.
        /// </param>
        /// <returns>
        /// In RV32 the low 32 bits zero-extended; in RV64 the value unchanged.
        /// </returns>
        static abstract ulong Zext(ulong value);

        /// <summary>
        /// Upper XLEN bits of signed times signed (MULH).
        /// </summary>
        /// <param name="a">
        /// The rs1 value.
        /// </param>
        /// <param name="b">
        /// The rs2 value.
        /// </param>
        /// <returns>
        /// The high half of the product, in legal form.
        /// </returns>
        static abstract ulong MulH(ulong a, ulong b);

        /// <summary>
        /// Upper XLEN bits of signed times unsigned (MULHSU).
        /// </summary>
        /// <param name="a">
        /// The rs1 value, read as signed.
        /// </param>
        /// <param name="b">
        /// The rs2 value, read as unsigned.
        /// </param>
        /// <returns>
        /// The high half of the product, in legal form.
        /// </returns>
        static abstract ulong MulHSU(ulong a, ulong b);

        /// <summary>
        /// Upper XLEN bits of unsigned times unsigned (MULHU).
        /// </summary>
        /// <param name="a">
        /// The rs1 value.
        /// </param>
        /// <param name="b">
        /// The rs2 value.
        /// </param>
        /// <returns>
        /// The high half of the product, in legal form.
        /// </returns>
        static abstract ulong MulHU(ulong a, ulong b);
    }

    /// <summary>
    /// XLEN = 32 (<c>misa.MXL</c> = 1).
    /// </summary>
    public struct Rv32 : IXlen
    {
        /// <inheritdoc/>
        public static int Bits => 32;

        /// <inheritdoc/>
        public static int ShiftMask => 0x1F;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Fix(ulong value) => (ulong)(long)(int)value;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Zext(ulong value) => (uint)value;

        // The 32 x 32 products fit in 64 bits, so no 128-bit multiply is needed.

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong MulH(ulong a, ulong b) => Fix((ulong)((long)(int)a * (int)b >> 32));

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong MulHSU(ulong a, ulong b) => Fix((ulong)((long)(int)a * (long)(uint)b >> 32));

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong MulHU(ulong a, ulong b) => Fix((ulong)(uint)a * (uint)b >> 32);
    }

    /// <summary>
    /// XLEN = 64 (<c>misa.MXL</c> = 2).
    /// </summary>
    public struct Rv64 : IXlen
    {
        /// <inheritdoc/>
        public static int Bits => 64;

        /// <inheritdoc/>
        public static int ShiftMask => 0x3F;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Fix(ulong value) => value;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Zext(ulong value) => value;

        // The 64 x 64 products need 128 bits: Math.BigMul gives the exact high half.

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong MulH(ulong a, ulong b) => (ulong)Math.BigMul((long)a, (long)b, out _);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong MulHSU(ulong a, ulong b)
        {
            // Signed a times unsigned b: the unsigned high half, less b when a is negative.
            ulong high = Math.BigMul(a, b, out _);
            return (long)a < 0 ? high - b : high;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong MulHU(ulong a, ulong b) => Math.BigMul(a, b, out _);
    }

    /// <summary>
    /// Which register widths an instruction pattern belongs to.
    /// </summary>
    /// <remarks>
    /// Most instructions exist in both. A few patterns differ: the RV64 immediate shifts have a
    /// 6-bit shift amount, so their RV32 pattern fixes one more bit, and the W and doubleword
    /// instructions exist only in RV64.
    /// </remarks>
    [Flags]
    public enum Xlen
    {
        /// <summary>
        /// XLEN = 32.
        /// </summary>
        Rv32 = 1,

        /// <summary>
        /// XLEN = 64.
        /// </summary>
        Rv64 = 2,

        /// <summary>
        /// Both widths.
        /// </summary>
        Any = Rv32 | Rv64,
    }
}
