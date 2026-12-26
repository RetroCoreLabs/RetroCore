// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// PowerPC condition register helpers and branch condition evaluation.
/// </summary>
internal static class ConditionCodes
{
    // CR field bit positions within a 4-bit field
    public const int CR_LT = 8; // bit 0 of field
    public const int CR_GT = 4; // bit 1
    public const int CR_EQ = 2; // bit 2
    public const int CR_SO = 1; // bit 3

    /// <summary>
    /// Set CR field from signed 32-bit comparison result.
    /// Used by arithmetic instructions with Rc=1 and compare instructions.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetCR0_Signed(ref CpuState cpu, int result)
    {
        int cr;
        if (result < 0)
            cr = CR_LT;
        else if (result > 0)
            cr = CR_GT;
        else
            cr = CR_EQ;

        // Copy SO from XER
        if (cpu.XER_SO != 0) cr |= CR_SO;

        RegisterAccess.WriteCRField(ref cpu, 0, cr);
    }

    /// <summary>
    /// Set CR field from unsigned 32-bit comparison.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetCRField_Unsigned(ref CpuState cpu, int field, uint a, uint b)
    {
        int cr;
        if (a < b)
            cr = CR_LT;
        else if (a > b)
            cr = CR_GT;
        else
            cr = CR_EQ;

        if (cpu.XER_SO != 0) cr |= CR_SO;

        RegisterAccess.WriteCRField(ref cpu, field, cr);
    }

    /// <summary>
    /// Set CR field from signed 32-bit comparison.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetCRField_Signed(ref CpuState cpu, int field, int a, int b)
    {
        int cr;
        if (a < b)
            cr = CR_LT;
        else if (a > b)
            cr = CR_GT;
        else
            cr = CR_EQ;

        if (cpu.XER_SO != 0) cr |= CR_SO;

        RegisterAccess.WriteCRField(ref cpu, field, cr);
    }

    /// <summary>
    /// Record CR0 from a 32-bit result (for Rc=1 instructions).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RecordCR0(ref CpuState cpu, uint result)
    {
        SetCR0_Signed(ref cpu, (int)result);
    }

    /// <summary>
    /// Update XER SO and OV flags for overflow-detecting instructions (OE=1).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetOverflow(ref CpuState cpu, bool overflow)
    {
        if (overflow)
        {
            cpu.XER_OV = 1;
            cpu.XER_SO = 1; // SO is sticky
        }
        else
        {
            cpu.XER_OV = 0;
        }
    }

    /// <summary>
    /// Evaluate a PPC branch condition (BO + BI fields).
    /// Returns true if the branch should be taken.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool EvaluateBranchCondition(ref CpuState cpu, int bo, int bi)
    {
        // BO bit encoding:
        // bit 0 (0x10): 1 = don't test CR
        // bit 1 (0x08): 1 = branch if CR[BI]=1, 0 = branch if CR[BI]=0
        // bit 2 (0x04): 1 = don't decrement CTR
        // bit 3 (0x02): 1 = branch if CTR==0, 0 = branch if CTR!=0

        bool ctrOk;
        if ((bo & 0x04) != 0)
        {
            ctrOk = true; // don't test CTR
        }
        else
        {
            cpu.CTR--;
            bool ctrZero = cpu.CTR == 0;
            ctrOk = ((bo & 0x02) != 0) ? ctrZero : !ctrZero;
        }

        bool condOk;
        if ((bo & 0x10) != 0)
        {
            condOk = true; // don't test CR
        }
        else
        {
            int crBit = RegisterAccess.ReadCRBit(ref cpu, bi);
            bool crTrue = crBit != 0;
            condOk = ((bo & 0x08) != 0) ? crTrue : !crTrue;
        }

        return ctrOk && condOk;
    }
}
