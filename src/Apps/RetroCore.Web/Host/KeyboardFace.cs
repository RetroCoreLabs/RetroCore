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
        /// The sign on the Commodore key, for an SVG picture of 1 by 1.
        /// </summary>
        public const string CommodoreSign = "M0.56 0.112L0.446 0.0826L0.329 0.086L0.217 0.122L0.12 0.187L0.0443 0.277L-0.00362 0.384L-0.02 0.5L-0.00362 0.616L0.0443 0.723L0.12 0.813L0.217 0.878L0.329 0.914L0.446 0.917L0.56 0.888L0.56 0.665L0.497 0.709L0.423 0.729L0.347 0.724L0.276 0.694L0.22 0.643L0.183 0.575L0.17 0.5L0.183 0.425L0.22 0.357L0.276 0.306L0.347 0.276L0.423 0.271L0.497 0.291L0.56 0.335zM0.61 0.3L1 0.3L0.83 0.475L0.61 0.475zM0.61 0.7L1 0.7L0.83 0.525L0.61 0.525z";

        // The gap between two keys, in pixels.
        private const double Gap = 3;

        // The colours of the layout's two colour words, as the desktop program has them.
        private const string FunctionColour = "#C2332B";
        private const string BreakColour = "#141414";

        /// <summary>
        /// Finds the height of one key unit.
        /// </summary>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
        /// <returns>
        /// The height in pixels. A keyboard whose real look is known has keys as high as they are wide, as
        /// large as the page has room for; the others are lower.
        /// </returns>
        public static double RowHeight(KeyboardLayout layout)
        {
            if (layout.Look == null) return 36;
            const double Room = 1040;
            Measure(layout, out double columns, out _);
            return Math.Round(Math.Clamp(Room / columns, 38, 56));
        }

        /// <summary>
        /// Says whether a key has print on its front side.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <returns>
        /// True when it has.
        /// </returns>
        public static bool HasFrontPrint(KeyboardLook? look, KeyDefinition key)
        {
            if (look == null || look.CapStyle == KeyCapStyle.Flat) return false;
            for (int i = 0; i < key.Legends.Count; i++) if (IsFrontPrint(look, key.Legends[i])) return true;
            return false;
        }

        /// <summary>
        /// Says whether a print stands on the front side of a moulded key.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="legend">
        /// The print.
        /// </param>
        /// <returns>
        /// True for print placed there, and for the character graphics of the Commodore keyboards.
        /// </returns>
        public static bool IsFrontPrint(KeyboardLook? look, KeyLegend legend) =>
            look != null && look.CapStyle == KeyCapStyle.Sculpted && (legend.Position == LegendPosition.Front || IsKeyFontSign(legend.Text));

        /// <summary>
        /// Says whether a print is a character graphic that the Commodore key font has.
        /// </summary>
        /// <param name="text">
        /// The print.
        /// </param>
        /// <returns>
        /// True when the font has it.
        /// </returns>
        public static bool IsKeyFontSign(string text) => text.Length == 1 && ((text[0] >= '\uE140' && text[0] <= '\uE17F') || text[0] == '\u03C0');

        /// <summary>
        /// Finds the style classes of the whole keyboard: its lettering and the shape of its keys.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <returns>
        /// The class names.
        /// </returns>
        public static string LookClass(KeyboardLook? look)
        {
            if (look == null) return string.Empty;
            string lettering = look.Lettering switch
            {
                KeyLettering.PlainBold => "plainbold",
                KeyLettering.Engraved => "engraved",
                KeyLettering.EngravedWide => "engraved wide",
                KeyLettering.Geometric => "geometric",
                KeyLettering.Commodore64 => "commodore",
                _ => "plain",
            };
            return "real " + lettering + (look.CapStyle == KeyCapStyle.Flat ? " flat" : string.Empty) + (look.PrintAtTopLeft ? " topleft" : string.Empty);
        }

        /// <summary>
        /// Makes the style text of the case round the keys.
        /// </summary>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
        /// <returns>
        /// The style text.
        /// </returns>
        public static string CaseStyle(KeyboardLayout layout)
        {
            KeyboardLook? look = layout.Look;
            if (look == null) return string.Empty;
            Measure(layout, out double columns, out _);
            double height = RowHeight(layout);
            // The sizes in the style file go by the size of a key.
            StringBuilder style = new StringBuilder("--key:").Append(Pixels(height)).Append(";max-width:calc(").Append(Pixels(columns * height)).Append(" + 3.2rem);background:");
            if (look.Stripes.Count > 0)
            {
                // Slanted stripes at the lower right.
                const double Width = 13;
                const double End = 105;
                double at = End - (look.Stripes.Count * Width);
                style.Append("linear-gradient(-51deg,transparent ").Append(Pixels(at));
                for (int i = 0; i < look.Stripes.Count; i++)
                {
                    style.Append(',').Append(look.Stripes[look.Stripes.Count - 1 - i]).Append(' ').Append(Pixels(at)).Append(' ').Append(Pixels(at + Width));
                    at += Width;
                }
                style.Append(",transparent ").Append(Pixels(at)).Append("),");
            }
            return style.Append(look.CaseColor).Append(";border-color:").Append(Shaded(look.CaseColor, 0.8)).Append(";color:").Append(PrintColour(look.PanelColor ?? look.CaseColor)).ToString();
        }

        /// <summary>
        /// Makes the style text of the panel round the keys.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <returns>
        /// The style text, empty when there is no panel.
        /// </returns>
        public static string PanelStyle(KeyboardLook? look) => look?.PanelColor == null ? string.Empty : "background:" + look.PanelColor;

        /// <summary>
        /// Makes the style text of the strip behind the lamps.
        /// </summary>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
        /// <returns>
        /// The style text, or null when the keyboard has no such strip.
        /// </returns>
        public static string? LampStripStyle(KeyboardLayout layout)
        {
            if (layout.Look?.LampStripColor == null) return null;
            double first = double.MaxValue;
            double last = double.MinValue;
            for (int i = 0; i < layout.Indicators.Count; i++)
            {
                if (layout.Indicators[i].Placement != IndicatorPlacement.Standalone) continue;
                first = Math.Min(first, layout.Indicators[i].Row);
                last = Math.Max(last, layout.Indicators[i].Row);
            }
            if (last < first) return null;
            double height = RowHeight(layout);
            return "background:" + layout.Look.LampStripColor + ";color:" + PrintColour(layout.Look.LampStripColor) + ";top:" + Pixels((first * height) - 6) + ";height:" + Pixels(((last - first) * height) + 20);
        }

        /// <summary>
        /// Finds what to draw for a print: its own text, or the sign the key font has for it.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="text">
        /// The print.
        /// </param>
        /// <returns>
        /// The text to draw.
        /// </returns>
        public static string TextOf(KeyboardLook? look, string text)
        {
            if (look == null) return text;
            if (look.Lettering == KeyLettering.Commodore64) return text.Replace('f', '\uE001');
            return look.ZeroWithStroke && look.Lettering == KeyLettering.Engraved ? text.Replace('0', '\u00D8') : text;
        }

        /// <summary>
        /// Says whether a print is a zero that gets its stroke drawn over it.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="text">
        /// The print.
        /// </param>
        /// <returns>
        /// True when it does.
        /// </returns>
        public static bool HasStroke(KeyboardLook? look, string text) =>
            look != null && look.ZeroWithStroke && look.Lettering != KeyLettering.Engraved && text == "0";

        /// <summary>
        /// Makes the style text for a key's place, outline and colour.
        /// </summary>
        /// <param name="layout">
        /// The keyboard.
        /// </param>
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
        public static string KeyStyle(KeyboardLayout layout, KeyboardSection section, KeyDefinition key, double columns)
        {
            double height = RowHeight(layout);
            StringBuilder style = new StringBuilder();
            style.Append("left:").Append(Percent(section.OriginColumn + key.Column, columns));
            // The gap is taken from the width, so a neighbour never touches.
            style.Append(";width:calc(").Append(Percent(key.Width, columns)).Append(" - 3px)");
            style.Append(";top:").Append(Pixels((section.OriginRow + key.Row) * height));
            style.Append(";height:").Append(Pixels((key.Height * height) - Gap)).Append(';');
            string? colour = ColourOf(key.ColorKey) ?? (layout.Look != null ? UnknownKeyColour : null);
            // The key itself is its front and sides; its top is drawn on it.
            if (colour != null) style.Append("background:").Append(layout.Look != null ? Sides(colour) : colour).Append(";color:").Append(PrintColour(key.Shape?.TopColor ?? colour)).Append(';');
            if (key.Shape != null && key.Shape.CutWidth > 0) style.Append(Outline(key));
            return style.ToString();
        }

        /// <summary>
        /// Makes the style text for the top of a moulded key.
        /// </summary>
        /// <param name="look">
        /// The keyboard's look.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <returns>
        /// The style text.
        /// </returns>
        public static string CapStyle(KeyboardLook look, KeyDefinition key)
        {
            string colour = ColourOf(key.ColorKey) ?? UnknownKeyColour;
            string style = "background:linear-gradient(rgba(255,255,255,.17),rgba(255,255,255,0) 40%,rgba(0,0,0,0) 80%,rgba(0,0,0,.08))," + colour + ";";
            if (HasFrontPrint(look, key)) style += "--front:calc(var(--key) * 0.27);";
            return key.Shape != null && key.Shape.CutWidth > 0 ? style + CapOutline(key) : style;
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
        /// <param name="look">
        /// The keyboard's look, or null when it is not known.
        /// </param>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="legend">
        /// The print.
        /// </param>
        /// <returns>
        /// The class names.
        /// </returns>
        public static string PrintClass(KeyboardLook? look, KeyDefinition key, KeyLegend legend)
        {
            if (IsFrontPrint(look, legend))
            {
                bool pair = IsKeyFontSign(legend.Text);
                return "rc-vk-print front" + (pair ? " sign" : string.Empty) + (legend.Position == LegendPosition.BottomRight ? " right" : pair && HasRightHalf(key) ? " left" : string.Empty);
            }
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
            // The letter in the corner of a Spectrum key is as large as one in the middle.
            bool small = legend.Style != LegendStyle.Normal
                || (legend.Position != LegendPosition.Center && (legend.Position != LegendPosition.TopLeft || legend.Modifier != KeyModifier.None));
            int longest = LongestLine(legend.Text, out int lines);
            string size = small ? " small" : lines > 3 ? " tiny" : longest > 5 * key.Width ? " tiny" : longest > 2 || lines > 1 ? " word" : string.Empty;
            // As the desktop program: arrows and other signs stand in the middle also where words stand at the left.
            return "rc-vk-print " + place + size + (IsSigns(legend.Text) ? " symbol" : string.Empty);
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
            // Black print beside a key stands in a white field.
            if (legend.ColorArgb == 0xFF000000) style.Append("background:#fff;padding:0 2px;");
            if (legend.Position == LegendPosition.Center && key.Shape != null && key.Shape.CutWidth > 0)
            {
                // In the part of an L-shaped key that has the full height, clear of the missing corner.
                bool cutLeft = key.Shape.CutCorner == KeyCorner.TopLeft || key.Shape.CutCorner == KeyCorner.BottomLeft;
                double middle = (key.Width + (cutLeft ? key.Shape.CutWidth : -key.Shape.CutWidth)) / 2;
                style.Append("--middle:").Append(Percent(middle, key.Width)).Append(";--corner:").Append(Percent(cutLeft ? key.Shape.CutWidth : 0, key.Width)).Append(';');
            }
            if (legend.Position == LegendPosition.AboveKey || legend.Position == LegendPosition.BelowKey)
            {
                // The first lies nearest the key, each further one a line away.
                int line = 0;
                for (int i = 0; i < index; i++) if (key.Legends[i].Position == legend.Position) line++;
                style.Append(legend.Position == LegendPosition.AboveKey ? "bottom:calc(100% + " : "top:calc(100% + ").Append("calc(var(--line, 9px) * ").Append(line).Append(')').Append(");");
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
        /// <param name="layout">
        /// The keyboard.
        /// </param>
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
        public static string LampStyle(KeyboardLayout layout, KeyboardIndicator lamp, bool on, double columns)
        {
            uint colour = on ? lamp.OnColorArgb : lamp.OffColorArgb;
            string light = "background:#" + (colour & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) + ";";
            if (lamp.Placement == IndicatorPlacement.Standalone)
            {
                return light + "left:" + Percent(lamp.Column, columns) + ";top:" + Pixels(lamp.Row * RowHeight(layout));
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

        // A key that is not on the photograph of the real keyboard, as the desktop program has it.
        private const string UnknownKeyColour = "#4A4A4C";

        private static bool HasRightHalf(KeyDefinition key)
        {
            for (int i = 0; i < key.Legends.Count; i++)
            {
                if (key.Legends[i].Position == LegendPosition.BottomRight && IsKeyFontSign(key.Legends[i].Text)) return true;
            }
            return false;
        }

        // The left side, the front and the right side of a moulded key, in the light from the upper left.
        private static string Sides(string colour) =>
            "linear-gradient(90deg," + Shaded(colour, 0.9) + " 2px," + Shaded(colour, 0.8) + " 2px calc(100% - 2px)," + Shaded(colour, 0.72) + " calc(100% - 2px))";

        private static string Shaded(string colour, double shade)
        {
            if (colour.Length != 7 || !int.TryParse(colour.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return colour;
            int red = (int)((rgb >> 16) * shade);
            int green = (int)(((rgb >> 8) & 0xFF) * shade);
            int blue = (int)((rgb & 0xFF) * shade);
            return "#" + ((red << 16) | (green << 8) | blue).ToString("X6", CultureInfo.InvariantCulture);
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
            return Outline(shape, Percent(shape.CutWidth, key.Width), Percent(shape.CutHeight, key.Height), "var(--edge, 0px)");
        }

        // The top of an L: its sides stand as far from the missing corner as from the other edges of the key.
        // The top is smaller than the key, so the share of the key is taken of the top with its margins added.
        private static string CapOutline(KeyDefinition key)
        {
            KeyShape shape = key.Shape!;
            double x = shape.CutWidth / key.Width;
            double y = shape.CutHeight / key.Height;
            return Outline(shape, "calc((100% + 2 * var(--side)) * " + Number(x) + ")", "calc((100% + 1px + var(--front)) * " + Number(y) + ")", "0px");
        }

        // The edge is how far the outline lies outside the key, so that the dark opening round it is not cut off.
        private static string Outline(KeyShape shape, string x, string y, string edge)
        {
            string low0 = "calc(0px - " + edge + ")";
            string high = "calc(100% + " + edge + ")";
            string right = "calc(100% - " + x + ")";
            string low = "calc(100% - " + y + ")";
            string points = shape.CutCorner switch
            {
                KeyCorner.TopLeft => x + " " + low0 + "," + high + " " + low0 + "," + high + " " + high + "," + low0 + " " + high + "," + low0 + " " + y + "," + x + " " + y,
                KeyCorner.TopRight => low0 + " " + low0 + "," + right + " " + low0 + "," + right + " " + y + "," + high + " " + y + "," + high + " " + high + "," + low0 + " " + high,
                KeyCorner.BottomRight => low0 + " " + low0 + "," + high + " " + low0 + "," + high + " " + low + "," + right + " " + low + "," + right + " " + high + "," + low0 + " " + high,
                _ => low0 + " " + low0 + "," + high + " " + low0 + "," + high + " " + high + "," + x + " " + high + "," + x + " " + low + "," + low0 + " " + low,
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

        // The signs that the desktop program draws as shapes.
        private static bool IsSigns(string text)
        {
            const string Signs = "\u2190\u2191\u2192\u2193\u25C4\u25B2\u25BA\u25BC\u21E4\u21E5\u21B5\u21E7\u2302\u21E6\u21E8\u21E9\u2196\u21DF\u2B91\u23B5\u3030\u2C65";
            bool any = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') continue;
                if (!Signs.Contains(text[i])) return false;
                any = true;
            }
            return any;
        }

        private static string Number(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

        private static string Percent(double part, double whole) => (part / whole * 100).ToString("0.###", CultureInfo.InvariantCulture) + "%";

        private static string Pixels(double value) => value.ToString("0.#", CultureInfo.InvariantCulture) + "px";
    }
}
