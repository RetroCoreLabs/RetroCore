//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base
{
    // What a break point can be bound to besides the program's own address: the physical address the
    // instruction comes from, and the program that runs. Asked by an attached debugger only, and only while
    // such a break point is set.
    public abstract partial class CpuBase
    {
        /// <summary>
        /// Gets the bits a physical address can have, or 0 when the debugger cannot tell from which
        /// physical address this processor fetches.
        /// </summary>
        /// <remarks>
        /// Physical means the address on the bus of the processor. The default is for a processor without
        /// address translation: its bus gets the program's address.
        /// </remarks>
        public virtual uint PhysicalFetchAddressMask => AddressMask;

        /// <summary>
        /// Gives the physical address the instruction at <paramref name="address"/> would be fetched from now.
        /// </summary>
        /// <remarks>
        /// The rules of <see cref="ReadByteForDebugger"/>: nothing changes that the program can see, and
        /// nothing is thrown.
        /// </remarks>
        /// <param name="address">
        /// The address as <see cref="BreakpointAddress"/> gives it.
        /// </param>
        /// <param name="physical">
        /// Receives the address on the bus.
        /// </param>
        /// <returns>
        /// False when no memory is mapped there.
        /// </returns>
        public virtual bool TryTranslateFetchForDebugger(uint address, out uint physical)
        {
            physical = address & AddressMask;
            return true;
        }

        /// <summary>
        /// Gets the ways this processor tells programs apart, the usual one first. Empty for a processor that
        /// has none.
        /// </summary>
        public virtual DebuggerProgramKind[] DebuggerProgramKinds => Array.Empty<DebuggerProgramKind>();

        /// <summary>
        /// Gives the value that says which program runs now.
        /// </summary>
        /// <param name="kind">
        /// The place of the kind in <see cref="DebuggerProgramKinds"/>.
        /// </param>
        /// <param name="value">
        /// Receives the value, with only the bits of <see cref="DebuggerProgramKind.Mask"/>.
        /// </param>
        /// <returns>
        /// False when no program is told apart now: address translation is off.
        /// </returns>
        public virtual bool TryGetDebuggerProgram(int kind, out ulong value)
        {
            value = 0;
            return false;
        }
    }
}
