// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Zero-overhead register access using Unsafe.Add on contiguous struct fields.
/// </summary>
internal static class RegisterAccess
{
    // ── GPR Access ─────────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadGPR(ref CpuState cpu, int reg)
    {
        return Unsafe.Add(ref cpu.GPR0, reg);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteGPR(ref CpuState cpu, int reg, uint value)
    {
        Unsafe.Add(ref cpu.GPR0, reg) = value;
    }

    /// <summary>
    /// Read GPR with R0-as-zero semantics (RA_or_0 operand).
    /// PPC addressing: when RA=0, the value is 0, not GPR0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadGPR_or_0(ref CpuState cpu, int reg)
    {
        if (reg == 0) return 0;
        return Unsafe.Add(ref cpu.GPR0, reg);
    }

    // ── FPR Access ─────────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong ReadFPR_Bits(ref CpuState cpu, int reg)
    {
        return Unsafe.Add(ref cpu.FPR0, reg);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ReadFPR(ref CpuState cpu, int reg)
    {
        ref ulong bits = ref Unsafe.Add(ref cpu.FPR0, reg);
        return Unsafe.As<ulong, double>(ref bits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteFPR(ref CpuState cpu, int reg, double value)
    {
        Unsafe.Add(ref cpu.FPR0, reg) = Unsafe.As<double, ulong>(ref value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteFPR_Bits(ref CpuState cpu, int reg, ulong bits)
    {
        Unsafe.Add(ref cpu.FPR0, reg) = bits;
    }

    // ── CR Field Access (4-bit fields within 32-bit CR) ────────────────────

    /// <summary>
    /// Read a 4-bit CR field (0-7). Field 0 is bits 31-28, field 7 is bits 3-0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadCRField(ref CpuState cpu, int field)
    {
        return (int)((cpu.CR >> (28 - (field << 2))) & 0xF);
    }

    /// <summary>
    /// Write a 4-bit CR field (0-7).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteCRField(ref CpuState cpu, int field, int value)
    {
        int shift = 28 - (field << 2);
        cpu.CR = (cpu.CR & ~(0xFu << shift)) | ((uint)(value & 0xF) << shift);
    }

    /// <summary>
    /// Read a single CR bit (0-31). Bit 0 is MSB of CR.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadCRBit(ref CpuState cpu, int bit)
    {
        return (int)((cpu.CR >> (31 - bit)) & 1);
    }

    /// <summary>
    /// Write a single CR bit (0-31).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteCRBit(ref CpuState cpu, int bit, int value)
    {
        int shift = 31 - bit;
        if (value != 0)
            cpu.CR |= (1u << shift);
        else
            cpu.CR &= ~(1u << shift);
    }

    // ── XER Composite ──────────────────────────────────────────────────────

    /// <summary>
    /// Pack XER individual fields back into a 32-bit register value.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint PackXER(ref CpuState cpu)
    {
        uint xer = 0;
        if (cpu.XER_SO != 0) xer |= 0x80000000;
        if (cpu.XER_OV != 0) xer |= 0x40000000;
        if (cpu.XER_CA != 0) xer |= 0x20000000;
        xer |= (uint)(cpu.XER_ByteCount & 0x7F);
        return xer;
    }

    /// <summary>
    /// Unpack a 32-bit XER value into individual fields.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void UnpackXER(ref CpuState cpu, uint xer)
    {
        cpu.XER_SO = (xer & 0x80000000) != 0 ? 1 : 0;
        cpu.XER_OV = (xer & 0x40000000) != 0 ? 1 : 0;
        cpu.XER_CA = (xer & 0x20000000) != 0 ? 1 : 0;
        cpu.XER_ByteCount = (int)(xer & 0x7F);
    }

    // ── SPR Access ─────────────────────────────────────────────────────────

    /// <summary>
    /// Read a Special Purpose Register by SPR number.
    /// SPR field in instruction is split: spr = (bits16-20 shifted left by 5) OR bits11-15
    /// </summary>
    public static uint ReadSPR(ref CpuState cpu, int spr)
    {
        switch (spr)
        {
            case 1: return PackXER(ref cpu);
            case 8: return cpu.LR;
            case 9: return cpu.CTR;
            case 18: return cpu.DSISR;
            case 19: return cpu.DAR;
            case 22: return cpu.DEC;
            case 25: return cpu.SDR1;
            case 26: return cpu.SRR0;
            case 27: return cpu.SRR1;
            case 272: return cpu.SPRG0;
            case 273: return cpu.SPRG1;
            case 274: return cpu.SPRG2;
            case 275: return cpu.SPRG3;
            case 287: return cpu.PVR;
            default: return 0;
        }
    }

    /// <summary>
    /// Write a Special Purpose Register by SPR number.
    /// </summary>
    public static void WriteSPR(ref CpuState cpu, int spr, uint value)
    {
        switch (spr)
        {
            case 1: UnpackXER(ref cpu, value); break;
            case 8: cpu.LR = value; break;
            case 9: cpu.CTR = value; break;
            case 18: cpu.DSISR = value; break;
            case 19: cpu.DAR = value; break;
            case 22: cpu.DEC = value; break;
            case 25: cpu.SDR1 = value; break;
            case 26: cpu.SRR0 = value; break;
            case 27: cpu.SRR1 = value; break;
            case 272: cpu.SPRG0 = value; break;
            case 273: cpu.SPRG1 = value; break;
            case 274: cpu.SPRG2 = value; break;
            case 275: cpu.SPRG3 = value; break;
            // PVR (287) is read-only
        }
    }
}
