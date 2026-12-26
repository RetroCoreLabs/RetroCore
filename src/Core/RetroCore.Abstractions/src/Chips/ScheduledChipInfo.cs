//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Information about a chip registered for frequency-based scheduling
    /// </summary>
    public struct ScheduledChipInfo
    {
        /// <summary>The chip participating in scheduled updates.</summary>
        public IChip Chip;

        /// <summary>Nominal frequency at which the scheduler should tick the chip.</summary>
        public double Frequency;

        /// <summary>Friendly name recorded with the registration (used by diagnostics/UI).</summary>
        public string Name;

        /// <summary>True when the frequency was chosen explicitly by the machine builder rather than inherited from the chip's <see cref="ChipAttribute"/>.</summary>
        public bool FrequencyExplicitlySet;
    }
}
