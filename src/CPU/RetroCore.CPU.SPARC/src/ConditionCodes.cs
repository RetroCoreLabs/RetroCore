//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC condition code helpers and branch condition evaluation.
/// </summary>
internal static class ConditionCodes
{
    // ── Condition codes ──────────────────────────────────────────────
    public const int COND_N = 0;    // Never
    public const int COND_E = 1;    // Equal (Z)
    public const int COND_LE = 2;   // Less or Equal: Z | (N ^ V)
    public const int COND_L = 3;    // Less: N ^ V
    public const int COND_LEU = 4;  // Less or Equal Unsigned: C | Z
    public const int COND_CS = 5;   // Carry Set: C
    public const int COND_NEG = 6;  // Negative: N
    public const int COND_VS = 7;   // Overflow Set: V
    public const int COND_A = 8;    // Always
    public const int COND_NE = 9;   // Not Equal: ~Z
    public const int COND_G = 10;   // Greater: ~(Z | (N ^ V))
    public const int COND_GE = 11;  // Greater or Equal: ~(N ^ V)
    public const int COND_GU = 12;  // Greater Unsigned: ~(C | Z)
    public const int COND_CC = 13;  // Carry Clear: ~C
    public const int COND_POS = 14; // Positive: ~N
    public const int COND_VC = 15;  // Overflow Clear: ~V

    /// <summary>
    /// Set ICC flags from a 32-bit ALU result (for v7/v8 cc-setting instructions).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetICCAdd(ref CpuState cpu, uint src1, uint src2, uint result)
    {
        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        // Overflow: both operands same sign, result different sign
        cpu.ICC_V = (((src1 ^ result) & (src2 ^ result)) >> 31) != 0 ? 1 : 0;
        // Carry: unsigned overflow
        cpu.ICC_C = result < src1 ? 1 : 0;

        SyncPSR(ref cpu);
    }

    /// <summary>
    /// Set ICC flags from a subtract result.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetICCSub(ref CpuState cpu, uint src1, uint src2, uint result)
    {
        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        // Overflow: operands different sign, result same sign as src2
        cpu.ICC_V = (((src1 ^ src2) & (src1 ^ result)) >> 31) != 0 ? 1 : 0;
        // Carry (borrow): unsigned underflow
        cpu.ICC_C = src1 < src2 ? 1 : 0;

        SyncPSR(ref cpu);
    }

    /// <summary>
    /// Set ICC flags from a logical operation result (V=0, C=0).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetICCLogical(ref CpuState cpu, uint result)
    {
        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        cpu.ICC_V = 0;
        cpu.ICC_C = 0;

        SyncPSR(ref cpu);
    }

    /// <summary>
    /// Sync ICC fields back to PSR (v7/v8).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SyncPSR(ref CpuState cpu)
    {
        if (cpu.Version < 9)
        {
            RegisterAccess.SyncPSRFromICC(ref cpu);
        }
        else
        {
            // For v9, pack into CCR.icc (bits 3-0)
            cpu.CCR = (byte)((cpu.CCR & 0xF0)
                | ((cpu.ICC_N & 1) << 3)
                | ((cpu.ICC_Z & 1) << 2)
                | ((cpu.ICC_V & 1) << 1)
                | (cpu.ICC_C & 1));
        }
    }

