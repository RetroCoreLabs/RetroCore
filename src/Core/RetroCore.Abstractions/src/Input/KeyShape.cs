//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// The shape of a key that is not a plain rectangle in one colour: a corner taken out of it, as on
    /// an L-shaped Return key, or a round top in its own colour.
    /// </summary>
    /// <remarks>
    /// Colours are the hardware's own, written as #RRGGBB. The colour of the key around the top is
    /// <see cref="KeyDefinition.ColorKey"/>.
    /// </remarks>
    public sealed class KeyShape
    {
        /// <summary>
        /// Describes a key's shape.
        /// </summary>
        /// <param name="cutCorner">
        /// The corner that is taken out.
        /// </param>
        /// <param name="cutWidth">
        /// How much is taken out from left to right, in key units; 0 for a rectangular key.
        /// </param>
        /// <param name="cutHeight">
        /// How much is taken out from top to bottom, in key units; 0 for a rectangular key.
        /// </param>
        /// <param name="topColor">
        /// The colour of the round top as #RRGGBB, or null for a flat key.
        /// </param>
        /// <param name="topEdgeColor">
        /// The colour of the line around the round top as #RRGGBB, or null for no line.
        /// </param>
        public KeyShape(KeyCorner cutCorner = KeyCorner.TopLeft, double cutWidth = 0, double cutHeight = 0, string? topColor = null, string? topEdgeColor = null)
        {
            CutCorner = cutCorner;
            CutWidth = cutWidth;
            CutHeight = cutHeight;
            TopColor = topColor;
            TopEdgeColor = topEdgeColor;
        }

        /// <summary>
        /// The corner that is taken out.
        /// </summary>
        public KeyCorner CutCorner { get; }

        /// <summary>
        /// How much is taken out from left to right, in key units; 0 for a rectangular key.
        /// </summary>
        public double CutWidth { get; }

        /// <summary>
        /// How much is taken out from top to bottom, in key units; 0 for a rectangular key.
        /// </summary>
        public double CutHeight { get; }

        /// <summary>
        /// The colour of the round top as #RRGGBB, or null for a flat key.
        /// </summary>
        public string? TopColor { get; }

        /// <summary>
        /// The colour of the line around the round top as #RRGGBB, or null for no line.
        /// </summary>
        public string? TopEdgeColor { get; }
    }

    /// <summary>
    /// A corner of a key.
    /// </summary>
    public enum KeyCorner
    {
        /// <summary>
        /// Top left.
        /// </summary>
        TopLeft = 0,

        /// <summary>
        /// Top right.
        /// </summary>
        TopRight = 1,

        /// <summary>
        /// Bottom left.
        /// </summary>
        BottomLeft = 2,

        /// <summary>
        /// Bottom right.
        /// </summary>
        BottomRight = 3,
    }
}
