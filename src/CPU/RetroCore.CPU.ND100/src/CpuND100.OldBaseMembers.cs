//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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

        /// <inheritdoc/>
        public override DisassemblerBase? DebuggerDisassembler => disassembler;
    }
}
