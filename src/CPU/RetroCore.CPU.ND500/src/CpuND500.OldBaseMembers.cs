//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Members that the CPU base class of the old repository held and the CPU base class of this
    /// repository does not. The ND-500 CPU code uses them, so the ND-500 CPU class holds them itself.
    /// Each one says what it was in the old base class and who uses it. The ND-100 CPU class has
    /// the same kind of file.
    /// </summary>
    public partial class CpuND500
    {
        /// <summary>
        /// How many bits does the CPU use for accessing data in memory.
        /// Old base class: default 8 bits, set in the CPU constructor when different. It was read by
        /// the old debugger's stepper and the old call stack frame; nothing in this repository reads
        /// it yet. One user: the ND-500 CPU constructor sets it.
        /// </summary>
        public DataMemoryWidth DataMemoryWidth { get; internal set; } = DataMemoryWidth.Bit8;

        /// <summary>
        /// Width of an address in bits: 32 for the ND-500 (the virtual address, which is what the
        /// program counter holds). Old base class: a property whose setter also set the bus mask;
        /// here the constructor sets the bus mask and the CPU's own mask in the two lines after it.
        /// Two users: the constructor sets it, the disassembler reads it for the width of the
        /// address column.
        /// </summary>
        public int MemoryAddressBits { get; internal set; } = 32;

        /// <summary>
        /// The CPU's disassembler.
        /// Old base class: a field of the same name (of the old disassembler interface type). The base
        /// class here asks each CPU for its disassembler through <see cref="DebuggerDisassembler"/>.
        /// Two users: the constructor makes it, <c>Disassemble(address, endAddress)</c> calls it.
        /// </summary>
        public DisassemblerBase? disassembler;

        /// <inheritdoc/>
        public override DisassemblerBase? DebuggerDisassembler => disassembler;

        /// <summary>
        /// Runs one ND-500 step and returns the scheduler ticks it took. This is the run method
        /// every CPU in this repository has: not virtual, called by a run loop, which then gives
        /// the returned ticks to the device scheduler.
        /// </summary>
        /// <remarks>
        /// <para>The unit is one tick per step. Read in the old code (2026-12-27): the old base
        /// class called the CPU once per clock cycle, and each call ran one whole step of the
        /// ND-500 (one instruction, or one trap taken), then raised the per-cycle event once. One
        /// tick per step keeps that.</para>
        /// <para>The break point check is the first thing, as in every CPU here; the old base
        /// class did it around the per-cycle call. The old base class also held the speed down
        /// to a clock rate here; in this repository that is the host program's job.</para>
        /// <para>The step is counted as a clock cycle, not as an executed instruction: the old
        /// ND-500 code never counted executed instructions (see the finding in
        /// docs/ND-MOVE-QUESTIONS.md), and nothing is changed on the way.</para>
        /// <para>Three callers: the two run loops in CpuND500.ProcessControl.cs (the bounded one
        /// and the run thread), where the old per-cycle call stood, and the machine's run loop.</para>
        /// </remarks>
        /// <returns>The ticks taken: 1, or 0 when nothing ran (break point).</returns>
        public int ExecuteOne()
        {
            if (CheckBreakpointAndHaltIfHit()) return 0;

            ExecuteOneClockCycleImpl(false);
            AccountCycles(1);
            return 1;
        }
    }
}
