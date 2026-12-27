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
        // The old CPU base class called the CPU once per clock tick and raised a clock event that
        // the cards and the machine hooked. In this repository the machine owns the run loop and
        // the CPU base class has no clock members, so the ND-100 CPU class holds them. Left to the
        // ND-100 machine's run loop, which is where this repository puts them: the check for a
        // break point at the program address (CheckBreakpointAndHaltIfHit) and holding the speed
        // down. The old base class did both inside ExecuteOneClockCycle.

        /// <summary>
        /// Trigger Clock output on every clock cycle - hooked by memory mapped devices and periperhals
        /// </summary>
        public event Action<bool>? OnClockOut;

        /// <summary>
        /// Deterministic idle fast-forward hook (task #55, opt-in). When set, CpuND100's level-0 idle
        /// path calls this to advance the timer directly to its next pulse instead of executing
        /// SINTRAN's idle busy-loop ~10150 times per 20ms RTC tick. Wired by the machine to
        /// NDBusRTC.TryDeterministicIdlePulse(). Null (default) => no fast-forward, so every
        /// non-opted-in path (all other tests, production) behaves exactly as before. Measured win:
        /// the ND-500 monitor "status" phase dropped from ~18min to ~185s.
        /// </summary>
        public Func<bool>? OnIdleFastForward;

        /// <summary>After every opcode - this event will be raised</summary>
        public delegate void OpcodeCompleteEvent(uint PC);

        /// <summary>After every opcode - this event will be raised</summary>
        public event OpcodeCompleteEvent? OnOpcodeComplete;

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

        /// <summary>
        /// Raises the clock event, and the opcode-completed event when the instruction has no cycles
        /// left. Same body as in the old base class.
        /// </summary>
        internal void ExecuteClockOut()
        {
            OnClockOut?.Invoke(true);
            if (regs.Cycles == 0)
            {
                OpcodeCompleted();
            }
        }

        /// <summary>Raises <see cref="OnOpcodeComplete"/>. Same body as in the old base class.</summary>
        internal void OpcodeCompleted()
        {
            if (OnOpcodeComplete != null)
            {
                OnOpcodeComplete(regs.PC);
            }
        }

        /// <inheritdoc/>
        public override DisassemblerBase? DebuggerDisassembler => disassembler;
    }
}
