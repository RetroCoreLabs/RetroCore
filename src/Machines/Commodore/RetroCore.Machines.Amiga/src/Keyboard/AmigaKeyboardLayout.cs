//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Amiga.Input;

namespace RetroCore.Machines.Amiga.Keyboard
{
    /// <summary>
    /// Makes the on-screen keyboard from a model's table of places and a country's print.
    /// </summary>
    /// <remarks>
    /// Key codes and grid places: Amiga Hardware Reference Manual, appendix G, "Matrix Table". A key sends
    /// the same code on every model and whatever is printed on it.
    /// </remarks>
    internal static class AmigaKeyboardLayout
    {
        /// <summary>
        /// The id of the light in the Caps Lock key.
        /// </summary>
        public const string CapsLockLampId = "capslock";

        // The light is dark red when off. Red is what an owner of an A500 writes of the light; no
        // photograph with the light on was found, so the exact shade is not known.
        private const uint LampOn = 0xFFFF3020;
        private const uint LampOff = 0xFF4A2020;

        private const byte PadEnter = 0x43;
        private const byte Return = 0x44;
        private const byte LeftAmiga = 0x66;
        private const byte RightAmiga = 0x67;
        private const byte GridRows = 6;

        // Short name and name of each country, in the order of KeyboardCountry.
        private static readonly (string Id, string Name)[] s_countries =
        {
            ("us", "American"), ("gb", "British"), ("no", "Norwegian"), ("dk", "Danish"), ("se", "Swedish and Finnish"),
        };

        // Key code by grid column (0 to 14) and row (0 to 5). Column 15 has no keys.
        private static readonly byte[] s_grid =
        {
            0x5F, 0x4C, 0x4F, 0x4E, 0x4D, 0x4A,
            0x59, 0x0D, 0x44, 0x46, 0x41, 0x0F,
            0x58, 0x0C, 0x1B, 0x2B, 0x40, 0x1D,
            0x57, 0x0B, 0x1A, 0x2A, 0x3B, 0x2D,
            0x56, 0x0A, 0x19, 0x29, 0x3A, 0x3D,
            0x5C, 0x09, 0x18, 0x28, 0x39, 0x43,
            0x55, 0x08, 0x17, 0x27, 0x38, 0x1E,
            0x5B, 0x07, 0x16, 0x26, 0x37, 0x2E,
            0x54, 0x06, 0x15, 0x25, 0x36, 0x3E,
            0x53, 0x05, 0x14, 0x24, 0x35, 0x3C,
            0x52, 0x04, 0x13, 0x23, 0x34, 0x1F,
            0x51, 0x03, 0x12, 0x22, 0x33, 0x2F,
            0x50, 0x02, 0x11, 0x21, 0x32, 0x3F,
            0x5A, 0x01, 0x10, 0x20, 0x31, 0x5E,
            0x45, 0x00, 0x42, 0x62, 0x30, 0x5D,
        };

        /// <summary>
        /// Finds a country by its short name.
        /// </summary>
        /// <param name="id">
        /// us, gb, no, dk or se.
        /// </param>
        /// <param name="country">
        /// The country.
        /// </param>
        /// <returns>
        /// False when the name is none of them.
        /// </returns>
        public static bool TryGetCountry(string id, out KeyboardCountry country)
        {
            for (int i = 0; i < s_countries.Length; i++)
            {
                if (s_countries[i].Id != id) continue;
                country = (KeyboardCountry)i;
                return true;
            }
            country = KeyboardCountry.American;
            return false;
        }

