//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Media;
using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The fonts for the lettering on keys. They are inside the program; their licences are beside them
    /// in Assets/Fonts.
    /// </summary>
    internal static class KeyLetteringFonts
    {
        private const string Folder = "avares://RetroCore/Assets/Fonts#";

        // Commodore's key lettering, with the graphic signs on the front of the keys.
        private static readonly Typeface s_commodore = new Typeface(new FontFamily(Folder + "C64 Keyboard"));
        private static readonly Typeface s_engraved = new Typeface(new FontFamily(Folder + "Routed Gothic"));
        private static readonly Typeface s_engravedWide = new Typeface(new FontFamily(Folder + "Routed Gothic Wide"));
        private static readonly Typeface s_geometric = new Typeface(new FontFamily(Folder + "Jost"));

        /// <summary>
        /// Finds the font for one print on a key.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="legend">
        /// The print.
        /// </param>
        /// <param name="plain">
        /// The font of the window, used for plain letters.
        /// </param>
        /// <returns>
        /// The font.
        /// </returns>
        public static Typeface For(KeyboardLook? look, KeyLegend legend, FontFamily plain)
        {
            if (IsCommodoreGraphic(legend.Text)) return s_commodore;
            KeyLettering lettering = look?.Lettering ?? KeyLettering.Plain;
            // The Commodore 128 has geometric letters on top of its keys and bold plain ones on the front.
            if (lettering == KeyLettering.Geometric && legend.Position == LegendPosition.Front) lettering = KeyLettering.PlainBold;
            return lettering switch
            {
                KeyLettering.PlainBold => new Typeface(plain, FontStyle.Normal, FontWeight.Bold),
                KeyLettering.Engraved => s_engraved,
                KeyLettering.EngravedWide => s_engravedWide,
                KeyLettering.Geometric => s_geometric,
                KeyLettering.Commodore64 => s_commodore,
                _ => new Typeface(plain),
            };
        }

        /// <summary>
        /// Says whether a print is one of the graphic signs on the front of Commodore keys.
        /// </summary>
        /// <param name="text">
        /// The print.
        /// </param>
        /// <returns>
        /// True for the character codes E140 to E17F, hexadecimal, that the key font has these signs at, and
        /// for the pi on the key with the arrow up.
        /// </returns>
        public static bool IsCommodoreGraphic(string text) => text.Length > 0 && ((text[0] >= '\uE140' && text[0] <= '\uE17F') || text[0] == '\u03C0');
    }
}
