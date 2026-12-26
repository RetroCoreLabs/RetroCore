//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I section 2.7 "Memory Ordering Instructions",
//   section 2.8 "Environment Call and Breakpoints", the Zifencei and Zicsr chapters;
//   Vol II section 2.1.3 "Machine-Mode Privileged Instructions".
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    internal static partial class Instructions
    {
        // How a CSR instruction combines the old value with its operand.
        private const int CsrSwap = 0, CsrSet = 1, CsrClear = 2;

        // ── MISC-MEM (opcode 0001111) ────────────────────────────────
        // FENCE and FENCE.I are NOPs in single-hart in-order emulation: every access completes
        // before the next one starts, so all orderings a FENCE can ask for already hold. That
        // includes the extra ordering of menvcfg.FIOM and senvcfg.FIOM.

        // FENCE  fm pred succ rs1 000 rd 0001111
        [Opcode(Mask = 0x0000707F, Match = 0x0000000F, Mnemonic = "fence", Format = OpcodeFormat.None)]
        internal static void OpFENCE(ref CpuStateRiscV cpu, uint ir)
        {
        }

        // FENCE.I  imm[11:0] rs1 001 rd 0001111 (Zifencei)
        [Opcode(Mask = 0x0000707F, Match = 0x0000100F, Mnemonic = "fence.i", Ext = IsaExtensions.Zifencei, Format = OpcodeFormat.None)]
        internal static void OpFENCE_I(ref CpuStateRiscV cpu, uint ir)
        {
        }

        // ── SYSTEM, funct3 = 0 (opcode 1110011) ──────────────────────
        // mepc gets the address of ECALL / EBREAK itself: ExecuteOne passes it when it enters the trap.

        // ECALL  000000000000 00000 000 00000 1110011
        [Opcode(Mask = 0xFFFFFFFF, Match = 0x00000073, Mnemonic = "ecall", Format = OpcodeFormat.None)]
        internal static void OpECALL(ref CpuStateRiscV cpu, uint ir)
        {
            ExceptionCause cause = cpu.PrivMode switch
            {
                CpuStateRiscV.PRIV_U => ExceptionCause.EnvironmentCallFromUMode,
                CpuStateRiscV.PRIV_S => ExceptionCause.EnvironmentCallFromSMode,
                _ => ExceptionCause.EnvironmentCallFromMMode,
            };
            TrapHandling.RaiseException(ref cpu, cause, 0);
        }

        // EBREAK  000000000001 00000 000 00000 1110011
        // mtval may be 0 or the instruction address (Vol II section 2.1.1.16); this hart writes 0.
        [Opcode(Mask = 0xFFFFFFFF, Match = 0x00100073, Mnemonic = "ebreak", Format = OpcodeFormat.None)]
        internal static void OpEBREAK(ref CpuStateRiscV cpu, uint ir)
        {
            TrapHandling.RaiseException(ref cpu, ExceptionCause.Breakpoint, 0);
        }

        // MRET  0011000 00010 00000 000 00000 1110011
        [Opcode(Mask = 0xFFFFFFFF, Match = 0x30200073, Mnemonic = "mret", Format = OpcodeFormat.None)]
        internal static void OpMRET(ref CpuStateRiscV cpu, uint ir)
        {
            TrapHandling.Mret(ref cpu, ir);
        }

        // SRET  0001000 00010 00000 000 00000 1110011
        [Opcode(Mask = 0xFFFFFFFF, Match = 0x10200073, Mnemonic = "sret", Ext = IsaExtensions.S, Format = OpcodeFormat.None)]
        internal static void OpSRET(ref CpuStateRiscV cpu, uint ir)
        {
            TrapHandling.Sret(ref cpu, ir);
        }

        // WFI  0001000 00101 00000 000 00000 1110011
        // Stalls until an interrupt is pending AND enabled in mie, whatever mstatus.MIE says
        // (Vol II section 2.1.3.3). PC already points past WFI, so an interrupt sets mepc = pc + 4.
        // Below M-mode with mstatus.TW = 1 it is illegal at once, which the spec allows. In
        // U-mode on a hart with S-mode it is always illegal: the spec allows that unless WFI
        // finishes within a bounded time, which a wait for an interrupt does not.
        [Opcode(Mask = 0xFFFFFFFF, Match = 0x10500073, Mnemonic = "wfi", Format = OpcodeFormat.None)]
        internal static void OpWFI(ref CpuStateRiscV cpu, uint ir)
        {
            if ((cpu.PrivMode != CpuStateRiscV.PRIV_M && (cpu.Csrs.Mstatus & CSRFile.MSTATUS_TW) != 0)
                || (cpu.PrivMode == CpuStateRiscV.PRIV_U && cpu.Csrs.HasS))
            {
                OpILLEGAL(ref cpu, ir);
                return;
            }
            cpu.stopMode |= StopMode.WAIT;
        }

        // SFENCE.VMA  0001001 rs2 rs1 000 00000 1110011
        // Illegal in U-mode, and in S-mode while mstatus.TVM = 1 (Vol II, "Supervisor Memory-
        // Management Fence Instruction"). With rs1 = x0 it empties the whole translation cache;
        // with rs1 naming an address, only the translations from the leaf PTE for that address
        // (TranslationCache.FlushPage), whatever rs2 names, since ASIDLEN is 0. Linux names an
        // address in nearly every fence: 91,286 of 91,315 in the first 2 billion instructions of
        // the Debian desktop boot (measured 2026-10-30). Emptying the whole cache for each took 0.7
        // to 2.1% of the hart's time in clearing alone in three 30-second samples of the in-app
        // desktop boot; with this, 0.3 to 1.1% at the same points.
        [Opcode(Mask = 0xFE007FFF, Match = 0x12000073, Mnemonic = "sfence.vma", Ext = IsaExtensions.S, Format = OpcodeFormat.Rs1Rs2)]
        internal static void OpSFENCE_VMA(ref CpuStateRiscV cpu, uint ir)
        {
            if (cpu.PrivMode == CpuStateRiscV.PRIV_U
                || (cpu.PrivMode == CpuStateRiscV.PRIV_S && (cpu.Csrs.Mstatus & CSRFile.MSTATUS_TVM) != 0))
            {
                OpILLEGAL(ref cpu, ir);
                return;
            }
            int rs1 = Rs1(ir);
            if (rs1 == 0)
            {
                cpu.Csrs.Tlb.Flush();
                return;
            }
            // The address as a load or store forms it: 32 bits wide under Sv32.
            ulong va = ReadX(ref cpu, rs1);
            if (cpu.Csrs.PagingMode == CSRFile.SATP_MODE_SV32) va &= 0xFFFF_FFFFul;
            cpu.Csrs.Tlb.FlushPage(va >> 12);
        }

        // ── Zicsr (opcode 1110011, funct3 != 0) ──────────────────────
        // CSRRS/CSRRC with rs1 = x0 (or uimm = 0) do not write the CSR, so they may read a
        // read-only CSR. CSRRW with rd = x0 does not read it; standard CSRs have no read side
        // effects, so reading it for the access check changes nothing.

        // CSRRW  csr rs1 001 rd 1110011
        [Opcode(Mask = 0x0000707F, Match = 0x00001073, Mnemonic = "csrrw", Format = OpcodeFormat.Csr)]
        internal static void OpCSRRW<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            CsrAccess<X>(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), CsrSwap, true);
        }

        // CSRRS  csr rs1 010 rd 1110011
        [Opcode(Mask = 0x0000707F, Match = 0x00002073, Mnemonic = "csrrs", Format = OpcodeFormat.Csr)]
        internal static void OpCSRRS<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            int rs1 = Rs1(ir);
            CsrAccess<X>(ref cpu, ir, X.Zext(ReadX(ref cpu, rs1)), CsrSet, rs1 != 0);
        }

        // CSRRC  csr rs1 011 rd 1110011
        [Opcode(Mask = 0x0000707F, Match = 0x00003073, Mnemonic = "csrrc", Format = OpcodeFormat.Csr)]
        internal static void OpCSRRC<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            int rs1 = Rs1(ir);
            CsrAccess<X>(ref cpu, ir, X.Zext(ReadX(ref cpu, rs1)), CsrClear, rs1 != 0);
        }

        // CSRRWI  csr uimm 101 rd 1110011 (uimm = the 5-bit rs1 field, zero-extended)
        [Opcode(Mask = 0x0000707F, Match = 0x00005073, Mnemonic = "csrrwi", Format = OpcodeFormat.CsrI)]
        internal static void OpCSRRWI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            CsrAccess<X>(ref cpu, ir, (uint)Rs1(ir), CsrSwap, true);
        }

        // CSRRSI  csr uimm 110 rd 1110011
        [Opcode(Mask = 0x0000707F, Match = 0x00006073, Mnemonic = "csrrsi", Format = OpcodeFormat.CsrI)]
        internal static void OpCSRRSI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            uint uimm = (uint)Rs1(ir);
            CsrAccess<X>(ref cpu, ir, uimm, CsrSet, uimm != 0);
        }

        // CSRRCI  csr uimm 111 rd 1110011
        [Opcode(Mask = 0x0000707F, Match = 0x00007073, Mnemonic = "csrrci", Format = OpcodeFormat.CsrI)]
        internal static void OpCSRRCI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            uint uimm = (uint)Rs1(ir);
            CsrAccess<X>(ref cpu, ir, uimm, CsrClear, uimm != 0);
        }

        // Shared body of the six CSR instructions. An illegal access traps with rd unchanged.
        // The old value is zero-extended to XLEN; on RV32 X.Fix keeps it in the sign-extended
        // 64-bit form every RV32 register uses.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CsrAccess<X>(ref CpuStateRiscV cpu, uint ir, ulong operand, int op, bool writes) where X : struct, IXlen
        {
            int csr = CsrAddr(ir);
            CSRFile csrs = cpu.Csrs;
            if (!csrs.TryAccess(csr, cpu.PrivMode, writes, out ulong old))
            {
                OpILLEGAL(ref cpu, ir);
                return;
            }
            if (writes)
            {
                // Set and clear work on the value the CSR feeds back, which for mip.SEIP is
                // not the value read (see CSRFile.ReadModifyWriteBase).
                ulong basis = op == CsrSwap ? 0 : csrs.ReadModifyWriteBase(csr, old);
                csrs.Write(csr, op == CsrSwap ? operand : op == CsrSet ? basis | operand : basis & ~operand);
            }
            WriteX(ref cpu, Rd(ir), X.Fix(old));
        }
    }
}
