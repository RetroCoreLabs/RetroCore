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
    /// Static identity metadata for an emulated chip class — name, manufacturer,
    /// part number, year, nominal clock frequency, and sound-specific extensions.
    /// Applied to the chip class itself; read via reflection by <c>ChipBuilder</c>
    /// (for default scheduling frequency) and by host UIs (for chip-browser
    /// tooltips and diagnostics).
    ///
    /// <para>Renamed from the earlier <c>ChipConfigAttribute</c> — the attribute
    /// describes <i>what the chip is</i>, not any runtime configuration, so a
    /// noun-based name matches .NET BCL conventions (<c>[Serializable]</c>,
    /// <c>[Obsolete]</c>, etc.).</para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class ChipAttribute : Attribute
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
        /// <remarks>
        /// Leave it unset for a part with no year to state, such as board logic, a memory window or a keyboard matrix.
        /// The default, 1970, stands for "not stated": see <see cref="YearIsStated"/>.
        /// </remarks>
        public int Year { get; set; } = 1970;

        /// <summary>
        /// True when <see cref="Year"/> was given. A tool shows no year for a part that states none.
        /// </summary>
        public bool YearIsStated
        {
            get { return Year > 1970; }
        }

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

        /// <summary>Construct the attribute with an optional nominal frequency (Hertz).</summary>
        public ChipAttribute(long frequency = 0)
        {
            Frequency = frequency;
        }
    }
}