    /// <summary>
    /// Evaluate a branch condition against ICC flags.
    /// Returns true if the branch condition is satisfied.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateICC(ref CpuState cpu, int cond)
    {
        int n = cpu.ICC_N;
        int z = cpu.ICC_Z;
        int v = cpu.ICC_V;
        int c = cpu.ICC_C;

        switch (cond)
        {
            case COND_N: return false;                          // Never
            case COND_E: return z != 0;                         // Equal: Z
            case COND_LE: return z != 0 || (n ^ v) != 0;       // Less or Equal
            case COND_L: return (n ^ v) != 0;                   // Less
            case COND_LEU: return c != 0 || z != 0;             // Less or Equal Unsigned
            case COND_CS: return c != 0;                        // Carry Set
            case COND_NEG: return n != 0;                       // Negative
            case COND_VS: return v != 0;                        // Overflow
            case COND_A: return true;                           // Always
            case COND_NE: return z == 0;                        // Not Equal
            case COND_G: return z == 0 && (n ^ v) == 0;        // Greater
            case COND_GE: return (n ^ v) == 0;                 // Greater or Equal
            case COND_GU: return c == 0 && z == 0;             // Greater Unsigned
            case COND_CC: return c == 0;                        // Carry Clear
            case COND_POS: return n == 0;                       // Positive
            case COND_VC: return v == 0;                        // Overflow Clear
            default: return false;
        }
    }

    /// <summary>
    /// Evaluate FP condition codes (FCC in FSR).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateFCC(ref CpuState cpu, int cond)
    {
        int fcc = (int)((cpu.FSR >> 10) & 0x3);
        // FCC: 0=EQ, 1=LT, 2=GT, 3=UN(ordered)
        bool eq = fcc == 0;
        bool lt = fcc == 1;
        bool gt = fcc == 2;
        bool un = fcc == 3;

        switch (cond)
        {
            case 0: return false;               // FBN: Never
            case 1: return un || lt || gt;       // FBNE: not equal
            case 2: return lt || gt;             // FBLG: less or greater
            case 3: return un || lt;             // FBUL: unordered or less
            case 4: return lt;                   // FBL: less
            case 5: return un || gt;             // FBUG: unordered or greater
            case 6: return gt;                   // FBG: greater
            case 7: return un;                   // FBU: unordered
            case 8: return true;                 // FBA: always
            case 9: return eq;                   // FBE: equal
            case 10: return eq || un;            // FBUE: unordered or equal
            case 11: return eq || gt;            // FBGE: greater or equal
            case 12: return eq || gt || un;      // FBUGE: unordered or greater or equal
            case 13: return eq || lt;            // FBLE: less or equal
            case 14: return eq || lt || un;      // FBULE: unordered or less or equal
            case 15: return eq || lt || gt;      // FBO: ordered
            default: return false;
        }
    }

    // ── v9 XCC (64-bit condition codes) ─────────────────────────────

