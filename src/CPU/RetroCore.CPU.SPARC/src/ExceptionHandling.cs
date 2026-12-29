//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC trap/exception processing.
/// v7/v8: Single trap level. ET=0, PS=S, S=1, CWP--, PC/nPC saved to l1/l2.
/// v9: Multiple trap levels (TL). TPC/TNPC/TSTATE/TT saved per level.
/// </summary>
internal static class ExceptionHandling
{
    // ── v7/v8 Trap Vectors ───────────────────────────────────────────
    public const byte TT_INSTRUCTION_ACCESS = 0x01;
    public const byte TT_ILLEGAL_INSTRUCTION = 0x02;
    public const byte TT_PRIVILEGED_INSTRUCTION = 0x03;
    public const byte TT_FP_DISABLED = 0x04;
    public const byte TT_WINDOW_OVERFLOW = 0x05;
    public const byte TT_WINDOW_UNDERFLOW = 0x06;
    public const byte TT_MEM_ADDRESS_NOT_ALIGNED = 0x07;
    public const byte TT_FP_EXCEPTION = 0x08;
    public const byte TT_DATA_ACCESS_EXCEPTION = 0x09;
    public const byte TT_TAG_OVERFLOW = 0x0A;
    public const byte TT_INSTRUCTION_ACCESS_ERROR = 0x21;   // V8 Table 7-1, priority 3
    public const byte TT_DATA_ACCESS_ERROR = 0x29;          // V8 Table 7-1, priority 12
    public const byte TT_DATA_STORE_ERROR = 0x2B;           // V8 Table 7-1, priority 2
    public const byte TT_CP_DISABLED = 0x24;
    public const byte TT_DIVISION_BY_ZERO = 0x2A;

    // ── v9 Trap Vectors ──────────────────────────────────────────────
    public const ushort TT64_ILLEGAL_INSTRUCTION = 0x010;
    public const ushort TT64_PRIVILEGED_OPCODE = 0x011;
    public const ushort TT64_FP_DISABLED = 0x020;
    public const ushort TT64_FP_EXCEPTION_IEEE = 0x021;
    public const ushort TT64_TAG_OVERFLOW = 0x023;
    public const ushort TT64_CLEAN_WINDOW = 0x024;
    public const ushort TT64_DIVISION_BY_ZERO = 0x028;
    public const ushort TT64_DATA_ACCESS_EXCEPTION = 0x030;
    public const ushort TT64_MEM_ADDRESS_NOT_ALIGNED = 0x034;
    public const ushort TT64_PRIVILEGED_ACTION = 0x037;

    /// <summary>
    /// Process a trap on v7/v8 SPARC.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Trap32(ref CpuState cpu, byte tt)
    {
        // If traps are already disabled, this is an error trap or reset
        if ((cpu.PSR & CpuState.PSR_ET) == 0)
        {
            cpu.HaltedFlag = 1;
            return;
        }

        // Tell the timing model this step entered a trap.
        cpu.TrapEntered = 1;

        // Disable traps
        cpu.PSR &= ~CpuState.PSR_ET;

        // Save supervisor state
        uint oldS = cpu.PSR & CpuState.PSR_S;
        cpu.PSR = (cpu.PSR & ~CpuState.PSR_PS) | (oldS != 0 ? CpuState.PSR_PS : 0);

        // Enter supervisor mode
        cpu.PSR |= CpuState.PSR_S;

        // Decrement CWP (new window for trap handler)
        cpu.CWP = (cpu.CWP - 1 + cpu.NWindows) % cpu.NWindows;
        cpu.PSR = (cpu.PSR & ~CpuState.PSR_CWP) | (uint)cpu.CWP;
        RegisterAccess.UpdateWindowBase(ref cpu);

        // Save PC and nPC into the new window's l1 and l2 registers. When the instruction at PC
        // is an annulled delay slot, the saved pair is nPC and nPC + 4 instead, so the handler's
        // return skips the annulled instruction (SPARC V8 manual, Appendix C.8, execute_trap:
        // "if (annul = 0) then r[17] <- PC; r[18] <- nPC else r[17] <- nPC; r[18] <- nPC + 4;
        // annul <- 0"). Only an interrupt can arrive there: an annulled slot is never dispatched,
        // so it raises no trap of its own. Saving PC here made RETT run the annulled instruction;
        // measured 2026-10-29 on the SS2, a level 14 tick between an untaken "bcc,a" and its
        // "inc %l6" stepped the OpenBoot 2.9 memory test's pass counter mid-pass, and the POST
        // reported "Memory mats test fail at longword 1000000".
        if (cpu.Annulled != 0)
        {
            RegisterAccess.WriteReg(ref cpu, 17, cpu.NPC);      // %l1 = nPC
            RegisterAccess.WriteReg(ref cpu, 18, cpu.NPC + 4);  // %l2 = nPC + 4
        }
        else
        {
            RegisterAccess.WriteReg(ref cpu, 17, cpu.PC);   // %l1 = PC
            RegisterAccess.WriteReg(ref cpu, 18, cpu.NPC);  // %l2 = nPC
        }

        // Set TBR.TT field and jump to trap handler
        cpu.TBR = (cpu.TBR & 0xFFFFF000) | ((uint)tt << 4);
        cpu.Owner?.ReportTrap(cpu.PC, cpu.TBR, tt);
        cpu.PC = cpu.TBR;
        cpu.NPC = cpu.TBR + 4;

        // The annul is used up by the trap (execute_trap: annul <- 0).
        cpu.Annulled = 0;

#if CYCLE_ACCURATE
        cpu.Cycles += 4;
#endif
    }

