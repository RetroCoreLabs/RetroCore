//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// How the page draws the keys of an on-screen keyboard: the style texts for a key's place, colour
    /// and outline, and for the print on it.
    /// </summary>
    internal static class KeyboardFace
    {
        /// <summary>
        /// The height of one key unit, in pixels.
        /// </summary>
        public const double RowHeight = 36;

        // The gap between two keys, in pixels.
        private const double Gap = 3;

        // The colours of the layout's two colour words, as the desktop program has them.
        private const string FunctionColour = "#C2332B";
        private const string BreakColour = "#141414";

        /// <summary>
        /// Makes the style text for a key's place, outline and colour.
        /// </summary>
        /// <param name="section">
        /// The group the key is in.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="columns">
        /// The width of the whole keyboard in key units.
        /// </param>
        /// <returns>
        /// The style text.
        /// </returns>
        public static string KeyStyle(KeyboardSection section, KeyDefinition key, double columns)
        {
            StringBuilder style = new StringBuilder();
            style.Append("left:").Append(Percent(section.OriginColumn + key.Column, columns));
            // The gap is taken from the width, so a neighbour never touches.
            style.Append(";width:calc(").Append(Percent(key.Width, columns)).Append(" - 3px)");
            style.Append(";top:").Append(Pixels((section.OriginRow + key.Row) * RowHeight));
            style.Append(";height:").Append(Pixels((key.Height * RowHeight) - Gap)).Append(';');
            string? colour = ColourOf(key.ColorKey);
            if (colour != null) style.Append("background:").Append(colour).Append(";color:").Append(PrintColour(key.Shape?.TopColor ?? colour)).Append(';');
            if (key.Shape != null && key.Shape.CutWidth > 0) style.Append(Outline(key));
            return style.ToString();
        }

        /// <summary>
        /// Makes the style text for the round top of a key.
        /// </summary>
        /// <param name="shape">
        /// The key's shape, with a colour for the top.
        /// </param>
        /// <returns>
        /// The style text.
        /// </returns>
        public static string TopStyle(KeyShape shape) =>
            "background:" + shape.TopColor + ";border-color:" + (shape.TopEdgeColor ?? "transparent");

        /// <summary>
        /// Finds the style class that puts a print in its place on the key.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="legend">
        /// The print.
        /// </param>
        /// <returns>
        /// The class names.
        /// </returns>
        public static string PrintClass(KeyDefinition key, KeyLegend legend)
        {
            string place = legend.Position switch
            {
                LegendPosition.TopLeft => "tl",
                LegendPosition.TopRight => "tr",
                LegendPosition.BottomLeft => "bl",
                LegendPosition.BottomRight => "br",
                LegendPosition.Top => "t",
                LegendPosition.Bottom or LegendPosition.Front => "b",
                LegendPosition.AboveKey => "above",
                LegendPosition.BelowKey => "below",
                _ => "c",
            };
            bool small = legend.Position != LegendPosition.Center || legend.Style != LegendStyle.Normal;
            int longest = LongestLine(legend.Text, out int lines);
            string size = small ? " small" : lines > 3 ? " tiny" : longest > 5 * key.Width ? " tiny" : longest > 2 || lines > 1 ? " word" : string.Empty;
            return "rc-vk-print " + place + size;
        }

        /// <summary>
        /// Makes the style text for a print that has a colour of its own, or is one of several above or
        /// below a key.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="index">
        /// The number of the print on the key.
        /// </param>
        /// <returns>
        /// The style text, empty when the key's own colour is used.
        /// </returns>
        public static string PrintStyle(KeyDefinition key, int index)
        {
            KeyLegend legend = key.Legends[index];
            StringBuilder style = new StringBuilder();
            string? colour = legend.ColorArgb != 0 ? "#" + (legend.ColorArgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) : legend.Modifier switch
            {
                // As the desktop program: the Spectrum's Symbol Shift, extended mode and graphics.
                KeyModifier.SymbolShift => "#E05050",
                KeyModifier.Extended => "#5BC85B",
                KeyModifier.Graph => "#50C0C0",
                _ => null,
            };
            if (colour != null) style.Append("color:").Append(colour).Append(';');
            if (legend.Position == LegendPosition.Center && key.Shape != null && key.Shape.CutWidth > 0)
            {
                // In the part of an L-shaped key that has the full height, clear of the missing corner.
                bool cutLeft = key.Shape.CutCorner == KeyCorner.TopLeft || key.Shape.CutCorner == KeyCorner.BottomLeft;
                double middle = (key.Width + (cutLeft ? key.Shape.CutWidth : -key.Shape.CutWidth)) / 2;
                style.Append("left:").Append(Percent(middle, key.Width)).Append(';');
            }
            if (legend.Position == LegendPosition.AboveKey || legend.Position == LegendPosition.BelowKey)
            {
                // The first lies nearest the key, each further one a line away.
                int line = 0;
                for (int i = 0; i < index; i++) if (key.Legends[i].Position == legend.Position) line++;
                style.Append(legend.Position == LegendPosition.AboveKey ? "bottom:calc(100% + " : "top:calc(100% + ").Append(Pixels(line * 9)).Append(");");
            }
            return style.ToString();
        }

        /// <summary>
        /// Makes the outline of a character graphic, one square for each pixel, for a picture of 8 by 8.
        /// </summary>
        /// <param name="glyph">
        /// The 8 rows, the leftmost pixel in the highest bit.
        /// </param>
        /// <returns>
        /// The path text of an SVG picture.
        /// </returns>
        public static string GlyphPath(byte[] glyph)
        {
            StringBuilder path = new StringBuilder();
            for (int row = 0; row < 8 && row < glyph.Length; row++)
            {
                for (int column = 0; column < 8; column++)
                {
                    if ((glyph[row] & (0x80 >> column)) != 0) path.Append('M').Append(column).Append(' ').Append(row).Append("h1v1h-1z");
                }
            }
            return path.ToString();
        }

        /// <summary>
        /// Makes the style text for a lamp's place and colour.
        /// </summary>
        /// <param name="lamp">
        /// The lamp.
        /// </param>
        /// <param name="on">
        /// True when it is lit.
        /// </param>
        /// <param name="columns">
        /// The width of the whole keyboard in key units; not used for a lamp in a key.
        /// </param>
        /// <returns>
        /// The style text.
        /// </returns>
        public static string LampStyle(KeyboardIndicator lamp, bool on, double columns)
        {
            uint colour = on ? lamp.OnColorArgb : lamp.OffColorArgb;
            string light = "background:#" + (colour & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) + ";";
            if (lamp.Placement == IndicatorPlacement.Standalone)
            {
                return light + "left:" + Percent(lamp.Column, columns) + ";top:" + Pixels(lamp.Row * RowHeight);
            }
            return double.IsNaN(lamp.OnKeyX) ? light + "right:4px;top:4px" : light + "left:calc(" + Percent(lamp.OnKeyX, 1) + " - 3px);top:calc(" + Percent(lamp.OnKeyY, 1) + " - 3px)";
        }

        /// <summary>
        /// Measures a keyboard in key units.
        /// </summary>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
        /// <param name="columns">
        /// The width.
        /// </param>
        /// <param name="rows">
        /// The height.
        /// </param>
        public static void Measure(KeyboardLayout layout, out double columns, out double rows)
        {
            columns = 1;
            rows = 1;
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                for (int k = 0; k < section.Keys.Count; k++)
                {
                    KeyDefinition key = section.Keys[k];
                    columns = Math.Max(columns, section.OriginColumn + key.Column + key.Width);
                    // Print below a key needs a third of a row more.
                    double below = 0;
                    for (int i = 0; i < key.Legends.Count; i++) if (key.Legends[i].Position == LegendPosition.BelowKey) below = 0.35;
                    rows = Math.Max(rows, section.OriginRow + key.Row + key.Height + below);
                }
            }
            for (int i = 0; i < layout.Indicators.Count; i++)
            {
                if (layout.Indicators[i].Placement == IndicatorPlacement.Standalone) rows = Math.Max(rows, layout.Indicators[i].Row + 0.6);
            }
        }

        private static string? ColourOf(string? colourKey) => colourKey switch
        {
            null => null,
            "function" => FunctionColour,
            "break" => BreakColour,
            _ => colourKey.StartsWith('#') ? colourKey : null,
        };

        // Dark print on a light key, light print on a dark one (WCAG 2 relative luminance).
        private static string PrintColour(string key)
        {
            const double Middle = 0.18;
            if (key.Length != 7 || !int.TryParse(key.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return "#E6E8EC";
            double light = (0.2126 * Linear(rgb >> 16)) + (0.7152 * Linear((rgb >> 8) & 0xFF)) + (0.0722 * Linear(rgb & 0xFF));
            return light > Middle ? "#202020" : "#E6E8EC";
        }

        private static double Linear(int part)
        {
            double value = part / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        // An L: the outline goes round the corner that is missing.
        private static string Outline(KeyDefinition key)
        {
            KeyShape shape = key.Shape!;
            string x = Percent(shape.CutWidth, key.Width);
            string y = Percent(shape.CutHeight, key.Height);
            string right = "calc(100% - " + x + ")";
            string low = "calc(100% - " + y + ")";
            string points = shape.CutCorner switch
            {
                KeyCorner.TopLeft => x + " 0,100% 0,100% 100%,0 100%,0 " + y + "," + x + " " + y,
                KeyCorner.TopRight => "0 0," + right + " 0," + right + " " + y + ",100% " + y + ",100% 100%,0 100%",
                KeyCorner.BottomRight => "0 0,100% 0,100% " + low + "," + right + " " + low + "," + right + " 100%,0 100%",
                _ => "0 0,100% 0,100% 100%," + x + " 100%," + x + " " + low + ",0 " + low,
            };
            return "clip-path:polygon(" + points + ");";
        }

        private static int LongestLine(string text, out int lines)
        {
            lines = 1;
            int longest = 0;
            int length = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    lines++;
                    length = 0;
                    continue;
                }
                longest = Math.Max(longest, ++length);
            }
            return longest;
        }

        private static string Percent(double part, double whole) => (part / whole * 100).ToString("0.###", CultureInfo.InvariantCulture) + "%";

        private static string Pixels(double value) => value.ToString("0.#", CultureInfo.InvariantCulture) + "px";
    }
}
