//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions.Bus
{
    /// <summary>Cartridge contract for runtime insertion / removal on a host bus.</summary>
    /// <remarks>Covers both simple fixed-ROM cartridges and complex bank-switching cartridges that snoop CPU writes to mode-select registers.</remarks>
    public interface ICartridge
    {
        /// <summary>Human-readable cartridge name.</summary>
        string Name { get; }

        /// <summary>Cartridge kind (ROM, ROMWithRAM, MegaROM, Custom).</summary>
        CartridgeType Type { get; }

        /// <summary>Returns the memory devices exposed by the cartridge (ROM banks, save RAM, etc.).</summary>
        /// <returns>Array of memory devices to install on the bus. Empty when the cartridge has no memory-mapped surface.</returns>
        IMemoryDevice[] GetMemoryDevices();

        /// <summary>Returns the I/O devices exposed by the cartridge, if any.</summary>
        /// <returns>Array of I/O devices to attach to the bus. Empty when the cartridge has no I/O surface.</returns>
        IIODevice[] GetIODevices();

        // For complex cartridges with banking

        /// <summary>Notifies the cartridge of a CPU write it has claimed via <see cref="HandlesWrite"/>.</summary>
        /// <param name="address">Bus address of the write.</param>
        /// <param name="value">Byte value the CPU is writing.</param>
        void OnMemoryWrite(uint address, byte value);

        /// <summary>Indicates whether the cartridge intercepts writes at <paramref name="address"/> (e.g. a bank-switch register).</summary>
        /// <param name="address">Bus address being written.</param>
        /// <returns><see langword="true"/> when the cartridge wants <see cref="OnMemoryWrite"/> for this address; otherwise <see langword="false"/>.</returns>
        bool HandlesWrite(uint address);
    }
}
