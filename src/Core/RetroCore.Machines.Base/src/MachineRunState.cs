//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Raised by <see cref="MachineBase"/> when its lifecycle state changes —
    /// e.g. the CPU halts on a BDOS 0 (P_TERMCPM), hits HLT, encounters an
    /// unrecoverable fault, or a debugger pauses execution. Hosts subscribe
    /// to surface "Machine halted: …" notifications in the Cli without
    /// having to poll <see cref="MachineBase.RunState"/>.
    /// </summary>
    /// <param name="previous">State before the transition.</param>
    /// <param name="current">New state after the transition.</param>
    /// <param name="reason">Human-readable cause when the machine knows one (e.g. <c>"BDOS function 0 (P_TERMCPM)"</c>, <c>"HLT instruction"</c>, <c>"Bus error"</c>). <c>null</c> when no specific reason is supplied — the host should still surface the state change.</param>
    /// <remarks>
    /// The event fires <b>only on actual state transitions</b>. Per-frame
    /// Stopped → Running → Stopped churn (canonical Run loop pattern) does
    /// fire on every flip — subscribers that only care about meaningful
    /// halts filter on <c>current == MachineRunState.Halted</c> (or
    /// <c>== MachineRunState.Paused</c> for debugger pauses).
    /// </remarks>
    public delegate void MachineRunStateChanged(MachineRunState previous, MachineRunState current, string? reason);

    /// <summary>
    /// Coarse lifecycle state of a <see cref="MachineBase"/> instance. Set by the
    /// machine itself on power-on, reset, run start, run end, halt. Consumers (UI,
    /// test harness, CI) read it to distinguish "CPU paused waiting for me" from
    /// "CPU halted / crashed" without having to reach into the CPU state struct.
    /// </summary>
    public enum MachineRunState
    {
        /// <summary>Machine is powered on but not running. <c>Reset</c> transitions here.</summary>
        Stopped,

        /// <summary>Machine's execute loop is currently running instructions.</summary>
        Running,

        /// <summary>Execution was paused (e.g., by a debugger breakpoint). Distinct from Stopped.</summary>
        Paused,

        /// <summary>CPU reached a HALT instruction or an unrecoverable fault. Needs an explicit <c>Reset</c> to resume.</summary>
        Halted,
    }
}
