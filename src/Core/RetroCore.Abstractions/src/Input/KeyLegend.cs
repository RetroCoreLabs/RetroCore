//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// One printed legend on a keycap, at a specific position.
    /// </summary>
    /// <remarks>
    /// A key may carry several legends so a single keycap can show its unshifted character, its
    /// shifted symbol, a Symbol-Shift token, and a graphic — each at its own
    /// <see cref="LegendPosition"/>. The <see cref="Modifier"/> says which modifier surfaces this
    /// legend, so the renderer can highlight the active one when a modifier is latched.
    /// </remarks>
    public sealed class KeyLegend
    {
        /// <summary>
        /// Initializes a new <see cref="KeyLegend"/>.
        /// </summary>
        /// <param name="text">
        /// The legend text or glyph.
        /// </param>
        /// <param name="position">
        /// Where the legend sits on the keycap.
        /// </param>
        /// <param name="modifier">
        /// The modifier that surfaces this legend.
        /// </param>
        /// <param name="style">
        /// The legend's visual style.
        /// </param>
        /// <param name="glyph">
        /// Optional 8x8 1-bit-per-pixel bitmap (8 rows, MSB = leftmost pixel) to draw
        /// instead of <paramref name="text"/> — used for machine-specific glyphs such
        /// as the C64 PETSCII graphics taken from the character ROM.
        /// </param>
        /// <param name="colorArgb">
        /// Optional explicit legend colour, packed 0xAARRGGBB. 0 (the default) means
        /// "unspecified" — the renderer picks a colour from <paramref name="modifier"/>
        /// (e.g. ZX Symbol-Shift = red, Extended = green, none = white). Set this when
        /// the legend has a colour of its own, such as the ZX number-row colour names
        /// (BLUE drawn in blue, RED in red, …).
        /// </param>
        public KeyLegend(string text, LegendPosition position = LegendPosition.Center, KeyModifier modifier = KeyModifier.None, LegendStyle style = LegendStyle.Normal, byte[]? glyph = null, uint colorArgb = 0)
        {
            Text = text;
            Position = position;
            Modifier = modifier;
            Style = style;
            Glyph = glyph;
            ColorArgb = colorArgb;
        }

        /// <summary>
        /// Gets the legend text or glyph.
        /// </summary>
        /// <value>
        /// The text shown for this legend.
        /// </value>
        public string Text { get; }

        /// <summary>
        /// Gets where the legend sits on the keycap.
        /// </summary>
        /// <value>
        /// The legend position.
        /// </value>
        public LegendPosition Position { get; }

        /// <summary>
        /// Gets the modifier that surfaces this legend.
        /// </summary>
        /// <value>
        /// The associated modifier, or <see cref="KeyModifier.None"/> for the primary legend.
        /// </value>
        public KeyModifier Modifier { get; }

        /// <summary>
        /// Gets the legend's visual style.
        /// </summary>
        /// <value>
        /// The legend style.
        /// </value>
        public LegendStyle Style { get; }

        /// <summary>
        /// Gets the optional 8x8 1bpp glyph bitmap drawn in place of <see cref="Text"/>.
        /// </summary>
        /// <value>
        /// Eight bytes (one per row, MSB = leftmost pixel), or <see langword="null"/>
        /// when the legend renders as text.
        /// </value>
        public byte[]? Glyph { get; }

        /// <summary>
        /// Gets the explicit legend colour packed as 0xAARRGGBB, or 0 when unspecified.
        /// </summary>
        /// <value>
        /// A packed ARGB colour, or 0 to let the renderer choose from <see cref="Modifier"/>.
        /// </value>
        public uint ColorArgb { get; }
    }
}
