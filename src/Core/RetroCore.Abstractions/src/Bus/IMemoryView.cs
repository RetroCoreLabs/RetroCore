//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions.Bus
{
    /// <summary>Switchable view over a single address range with one or more registered memory configurations.</summary>
    /// <remarks>
    /// Used for machines that map different memory devices into the same address window depending on a mode bit
    /// (e.g. C64 <c>$A000-$BFFF</c> swapping between BASIC ROM, RAM, and cartridge ROM under the LORAM/HIRAM
    /// CPU-port bits). A view holds one <see cref="IMemoryDevice"/> per configuration index; calling
    /// <see cref="SelectConfiguration"/> rerouters every read/write in the range to the new device.
    /// </remarks>
    public interface IMemoryView
    {
        /// <summary>Human-readable name of this memory view (e.g., "C64 $A000-$BFFF").</summary>
        string Name { get; }

        /// <summary>First address in the view's range (inclusive).</summary>
        uint StartAddress { get; }

        /// <summary>Last address in the view's range (inclusive).</summary>
        uint EndAddress { get; }

        /// <summary>Index of the currently-selected configuration.</summary>
        int ActiveConfiguration { get; }

        /// <summary>Register a memory device for a given configuration index. Pass null to leave the slot unmapped.</summary>
        void AddConfiguration(int index, IMemoryDevice? device);

        /// <summary>Activate configuration <paramref name="index"/>. Subsequent reads/writes to the view's range route through that configuration's device.</summary>
        void SelectConfiguration(int index);

        /// <summary>The device currently mapped by the active configuration, or null if unmapped.</summary>
        IMemoryDevice? GetActiveDevice();
    }
}
