//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// A memory-mapped device on a 16-bit data bus that must see a word access as one access.
    /// </summary>
    /// <remarks>
    /// Without this the flat system bus splits a word into two byte accesses. That is wrong for a
    /// chip whose registers are 16 bits wide: it would act twice, each time on half a value. A
    /// device that has this interface gets <see cref="IMemoryDevice.Read16"/> and
    /// <see cref="IMemoryDevice.Write16"/> for each aligned word, and the byte methods only for a
    /// real byte access. A long is two words, unless <see cref="TakesLongs"/> says otherwise.
    /// </remarks>
    public interface IWordBusDevice : IMemoryDevice
    {
        /// <summary>
        /// True for a device on a 32-bit data bus: a long at a multiple of four is one access,
        /// <see cref="IMemoryDevice.Read32"/> or <see cref="IMemoryDevice.Write32"/>. The answer never changes.
        /// </summary>
        bool TakesLongs => false;
    }
}
