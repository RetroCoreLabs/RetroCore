// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Helper to encode PPC instructions correctly for unit tests.
/// Avoids hand-encoding errors with the tricky PPC bit layouts.
/// </summary>
internal static class PPCEncoder
{
    // D-form: opcode(6) RT(5) RA(5) D(16)
    public static uint D(int opcode, int rt, int ra, int d) =>
        ((uint)opcode << 26) | ((uint)(rt & 0x1F) << 21) | ((uint)(ra & 0x1F) << 16) | ((uint)d & 0xFFFF);

    // I-form: opcode(6) LI(24) AA(1) LK(1)
    public static uint I(int opcode, int li, int aa, int lk) =>
        ((uint)opcode << 26) | ((uint)li & 0x03FFFFFC) | ((uint)aa << 1) | (uint)lk;

    // B-form: opcode(6) BO(5) BI(5) BD(14) AA(1) LK(1)
    public static uint B(int opcode, int bo, int bi, int bd, int aa, int lk) =>
        ((uint)opcode << 26) | ((uint)(bo & 0x1F) << 21) | ((uint)(bi & 0x1F) << 16) |
        ((uint)bd & 0xFFFC) | ((uint)aa << 1) | (uint)lk;

    // X-form: opcode(6) RT(5) RA(5) RB(5) XO(10) Rc(1)
    public static uint X(int opcode, int rt, int ra, int rb, int xo, int rc = 0) =>
        ((uint)opcode << 26) | ((uint)(rt & 0x1F) << 21) | ((uint)(ra & 0x1F) << 16) |
        ((uint)(rb & 0x1F) << 11) | ((uint)(xo & 0x3FF) << 1) | (uint)rc;

    // XO-form: opcode(6) RT(5) RA(5) RB(5) OE(1) XO(9) Rc(1)
    public static uint XO(int opcode, int rt, int ra, int rb, int oe, int xo, int rc = 0) =>
        ((uint)opcode << 26) | ((uint)(rt & 0x1F) << 21) | ((uint)(ra & 0x1F) << 16) |
        ((uint)(rb & 0x1F) << 11) | ((uint)oe << 10) | ((uint)(xo & 0x1FF) << 1) | (uint)rc;

    // XL-form: opcode(6) BT(5) BA(5) BB(5) XO(10) LK(1)
    public static uint XL(int opcode, int bt, int ba, int bb, int xo, int lk = 0) =>
        X(opcode, bt, ba, bb, xo, lk);

    // XFX-form for MFSPR/MTSPR: opcode(6) RT(5) SPR(10) XO(10) Rc(0)
    // SPR: bits 16-20 = spr[5:9] (high), bits 11-15 = spr[0:4] (low). SPR = (high<<5)|low
    public static uint XFX_SPR(int opcode, int rt, int spr, int xo) =>
        ((uint)opcode << 26) | ((uint)(rt & 0x1F) << 21) |
        ((uint)((spr >> 5) & 0x1F) << 16) | ((uint)(spr & 0x1F) << 11) |
        ((uint)(xo & 0x3FF) << 1);

    // XFX-form for MTCRF: opcode(6) RS(5) 0 FXM(8) 0 XO(10) 0
    public static uint MTCRF(int rs, int fxm) =>
        ((uint)31 << 26) | ((uint)(rs & 0x1F) << 21) | ((uint)(fxm & 0xFF) << 12) | ((uint)144 << 1);

    // M-form: opcode(6) RS(5) RA(5) SH/RB(5) MB(5) ME(5) Rc(1)
    public static uint M(int opcode, int rs, int ra, int sh, int mb, int me, int rc = 0) =>
        ((uint)opcode << 26) | ((uint)(rs & 0x1F) << 21) | ((uint)(ra & 0x1F) << 16) |
        ((uint)(sh & 0x1F) << 11) | ((uint)(mb & 0x1F) << 6) | ((uint)(me & 0x1F) << 1) | (uint)rc;

    // A-form: opcode(6) FRT(5) FRA(5) FRB(5) FRC(5) XO(5) Rc(1)
    public static uint A(int opcode, int frt, int fra, int frb, int frc, int xo, int rc = 0) =>
        ((uint)opcode << 26) | ((uint)(frt & 0x1F) << 21) | ((uint)(fra & 0x1F) << 16) |
        ((uint)(frb & 0x1F) << 11) | ((uint)(frc & 0x1F) << 6) | ((uint)(xo & 0x1F) << 1) | (uint)rc;

    // Convenience: MFSPR RT, SPR
    public static uint MFSPR(int rt, int spr) => XFX_SPR(31, rt, spr, 339);

    // Convenience: MTSPR SPR, RS
    public static uint MTSPR(int spr, int rs) => XFX_SPR(31, rs, spr, 467);

    // Convenience: MFTB RT, TBR
    public static uint MFTB(int rt, int tbr) => XFX_SPR(31, rt, tbr, 371);
}
