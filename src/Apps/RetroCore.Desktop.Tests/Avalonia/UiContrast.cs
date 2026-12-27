//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Avalonia.Media;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>The contrast of two colours as WCAG 2.1 defines it. Text needs 4.5 to 1.</summary>
    internal static class UiContrast
    {
        /// <summary>Works out the contrast of two colours.</summary>
        /// <param name="a">One colour.</param>
        /// <param name="b">The other.</param>
        /// <returns>1 (the same) to 21 (black on white).</returns>
        public static double Of(Color a, Color b)
        {
            double first = Luminance(a);
            double second = Luminance(b);
            return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        }

        private static double Luminance(Color colour)
        {
            return 0.2126 * Linear(colour.R) + 0.7152 * Linear(colour.G) + 0.0722 * Linear(colour.B);
        }

        private static double Linear(byte part)
        {
            double value = part / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }
}
