//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// What a real keyboard looks like apart from its keys: the case around them, how the key caps are
    /// moulded and the lettering on them.
    /// </summary>
    /// <remarks>
    /// Colours are the hardware's own, written as #RRGGBB.
    /// </remarks>
    public sealed class KeyboardLook
    {
        /// <summary>
        /// Describes a keyboard's look.
        /// </summary>
        /// <param name="caseColor">
        /// The colour of the case around the keys.
        /// </param>
        /// <param name="lettering">
        /// The lettering on the keys.
        /// </param>
        public KeyboardLook(string caseColor, KeyLettering lettering)
        {
            ArgumentNullException.ThrowIfNull(caseColor);
            CaseColor = caseColor;
            Lettering = lettering;
        }

        /// <summary>
        /// The colour of the case around the keys.
        /// </summary>
        public string CaseColor { get; }

        /// <summary>
        /// The lettering on the keys.
        /// </summary>
        public KeyLettering Lettering { get; }

        /// <summary>
        /// The colour of a panel in the case that the keys stand in, or null when they stand in the case itself.
        /// </summary>
        public string? PanelColor { get; init; }

        /// <summary>
        /// The colour of a strip in the case with the lamps on it, or null for none.
        /// </summary>
        public string? LampStripColor { get; init; }

        /// <summary>
        /// How the key caps are moulded.
        /// </summary>
        public KeyCapStyle CapStyle { get; init; } = KeyCapStyle.Sculpted;

        /// <summary>
        /// True when the main print stands at the top left of the key instead of in the middle.
        /// </summary>
        public bool PrintAtTopLeft { get; init; }

        /// <summary>
        /// True when the digit zero is printed with a stroke through it.
        /// </summary>
        public bool ZeroWithStroke { get; init; }

        /// <summary>
        /// The colours of the slanted stripes in the lower right corner of the case, from left to right.
        /// </summary>
        public IReadOnlyList<string> Stripes { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// How key caps are moulded.
    /// </summary>
    public enum KeyCapStyle
    {
        /// <summary>
        /// A high cap with sloping sides, and a top smaller than its foot.
        /// </summary>
        Sculpted = 0,

        /// <summary>
        /// A low, flat key.
        /// </summary>
        Flat = 1,
    }

    /// <summary>
    /// The kinds of lettering found on keys.
    /// </summary>
    public enum KeyLettering
    {
        /// <summary>
        /// Plain sans serif letters.
        /// </summary>
        Plain = 0,

        /// <summary>
        /// Plain sans serif letters in bold.
        /// </summary>
        PlainBold = 1,

        /// <summary>
        /// Engraved letters with lines of one width and round ends.
        /// </summary>
        Engraved = 2,

        /// <summary>
        /// Wide engraved letters.
        /// </summary>
        EngravedWide = 3,

        /// <summary>
        /// Letters built from circles and straight lines.
        /// </summary>
        Geometric = 4,

        /// <summary>
        /// The lettering of the Commodore 64.
        /// </summary>
        Commodore64 = 5,
    }
}
