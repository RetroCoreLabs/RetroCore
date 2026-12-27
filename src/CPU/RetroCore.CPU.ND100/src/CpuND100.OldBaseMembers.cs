//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Members that the CPU base class of the old repository held and the CPU base class of this
    /// repository does not. The ND-100 CPU code uses them, so the ND-100 CPU class holds them itself.
    /// Each one says what it was in the old base class.
    /// </summary>
    public partial class CpuND100
    {
        /// <summary>
        /// How many bits does the CPU use for accessing data in memory.
        /// Old base class: default 8 bits, set in the CPU constructor when different. It was read by
        /// the old debugger's stepper and the old call stack frame; nothing in this repository reads
        /// it yet.
        /// </summary>
        public DataMemoryWidth DataMemoryWidth { get; internal set; } = DataMemoryWidth.Bit8;

        /// <summary>
        /// What to tell GDB when asking for architecture.
        /// Old base class: read by the old GDB server; nothing in this repository reads it yet.
        /// </summary>
        public string gdbArchitecture { get; internal set; } = "";

        /// <summary>
        /// The I/O port object: raises a read, a write and an identify event per I/O address. The IOX
        /// instructions and the operator's panel code go through it.
        /// Old base class: the same line. The old base class never gave this object its CPU (the
        /// call stood in a switched-off block), and neither does this class.
        /// </summary>
        public IOPorts IOPort = new IOPorts();

        /// <summary>
        /// The CPU's disassembler.
        /// Old base class: a field of the same name (of the old disassembler interface type). The base
        /// class here asks each CPU for its disassembler through <see cref="DebuggerDisassembler"/>.
        /// </summary>
        public DisassemblerBase? disassembler;

        // ── The clock ────────────────────────────────────────────────────────────────────────
        // The old CPU base class called the CPU once per clock tick and then raised a clock event
        // (OnClockOut) that the machine hooked to give the cards their time. This repository does
        // not do that: the machine owns the run loop and the cards get their time from the device
        // scheduler (DeviceScheduler), which the machine's run loop advances. So the ND-100 CPU
        // raises no clock event. Also left to the machine's run loop: the check for a break point
        // at the program address (CheckBreakpointAndHaltIfHit) and holding the speed down.

        /// <summary>
        /// Deterministic idle fast-forward hook (task #55, opt-in). When set, CpuND100's level-0 idle
        /// path calls this to advance the timer directly to its next pulse instead of executing
        /// SINTRAN's idle busy-loop ~10150 times per 20ms RTC tick. Wired by the machine to
        /// NDBusRTC.TryDeterministicIdlePulse(). Null (default) => no fast-forward, so every
        /// non-opted-in path (all other tests, production) behaves exactly as before. Measured win:
        /// the ND-500 monitor "status" phase dropped from ~18min to ~185s.
        /// </summary>
        public Func<bool>? OnIdleFastForward;

        /// <summary>
        /// One clock cycle of the CPU: the ND-100's own clock method, then one cycle added to the
        /// CPU's cycle total, which the host program's run loop in this repository measures progress
        /// by. (The old code kept no cycle total.)
        /// </summary>
        /// <param name="IsStepping">True when the debugger steps; forces the run state.</param>
        /// <returns>The program counter after the cycle.</returns>
        public uint ExecuteOneClockCycle(bool IsStepping)
        {
            uint pcAfterExecution = ExecuteOneClockCycleImpl(IsStepping);
            AccountCycles(1);
            return pcAfterExecution;
        }
    }
}
