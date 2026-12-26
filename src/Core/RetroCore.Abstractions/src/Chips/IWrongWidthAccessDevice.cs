//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// A memory device that reacts when the bus refuses a CPU access to it for its width.
    /// </summary>
    /// <remarks>
    /// The widths come from <see cref="ChipRegisterAccessWidthAttribute"/> on the chip's
    /// register enum. The bus calls <see cref="OnWrongWidthAccess"/> instead of reading or
    /// writing any byte, then tells the machine. A chip that declares widths but has nothing
    /// of its own to do on a refusal does not need this interface.
    /// </remarks>
    public interface IWrongWidthAccessDevice
    {
        /// <summary>
        /// The bus refused an access to this device for its width; no byte was read or written.
        /// </summary>
        /// <param name="address">
        /// The bus address of the access (its first byte).
        /// </param>
        /// <param name="widthBytes">
        /// The width of the access: 1, 2 or 4.
        /// </param>
        /// <param name="isWrite">
        /// True for a write, false for a read.
        /// </param>
        void OnWrongWidthAccess(uint address, int widthBytes, bool isWrite);
    }
}
