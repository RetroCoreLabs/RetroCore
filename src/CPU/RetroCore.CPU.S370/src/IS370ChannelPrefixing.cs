//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Implemented by channels (the object set as <see cref="S370Cpu.Channels"/>) that apply
    /// the CPU's prefix to their own references to the assigned storage locations.
    /// </summary>
    /// <remarks>
    /// GA22-7000-4 page 96: prefixing applies to all references to main storage "except for
    /// ... references by a channel to extended-logout locations, to I/O data, to
    /// indirect-data-address words, and to CCWs". So a channel's reads of the CAW at 72 and its
    /// stores of the CSW at 64 and the channel ID at 168 are real addresses of the CPU the
    /// channel is configured to, and go through the same exchange of real block 0 with the
    /// prefix block (<see cref="S370Cpu.RealToAbsolute"/>); I/O data, CCWs and IDAWs stay
    /// absolute. The CPU calls <see cref="PrefixChanged"/> whenever its prefix register is
    /// loaded (SET PREFIX, initial CPU reset). Channels that do not implement this interface
    /// cannot follow a nonzero prefix, so SET PREFIX to a nonzero value stops the CPU with
    /// "not modeled yet" while they are attached.
    /// </remarks>
    public interface IS370ChannelPrefixing
    {
        /// <summary>
        /// The CPU's prefix register has been loaded.
        /// </summary>
        /// <param name="prefix">The prefix, bits 8-19 of an address (a multiple of 4,096); 0 means none.</param>
        void PrefixChanged(uint prefix);
    }
}
