//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND100.OldFramework.Chips
{
    /// <summary>
    /// Defines compile-time configuration and metadata for any emulated chip.
    /// This attribute should be applied to all CPU, GPU, sound, and peripheral
    /// emulation classes to provide consistent identification and documentation.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class ChipConfigAttribute : Attribute
    {
        /// <summary>
        /// Nominal clock frequency of the chip in Hertz.
        /// </summary>
        public long Frequency { get; set; }

        /// <summary>
        /// Human-readable description of the chip or device.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Manufacturer or vendor name (e.g., MOS Technology, Zilog, General Instrument).
        /// </summary>
        public string Manufacturer { get; set; } = string.Empty;

        /// <summary>
        /// Manufacturer part number or internal designation (e.g., 6581, AY-3-8912).
        /// </summary>
        public string PartNumber { get; set; } = string.Empty;

        /// <summary>
        /// Common name or short identifier of the chip (e.g., "MOS6581 SID", "AY-3-8912").
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Year of initial release or public introduction.
        /// </summary>
        public int Year { get; set; } = 1970;

        // --- Optional sound-specific extensions ---

        /// <summary>
        /// Number of sound channels (for sound chips; 0 for non-audio devices).
        /// </summary>
        public int Channels { get; set; }

        /// <summary>
        /// Indicates whether the device has a programmable noise generator.
        /// </summary>
        public bool HasNoiseGenerator { get; set; }

        /// <summary>
        /// Indicates whether the device includes an envelope or volume envelope generator.
        /// </summary>
        public bool HasEnvelopeGenerator { get; set; }

        /// <summary>
        /// Creates a new chip configuration attribute.
        /// </summary>
        /// <param name="frequency">Nominal operating frequency in Hertz.</param>
        public ChipConfigAttribute(long frequency = 0)
        {
            Frequency = frequency;
        }
    }

}
