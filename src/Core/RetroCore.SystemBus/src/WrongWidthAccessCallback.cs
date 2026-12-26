//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Callback invoked by a <see cref="MemorySpace"/> when it refuses an access for its width:
    /// the device that claims the address declares, with
    /// <see cref="RetroCore.Abstractions.Chips.ChipRegisterAccessWidthAttribute"/>,
    /// that its register there does not take that width.
    /// </summary>
    /// <param name="physicalAddress">
    /// Physical address (post-MMU) of the first byte of the access.
    /// </param>
    /// <param name="space">
    /// Memory-space index the access targeted.
    /// </param>
    /// <param name="widthBytes">
    /// The width of the access: 1, 2 or 4.
    /// </param>
    /// <param name="isRead">
    /// True for a read, false for a write.
    /// </param>
    /// <remarks>
    /// The device has already been told (<see cref="RetroCore.Abstractions.Chips.IWrongWidthAccessDevice"/>)
    /// and no byte of the access reached it. The machine decides what the CPU sees, in the same way
    /// as for <see cref="UnmappedAccessCallback"/>: it may throw or raise a trap; when it returns
    /// normally, a read returns the space's unmapped default byte in every lane and a write is
    /// dropped. A space with no handler throws on a refused access, so a declared width rule
    /// can never be ignored without anyone noticing.
    /// </remarks>
    public delegate void WrongWidthAccessCallback(uint physicalAddress, int space, int widthBytes, bool isRead);
}
