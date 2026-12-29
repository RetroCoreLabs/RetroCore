//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V Debug Specification, chapter "Sdtrig (ISA Extension)" and the mcontrol register
//   (riscv-debug-spec, Sdtrig.adoc and xml/hwbp_registers.xml).
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// The hart's Sdtrig triggers: mcontrol address matches that raise a breakpoint exception.
/// </summary>
/// <remarks>
/// This is the guest's own breakpoint hardware, programmed through tdata1/tdata2; the RetroCore
/// debugger's breakpoints are a separate thing that pause the emulator, checked by
/// <c>CpuBase.CheckBreakpointAndHaltIfHit</c> at the top of <see cref="CpuRiscV.ExecuteOne"/>.
/// Rules this hart follows:
///  - timing is "before": the trap is taken in place of the access, mepc holds the instruction.
///  - the compare values are every byte address of the access, so a word load at 0x100 matches tdata2 = 0x102.
///  - mtval holds the address that made the trigger fire.
///  - in M-mode the trigger does not match while mstatus.MIE = 0, the first of the two ways the spec gives to stop it firing inside its own trap handler ("Native Triggers").
///  - an execute match ranks above an instruction access fault, a load/store match above misaligned and access faults (the "Priority" table), so both are checked before translation and PMP.
///  - when several triggers match, the lowest-numbered one fires and only its hit bit is set.
/// </remarks>
internal static class Trigger
{
    /// <summary>
    /// Checks an access against every trigger and raises the breakpoint exception on a match.
    /// </summary>
    /// <param name="cpu">
    /// Hart state.
    /// </param>
    /// <param name="address">
    /// Virtual address of the first byte, or the PC for an instruction fetch.
    /// </param>
    /// <param name="size">
    /// Number of bytes: 1, 2, 4 or 8.
    /// </param>
    /// <param name="kind">
    /// The access as mcontrol bits: <see cref="CSRFile.MCONTROL_EXECUTE"/>, <see cref="CSRFile.MCONTROL_LOAD"/>,
    /// <see cref="CSRFile.MCONTROL_STORE"/>, or load and store together for an AMO, which matches either.
    /// </param>
    /// <returns>
    /// True when the trigger fired; the access must then not happen.
    /// </returns>
    /// <remarks>
    /// The caller has already tested the matching bit of <see cref="CSRFile.TriggerArm"/>.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool Fires(ref CpuStateRiscV cpu, ulong address, int size, int kind)
    {
        CSRFile csrs = cpu.Csrs;
        if ((kind & CSRFile.MCONTROL_EXECUTE) == 0) csrs.DataWatch?.Begin(address);
        // The privilege bit a trigger needs to match in the current mode.
        ulong mode;
        if (cpu.PrivMode == CpuStateRiscV.PRIV_M)
        {
            if ((csrs.Mstatus & CSRFile.MSTATUS_MIE) == 0) return false;
            mode = CSRFile.MCONTROL_M;
        }
        else if (cpu.PrivMode == CpuStateRiscV.PRIV_S)
        {
            // When breakpoints go to S-mode (medeleg bit 3), the same rule as M: no match while SIE = 0.
            if ((csrs.Medeleg & (1ul << 3)) != 0 && (csrs.Mstatus & CSRFile.MSTATUS_SIE) == 0) return false;
            mode = CSRFile.MCONTROL_S;
        }
        else
        {
            mode = CSRFile.MCONTROL_U;
        }

        ulong last = address + (ulong)(size - 1);
        for (int i = 0; i < csrs.Triggers; i++)
        {
            ulong tdata1 = csrs.TriggerTdata1[i];
            if ((tdata1 & mode) == 0 || (tdata1 & (ulong)kind) == 0) continue;

            ulong tdata2 = csrs.TriggerTdata2[i];
            ulong hitAddress;
            switch ((tdata1 & CSRFile.MCONTROL_MATCH) >> 7)
            {
                case 0:   // equal: tdata2 is one of the byte addresses
                    if (tdata2 < address || tdata2 > last) continue;
                    hitAddress = tdata2;
                    break;
                case 2:   // greater or equal: the highest byte reaches tdata2
                    if (last < tdata2) continue;
                    hitAddress = address >= tdata2 ? address : tdata2;
                    break;
                case 3:   // less than: the lowest byte is below tdata2
                    if (address >= tdata2) continue;
                    hitAddress = address;
                    break;
                default:
                    continue;
            }

            csrs.TriggerTdata1[i] = tdata1 | CSRFile.MCONTROL_HIT;
            TrapHandling.RaiseException(ref cpu, ExceptionCause.Breakpoint, hitAddress);
            return true;
        }
        return false;
    }
}
