//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Base interface for all hardware chips
    /// </summary>
    public interface IChip
    {
        /// <summary>Human-readable identifier of the chip instance (e.g., "VICII#1").</summary>
        string Name { get; }

        /// <summary>Chip class/family identifier (e.g., "VICII", "SID", "MOS6526 CIA").</summary>
        string ChipType { get; }

        /// <summary>Whether the chip is currently participating in the emulation.</summary>
        bool IsEnabled { get; set; }

        /// <summary>Power-on or hardware-reset the chip to its initial state.</summary>
        void Reset();

        /// <summary>Resolve the <see cref="ChipAttribute"/> attached to the concrete chip class (part number, manufacturer, year, nominal frequency, audio channels, etc.), or null when the chip doesn't declare one.</summary>
        ChipAttribute? GetChipMetadata()
        {
            return (ChipAttribute?)System.Attribute.GetCustomAttribute(GetType(), typeof(ChipAttribute));
        }
    }
}