    /// <summary>
    /// Process a trap on v9 SPARC.
    /// Implements the multi-level trap model: TPC/TNPC/TSTATE/TT saved per TL.
    /// </summary>
    public static unsafe void Trap64(ref CpuState cpu, ushort tt)
    {
        // Increment trap level
        int newTL = cpu.TL + 1;

        if (newTL > cpu.MaxTL)
        {
            // Exceeded maximum trap level - enter RED state or halt
            cpu.HaltedFlag = 1;
            return;
        }

        cpu.TL = newTL;

        // Save state at new trap level (1-indexed)
        cpu.TPC[newTL - 1] = cpu.PC64;
        cpu.TNPC[newTL - 1] = cpu.NPC64;

        // Pack TSTATE: CCR(39-32) | ASI(31-24) | PSTATE(19-8) | CWP(4-0)
        ulong tstate = ((ulong)cpu.CCR << 32)
            | ((ulong)cpu.ASI << 24)
            | ((ulong)(cpu.PSTATE & 0xFFF) << 8)
            | (uint)(cpu.CWP & 0x1F);
        cpu.TSTATE[newTL - 1] = tstate;

        // Save trap type (9-bit, not truncated)
        cpu.TT[newTL - 1] = tt;

        // Enter privileged mode, disable interrupts
        cpu.PSTATE |= CpuState.PSTATE_PRIV;
        cpu.PSTATE &= ~CpuState.PSTATE_IE;
        cpu.PSTATE &= ~CpuState.PSTATE_AM; // Clear address masking

        // If TL > MAXTL-1, enter RED state
        if (newTL >= cpu.MaxTL)
        {
            cpu.PSTATE |= CpuState.PSTATE_RED;
        }

        // Compute trap vector address
        // PC = TBA | (TT << 5) for TL=1, or RED vector base for higher TL
        ulong vectorAddr;
        if ((cpu.PSTATE & CpuState.PSTATE_RED) != 0)
        {
            // RED state: vectors at RSTVaddr (implementation-dependent, typically 0xFFF0000000)
            vectorAddr = 0xFFF0000020UL + ((ulong)tt << 5);
        }
        else
        {
            vectorAddr = cpu.TBA64 | ((ulong)tt << 5);
        }

        cpu.PC64 = vectorAddr;
        cpu.NPC64 = vectorAddr + 4;
        // Also update 32-bit PC/NPC for compatibility
        cpu.PC = (uint)vectorAddr;
        cpu.NPC = (uint)(vectorAddr + 4);

        cpu.Annulled = 0;

#if CYCLE_ACCURATE
        cpu.Cycles += 4;
#endif
    }

    /// <summary>
    /// Dispatch a trap to the appropriate handler based on CPU version.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Trap(ref CpuState cpu, byte tt32, ushort tt64)
    {
        if (cpu.Version < 9)
            Trap32(ref cpu, tt32);
        else
            Trap64(ref cpu, tt64);
    }