        /// <summary>
        /// Builds a keyboard.
        /// </summary>
        /// <param name="model">
        /// The Amiga model.
        /// </param>
        /// <param name="country">
        /// Which country's keyboard.
        /// </param>
        /// <returns>
        /// The groups of keys: function keys, typewriter keys, cursor keys and number pad.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The model's keyboard for this country is not known.
        /// </exception>
        public static KeyboardLayout Build(AmigaKeyboardModel model, KeyboardCountry country)
        {
            (string id, string name) = s_countries[(int)country];
            AmigaKeyboardModel.KeyPlaces places = model.PlacesFor(country)
                ?? throw new ArgumentException("No " + name + " keyboard is known for the " + model.Name + ".", nameof(country));

            KeyboardSection[] sections = new KeyboardSection[places.Groups.Length];
            for (int g = 0; g < sections.Length; g++)
            {
                AmigaKeyboardModel.KeyGroup group = places.Groups[g];
                List<KeyDefinition> keys = new List<KeyDefinition>();
                for (int r = 0; r < group.Rows.Length; r++)
                {
                    AmigaKeyboardModel.KeyRow row = group.Rows[r];
                    double column = row.Column;
                    for (int i = 0; i < row.Codes.Length; i++)
                    {
                        AmigaKeyboardModel.KeySize size = places.SizeOf(row.Codes[i]);
                        keys.Add(Key(row.Codes[i], model, country, row.Row, column, size, ShapeOf(row.Codes[i], group, places, row.Row, column, size)));
                        column += size.Width;
                    }
                }
                sections[g] = new KeyboardSection(group.Name, group.Row, group.Column, keys);
            }
            return new KeyboardLayout(model.Id + "-" + id, model.Name + " (" + name + ")", sections,
                look: new KeyboardLook(model.CaseColour, KeyLettering.Plain) { PrintAtTopLeft = true });
        }

        /// <summary>
        /// Finds the place of a key in the grid the keyboard's processor reads.
        /// </summary>
        /// <param name="code">
        /// The Amiga key code.
        /// </param>
        /// <param name="column">
        /// The column, or -1.
        /// </param>
        /// <param name="row">
        /// The row, or -1.
        /// </param>
        /// <returns>
        /// False for Ctrl, the Shift, Alt and Amiga keys: each has a wire of its own.
        /// </returns>
        public static bool TryGetCell(byte code, out int column, out int row)
        {
            int place = Array.IndexOf(s_grid, code);
            column = place < 0 ? -1 : place / GridRows;
            row = place < 0 ? -1 : place % GridRows;
            return place >= 0;
        }

        private static KeyDefinition Key(byte code, AmigaKeyboardModel model, KeyboardCountry country, double row, double column, AmigaKeyboardModel.KeySize size, KeyShape? shape)
        {
            KeyModifier latch = LatchOf(code, out HostKey held);
            KeyOutput[] outputs = { latch == KeyModifier.None ? KeyOutput.Code(code) : KeyOutput.Host(held) };
            KeyboardIndicator? lamp = code != AmigaKeyboard.CapsLock ? null
                : new KeyboardIndicator(CapsLockLampId, "CAPS LOCK", IndicatorPlacement.OnKey, 0, 0, LampOn, LampOff);
            TryGetCell(code, out int gridColumn, out int gridRow);
            return new KeyDefinition(row, column, size.Width, size.Height, CategoryOf(code, latch), KeyRenderMode.MultiLegend,
                model.IsDark(code, country) ? model.DarkCap : model.LightCap, latch, LegendsOf(code, model, country), outputs,
                gridRow, gridColumn, lamp, "$" + code.ToString("X2"), PcKeysOf(code), shape);
        }

        // Return is an L: the row beside its upper or lower half reaches in over it. Which corner is
        // missing, and how much of it, follows from the places of the keys in that row.
        private static KeyShape? ShapeOf(byte code, AmigaKeyboardModel.KeyGroup group, AmigaKeyboardModel.KeyPlaces places,
            double row, double column, AmigaKeyboardModel.KeySize size)
        {
            if (code != Return) return null;
            for (int r = 0; r < group.Rows.Length; r++)
            {
                AmigaKeyboardModel.KeyRow beside = group.Rows[r];
                if (beside.Column >= column || beside.Row < row || beside.Row >= row + size.Height) continue;
                double end = beside.Column;
                for (int i = 0; i < beside.Codes.Length; i++) end += places.SizeOf(beside.Codes[i]).Width;
                if (end > column) return new KeyShape(beside.Row == row ? KeyCorner.TopLeft : KeyCorner.BottomLeft, end - column, 1);
            }
            return null;
        }

