//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Which address space a debugger memory reference names.
    /// Ordinals match DAPDataBreakpointAddressSpace in the libdap reference implementation
    /// (external/libdap/libdap/include/dap_types.h:466) so the two wire formats agree.
    /// </summary>
    public enum DebugAddressSpace
    {
        /// <summary>Virtual address (the default). For ND-100 this resolves to I-space.</summary>
        Virtual = 0,

        /// <summary>Physical address - bypasses the MMU entirely.</summary>
        Physical = 1,

        /// <summary>Instruction space. On ND-100 this is the PT field of the level's PCR.</summary>
        ISpace = 2,

        /// <summary>Data space. On ND-100 this is the APT field of the level's PCR.</summary>
        DSpace = 3
    }

    /// <summary>
    /// A parsed debugger <c>memoryReference</c> of the form <c>[prefix:]address[@pil]</c>.
    ///
    /// DAP has no wire field for an address space or a program level, so - exactly as the C
    /// reference emulator nd100x does - both are encoded into the memoryReference string itself
    /// and decoded by the debugger session. See parse_memory_reference(), nd100x
    /// external/libdap/libdap/src/dap_server_cmds.c:213.
    ///
    /// Accepted prefixes: <c>phys:</c>/<c>P:</c>, <c>ispace:</c>/<c>I:</c>, <c>dspace:</c>/<c>D:</c>,
    /// <c>virt:</c>/<c>V:</c> (default). Optional <c>@N</c> suffix selects program level N (0-15);
    /// without it the current level is used.
    ///
    /// Examples: <c>0x1000</c>, <c>phys:0x10000</c>, <c>ispace:0xBA60@0</c>, <c>D:0x40@3</c>.
    /// </summary>
    public struct DebugMemoryReference
    {
        /// <summary>The address space named by the prefix.</summary>
        public DebugAddressSpace Space;

        /// <summary>Program level 0-15, or -1 for "the level the CPU is currently on".</summary>
        public int Pil;

        /// <summary>The parsed address, with prefix and suffix removed.</summary>
        public uint Address;

        /// <summary>
        /// Re-encode this reference as a string, so a response can echo back an address the client
        /// can feed straight back in. Mirrors nd100x dap_server_cmds.c:1763-1775.
        /// </summary>
        /// <returns>The canonical string form of this reference.</returns>
        public override string ToString()
        {
            string prefix;
            switch (Space)
            {
                case DebugAddressSpace.Physical: prefix = "phys:"; break;
                case DebugAddressSpace.ISpace: prefix = "ispace:"; break;
                case DebugAddressSpace.DSpace: prefix = "dspace:"; break;
                default: prefix = string.Empty; break;
            }

            string pil = (Pil >= 0) ? ("@" + Pil.ToString(CultureInfo.InvariantCulture)) : string.Empty;
            return prefix + "0x" + Address.ToString("X", CultureInfo.InvariantCulture) + pil;
        }
    }

    /// <summary>
    /// Implemented by a machine that reads, writes and disassembles memory for the debugger
    /// itself, because an address alone does not say which memory is meant: the machine has
    /// several address spaces (physical, instruction side, data side) and paging that differs per
    /// program level. The Norsk Data ND-100 is such a machine.
    /// </summary>
    /// <remarks>
    /// <para>For a machine with this interface the debugger hands over every memory read, write
    /// and disassembly, with or without a prefix. For a machine without it, a reference with a
    /// prefix other than <c>virt:</c> or with a program level is refused, so that such a request
    /// fails loudly instead of quietly reading the wrong memory.</para>
    /// <para>Nothing here may change what the running program sees: no page fault, no change of
    /// program level, no "used" or "written" mark on a page.</para>
    /// </remarks>
    public interface IMachineDebugMemory
    {
        /// <summary>
        /// How many bytes one address holds: 1 on most machines, 2 on a machine whose addresses
        /// count 16-bit words (the ND-100).
        /// </summary>
        int BytesPerAddress => 1;

        /// <summary>Read memory through the requested address space / program level.</summary>
        /// <param name="reference">Decoded memory reference (space, program level, address).</param>
        /// <param name="byteCount">Bytes requested by the client.</param>
        /// <param name="unreadableBytes">Receives the number of bytes that could not be read.</param>
        /// <returns>The bytes read, <paramref name="byteCount"/> long; unreadable ones are zero.</returns>
        byte[] ReadDebugMemory(DebugMemoryReference reference, int byteCount, out int unreadableBytes);

        /// <summary>Write memory through the requested address space / program level.</summary>
        /// <param name="reference">Decoded memory reference (space, program level, address).</param>
        /// <param name="data">The bytes to write.</param>
        /// <param name="bytesWritten">Receives the number of bytes actually written.</param>
        /// <returns>True if anything was written.</returns>
        bool WriteDebugMemory(DebugMemoryReference reference, byte[] data, out int bytesWritten);

        /// <summary>Disassemble through the requested address space / program level.</summary>
        /// <param name="reference">Decoded memory reference (space, program level, address).</param>
        /// <param name="instructionCount">Number of instructions to decode.</param>
        /// <returns>The decoded instructions by address, in the order they were decoded.</returns>
        Dictionary<uint, string> DisassembleDebugMemory(DebugMemoryReference reference, int instructionCount);
    }
}
