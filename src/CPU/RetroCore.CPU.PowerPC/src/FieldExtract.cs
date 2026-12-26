// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Instruction field extraction. PPC instructions are 32-bit, big-endian bit numbering.
/// Bit 0 is MSB (leftmost). Field references use IBM-style bit numbering.
/// </summary>
internal static class FieldExtract
{
    // ── Primary opcode (bits 0-5) ──────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int OPCD(uint instr) => (int)(instr >> 26);

    // ── Register fields ────────────────────────────────────────────────────
    // PowerPC bit numbering: 0=MSB. Bits 6-10, 11-15, 16-20 are 5-bit register fields.

    /// <summary>bits 6-10: RT/RS/RD/FRT/FRS/BF/BO</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RT(uint instr) => (int)((instr >> 21) & 0x1F);

    /// <summary>bits 11-15: RA/FRA/BI</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RA(uint instr) => (int)((instr >> 16) & 0x1F);

    /// <summary>bits 16-20: RB/FRB/SH/NB</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RB(uint instr) => (int)((instr >> 11) & 0x1F);

    /// <summary>bits 21-25: FRC (A-form only)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RC(uint instr) => (int)((instr >> 6) & 0x1F);

    // ── Extended opcodes ───────────────────────────────────────────────────

    /// <summary>bits 21-30: XO for X-form, XL-form (10 bits)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int XO_10(uint instr) => (int)((instr >> 1) & 0x3FF);

    /// <summary>bits 22-30: XO for XO-form (9 bits)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int XO_9(uint instr) => (int)((instr >> 1) & 0x1FF);

    /// <summary>bits 26-30: XO for A-form (5 bits)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int XO_5(uint instr) => (int)((instr >> 1) & 0x1F);

    // ── Immediate fields ───────────────────────────────────────────────────

    /// <summary>bits 16-31: D-form signed immediate (SIMM)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SIMM(uint instr) => (short)(instr & 0xFFFF);

    /// <summary>bits 16-31: D-form unsigned immediate (UIMM)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int UIMM(uint instr) => (int)(instr & 0xFFFF);

    /// <summary>bits 6-29: I-form branch target (LI), sign-extended and shifted left 2</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int LI(uint instr)
    {
        int val = (int)(instr & 0x03FFFFFC);
        if ((val & 0x02000000) != 0) val |= unchecked((int)0xFC000000); // sign extend
        return val;
    }

    /// <summary>bits 16-29: B-form branch displacement (BD), sign-extended and shifted left 2</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int BD(uint instr)
    {
        int val = (int)(instr & 0x0000FFFC);
        if ((val & 0x00008000) != 0) val |= unchecked((int)0xFFFF0000); // sign extend
        return val;
    }

    // ── Control bits ───────────────────────────────────────────────────────

    /// <summary>bit 30: AA (absolute address)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AA(uint instr) => (int)((instr >> 1) & 1);

    /// <summary>bit 31: LK (link - save return address to LR)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int LK(uint instr) => (int)(instr & 1);

    /// <summary>bit 31: Rc (record - update CR0)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Rc(uint instr) => (int)(instr & 1);

    /// <summary>bit 21: OE (overflow enable - update XER SO/OV)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int OE(uint instr) => (int)((instr >> 10) & 1);

    // ── Branch condition fields ────────────────────────────────────────────

    /// <summary>bits 6-10: BO field (branch options)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int BO(uint instr) => RT(instr);

    /// <summary>bits 11-15: BI field (CR bit to test)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int BI(uint instr) => RA(instr);

    // ── Rotate/Mask fields (M-form) ───────────────────────────────────────

    /// <summary>bits 16-20: SH (shift amount) for M-form and SRAWI</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SH(uint instr) => (int)((instr >> 11) & 0x1F);

    /// <summary>bits 21-25: MB (mask begin)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int MB(uint instr) => (int)((instr >> 6) & 0x1F);

    /// <summary>bits 26-30: ME (mask end)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ME(uint instr) => (int)((instr >> 1) & 0x1F);

    // ── SPR field (swapped halves) ─────────────────────────────────────────

    /// <summary>
    /// Decode SPR number from bits 11-20. The field is split and swapped:
    /// SPR = ((bits 16-20) shifted left by 5) OR (bits 11-15)
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SPR(uint instr)
    {
        int lo = (int)((instr >> 16) & 0x1F);
        int hi = (int)((instr >> 11) & 0x1F);
        return (lo << 5) | hi;
    }

    /// <summary>bits 7-14: FM field for MTFSF (8-bit mask)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FM(uint instr) => (int)((instr >> 17) & 0xFF);

    /// <summary>bits 6-8: BF field (CR field for compare)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int BF(uint instr) => (int)((instr >> 23) & 0x7);

    /// <summary>bits 12-19: FXM field for MTCRF (8-bit mask)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FXM(uint instr) => (int)((instr >> 12) & 0xFF);

    // ── Mask computation for rotate instructions ───────────────────────────

    /// <summary>
    /// Compute 32-bit mask for RLWINM/RLWIMI/RLWNM from MB and ME fields.
    /// Handles wrap-around (MB > ME): bits 0..ME and MB..31 are 1.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ComputeMask(int mb, int me)
    {
        if (mb <= me)
        {
            // Normal: bits MB through ME are 1 (PowerPC bit 0 = MSB)
            uint maskBegin = 0xFFFFFFFFu >> mb;
            uint maskEnd = (me < 31) ? (0xFFFFFFFFu >> (me + 1)) : 0u;
            return maskBegin & ~maskEnd;
        }
        else
        {
            // Wrap-around: bits 0..ME and MB..31 are 1
            uint lowPart = (me < 31) ? ((1u << (me + 1)) - 1) : 0xFFFFFFFFu;
            uint highPart = (mb < 32) ? (0xFFFFFFFFu << mb) : 0u;
            return lowPart | highPart;
        }
    }
}