        // The seven keys that stay down after a click until the next click. The codes the other keys send
        // do not depend on them, so each has a latch of its own only to be held alone: left and right
        // are different keys to a program.
        private static KeyModifier LatchOf(byte code, out HostKey held)
        {
            switch (code)
            {
                case 0x60: held = HostKey.LeftShift; return KeyModifier.Shift;
                case 0x61: held = HostKey.RightShift; return KeyModifier.Sticky;
                case 0x63: held = HostKey.LeftCtrl; return KeyModifier.Ctrl;
                case 0x64: held = HostKey.LeftAlt; return KeyModifier.Alt;
                case 0x65: held = HostKey.RightAlt; return KeyModifier.Option;
                case 0x66: held = HostKey.LWin; return KeyModifier.Meta;
                case 0x67: held = HostKey.RWin; return KeyModifier.Command;
                default: held = HostKey.None; return KeyModifier.None;
            }
        }

        private static KeyCategory CategoryOf(byte code, KeyModifier latch)
        {
            if (latch != KeyModifier.None) return KeyCategory.Modifier;
            if (code >= 0x50 && code <= 0x59) return KeyCategory.Function;
            if (code < 0x40 || code == 0x4A || (code >= 0x5A && code <= 0x5E)) return KeyCategory.Alphanumeric;
            return code == 0x40 || code == 0x42 || code == 0x45 ? KeyCategory.System : KeyCategory.Special;
        }

        // Every PC key that presses this key, from the one table that typing uses.
        private static PcKey[] PcKeysOf(byte code)
        {
            List<PcKey> found = new List<PcKey>();
            for (int key = 1; key <= byte.MaxValue; key++)
            {
                if (AmigaKeyMap.TryGetCode((HostKey)key, out byte pressed) && pressed == code) found.Add(new PcKey((HostKey)key));
            }
            return found.ToArray();
        }

        private static KeyLegend[] LegendsOf(byte code, AmigaKeyboardModel model, KeyboardCountry country)
        {
            string[] print = AmigaKeyPrint.On(code, country);
            // Words are small on the pad's Enter, and wherever a model prints them its own way.
            bool small = code == PadEnter;
            for (int i = 0; i < model.OwnPrint.Length; i++)
            {
                if (model.OwnPrint[i].Code != code) continue;
                print = model.OwnPrint[i].Print;
                small = true;
            }
            uint colour = code == LeftAmiga || code == RightAmiga ? model.AmigaPrint : model.Print;
            List<KeyLegend> legends = new List<KeyLegend>();
            if (print.Length == 1)
            {
                legends.Add(Legend(print[0], LegendPosition.Center, colour, small ? LegendStyle.Small : LegendStyle.Normal));
            }
            else
            {
                for (int i = 0; i < print.Length; i++)
                {
                    if (print[i].Length == 0) continue;
                    legends.Add(Legend(print[i], i switch
                    {
                        0 => LegendPosition.BottomLeft,
                        1 => LegendPosition.TopLeft,
                        2 => LegendPosition.BottomRight,
                        3 => LegendPosition.TopRight,
                        _ => LegendPosition.Center,
                    }, colour));
                }
            }
            // Beside a character below left, the print on the front has room only at the right.
            string? front = model.HasFrontPrint ? AmigaKeyPrint.OnFront(code) : null;
            if (front != null) legends.Add(Legend(front, print.Length == 1 ? LegendPosition.Front : LegendPosition.BottomRight, colour));
            return legends.ToArray();
        }

        private static KeyLegend Legend(string text, LegendPosition position, uint colour, LegendStyle style = LegendStyle.Normal) =>
            new KeyLegend(text, position, position == LegendPosition.TopLeft ? KeyModifier.Shift : KeyModifier.None, style, colorArgb: colour);
    }
}
