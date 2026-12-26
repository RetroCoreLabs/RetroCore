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
    /// Integer register reads and writes for the instruction handlers.
    /// </summary>
    /// <remarks>
    /// x0 is hardwired to zero without a branch on either side. A write to x0 lands in
    /// <see cref="CpuStateRiscV.X0"/>, and <see cref="CpuRiscV.ExecuteOne"/> stores 0 there
    /// after every instruction. That is one store per instruction instead of a test on
    /// every write. A handler therefore writes rd LAST, after its last register read.
    /// </remarks>
    internal static class RegisterAccess
    {
        /// <summary>
        /// The RISC-V canonical single-precision NaN: positive, quiet, payload zero.
        /// </summary>
        public const uint CanonicalNaN32 = 0x7FC0_0000u;

        /// <summary>
        /// The RISC-V canonical double-precision NaN: positive, quiet, payload zero.
        /// </summary>
        public const ulong CanonicalNaN64 = 0x7FF8_0000_0000_0000ul;

        /// <summary>
        /// Reads x[<paramref name="idx"/>].
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="idx">
        /// Register number, 0 to 31.
        /// </param>
        /// <returns>
        /// The register value in its legal form (see <see cref="IXlen.Fix"/>).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong ReadX(ref CpuStateRiscV cpu, int idx) => Unsafe.Add(ref cpu.X0, idx);

        /// <summary>
        /// Writes x[<paramref name="idx"/>]. A write to x0 is undone at the end of the instruction.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="idx">
        /// Register number, 0 to 31.
        /// </param>
        /// <param name="value">
        /// Value in its legal form.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteX(ref CpuStateRiscV cpu, int idx, ulong value) => Unsafe.Add(ref cpu.X0, idx) = value;

        /// <summary>
        /// Reads f[<paramref name="idx"/>] as its raw 64 bits.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="idx">
        /// Register number, 0 to 31.
        /// </param>
        /// <returns>
        /// The register's bits; a single-precision value is NaN-boxed.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong ReadF(ref CpuStateRiscV cpu, int idx) => Unsafe.Add(ref cpu.F0, idx);

        /// <summary>
        /// Reads f[<paramref name="idx"/>] as a single-precision operand.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="idx">
        /// Register number, 0 to 31.
        /// </param>
        /// <returns>
        /// The low 32 bits when the value is properly NaN-boxed, otherwise the canonical NaN
        /// 0x7FC00000, as Vol I "NaN Boxing of Narrower Values" requires.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadF32(ref CpuStateRiscV cpu, int idx)
        {
            ulong v = Unsafe.Add(ref cpu.F0, idx);
            return (v >> 32) == 0xFFFF_FFFFul ? (uint)v : CanonicalNaN32;
        }

        /// <summary>
        /// Writes f[<paramref name="idx"/>] with its raw 64 bits and marks the floating-point
        /// state dirty (mstatus.FS = Dirty).
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="idx">
        /// Register number, 0 to 31.
        /// </param>
        /// <param name="value">
        /// The bits to store.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteF(ref CpuStateRiscV cpu, int idx, ulong value)
        {
            Unsafe.Add(ref cpu.F0, idx) = value;
            cpu.Csrs.Mstatus |= CSRFile.MSTATUS_FS;
        }

        /// <summary>
        /// Writes a single-precision value into f[<paramref name="idx"/>], NaN-boxed, and marks
        /// the floating-point state dirty.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="idx">
        /// Register number, 0 to 31.
        /// </param>
        /// <param name="value">
        /// The single-precision bits.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteF32(ref CpuStateRiscV cpu, int idx, uint value)
        {
            Unsafe.Add(ref cpu.F0, idx) = 0xFFFF_FFFF_0000_0000ul | value;
            cpu.Csrs.Mstatus |= CSRFile.MSTATUS_FS;
        }
    }
}
