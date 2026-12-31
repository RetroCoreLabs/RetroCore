//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.Machines.AppleII
{
    /// <summary>A processor on a card that can take the bus from the 6502 (<see cref="AppleIISlot.TakeBus"/>).</summary>
    public interface IAppleIIProcessor
    {
        /// <summary>Its name for the debugger, such as <c>z80</c>.</summary>
        string CpuName { get; }

        /// <summary>The processor.</summary>
        CpuBase Cpu { get; }

        /// <summary>Runs one instruction. The machine calls this while the card has the bus.</summary>
        /// <returns>How long it took, in clocks of the 6502; 0 when a breakpoint stopped it before the instruction.</returns>
        int ExecuteOne();
    }
}
