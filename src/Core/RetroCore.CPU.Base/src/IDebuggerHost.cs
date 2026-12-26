//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Base
{
    /// <summary>Minimal hook a CPU exposes to an external debugger.</summary>
    /// <remarks>
    /// Intentionally tiny so that CPU.Base does not pull in the full breakpoint-manager or disassembler
    /// contracts (those live in <c>RetroCore.Debugger.Abstractions</c>). A concrete CPU
    /// invokes <see cref="ShouldBreak"/> inside its execute loop before fetching the next instruction.
    /// When no host is attached, the call site is a null-check and a single virtual call on the null
    /// path — branch-predictor friendly.
    /// </remarks>
    public interface IDebuggerHost
    {
        /// <summary>Indicates whether execution should pause at <paramref name="pc"/>.</summary>
        /// <remarks>Implementations typically check a breakpoint table for the program-counter value.</remarks>
        /// <param name="pc">Address the CPU is about to fetch from.</param>
        /// <returns><see langword="true"/> to halt before executing the next instruction; otherwise <see langword="false"/>.</returns>
        bool ShouldBreak(uint pc);

        /// <summary>Notifies the host that an instruction has just been executed at <paramref name="pc"/>.</summary>
        /// <remarks>Used by call-stack trackers, trace sinks, and coverage collectors.</remarks>
        /// <param name="pc">Address of the instruction that was just executed.</param>
        /// <param name="flags">Behavioural classification of the executed instruction.</param>
        void OnInstructionExecuted(uint pc, InstructionFlags flags);

        /// <summary>Indicates whether <see cref="ShouldBreak"/> can answer true for any address right now.</summary>
        /// <remarks>
        /// A CPU that runs several instructions in one call asks this once per call and, while it is
        /// false, does not call <see cref="ShouldBreak"/> for the rest of them. A breakpoint set while
        /// such a call runs is then seen from the next call on. The default, true, keeps a host that
        /// does not answer it asked at every instruction.
        /// </remarks>
        /// <returns><see langword="false"/> when no address has a breakpoint; otherwise <see langword="true"/>.</returns>
        bool HasBreakpoints => true;
    }
}
