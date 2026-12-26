//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Interface for enhanced schedulable devices
    /// </summary>
    public interface IEnhancedSchedulableDevice : IChip
    {
        /// <summary>Advance the device state by one scheduler tick.</summary>
        void Update();

        /// <summary>Operating frequency of the device in Hertz.</summary>
        double Frequency { get; set; }
    }
}
