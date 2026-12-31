//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Enums;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// Where an instruction break point stops: an address, and what that address is bound to. Two break points
    /// with the same number for the address but another space, level or program are two places.
    /// </summary>
    /// <param name="Address">
    /// The address, without prefix.
    /// </param>
    /// <param name="Space">
    /// Virtual for the address the program uses, physical for the one on the bus.
    /// </param>
    /// <param name="Level">
    /// The program level, or -1 for any.
    /// </param>
    /// <param name="ProgramKind">
    /// Which of the ways of the processor to tell programs apart (<c>CpuBase.DebuggerProgramKinds</c>), or -1 for
    /// any program.
    /// </param>
    /// <param name="Program">
    /// The value of that kind.
    /// </param>
    public readonly record struct BreakpointPlace(
        uint Address,
        DapDataAddressSpace Space = DapDataAddressSpace.Virtual,
        int Level = -1,
        int ProgramKind = -1,
        ulong Program = 0)
    {
        /// <summary>
        /// Gets a value indicating whether the address alone decides: any program, any level.
        /// </summary>
        public bool IsPlain => Space == DapDataAddressSpace.Virtual && Level < 0 && ProgramKind < 0;

        /// <summary>
        /// Makes the plain place of an address of the program.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        public static implicit operator BreakpointPlace(uint address) => new BreakpointPlace(address);
    }
}
