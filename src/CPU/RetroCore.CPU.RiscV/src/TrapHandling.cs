//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol II sections 2.1.1.6.1 (privilege and
//   interrupt-enable stack), 2.1.1.7 (mtvec), 2.1.1.8 (medeleg/mideleg), 2.1.1.9 (mip/mie),
//   2.1.1.14-16 (mepc, mcause, mtval), 2.1.3.2 (trap-return instructions), and the
//   Supervisor-Level ISA chapter (sstatus, stvec, sepc, scause, stval).
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Trap entry and return, to M-mode or, through medeleg and mideleg, to S-mode.
    /// </summary>
    /// <remarks>
    /// Traps are not C# exceptions. A handler that faults calls <see cref="RaiseException"/>,
    /// which only records the trap, and returns without touching rd or memory. The trap is
    /// entered once, by <see cref="EnterPendingTrap"/> from <see cref="CpuRiscV.ExecuteOne"/>,
    /// which knows the address of the instruction for mepc or sepc.
    /// A trap goes to S-mode only when it happens in S or U and its delegation bit is set; a
    /// trap never goes to a lower privilege than the one it happens in.
    /// </remarks>
    internal static class TrapHandling
    {
        /// <summary>
        /// Records a synchronous exception for the current instruction.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="cause">
        /// Exception code for mcause or scause.
        /// </param>
        /// <param name="tval">
        /// Value for mtval or stval: faulting address, instruction bits, or 0.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RaiseException(ref CpuStateRiscV cpu, ExceptionCause cause, ulong tval)
        {
            cpu.TrapPending = 1;
            cpu.TrapCause = (uint)cause;
            cpu.TrapValue = tval;
        }

        /// <summary>
        /// Enters the trap recorded by <see cref="RaiseException"/>.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="instructionPc">
        /// Address of the instruction that trapped; it goes to mepc or sepc.
        /// </param>
        public static void EnterPendingTrap(ref CpuStateRiscV cpu, ulong instructionPc)
        {
            cpu.TrapPending = 0;
            EnterTrap(ref cpu, cpu.TrapCause, cpu.TrapValue, instructionPc);
        }

        /// <summary>
        /// Takes the highest-priority interrupt that is pending, enabled and allowed at the
        /// hart's privilege, if there is one.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="pending">
        /// mip AND mie, non-zero.
        /// </param>
        /// <returns>
        /// True when an interrupt was taken.
        /// </returns>
        /// <remarks>
        /// Rules (Vol II section 2.1.1.9):
        ///  - an interrupt not delegated in mideleg goes to M-mode; it is allowed below M always, and in M while mstatus.MIE = 1.
        ///  - a delegated one goes to S-mode; it is allowed in U always, in S while mstatus.SIE = 1, and never in M.
        ///  - interrupts for M-mode come before those for S-mode; within each, the order is MEI, MSI, MTI, SEI, SSI, STI.
        ///  - mepc or sepc is the instruction that has not run yet.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryServiceInterrupt(ref CpuStateRiscV cpu, uint pending)
        {
            CSRFile csrs = cpu.Csrs;
            uint mstatus = csrs.Mstatus;
            byte priv = cpu.PrivMode;
            uint toS = pending & csrs.Mideleg;
            uint toM = pending & ~csrs.Mideleg;
            bool mAllowed = priv != CpuStateRiscV.PRIV_M || (mstatus & CSRFile.MSTATUS_MIE) != 0;
            bool sAllowed = priv == CpuStateRiscV.PRIV_U || (priv == CpuStateRiscV.PRIV_S && (mstatus & CSRFile.MSTATUS_SIE) != 0);
            uint chosen = mAllowed && toM != 0 ? toM : sAllowed ? toS : 0;
            if (chosen == 0) return false;

            uint cause;
            if ((chosen & CSRFile.MIP_MEIP) != 0) cause = 11;        // machine external
            else if ((chosen & CSRFile.MIP_MSIP) != 0) cause = 3;    // machine software
            else if ((chosen & CSRFile.MIP_MTIP) != 0) cause = 7;    // machine timer
            else if ((chosen & CSRFile.MIP_SEIP) != 0) cause = 9;    // supervisor external
            else if ((chosen & CSRFile.MIP_SSIP) != 0) cause = 1;    // supervisor software
            else cause = 5;                                          // supervisor timer
            EnterTrap(ref cpu, cause | csrs.InterruptBit, 0, cpu.PC);
            return true;
        }

        /// <summary>
        /// MRET: returns from an M-mode trap.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="ir">
        /// The MRET word, for mtval if it is illegal.
        /// </param>
        /// <remarks>
        /// Illegal below M-mode. MIE takes MPIE, the privilege takes MPP, MPIE becomes 1, MPP
        /// becomes U (the least-privileged mode), and MPRV is cleared when MPP was not M.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Mret(ref CpuStateRiscV cpu, uint ir)
        {
            if (cpu.PrivMode != CpuStateRiscV.PRIV_M)
            {
                RaiseException(ref cpu, ExceptionCause.IllegalInstruction, ir);
                return;
            }

            CSRFile csrs = cpu.Csrs;
            uint mstatus = csrs.Mstatus;
            byte mpp = (byte)((mstatus & CSRFile.MSTATUS_MPP) >> CSRFile.MSTATUS_MPP_SHIFT);

            // MIE ← MPIE, MPIE ← 1, MPP ← U (00).
            uint mie = (mstatus & CSRFile.MSTATUS_MPIE) != 0 ? CSRFile.MSTATUS_MIE : 0;
            mstatus &= ~(CSRFile.MSTATUS_MIE | CSRFile.MSTATUS_MPP);
            mstatus |= mie | CSRFile.MSTATUS_MPIE;
            if (mpp != CpuStateRiscV.PRIV_M) mstatus &= ~CSRFile.MSTATUS_MPRV;
            csrs.Mstatus = mstatus;

            cpu.PrivMode = mpp;
            cpu.PC = csrs.Mepc;
        }

        /// <summary>
        /// SRET: returns from an S-mode trap.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="ir">
        /// The SRET word, for the trap value if it is illegal.
        /// </param>
        /// <remarks>
        /// Illegal in U-mode, and in S-mode while mstatus.TSR = 1. SIE takes SPIE, the privilege
        /// takes SPP, SPIE becomes 1, SPP becomes U, and MPRV is cleared: the new mode is
        /// always below M.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Sret(ref CpuStateRiscV cpu, uint ir)
        {
            CSRFile csrs = cpu.Csrs;
            uint mstatus = csrs.Mstatus;
            if (cpu.PrivMode == CpuStateRiscV.PRIV_U
                || (cpu.PrivMode == CpuStateRiscV.PRIV_S && (mstatus & CSRFile.MSTATUS_TSR) != 0))
            {
                RaiseException(ref cpu, ExceptionCause.IllegalInstruction, ir);
                return;
            }

            byte spp = (mstatus & CSRFile.MSTATUS_SPP) != 0 ? CpuStateRiscV.PRIV_S : CpuStateRiscV.PRIV_U;

            // SIE ← SPIE, SPIE ← 1, SPP ← U (0).
            uint sie = (mstatus & CSRFile.MSTATUS_SPIE) != 0 ? CSRFile.MSTATUS_SIE : 0;
            mstatus &= ~(CSRFile.MSTATUS_SIE | CSRFile.MSTATUS_SPP | CSRFile.MSTATUS_MPRV);
            mstatus |= sie | CSRFile.MSTATUS_SPIE;
            csrs.Mstatus = mstatus;

            cpu.PrivMode = spp;
            cpu.PC = csrs.Sepc;
        }

        // Sends the trap to S-mode when it happens below M and its delegation bit is set, else to M.
        private static void EnterTrap(ref CpuStateRiscV cpu, ulong cause, ulong tval, ulong pc)
        {
            CSRFile csrs = cpu.Csrs;
            cpu.TrapCount++;
            bool interrupt = (cause & csrs.InterruptBit) != 0;
            int code = (int)(cause & 0x3F);
            ulong delegation = interrupt ? csrs.Mideleg : csrs.Medeleg;
            if (cpu.PrivMode != CpuStateRiscV.PRIV_M && ((delegation >> code) & 1) != 0)
            {
                EnterSupervisorTrap(ref cpu, cause, tval, pc, interrupt, code);
                return;
            }

            // mepc ← pc, mcause, mtval; MPIE ← MIE, MIE ← 0, MPP ← privilege; enter M-mode; pc ← mtvec.
            csrs.Mepc = pc;
            csrs.Mcause = cause;
            csrs.Mtval = tval;

            uint mstatus = csrs.Mstatus;
            uint mpie = (mstatus & CSRFile.MSTATUS_MIE) != 0 ? CSRFile.MSTATUS_MPIE : 0;
            mstatus &= ~(CSRFile.MSTATUS_MIE | CSRFile.MSTATUS_MPIE | CSRFile.MSTATUS_MPP);
            mstatus |= mpie | (((uint)cpu.PrivMode << CSRFile.MSTATUS_MPP_SHIFT) & CSRFile.MSTATUS_MPP);
            csrs.Mstatus = mstatus;

            cpu.PrivMode = CpuStateRiscV.PRIV_M;
            cpu.PC = TrapVector(csrs, csrs.Mtvec, interrupt, code);
        }

        // sepc ← pc, scause, stval; SPIE ← SIE, SIE ← 0, SPP ← privilege (0 = U, 1 = S); enter S-mode; pc ← stvec.
        private static void EnterSupervisorTrap(ref CpuStateRiscV cpu, ulong cause, ulong tval, ulong pc, bool interrupt, int code)
        {
            CSRFile csrs = cpu.Csrs;
            csrs.Sepc = pc;
            csrs.Scause = cause;
            csrs.Stval = tval;

            uint mstatus = csrs.Mstatus;
            uint spie = (mstatus & CSRFile.MSTATUS_SIE) != 0 ? CSRFile.MSTATUS_SPIE : 0;
            uint spp = cpu.PrivMode == CpuStateRiscV.PRIV_S ? CSRFile.MSTATUS_SPP : 0;
            mstatus &= ~(CSRFile.MSTATUS_SIE | CSRFile.MSTATUS_SPIE | CSRFile.MSTATUS_SPP);
            mstatus |= spie | spp;
            csrs.Mstatus = mstatus;

            cpu.PrivMode = CpuStateRiscV.PRIV_S;
            cpu.PC = TrapVector(csrs, csrs.Stvec, interrupt, code);
        }

        // Direct (MODE 0): every trap to BASE. Vectored (MODE 1): interrupts to BASE + 4 × cause.
        private static ulong TrapVector(CSRFile csrs, ulong tvec, bool interrupt, int code)
        {
            ulong target = tvec & ~0x3ul;
            if (interrupt && (tvec & 0x1u) != 0)
            {
                target += (ulong)code << 2;
                if (csrs.Xlen == Xlen.Rv32) target = (uint)target;   // an RV32 address wraps at 32 bits
            }
            return target;
        }
    }
}
