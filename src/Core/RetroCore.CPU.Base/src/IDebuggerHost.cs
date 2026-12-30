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
    /// invokes <see cref="ShouldBreak"/> inside its execute loop before fetching the next instruction, but
    /// only while <see cref="HasBreakpoints"/> is true. The CPU asks <see cref="HasBreakpoints"/> and
    /// <see cref="WantsRecentAddresses"/> when the host is attached and each time the host calls
    /// <see cref="CpuBase.DebuggerNeedsChanged"/>, not for every instruction.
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
        /// While it is false no CPU calls <see cref="ShouldBreak"/>. A host whose answer changes calls
        /// <see cref="CpuBase.DebuggerNeedsChanged"/> after the change. The default, true, keeps a host
        /// that does not answer it asked at every instruction.
        /// </remarks>
        /// <returns><see langword="false"/> when no address has a breakpoint; otherwise <see langword="true"/>.</returns>
        bool HasBreakpoints => true;

        /// <summary>Indicates whether the CPU keeps the addresses of its last instructions (<see cref="CpuBase.CopyRecentPcs"/>).</summary>
        /// <remarks>
        /// Wanted while a client is there that may show the code in front of a stop. The addresses are also
        /// kept while there are breakpoints. A host whose answer changes calls
        /// <see cref="CpuBase.DebuggerNeedsChanged"/> after the change.
        /// </remarks>
        /// <returns><see langword="true"/> while a client may ask for them; otherwise <see langword="false"/>.</returns>
        bool WantsRecentAddresses => true;
    }
}
