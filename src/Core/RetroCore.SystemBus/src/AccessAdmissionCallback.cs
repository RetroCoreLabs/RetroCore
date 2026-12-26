//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Callback a <see cref="MemorySpace"/> asks before an access reaches a device or the
    /// unmapped policy: a chip that decodes addresses in front of its devices, and refuses an
    /// access for its address and width before any device sees it.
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
    /// <returns>
    /// True to let the access go on; false to refuse it.
    /// </returns>
    /// <remarks>
    /// It is asked only on the slow path: an access a fast memory range answers never reaches
    /// it. A 32-bit access is asked once, as one access of 4 bytes, before it is split. A refused
    /// access moves no byte and goes to <see cref="MemorySpace.WrongWidthHandler"/>, as an
    /// access a device's own width rule refuses does; a space with no handler throws.
    /// </remarks>
    public delegate bool AccessAdmissionCallback(uint physicalAddress, int space, int widthBytes, bool isRead);
}
