//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// How the ND-100's call and return rules reach the debugger in this repository.
    /// </summary>
    /// <remarks>
    /// In the old repository a general tracker looked at every instruction and asked these rules.
    /// Here the instruction itself reports: JPL and JMP call the two methods below, and those tell
    /// the call stack that is attached to the CPU (<see cref="RetroCore.CPU.Base.CpuBase.CallStack"/>).
    /// The debugger uses that call stack for its stack view and for "step out".
    /// </remarks>
    public partial class CpuND100CallStackTracker
    {
        /// <summary>
        /// Reports the JPL that is about to run as a call. Call it before JPL changes P and L, and
        /// only for a JPL that saves the link.
        /// </summary>
        internal void ReportCall()
        {
            ICallStackTracker? tracker = _cpuND100.CallStack;
            if (tracker == null) return;

            // P already points at the instruction after the JPL; every ND-100 instruction is one word.
            uint returnPc = GetReturnAddress(0);
            uint callerPc = (returnPc - 1) & 0xFFFF;
            tracker.OnCall(callerPc, GetCallTargetAddress(callerPc, "JPL"), returnPc);
        }

        /// <summary>
        /// Reports the JMP that is about to run as a return when it jumps to the address in the L
        /// register. Call it before JMP changes P.
        /// </summary>
        internal void ReportReturnIfJumpToLink()
        {
            ICallStackTracker? tracker = _cpuND100.CallStack;
            if (tracker == null) return;

            uint callerPc = (uint)((_cpuND100.regs.currentRegisters.P - 1) & 0xFFFF);
            if (IsJumpToLinkRegister(callerPc))
            {
                tracker.OnReturn(_cpuND100.regs.currentRegisters.L);
            }
        }
    }

    public partial class CpuND100CallStackTracker
    {
        /// <summary>
        /// Reports a register operation that is about to put the L register into P (EXIT) as a
        /// return. Call it before the operation changes P.
        /// </summary>
        internal void ReportReturnThroughLink()
        {
            ICallStackTracker? tracker = _cpuND100.CallStack;
            if (tracker == null) return;

            tracker.OnReturn(_cpuND100.regs.currentRegisters.L);
        }
    }

    public partial class CpuND100
    {
        private CpuND100CallStackTracker? _callStackRules;

        /// <summary>The ND-100's call and return rules, used by JPL and JMP.</summary>
        internal CpuND100CallStackTracker CallStackRules => _callStackRules ??= new CpuND100CallStackTracker(this);
    }
}
