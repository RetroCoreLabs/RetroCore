//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Z80;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Z80 of the SoftCard. For the debugger a physical address is one on the bus of the Apple, so an instruction
    /// at 0100 comes from physical address 1100.
    /// </summary>
    internal sealed class SoftCardProcessor : CpuZ80
    {
        /// <summary>Makes it.</summary>
        /// <param name="bus">The address part of the card.</param>
        public SoftCardProcessor(SoftCardBus bus) : base(bus) { }

        /// <inheritdoc/>
        public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
        {
            physical = SoftCardBus.ToApple(address);
            return true;
        }
    }
}
