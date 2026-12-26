//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Register access for SPARC register windows.
/// g0 is hardwired to zero on ALL reads.
/// Windowed registers (r8-r31) are accessed via WindowBase offset.
/// </summary>
internal static class RegisterAccess
{
    // ── Integer Register Read (v7/v8, 32-bit) ───────────────────────

    /// <summary>
    /// Read a general register by number (0-31). g0 always returns 0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe uint ReadReg(ref CpuState cpu, int reg)
    {
        if (reg == 0) return 0; // g0 hardwired to zero

        if (reg < 8)
        {
            // Global register g1-g7
            return cpu.RegFile[reg];
        }

        // Windowed register r8-r31
        // r8-r15 = outs: WindowBase + (reg - 8)
        // r16-r23 = locals: WindowBase + (reg - 8)
        // r24-r31 = ins: need to access the previous window's outs
        int physReg;
        if (reg < 24)
        {
            // Outs (r8-r15) and Locals (r16-r23) are contiguous from WindowBase
            physReg = cpu.WindowBase + (reg - 8);
        }
        else
        {
            // Ins (r24-r31): these are the outs of the next window (CWP+1)
            int nextWindow = (cpu.CWP + 1) % cpu.NWindows;
            physReg = nextWindow * 16 + 8 + (reg - 24);
        }

        return cpu.RegFile[physReg];
    }

    /// <summary>
    /// Write a general register by number (0-31). Writes to g0 are silently discarded.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void WriteReg(ref CpuState cpu, int reg, uint value)
    {
        if (reg == 0) return; // g0 writes discarded

        if (reg < 8)
        {
            cpu.RegFile[reg] = value;
            return;
        }

        int physReg;
        if (reg < 24)
        {
            physReg = cpu.WindowBase + (reg - 8);
        }
        else
        {
            int nextWindow = (cpu.CWP + 1) % cpu.NWindows;
            physReg = nextWindow * 16 + 8 + (reg - 24);
        }

        cpu.RegFile[physReg] = value;
    }

    // ── Integer Register Read (v9, 64-bit) ──────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ulong ReadReg64(ref CpuState cpu, int reg)
    {
        if (reg == 0) return 0;

        if (reg < 8)
        {
            return cpu.RegFile64[reg];
        }

        int physReg;
        if (reg < 24)
        {
            physReg = cpu.WindowBase + (reg - 8);
        }
        else
        {
            // Ins (r24-r31): outs of the next window (CWP+1)
            // v9 uses reversed CWP mapping: phys = (NWindows-1-CWP)*16+8
            int nextCWP = (cpu.CWP + 1) % cpu.NWindows;
            int physWindow = (cpu.NWindows - 1) - nextCWP;
            physReg = physWindow * 16 + 8 + (reg - 24);
        }

        return cpu.RegFile64[physReg];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void WriteReg64(ref CpuState cpu, int reg, ulong value)
    {
        if (reg == 0) return;

        if (reg < 8)
        {
            cpu.RegFile64[reg] = value;
            return;
        }

        int physReg;
        if (reg < 24)
        {
            physReg = cpu.WindowBase + (reg - 8);
        }
        else
        {
            int nextCWP = (cpu.CWP + 1) % cpu.NWindows;
            int physWindow = (cpu.NWindows - 1) - nextCWP;
            physReg = physWindow * 16 + 8 + (reg - 24);
        }

        cpu.RegFile64[physReg] = value;
    }

    // ── FPR Access ──────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe uint ReadFReg(ref CpuState cpu, int reg)
    {
        return cpu.FRegFile[reg];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void WriteFReg(ref CpuState cpu, int reg, uint value)
    {
        cpu.FRegFile[reg] = value;
    }

    /// <summary>
    /// Read a double-precision FP register (even-numbered, returns 64-bit).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ulong ReadFRegDouble(ref CpuState cpu, int reg)
    {
        return ((ulong)cpu.FRegFile[reg] << 32) | cpu.FRegFile[reg + 1];
    }

    /// <summary>
    /// Write a double-precision FP register.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void WriteFRegDouble(ref CpuState cpu, int reg, ulong value)
    {
        cpu.FRegFile[reg] = (uint)(value >> 32);
        cpu.FRegFile[reg + 1] = (uint)value;
    }

    // ── Window Manipulation ─────────────────────────────────────────

    /// <summary>
    /// Update WindowBase after CWP change (v7/v8).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void UpdateWindowBase(ref CpuState cpu)
    {
        cpu.WindowBase = cpu.CWP * 16 + 8;
    }

    /// <summary>
    /// Update WindowBase after CWP change (v9 - reversed direction).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void UpdateWindowBase64(ref CpuState cpu)
    {
        cpu.WindowBase = ((cpu.NWindows - 1) - cpu.CWP) * 16 + 8;
    }

    // ── PSR Access Helpers (v7/v8) ──────────────────────────────────

    /// <summary>
    /// Sync ICC flags from PSR into individual fields for branch-free access.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SyncICCFromPSR(ref CpuState cpu)
    {
        cpu.ICC_N = (int)((cpu.PSR >> 23) & 1);
        cpu.ICC_Z = (int)((cpu.PSR >> 22) & 1);
        cpu.ICC_V = (int)((cpu.PSR >> 21) & 1);
        cpu.ICC_C = (int)((cpu.PSR >> 20) & 1);
    }

    /// <summary>
    /// Sync individual ICC fields back into PSR.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SyncPSRFromICC(ref CpuState cpu)
    {
        cpu.PSR = (cpu.PSR & ~CpuState.PSR_ICC)
            | ((uint)(cpu.ICC_N & 1) << 23)
            | ((uint)(cpu.ICC_Z & 1) << 22)
            | ((uint)(cpu.ICC_V & 1) << 21)
            | ((uint)(cpu.ICC_C & 1) << 20);
    }

    /// <summary>
    /// Returns true if in supervisor mode (v7/v8).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsSupervisor(ref CpuState cpu)
    {
        if (cpu.Version < 9)
            return (cpu.PSR & CpuState.PSR_S) != 0;
        return (cpu.PSTATE & CpuState.PSTATE_PRIV) != 0;
    }
}
