//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter 29 "B Extension for Bit Manipulation":
//     section 29.1 (Zbb) and the per-instruction encodings and results in 29.1.9.
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 2: BSF and BSR (ZF set
//     and the destination not to be relied on when the source is 0), POPCNT, BSWAP, ROL/ROR
//     (count masked to 6 bits for 64-bit operands, 5 bits for 32-bit ones), CMOVcc.
//

using System.Runtime.Intrinsics.X86;
using RetroCore.NativeCode;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.CPU.RiscV
{
    public partial class CpuRiscV
    {
        // The RV64 Zbb instructions the translator writes code for: each one's mask and match,
        // the same as its [Opcode] in Instructions/Bitmanip.cs. The index is the JitZbb* number.
        private static readonly uint[] s_jitZbbMask =
        {
            0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu,                     // andn, orn, xnor
            0xFFF0707Fu, 0xFFF0707Fu, 0xFFF0707Fu,                     // clz, ctz, cpop
            0xFFF0707Fu, 0xFFF0707Fu, 0xFFF0707Fu,                     // clzw, ctzw, cpopw
            0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu,        // max, maxu, min, minu
            0xFFF0707Fu, 0xFFF0707Fu, 0xFFF0707Fu,                     // sext.b, sext.h, zext.h
            0xFE00707Fu, 0xFE00707Fu, 0xFC00707Fu,                     // rol, ror, rori
            0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu,                     // rolw, rorw, roriw
            0xFFF0707Fu, 0xFFF0707Fu,                                  // orc.b, rev8
        };

        private static readonly uint[] s_jitZbbMatch =
        {
            0x40007033u, 0x40006033u, 0x40004033u,
            0x60001013u, 0x60101013u, 0x60201013u,
            0x6000101Bu, 0x6010101Bu, 0x6020101Bu,
            0x0A006033u, 0x0A007033u, 0x0A004033u, 0x0A005033u,
            0x60401013u, 0x60501013u, 0x0800403Bu,
            0x60001033u, 0x60005033u, 0x60005013u,
            0x6000103Bu, 0x6000503Bu, 0x6000501Bu,
            0x28705013u, 0x6B805013u,
        };

        // The same for an RV32 hart, index for index: ZEXT.H, RORI (a 5-bit shift amount) and REV8
        // have their RV32 encodings, and the W forms, which RV32 does not have, can match no word
        // (mask 0, match 1).
        private static readonly uint[] s_jitZbb32Mask =
        {
            0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu,                     // andn, orn, xnor
            0xFFF0707Fu, 0xFFF0707Fu, 0xFFF0707Fu,                     // clz, ctz, cpop
            0u, 0u, 0u,                                                // (clzw, ctzw, cpopw)
            0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu,        // max, maxu, min, minu
            0xFFF0707Fu, 0xFFF0707Fu, 0xFFF0707Fu,                     // sext.b, sext.h, zext.h
            0xFE00707Fu, 0xFE00707Fu, 0xFE00707Fu,                     // rol, ror, rori
            0u, 0u, 0u,                                                // (rolw, rorw, roriw)
            0xFFF0707Fu, 0xFFF0707Fu,                                  // orc.b, rev8
        };

        private static readonly uint[] s_jitZbb32Match =
        {
            0x40007033u, 0x40006033u, 0x40004033u,
            0x60001013u, 0x60101013u, 0x60201013u,
            1u, 1u, 1u,
            0x0A006033u, 0x0A007033u, 0x0A004033u, 0x0A005033u,
            0x60401013u, 0x60501013u, 0x08004033u,
            0x60001033u, 0x60005033u, 0x60005013u,
            1u, 1u, 1u,
            0x28705013u, 0x69805013u,
        };

        private const int JitZbbAndn = 0, JitZbbOrn = 1, JitZbbXnor = 2;
        private const int JitZbbClz = 3, JitZbbCtz = 4, JitZbbCpop = 5;
        private const int JitZbbClzw = 6, JitZbbCtzw = 7, JitZbbCpopw = 8;
        private const int JitZbbMax = 9, JitZbbMaxu = 10, JitZbbMin = 11, JitZbbMinu = 12;
        private const int JitZbbSextB = 13, JitZbbSextH = 14, JitZbbZextH = 15;
        private const int JitZbbRol = 16, JitZbbRor = 17, JitZbbRori = 18;
        private const int JitZbbRolw = 19, JitZbbRorw = 20, JitZbbRoriw = 21;
        private const int JitZbbOrcB = 22, JitZbbRev8 = 23;

        // The JitZbb* number of word, or -1 when it is none of them; rv32 picks the RV32 encodings.
        private static int JitZbb(uint word, bool rv32)
        {
            uint[] masks = rv32 ? s_jitZbb32Mask : s_jitZbbMask;
            uint[] matches = rv32 ? s_jitZbb32Match : s_jitZbbMatch;
            for (int i = 0; i < masks.Length; i++)
            {
                if ((word & masks[i]) == matches[i]) return i;
            }
            return -1;
        }

        // True when the translator writes code for Zbb instruction z, which the hart decoded with
        // the entry of mask and match. The entry must be the Zbb instruction's own: a hart without
        // Zbb decodes none of these words, and the walk has ended before it asks. CPOP and CPOPW
        // need the host's POPCNT.
        private static bool JitZbbTranslated(int z, uint mask, uint match, bool rv32)
        {
            if (mask != (rv32 ? s_jitZbb32Mask : s_jitZbbMask)[z] || match != (rv32 ? s_jitZbb32Match : s_jitZbbMatch)[z]) return false;
            return (z != JitZbbCpop && z != JitZbbCpopw) || Popcnt.X64.IsSupported;
        }

        // Zbb instruction z on x[rs1] (and x[rs2]); the result in rax, which the caller writes to
        // rd. rcx and rdx are free to use. Each result is the one Instructions/Bitmanip.cs gives.
        //
        // rv32: the registers hold sign-extended words (JitRv32 in CpuRiscV.JitTranslate.cs). ANDN,
        // ORN, XNOR, MIN, MAX, MINU, MAXU, SEXT.B, SEXT.H and ZEXT.H give the RV32 result on them
        // as they are (bitwise operations on sign-extended words, and unsigned order between
        // sign-extended words is their 32-bit unsigned order). CLZ, CTZ and CPOP count in the low
        // word, as CLZW, CTZW and CPOPW do; ROL, ROR and RORI rotate the low word and sign-extend,
        // as ROLW, RORW and RORIW do; REV8 swaps the low word's bytes and ORC.B works on the low
        // word, both sign-extended. ORC.B cannot use the 64-bit code: a word whose top byte is not
        // 0 but whose bit 31 is clear has a zero upper half, which the 64-bit code would keep,
        // while the RV32 result, 0xFF in the top byte, sign-extends to ones.
        private static void EmitJitZbb(X64Assembler a, uint word, int z, bool rv32)
        {
            uint rs1 = (word >> 15) & 31u;
            uint rs2 = (word >> 20) & 31u;
            if (rv32)
            {
                if (z == JitZbbClz) z = JitZbbClzw;
                else if (z == JitZbbCtz) z = JitZbbCtzw;
                else if (z == JitZbbCpop) z = JitZbbCpopw;
                else if (z == JitZbbRol) z = JitZbbRolw;
                else if (z == JitZbbRor) z = JitZbbRorw;
                else if (z == JitZbbRori) z = JitZbbRoriw;
                else if (z == JitZbbOrcB)
                {
                    JitLoad(a, rcx, rs1);
                    a.mov(eax, ecx);
                    a.and(eax, 0x7F7F_7F7F);
                    a.add(eax, 0x7F7F_7F7F);
                    a.or(eax, ecx);
                    a.and(eax, unchecked((int)0x8080_8080u));
                    a.shr(eax, 7);
                    a.imul(eax, eax, 0xFF);
                    a.movsxd(rax, eax);
                    return;
                }
                else if (z == JitZbbRev8)
                {
                    JitLoad(a, rax, rs1);
                    a.bswap(eax);
                    a.movsxd(rax, eax);
                    return;
                }
            }
            switch (z)
            {
                case JitZbbAndn:
                case JitZbbOrn:
                case JitZbbXnor:
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    if (z == JitZbbXnor)
                    {
                        a.xor(rax, rcx);
                        a.not(rax);
                        return;
                    }
                    a.not(rcx);
                    if (z == JitZbbAndn) a.and(rax, rcx);
                    else a.or(rax, rcx);
                    return;

                case JitZbbClz:                                         // 63 - highest set bit; 64 when rs1 = 0
                    JitLoad(a, rcx, rs1);
                    a.mov(rax, -1L);
                    a.bsr(rdx, rcx);
                    a.cmovne(rax, rdx);
                    a.neg(rax);
                    a.add(rax, 63);
                    return;
                case JitZbbClzw:                                        // the low word: 31 - highest set bit; 32 when 0
                    JitLoad(a, rcx, rs1);
                    a.mov(rax, -1L);
                    a.bsr(edx, ecx);
                    a.cmovne(rax, rdx);
                    a.neg(rax);
                    a.add(rax, 31);
                    return;
                case JitZbbCtz:                                         // lowest set bit; 64 when rs1 = 0
                    JitLoad(a, rcx, rs1);
                    a.mov(eax, 64);
                    a.bsf(rdx, rcx);
                    a.cmovne(rax, rdx);
                    return;
                case JitZbbCtzw:                                        // the low word; 32 when 0
                    JitLoad(a, rcx, rs1);
                    a.mov(eax, 32);
                    a.bsf(edx, ecx);
                    a.cmovne(rax, rdx);
                    return;
                case JitZbbCpop:
                    JitLoad(a, rcx, rs1);
                    a.popcnt(rax, rcx);
                    return;
                case JitZbbCpopw:
                    JitLoad(a, rcx, rs1);
                    a.popcnt(eax, ecx);                                 // writing eax clears bits 63:32
                    return;

                case JitZbbMax:
                case JitZbbMaxu:
                case JitZbbMin:
                case JitZbbMinu:
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    a.cmp(rax, rcx);
                    if (z == JitZbbMax) a.cmovl(rax, rcx);              // rs1 < rs2 signed: rs2
                    else if (z == JitZbbMaxu) a.cmovb(rax, rcx);        // rs1 < rs2 unsigned: rs2
                    else if (z == JitZbbMin) a.cmovg(rax, rcx);         // rs1 > rs2 signed: rs2
                    else a.cmova(rax, rcx);                             // rs1 > rs2 unsigned: rs2
                    return;

                case JitZbbSextB:
                    JitLoad(a, rax, rs1);
                    a.movsx(rax, al);
                    return;
                case JitZbbSextH:
                    JitLoad(a, rax, rs1);
                    a.movsx(rax, ax);
                    return;
                case JitZbbZextH:
                    JitLoad(a, rax, rs1);
                    a.movzx(eax, ax);
                    return;

                case JitZbbRol:
                case JitZbbRor:
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    if (z == JitZbbRol) a.rol(rax, cl);
                    else a.ror(rax, cl);
                    return;
                case JitZbbRori:
                    JitLoad(a, rax, rs1);
                    a.ror(rax, (byte)((word >> 20) & 63u));
                    return;
                case JitZbbRolw:
                case JitZbbRorw:
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    if (z == JitZbbRolw) a.rol(eax, cl);
                    else a.ror(eax, cl);
                    a.movsxd(rax, eax);
                    return;
                case JitZbbRoriw:
                    JitLoad(a, rax, rs1);
                    a.ror(eax, (byte)((word >> 20) & 31u));
                    a.movsxd(rax, eax);
                    return;

                case JitZbbOrcB:
                    // A byte's bit 7 is set in ((x & 0x7F..) + 0x7F..) | x exactly when the byte is
                    // not 0; no byte carries into the next (0x7F + 0x7F = 0xFE). Bit 7 of each byte
                    // moved to bit 0, times 0xFF, is 0xFF for a byte that was not 0.
                    JitLoad(a, rcx, rs1);
                    a.mov(rdx, 0x7F7F_7F7F_7F7F_7F7FL);
                    a.mov(rax, rcx);
                    a.and(rax, rdx);
                    a.add(rax, rdx);
                    a.or(rax, rcx);
                    a.mov(rdx, unchecked((long)0x8080_8080_8080_8080UL));
                    a.and(rax, rdx);
                    a.shr(rax, 7);
                    a.imul(rax, rax, 0xFF);
                    return;
                default:                                                // REV8
                    JitLoad(a, rax, rs1);
                    a.bswap(rax);
                    return;
            }
        }
    }
}
