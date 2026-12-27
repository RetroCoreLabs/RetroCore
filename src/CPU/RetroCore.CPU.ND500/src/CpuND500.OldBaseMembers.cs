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
    }
}
