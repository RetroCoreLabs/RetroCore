//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Says that a device answers at other addresses than before.
    /// </summary>
    public delegate void AddressesChangedHandler();

    /// <summary>
    /// A memory device whose addresses can change while it is on a bus.
    /// </summary>
    /// <remarks>
    /// The bus asks <see cref="IMemoryDevice.IsMappedAddress"/> once for each address and remembers the answer. A
    /// device whose answer can change afterwards must raise <see cref="AddressesChanged"/> after each change, or the
    /// bus goes on using the old one. <see cref="IChip.IsEnabled"/> needs no event: the bus asks it at every access.
    /// </remarks>
    public interface IMovableDevice
    {
        /// <summary>
        /// Raised after the answer of <see cref="IMemoryDevice.IsMappedAddress"/> has changed for some address.
        /// </summary>
        event AddressesChangedHandler? AddressesChanged;
    }
}
