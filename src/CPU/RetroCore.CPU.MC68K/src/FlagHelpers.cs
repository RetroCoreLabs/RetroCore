// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Branch-free flag computation helpers (Musashi-style).
    /// Individual flag fields use specific bit positions:
    ///   NFlag: bit 7 (byte) / bit 15 (word) / bit 31 (long) encodes negative
    ///   NotZFlag: any non-zero value means Z=0; zero means Z=1 (inverted)
    ///   VFlag: bit 7 encodes overflow
    ///   CFlag: bit 8 encodes carry
    ///   XFlag: bit 8 encodes extend (same encoding as CFlag)
    /// </summary>
    internal static class FlagHelpers
    {
        // ===== Size constants =====

        internal const uint MaskByte = 0xFF;
        internal const uint MaskWord = 0xFFFF;
        internal const uint MaskLong = 0xFFFFFFFF;

        // ===== Flag clear/set constants =====

        internal const int NFLAG_CLEAR = 0;
        internal const int VFLAG_CLEAR = 0;
        internal const int CFLAG_CLEAR = 0;
        internal const int XFLAG_CLEAR = 0;
        internal const int ZFLAG_SET = 0;       // NotZFlag=0 means Z is set

        // ===== N flag extraction (Musashi NFLAG_8/16/32) =====

        /// <summary>N flag from byte result. Bit 7 encodes N.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int NFlag8(uint result) => (int)result;

        /// <summary>N flag from word result. Bit 7 of (result >> 8) = bit 15.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int NFlag16(uint result) => (int)(result >> 8);

        /// <summary>N flag from long result. Bit 7 of (result >> 24) = bit 31.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int NFlag32(uint result) => (int)(result >> 24);

        /// <summary>N flag for the given operation size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int NFlag(uint result, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return NFlag8(result);
                case OperationSize.Word: return NFlag16(result);
                case OperationSize.Long: return NFlag32(result);
                default: return 0;
            }
        }

        // ===== Z flag (inverted: NotZFlag) =====

        /// <summary>NotZFlag from byte result. Non-zero if result is not zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ZFlag8(uint result) => (int)(result & MaskByte);

        /// <summary>NotZFlag from word result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ZFlag16(uint result) => (int)(result & MaskWord);

        /// <summary>NotZFlag from long result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ZFlag32(uint result) => (int)result;

        /// <summary>NotZFlag for the given operation size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ZFlag(uint result, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return ZFlag8(result);
                case OperationSize.Word: return ZFlag16(result);
                case OperationSize.Long: return ZFlag32(result);
                default: return 0;
            }
        }

        // ===== V flag for ADD (Musashi VFLAG_ADD_8/16/32) =====
        // Formula: (src^result) & (dst^result)  — shifted so bit 7 encodes V

        /// <summary>V flag from byte ADD. Bit 7 encodes overflow.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagAdd8(uint src, uint dst, uint result)
            => (int)((src ^ result) & (dst ^ result));

        /// <summary>V flag from word ADD. Shifted to put overflow in bit 7.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagAdd16(uint src, uint dst, uint result)
            => (int)(((src ^ result) & (dst ^ result)) >> 8);

        /// <summary>V flag from long ADD. Shifted to put overflow in bit 7.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagAdd32(uint src, uint dst, uint result)
            => (int)(((src ^ result) & (dst ^ result)) >> 24);

        /// <summary>V flag for ADD at the given operation size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagAdd(uint src, uint dst, uint result, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return VFlagAdd8(src, dst, result);
                case OperationSize.Word: return VFlagAdd16(src, dst, result);
                case OperationSize.Long: return VFlagAdd32(src, dst, result);
                default: return 0;
            }
        }

        // ===== V flag for SUB (Musashi VFLAG_SUB_8/16/32) =====
        // Formula: (src^dst) & (result^dst)  — shifted so bit 7 encodes V

        /// <summary>V flag from byte SUB.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagSub8(uint src, uint dst, uint result)
            => (int)((src ^ dst) & (result ^ dst));

        /// <summary>V flag from word SUB.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagSub16(uint src, uint dst, uint result)
            => (int)(((src ^ dst) & (result ^ dst)) >> 8);

        /// <summary>V flag from long SUB.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagSub32(uint src, uint dst, uint result)
            => (int)(((src ^ dst) & (result ^ dst)) >> 24);

        /// <summary>V flag for SUB at the given operation size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagSub(uint src, uint dst, uint result, OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return VFlagSub8(src, dst, result);
                case OperationSize.Word: return VFlagSub16(src, dst, result);
                case OperationSize.Long: return VFlagSub32(src, dst, result);
                default: return 0;
            }
        }

        // ===== C flag (Musashi CFLAG_8/16) =====
        // For 8/16-bit, the carry naturally overflows into the next bit position.
        // Bit 8 encodes carry.

        /// <summary>C flag from byte result. Bit 8 of wider result encodes carry.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CFlag8(uint result) => (int)result;

        /// <summary>C flag from word result. Shifted so bit 8 encodes carry.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CFlag16(uint result) => (int)(result >> 8);

        /// <summary>
        /// C flag from long ADD.
        /// For 32-bit: C = ((src AND dst) OR (NOT result AND (src OR dst))) shifted right by 23
        /// This avoids needing a 64-bit intermediate.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CFlagAdd32(uint src, uint dst, uint result)
            => (int)(((src & dst) | (~result & (src | dst))) >> 23);

        /// <summary>
        /// C flag from long SUB: dst - src = result.
        /// C = ((src AND result) OR (NOT dst AND (src OR result))) shifted right by 23
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CFlagSub32(uint src, uint dst, uint result)
            => (int)(((src & result) | (~dst & (src | result))) >> 23);

        // ===== Flag AS_1 conversions (single bit) =====

        /// <summary>Get X flag as 0 or 1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int XFlagAs1(ref CpuState cpu) => (cpu.XFlag >> 8) & 1;

        /// <summary>Get N flag as 0 or 1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int NFlagAs1(ref CpuState cpu) => (cpu.NFlag >> 7) & 1;

        /// <summary>Get V flag as 0 or 1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int VFlagAs1(ref CpuState cpu) => (cpu.VFlag >> 7) & 1;

        /// <summary>Get Z flag as 0 or 1 (inverted from NotZFlag).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ZFlagAs1(ref CpuState cpu) => cpu.NotZFlag == 0 ? 1 : 0;

        /// <summary>Get C flag as 0 or 1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CFlagAs1(ref CpuState cpu) => (cpu.CFlag >> 8) & 1;

        // ===== Composite flag-setting helpers =====

        /// <summary>
        /// Set flags for logic operations (AND, OR, EOR, NOT, TST, MOVE).
        /// N and Z set from result; V and C cleared; X unchanged.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetFlagsLogic(ref CpuState cpu, uint result, OperationSize size)
        {
            cpu.NFlag = NFlag(result, size);
            cpu.NotZFlag = ZFlag(result, size);
            cpu.VFlag = VFLAG_CLEAR;
            cpu.CFlag = CFLAG_CLEAR;
        }

        /// <summary>
        /// Get the mask for the given operation size.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint SizeMask(OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return MaskByte;
                case OperationSize.Word: return MaskWord;
                case OperationSize.Long: return MaskLong;
                default: return 0;
            }
        }

        // ===== Composite flag-setting helpers =====

        /// <summary>
        /// Set all flags for ADD operations. X=C set from carry, N/Z/V set from result.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetFlagsAdd(ref CpuState cpu, uint src, uint dst, uint res, OperationSize size)
        {
            cpu.NFlag = NFlag(res, size);
            cpu.VFlag = VFlagAdd(src, dst, res, size);
            cpu.NotZFlag = ZFlag(res, size);
            switch (size)
            {
                case OperationSize.Byte:
                    cpu.XFlag = cpu.CFlag = CFlag8(res);
                    break;
                case OperationSize.Word:
                    cpu.XFlag = cpu.CFlag = CFlag16(res);
                    break;
                case OperationSize.Long:
                    cpu.XFlag = cpu.CFlag = CFlagAdd32(src, dst, res);
                    break;
            }
        }

        /// <summary>
        /// Set all flags for SUB operations (dst - src = res). X=C set from borrow, N/Z/V set from result.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetFlagsSub(ref CpuState cpu, uint src, uint dst, uint res, OperationSize size)
        {
            cpu.NFlag = NFlag(res, size);
            cpu.VFlag = VFlagSub(src, dst, res, size);
            cpu.NotZFlag = ZFlag(res, size);
            switch (size)
            {
                case OperationSize.Byte:
                    cpu.XFlag = cpu.CFlag = CFlag8(res);
                    break;
                case OperationSize.Word:
                    cpu.XFlag = cpu.CFlag = CFlag16(res);
                    break;
                case OperationSize.Long:
                    cpu.XFlag = cpu.CFlag = CFlagSub32(src, dst, res);
                    break;
            }
        }

        /// <summary>
        /// Set flags for CMP operations (like SUB but X unchanged).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetFlagsCmp(ref CpuState cpu, uint src, uint dst, uint res, OperationSize size)
        {
            cpu.NFlag = NFlag(res, size);
            cpu.VFlag = VFlagSub(src, dst, res, size);
            cpu.NotZFlag = ZFlag(res, size);
            switch (size)
            {
                case OperationSize.Byte:
                    cpu.CFlag = CFlag8(res);
                    break;
                case OperationSize.Word:
                    cpu.CFlag = CFlag16(res);
                    break;
                case OperationSize.Long:
                    cpu.CFlag = CFlagSub32(src, dst, res);
                    break;
            }
        }

        /// <summary>
        /// Set flags for NEG (0 - src = res). V = src AND res, shifted for size.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetFlagsNeg(ref CpuState cpu, uint src, uint res, OperationSize size)
        {
            cpu.NFlag = NFlag(res, size);
            cpu.NotZFlag = ZFlag(res, size);
            switch (size)
            {
                case OperationSize.Byte:
                    cpu.XFlag = cpu.CFlag = CFlag8(res);
                    cpu.VFlag = (int)(src & res);
                    break;
                case OperationSize.Word:
                    cpu.XFlag = cpu.CFlag = CFlag16(res);
                    cpu.VFlag = (int)((src & res) >> 8);
                    break;
                case OperationSize.Long:
                    cpu.XFlag = cpu.CFlag = CFlagSub32(src, 0, res);
                    cpu.VFlag = (int)((src & res) >> 24);
                    break;
            }
        }

        /// <summary>V flag set constant (bit 7 set).</summary>
        internal const int VFLAG_SET = unchecked((int)0x80);

        /// <summary>
        /// Get the MSB mask for the given operation size.
        /// Byte=0x80, Word=0x8000, Long=0x80000000.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint MsbMask(OperationSize size)
        {
            switch (size)
            {
                case OperationSize.Byte: return 0x80;
                case OperationSize.Word: return 0x8000;
                case OperationSize.Long: return 0x80000000;
                default: return 0;
            }
        }

        /// <summary>
        /// Sign-extend a byte (8-bit) value to 32 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint SignExtend8(uint value)
        {
            return (uint)(int)(sbyte)(byte)value;
        }

        /// <summary>
        /// Sign-extend a word (16-bit) value to 32 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint SignExtend16(uint value)
        {
            return (uint)(int)(short)(ushort)value;
        }
    }
}
