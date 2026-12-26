//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Lightweight runtime descriptor returned by chip implementations to
    /// describe themselves to the UI and debugger — name, type, mapped
    /// address range, nominal frequency, and an optional property bag for
    /// chip-specific attributes.
    /// </summary>
    public class ChipConfiguration
    {
        /// <summary>Instance name (e.g., "VIC-II#1").</summary>
        public string Name { get; set; } = "";

        /// <summary>Short description / class name.</summary>
        public string Description { get; set; } = "";

        /// <summary>Base physical address the chip is mapped at.</summary>
        public uint BaseAddress { get; set; }

        /// <summary>Size in bytes of the mapped region.</summary>
        public uint Size { get; set; }

        /// <summary>Nominal clock frequency in Hz — 0 for memory chips.</summary>
        public double Frequency { get; set; }

        /// <summary>Optional property bag for chip-specific metadata (palette, waveform, etc.).</summary>
        public Dictionary<string, object>? Properties { get; set; } = null;
    }
}
