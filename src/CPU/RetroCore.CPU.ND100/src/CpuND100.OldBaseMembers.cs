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
        /// Runs one ND-100 instruction and returns the scheduler ticks it took. This is the run
        /// method every CPU in this repository has: not virtual, called by the machine's run loop,
        /// which then gives the returned ticks to the device scheduler.
        /// </summary>
        /// <remarks>
        /// <para>The unit is one tick per instruction. Read in the old code (2026-12-27): the old
        /// base class called the CPU once per clock tick, and the ND-100 loop waits for the
        /// registers' cycle counter to reach zero before it takes the next instruction - but no
        /// ND-100 code ever sets that counter (the instruction table's cycle value, 1 by default,
        /// is never copied into it). So every old clock tick ran exactly one instruction and the
        /// cards were clocked once per instruction. One tick per instruction keeps that.</para>
        /// <para>While the CPU is in the operator's communication state (OPCOM) or stopped, a call
        /// runs one step of the operator's communication instead and still takes one tick, as the
        /// old loop did. When the CPU is halted nothing runs: the stop mode is set and 0 is
        /// returned, so the machine's run loop stops with time standing still.</para>
        /// <para>The break point check is the first thing, as in every CPU here; the old base
        /// class did it around the per-tick call.</para>
        /// </remarks>
        /// <returns>The ticks taken: 1, or 0 when nothing ran (break point, halt).</returns>
        public int ExecuteOne()
        {
            if (CheckBreakpointAndHaltIfHit()) return 0;

            // The ND bus's interrupt lines, as the cards left them after the last instruction.
            TakeExternalInterruptLines();

            long before = TotalCycles;
            bool instructionState = (regs.runState != Registers.STATE.OPCOM) && (regs.runState != Registers.STATE.STOP);
            ExecuteOneClockCycleImpl(false);

            // An instruction counts itself (AccountInstruction in the instruction loop). A step of
            // the operator's communication is one tick with no instruction.
            if (!instructionState) AccountCycles(1);

            return (int)(TotalCycles - before);
        }
    }
}
