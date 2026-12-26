//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Called once for an access that nothing in the memory space answers, with the width of the
    /// whole access.
    /// </summary>
    /// <remarks>
    /// The byte-wide <see cref="UnmappedAccessCallback"/> is called once per byte, because a 16- or
    /// 32-bit access that misses the fast ranges is split into bytes. A machine whose bus records
    /// the size of a failed access (the microSPARC AFSR SIZE field, for one) needs one report per
    /// access instead, and sets <see cref="MemorySpace.UnmappedSizedHandler"/>.
    /// </remarks>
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
    public delegate void UnmappedSizedAccessCallback(uint physicalAddress, int space, int widthBytes, bool isRead);
}