    /// <summary>
    /// Return from trap (v9 DONE/RETRY).
    /// Restores TSTATE, decrements TL.
    /// </summary>
    public static unsafe void ReturnFromTrap64(ref CpuState cpu, bool isDone)
    {
        if (cpu.TL == 0)
        {
            // TL=0: illegal - raise illegal_instruction
            Trap64(ref cpu, TT64_ILLEGAL_INSTRUCTION);
            return;
        }

        int tl = cpu.TL;

        // Restore TSTATE
        ulong tstate = cpu.TSTATE[tl - 1];
        cpu.CCR = (byte)(tstate >> 32);
        cpu.ASI = (byte)(tstate >> 24);
        cpu.PSTATE = (uint)((tstate >> 8) & 0xFFF);
        cpu.CWP = (int)(tstate & 0x1F);
        if (cpu.CWP >= cpu.NWindows) cpu.CWP %= cpu.NWindows;
        RegisterAccess.UpdateWindowBase64(ref cpu);

        if (isDone)
        {
            // DONE: PC = TNPC, NPC = TNPC + 4
            cpu.PC64 = cpu.TNPC[tl - 1];
            cpu.NPC64 = cpu.TNPC[tl - 1] + 4;
        }
        else
        {
            // RETRY: PC = TPC, NPC = TNPC
            cpu.PC64 = cpu.TPC[tl - 1];
            cpu.NPC64 = cpu.TNPC[tl - 1];
        }

        cpu.PC = (uint)cpu.PC64;
        cpu.NPC = (uint)cpu.NPC64;

        // Decrement trap level
        cpu.TL = tl - 1;
    }

    // ── Convenience trap raisers (dispatch by version) ──────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SoftwareTrap32(ref CpuState cpu, int trapNumber)
    {
        Trap32(ref cpu, (byte)(0x80 + (trapNumber & 0x7F)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void InterruptTrap32(ref CpuState cpu, int level)
    {
        Trap32(ref cpu, (byte)(0x10 + level));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SoftwareTrap64(ref CpuState cpu, int trapNumber)
    {
        Trap64(ref cpu, (ushort)(0x100 + (trapNumber & 0x7F)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void IllegalInstruction(ref CpuState cpu)
    {
        Trap(ref cpu, TT_ILLEGAL_INSTRUCTION, TT64_ILLEGAL_INSTRUCTION);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void PrivilegedInstruction(ref CpuState cpu)
    {
        Trap(ref cpu, TT_PRIVILEGED_INSTRUCTION, TT64_PRIVILEGED_OPCODE);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WindowOverflow(ref CpuState cpu)
    {
        if (cpu.Version < 9)
        {
            Trap32(ref cpu, TT_WINDOW_OVERFLOW);
        }
        else
        {
            // v9: spill trap. TT = 0x080 + 4 * WSTATE.NORMAL
            int wstateNormal = cpu.WSTATE & 0x07;
            Trap64(ref cpu, (ushort)(0x080 + 4 * wstateNormal));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WindowUnderflow(ref CpuState cpu)
    {
        if (cpu.Version < 9)
        {
            Trap32(ref cpu, TT_WINDOW_UNDERFLOW);
        }
        else
        {
            // v9: fill trap. TT = 0x0C0 + 4 * WSTATE.NORMAL
            int wstateNormal = cpu.WSTATE & 0x07;
            Trap64(ref cpu, (ushort)(0x0C0 + 4 * wstateNormal));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DivisionByZero(ref CpuState cpu)
    {
        Trap(ref cpu, TT_DIVISION_BY_ZERO, TT64_DIVISION_BY_ZERO);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FPDisabled(ref CpuState cpu)
    {
        Trap(ref cpu, TT_FP_DISABLED, TT64_FP_DISABLED);
    }

    /// <summary>
    /// cp_disabled (tt 0x24): a coprocessor instruction with no coprocessor present or PSR.EC = 0.
    /// </summary>
    /// <remarks>
    /// SPARC V8 manual, Table 7-1 and Appendix C ("(EC = 0) or (bp_CP_present = 0)" gives
    /// cp_disabled). The L64801 data sheet, Table 2.2 footnote: "Coprocessor Instructions
    /// cause a Coprocessor_Disabled trap and are implemented in the trap handler."
    /// v7 and v8 only: v9 has no coprocessor instructions.
    /// </remarks>
    /// <param name="cpu">
    /// CPU state of the instruction that traps.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CpDisabled(ref CpuState cpu)
    {
        Trap32(ref cpu, TT_CP_DISABLED);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MemAddressNotAligned(ref CpuState cpu)
    {
        Trap(ref cpu, TT_MEM_ADDRESS_NOT_ALIGNED, TT64_MEM_ADDRESS_NOT_ALIGNED);
    }
}
