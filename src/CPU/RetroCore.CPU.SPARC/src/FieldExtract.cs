//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Instruction field extraction for SPARC.
/// SPARC instructions are 32-bit with well-defined field positions.
/// </summary>
internal static class FieldExtract
{
    // ── Primary opcode (bits 31-30) ──────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Op(uint instr) => (int)(instr >> 30);

    // ── Format 2 fields ──────────────────────────────────────────────

    /// <summary>bits 24-22: op2 field for format 2 instructions</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Op2(uint instr) => (int)((instr >> 22) & 0x7);

    /// <summary>bits 29-25: rd (or cond+a for branches)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RD(uint instr) => (int)((instr >> 25) & 0x1F);

    /// <summary>bits 28-25: condition code for Bicc/FBfcc</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Cond(uint instr) => (int)((instr >> 25) & 0xF);

    /// <summary>bit 29: annul bit for branches</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Annul(uint instr) => (int)((instr >> 29) & 1);

    /// <summary>bits 21-0: imm22 for SETHI or disp22 for branches</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Imm22(uint instr) => instr & 0x003FFFFF;

    /// <summary>bits 21-0: disp22, sign-extended and shifted left 2</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Disp22(uint instr)
    {
        int val = (int)(instr & 0x003FFFFF);
        // Sign extend from 22 bits
        if ((val & 0x00200000) != 0) val |= unchecked((int)0xFFC00000);
        return val << 2;
    }

    // ── Format 1 fields ──────────────────────────────────────────────

    /// <summary>bits 29-0: disp30 for CALL, shifted left 2</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Disp30(uint instr)
    {
        int val = (int)(instr & 0x3FFFFFFF);
        return val << 2;
    }

    // ── Format 3 fields ──────────────────────────────────────────────

    /// <summary>bits 24-19: op3 field (6 bits)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Op3(uint instr) => (int)((instr >> 19) & 0x3F);

    /// <summary>bits 18-14: rs1</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RS1(uint instr) => (int)((instr >> 14) & 0x1F);

    /// <summary>bit 13: i (immediate flag)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int I(uint instr) => (int)((instr >> 13) & 1);

    /// <summary>bits 4-0: rs2 (when i=0)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RS2(uint instr) => (int)(instr & 0x1F);

    /// <summary>bits 12-0: simm13 (when i=1), sign-extended to 32 bits</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Simm13(uint instr)
    {
        int val = (int)(instr & 0x1FFF);
        if ((val & 0x1000) != 0) val |= unchecked((int)0xFFFFE000);
        return val;
    }

    /// <summary>bits 12-5: ASI field (for alternate space load/store, when i=0)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ASI(uint instr) => (int)((instr >> 5) & 0xFF);

    // ── FPop fields ──────────────────────────────────────────────────

    /// <summary>bits 13-5: opf field for FPop1/FPop2</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int OPF(uint instr) => (int)((instr >> 5) & 0x1FF);

    // ── Source operand 2 (immediate or register) ─────────────────────

    /// <summary>
    /// Get the second source operand value (v7/v8).
    /// If i=0, returns rs2 register value. If i=1, returns sign-extended simm13.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetOperand2(ref CpuState cpu, uint instr)
    {
        if (I(instr) != 0)
        {
            return (uint)Simm13(instr);
        }

        return RegisterAccess.ReadReg(ref cpu, RS2(instr));
    }

    /// <summary>
    /// Get the second source operand value (v9, 64-bit).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong GetOperand2_64(ref CpuState cpu, uint instr)
    {
        if (I(instr) != 0)
        {
            return (ulong)(long)Simm13(instr); // Sign extend to 64 bits
        }

        return RegisterAccess.ReadReg64(ref cpu, RS2(instr));
    }

    // ── v9 branch fields ─────────────────────────────────────────────

    /// <summary>bits 20-19: cc field for BPcc (v9)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CC(uint instr) => (int)((instr >> 20) & 0x3);

    /// <summary>bit 19: predict bit for BPcc (v9)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Predict(uint instr) => (int)((instr >> 19) & 1);

    /// <summary>bits 18-0: disp19 for BPcc (v9), sign-extended and shifted left 2</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Disp19(uint instr)
    {
        int val = (int)(instr & 0x7FFFF);
        if ((val & 0x40000) != 0) val |= unchecked((int)0xFFF80000);
        return val << 2;
    }
}
