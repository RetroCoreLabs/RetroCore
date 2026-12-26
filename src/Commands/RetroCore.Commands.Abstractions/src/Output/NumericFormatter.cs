//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Stateless integer-formatting helpers that honour the session-global
    /// <see cref="NumericRadix"/> preference.
    /// </summary>
    /// <remarks>
    /// Commands typically call <see cref="Format(ICommandContext, ulong, int)"/>
    /// or <see cref="Format(NumericRadix, ulong, int)"/> when rendering values
    /// the user might want to see in a different base. Width hints (when
    /// non-zero) pad the value on the left with zeros to that many digits in
    /// the active radix — e.g. <c>Format(Hex, 0x42, 4)</c> → <c>"0x0042"</c>.
    /// <para>
    /// Hex / oct / bin outputs carry the conventional prefixes
    /// (<c>0x</c>, <c>0o</c>, <c>0b</c>); decimal is bare so it composes with
    /// existing decimal-only formats.
    /// </para>
    /// </remarks>
    public static class NumericFormatter
    {
        /// <summary><see cref="ICommandContext.State"/> key for the active radix.</summary>
        public const string StateKey = "cli.radix";

        /// <summary>
        /// Read the active radix from the context's state, falling back to
        /// <see cref="NumericRadix.Hex"/> when not set.
        /// </summary>
        /// <param name="ctx">Current command context.</param>
        public static NumericRadix GetRadix(ICommandContext ctx)
        {
            if (ctx == null) return NumericRadix.Hex;
            if (ctx.State.TryGetValue(StateKey, out object? v) && v is NumericRadix r) return r;
            return NumericRadix.Hex;
        }

        /// <summary>
        /// Set the active radix on the context's state. Persists for the
        /// session until changed again.
        /// </summary>
        /// <param name="ctx">Current command context.</param>
        /// <param name="radix">New radix.</param>
        public static void SetRadix(ICommandContext ctx, NumericRadix radix)
        {
            if (ctx == null) return;
            ctx.State[StateKey] = radix;
        }

        /// <summary>
        /// Format <paramref name="value"/> using the radix currently set on
        /// <paramref name="ctx"/>.
        /// </summary>
        /// <param name="ctx">Current command context.</param>
        /// <param name="value">Value to format.</param>
        /// <param name="width">Minimum digit-width — left-pads with zeros. 0 = no padding.</param>
        public static string Format(ICommandContext ctx, ulong value, int width = 0)
        {
            return Format(GetRadix(ctx), value, width);
        }

        /// <summary>
        /// Format <paramref name="value"/> in <paramref name="radix"/>.
        /// </summary>
        /// <param name="radix">Radix to render in.</param>
        /// <param name="value">Value to format.</param>
        /// <param name="width">Minimum digit-width.</param>
        public static string Format(NumericRadix radix, ulong value, int width = 0)
        {
            switch (radix)
            {
                case NumericRadix.Dec:
                    return width <= 0
                        ? value.ToString(CultureInfo.InvariantCulture)
                        : value.ToString("D" + width.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

                case NumericRadix.Oct:
                    {
                        string s = ToBase(value, 8);
                        if (width > 0 && s.Length < width) s = new string('0', width - s.Length) + s;
                        return "0o" + s;
                    }

                case NumericRadix.Bin:
                    {
                        string s = ToBase(value, 2);
                        if (width > 0 && s.Length < width) s = new string('0', width - s.Length) + s;
                        return "0b" + s;
                    }

                case NumericRadix.Hex:
                default:
                    {
                        string fmt = width <= 0 ? "X" : "X" + width.ToString(CultureInfo.InvariantCulture);
                        return "0x" + value.ToString(fmt, CultureInfo.InvariantCulture);
                    }
            }
        }

        /// <summary>
        /// Format an 8-bit value at its natural byte width.
        /// </summary>
        public static string FormatByte(ICommandContext ctx, byte value) => Format(GetRadix(ctx), value, NaturalWidth(GetRadix(ctx), 8));

        /// <summary>
        /// Format a 16-bit value at its natural word width.
        /// </summary>
        public static string FormatWord(ICommandContext ctx, ushort value) => Format(GetRadix(ctx), value, NaturalWidth(GetRadix(ctx), 16));

        /// <summary>
        /// Format a 32-bit value at its natural double-word width.
        /// </summary>
        public static string FormatDWord(ICommandContext ctx, uint value) => Format(GetRadix(ctx), value, NaturalWidth(GetRadix(ctx), 32));

        private static int NaturalWidth(NumericRadix radix, int bits)
        {
            switch (radix)
            {
                case NumericRadix.Hex: return (bits + 3) / 4;
                case NumericRadix.Oct: return (bits + 2) / 3;
                case NumericRadix.Bin: return bits;
                case NumericRadix.Dec:
                default: return 0;     // decimal doesn't pad
            }
        }

        private static string ToBase(ulong value, int baseN)
        {
            if (value == 0) return "0";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            while (value > 0)
            {
                int digit = (int)(value % (ulong)baseN);
                sb.Insert(0, (char)('0' + digit));
                value /= (ulong)baseN;
            }
            return sb.ToString();
        }
    }
}
