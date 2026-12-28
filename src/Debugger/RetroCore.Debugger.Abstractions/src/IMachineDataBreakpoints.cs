//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// What the debugger watches for one break point on memory: the addresses as the machine's
    /// access reports give them, which is not always what the user typed. The ND-100 counts
    /// memory in 16-bit words while its bus reports every access byte by byte, so physical word
    /// N is the two bus addresses 2N and 2N+1.
    /// </summary>
    public struct DebugWatchRange
    {
        /// <summary>True for an address before paging (virtual), false for one on the bus (physical).</summary>
        public bool IsVirtual;

        /// <summary>First address watched, in the unit the access reports use.</summary>
        public uint Start;

        /// <summary>Last address watched (inclusive), in the unit the access reports use.</summary>
        public uint End;

        /// <summary>The address space the reports must name, or <see cref="WatchpointSpace.Any"/>.</summary>
        public int Space;
    }

    /// <summary>
    /// Implemented by a machine whose break points on memory need the machine's own knowledge:
    /// an address unit that is not the byte, address spaces of its own, a program level that
    /// selects the paging, and break points on a change of program level. The Norsk Data ND-100
    /// is such a machine.
    /// </summary>
    /// <remarks>
    /// For a machine without this interface the debugger takes a break point address as a bus
    /// address as typed, and refuses a program level.
    /// </remarks>
    public interface IMachineDataBreakpoints
    {
        /// <summary>The program level the CPU is on now; a break point with a level stops on this level only.</summary>
        int CurrentDebugLevel { get; }

        /// <summary>Says what to watch for a break point on the given address.</summary>
        /// <param name="reference">The address as typed: address space, program level (-1 for any), address.</param>
        /// <param name="range">Receives what to watch.</param>
        /// <param name="refusal">Receives the reason, in plain words, when the machine cannot do it.</param>
        /// <returns>False when the machine cannot watch this.</returns>
        bool TryMapDataBreakpoint(DebugMemoryReference reference, out DebugWatchRange range, out string? refusal);

        /// <summary>Takes away every break point on a change of program level.</summary>
        void ClearLevelChangeBreakpoints();

        /// <summary>Sets a break point on a change of program level to or from the given level.</summary>
        /// <param name="level">The program level.</param>
        /// <param name="refusal">Receives the reason, in plain words, when the machine cannot do it.</param>
        /// <returns>False when the machine has no such level.</returns>
        bool TryAddLevelChangeBreakpoint(int level, out string? refusal);
    }

    /// <summary>
    /// Implemented by the debugger. A CPU that asks "is there a break point here" before every
    /// access by virtual address (the ND-100 does) is answered through this, by way of its
    /// machine. The value is not known yet at that moment, so none is reported.
    /// </summary>
    public interface IVirtualAccessCheck
    {
        /// <summary>
        /// Holds one access by virtual address against the break points on memory. On a hit the
        /// debugger pauses the CPU and tells its client, once per stop.
        /// </summary>
        /// <param name="virtualAddress">The address before paging, in the unit the machine gave for its break points.</param>
        /// <param name="space">The address space of the access, as the machine numbers them.</param>
        /// <param name="level">The program level the CPU is on.</param>
        /// <param name="isWrite">True for a write, false for a read or an instruction fetch.</param>
        /// <returns>True when a break point was hit.</returns>
        bool CheckVirtualAccess(uint virtualAddress, int space, int level, bool isWrite);

        /// <summary>
        /// The same question for an access whose value the CPU knows already: a write, asked
        /// about before it happens. The value is shown in the stop message and a break point
        /// condition can name it (<c>VALUE</c>).
        /// </summary>
        /// <param name="virtualAddress">The address before paging, in the unit the machine gave for its break points.</param>
        /// <param name="space">The address space of the access, as the machine numbers them.</param>
        /// <param name="level">The program level the CPU is on.</param>
        /// <param name="isWrite">True for a write, false for a read or an instruction fetch.</param>
        /// <param name="value">What stands at the address after a write; what was read, for a read.</param>
        /// <param name="valueBits">How many bits the value has (16 for an ND-100 word).</param>
        /// <returns>True when a break point was hit.</returns>
        bool CheckVirtualAccess(uint virtualAddress, int space, int level, bool isWrite, ulong value, int valueBits);
    }
}