    /// <summary>
    /// Set both ICC (32-bit) and XCC (64-bit) flags from a 64-bit add result.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetICCXCCAdd64(ref CpuState cpu, ulong src1, ulong src2, ulong result)
    {
        uint result32 = (uint)result;

        // ICC from low 32 bits
        cpu.ICC_N = (result32 >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result32 == 0 ? 1 : 0;
        cpu.ICC_V = (int)(((uint)(src1 ^ result) & (uint)(src2 ^ result)) >> 31) != 0 ? 1 : 0;
        cpu.ICC_C = result32 < (uint)src1 ? 1 : 0;

        // XCC from full 64 bits
        int xccN = (result >> 63) != 0 ? 1 : 0;
        int xccZ = result == 0 ? 1 : 0;
        int xccV = (int)(((src1 ^ result) & (src2 ^ result)) >> 63) != 0 ? 1 : 0;
        int xccC = result < src1 ? 1 : 0;

        cpu.CCR = (byte)(((xccN & 1) << 7) | ((xccZ & 1) << 6) | ((xccV & 1) << 5) | ((xccC & 1) << 4)
            | ((cpu.ICC_N & 1) << 3) | ((cpu.ICC_Z & 1) << 2) | ((cpu.ICC_V & 1) << 1) | (cpu.ICC_C & 1));
    }

    /// <summary>
    /// Set both ICC and XCC from a 64-bit subtract result.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetICCXCCSub64(ref CpuState cpu, ulong src1, ulong src2, ulong result)
    {
        uint result32 = (uint)result;
        uint s1_32 = (uint)src1;
        uint s2_32 = (uint)src2;

        cpu.ICC_N = (result32 >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result32 == 0 ? 1 : 0;
        cpu.ICC_V = (int)(((s1_32 ^ s2_32) & (s1_32 ^ result32)) >> 31) != 0 ? 1 : 0;
        cpu.ICC_C = s1_32 < s2_32 ? 1 : 0;

        int xccN = (result >> 63) != 0 ? 1 : 0;
        int xccZ = result == 0 ? 1 : 0;
        int xccV = (int)(((src1 ^ src2) & (src1 ^ result)) >> 63) != 0 ? 1 : 0;
        int xccC = src1 < src2 ? 1 : 0;

        cpu.CCR = (byte)(((xccN & 1) << 7) | ((xccZ & 1) << 6) | ((xccV & 1) << 5) | ((xccC & 1) << 4)
            | ((cpu.ICC_N & 1) << 3) | ((cpu.ICC_Z & 1) << 2) | ((cpu.ICC_V & 1) << 1) | (cpu.ICC_C & 1));
    }

    /// <summary>
    /// Set both ICC and XCC from a 64-bit logical result.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetICCXCCLogical64(ref CpuState cpu, ulong result)
    {
        uint result32 = (uint)result;
        cpu.ICC_N = (result32 >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result32 == 0 ? 1 : 0;
        cpu.ICC_V = 0;
        cpu.ICC_C = 0;

        int xccN = (result >> 63) != 0 ? 1 : 0;
        int xccZ = result == 0 ? 1 : 0;

        cpu.CCR = (byte)(((xccN & 1) << 7) | ((xccZ & 1) << 6)
            | ((cpu.ICC_N & 1) << 3) | ((cpu.ICC_Z & 1) << 2));
    }

    /// <summary>
    /// Evaluate XCC condition (v9 64-bit condition codes from CCR bits 7-4).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateXCC(ref CpuState cpu, int cond)
    {
        int n = (cpu.CCR >> 7) & 1;
        int z = (cpu.CCR >> 6) & 1;
        int v = (cpu.CCR >> 5) & 1;
        int c = (cpu.CCR >> 4) & 1;

        return EvaluateCondition(cond, n, z, v, c);
    }

    /// <summary>
    /// Generic condition evaluation using N, Z, V, C flags.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateCondition(int cond, int n, int z, int v, int c)
    {
        switch (cond)
        {
            case COND_N: return false;
            case COND_E: return z != 0;
            case COND_LE: return z != 0 || (n ^ v) != 0;
            case COND_L: return (n ^ v) != 0;
            case COND_LEU: return c != 0 || z != 0;
            case COND_CS: return c != 0;
            case COND_NEG: return n != 0;
            case COND_VS: return v != 0;
            case COND_A: return true;
            case COND_NE: return z == 0;
            case COND_G: return z == 0 && (n ^ v) == 0;
            case COND_GE: return (n ^ v) == 0;
            case COND_GU: return c == 0 && z == 0;
            case COND_CC: return c == 0;
            case COND_POS: return n == 0;
            case COND_VC: return v == 0;
            default: return false;
        }
    }

    /// <summary>
    /// Evaluate a branch condition using a cc selector (v9 BPcc).
    /// cc=0: icc, cc=2: xcc
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateBPcc(ref CpuState cpu, int cond, int cc)
    {
        if (cc == 2) // xcc
            return EvaluateXCC(ref cpu, cond);

        return EvaluateICC(ref cpu, cond);
    }

    /// <summary>
    /// Evaluate a register-based branch condition (v9 BPr).
    /// rcond: 001=BRZ, 010=BRLEZ, 011=BRLZ, 101=BRNZ, 110=BRGZ, 111=BRGEZ
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateRegCondition(long value, int rcond)
    {
        switch (rcond)
        {
            case 1: return value == 0;      // BRZ
            case 2: return value <= 0;      // BRLEZ
            case 3: return value < 0;       // BRLZ
            case 5: return value != 0;      // BRNZ
            case 6: return value > 0;       // BRGZ
            case 7: return value >= 0;      // BRGEZ
            default: return false;
        }
    }
}
