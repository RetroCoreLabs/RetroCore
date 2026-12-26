//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Bus
{
    /// <summary>
    /// Cartridge type enumeration
    /// </summary>
    public enum CartridgeType
    {
        /// <summary>Plain ROM cartridge — no bank switching, no RAM.</summary>
        ROM,
        /// <summary>ROM cartridge that also exposes RAM (battery-backed save RAM, etc.).</summary>
        ROMWithRAM,
        /// <summary>Large ROM cartridge with bank switching beyond the native address space.</summary>
        MegaROM,
        /// <summary>Custom cartridge hardware — the cartridge intercepts writes and implements its own logic.</summary>
        Custom
    }
}
