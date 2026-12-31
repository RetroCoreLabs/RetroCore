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
    /// Gives the keys of a finished keyboard layout the places, sizes, colours and print of the real
    /// keyboard, without touching what the keys do.
    /// </summary>
    /// <remarks>
    /// A machine first builds its layout from its wiring, which knows what every key sends. The wiring
    /// seldom follows the real key places. This class then moves the keys by the text printed on them.
    /// Places and sizes are in key widths, measured from the upper left corner of the whole keyboard.
    /// A key that is never named keeps its place.
    /// </remarks>
    public sealed class KeyTops
    {
        private readonly KeyboardLayout _source;
        private readonly List<Entry> _entries = new List<Entry>();
        private KeyboardLook? _look;

        /// <summary>
        /// Starts from a finished layout.
        /// </summary>
        /// <param name="source">
        /// The layout to change; it stays as it is, <see cref="Build"/> makes a new one.
        /// </param>
        /// <param name="colour">
        /// The colour of the keys, as <c>#RRGGBB</c>. Null keeps the colours the keys have.
        /// </param>
        public KeyTops(KeyboardLayout source, string? colour = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            _source = source;
            for (int s = 0; s < source.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = source.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    KeyDefinition key = keys[k];
                    if (colour != null) key = Changed(key, key.Row, key.Column, key.Width, key.Height, colour, null, null, null);
                    _entries.Add(new Entry(s, key));
                }
            }
        }

        /// <summary>
        /// Puts keys of one key width side by side.
        /// </summary>
        /// <param name="row">
        /// The upper edge of the keys.
        /// </param>
        /// <param name="column">
        /// The left edge of the first key.
        /// </param>
        /// <param name="names">
        /// The names of the keys from left to right, with a space between them.
        /// </param>
        /// <returns>
        /// This object, for the next line of the table.
        /// </returns>
        public KeyTops Row(double row, double column, string names)
        {
            ArgumentNullException.ThrowIfNull(names);
            string[] list = names.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < list.Length; i++) Key(list[i], row, column + i);
            return this;
        }

        /// <summary>
        /// Puts one key in its place.
        /// </summary>
        /// <param name="name">
        /// The name of the key: the text in the middle of it, with a space where the text has a new line,
        /// or its first text when nothing stands in the middle. When several keys have the same name, the
        /// first call takes the first of them, the next call the next.
        /// </param>
        /// <param name="row">
        /// The upper edge of the key.
        /// </param>
        /// <param name="column">
        /// The left edge of the key.
        /// </param>
        /// <param name="width">
        /// The width in key widths.
        /// </param>
        /// <param name="height">
        /// The height in key heights.
        /// </param>
        /// <param name="colour">
        /// The colour as <c>#RRGGBB</c>, or null to keep the colour it has.
        /// </param>
        /// <param name="print">
        /// The text on the key, or null to keep what is printed on it.
        /// </param>
        /// <param name="shape">
        /// The form of the key, or null to keep the one it has.
        /// </param>
        /// <param name="lamp">
        /// The lamp in the key, or null to keep what it has.
        /// </param>
        /// <returns>
        /// This object, for the next line of the table.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when no key with the name in <paramref name="name"/> is left to place.
        /// </exception>
        public KeyTops Key(string name, double row, double column, double width = 1.0, double height = 1.0,
            string? colour = null, string? print = null, KeyShape? shape = null, KeyboardIndicator? lamp = null)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Placed || NameOf(entry.Key) != name) continue;
                Place(entry, row, column, width, height, colour, print, shape, lamp);
                return this;
            }
            throw new ArgumentException("no key '" + name + "' is left to place on keyboard " + _source.Id, nameof(name));
        }

        /// <summary>
        /// Puts one key in its place, chosen by its contact in the key matrix instead of its name.
        /// </summary>
        /// <param name="matrixColumn">
        /// The column of the contact.
        /// </param>
        /// <param name="matrixRow">
        /// The row of the contact.
        /// </param>
        /// <param name="row">
        /// The upper edge of the key.
        /// </param>
        /// <param name="column">
        /// The left edge of the key.
        /// </param>
        /// <param name="width">
        /// The width in key widths.
        /// </param>
        /// <param name="shape">
        /// The form of the key, or null to keep the one it has.
        /// </param>
        /// <returns>
        /// This object, for the next line of the table.
        /// </returns>
        /// <remarks>
        /// For a keyboard with the same sign on two keys, such as a digit that is also on the keypad.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// Thrown when no key on this contact is left to place.
        /// </exception>
        public KeyTops Contact(int matrixColumn, int matrixRow, double row, double column, double width = 1.0, KeyShape? shape = null)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Placed || entry.Key.MatrixColumn != matrixColumn || entry.Key.MatrixRow != matrixRow) continue;
                Place(entry, row, column, width, 1.0, null, null, shape, null);
                return this;
            }
            throw new ArgumentException("no key on contact " + matrixColumn + "," + matrixRow + " is left to place on keyboard " + _source.Id, nameof(matrixColumn));
        }

        /// <summary>
        /// Gives keys another colour where they stand.
        /// </summary>
        /// <param name="colour">
        /// The colour as <c>#RRGGBB</c>.
        /// </param>
        /// <param name="names">
        /// The names of the keys, with a space between them; every key with such a name is coloured.
        /// </param>
        /// <returns>
        /// This object, for the next line of the table.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when no key has one of the names.
        /// </exception>
        public KeyTops Paint(string colour, string names)
        {
            ArgumentNullException.ThrowIfNull(names);
            string[] list = names.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int n = 0; n < list.Length; n++)
            {
                bool found = false;
                for (int i = 0; i < _entries.Count; i++)
                {
                    KeyDefinition key = _entries[i].Key;
                    if (NameOf(key) != list[n]) continue;
                    _entries[i].Key = Changed(key, key.Row, key.Column, key.Width, key.Height, colour, null, null, null);
                    found = true;
                }
                if (!found) throw new ArgumentException("no key '" + list[n] + "' on keyboard " + _source.Id, nameof(names));
            }
            return this;
        }

        /// <summary>
        /// Prints a text on the front side of a key.
        /// </summary>
        /// <param name="name">
        /// The key's name.
        /// </param>
        /// <param name="text">
        /// The text; a line break starts a new line.
        /// </param>
        /// <param name="colour">
        /// The colour of the print as 0xAARRGGBB, or 0 for that of the other print on the key.
        /// </param>
        /// <returns>
        /// This object.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// No key has that name.
        /// </exception>
        public KeyTops Front(string name, string text, uint colour = 0)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                KeyDefinition key = _entries[i].Key;
                if (NameOf(key) != name) continue;
                List<KeyLegend> legends = new List<KeyLegend>(key.Legends)
                {
                    new KeyLegend(text, LegendPosition.Front, style: LegendStyle.Small, colorArgb: colour),
                };
                _entries[i].Key = WithLegends(key, legends);
                return this;
            }
            throw new ArgumentException("no key '" + name + "' on keyboard " + _source.Id, nameof(name));
        }

        /// <summary>
        /// Sets the look of the case, the caps and the lettering.
        /// </summary>
        /// <param name="look">
        /// The look.
        /// </param>
        /// <returns>
        /// This object.
        /// </returns>
        public KeyTops Look(KeyboardLook look)
        {
            _look = look;
            return this;
        }

        /// <summary>
        /// Makes the changed layout.
        /// </summary>
        /// <param name="onlyPlaced">
        /// True to leave out the keys that were not placed: a second host key on the same contact is not a
        /// second key on the real keyboard.
        /// </param>
        /// <returns>
        /// A new layout with the sections and lamps of the first one.
        /// </returns>
        public KeyboardLayout Build(bool onlyPlaced = false)
        {
            KeyboardSection[] sections = new KeyboardSection[_source.Sections.Count];
            for (int s = 0; s < sections.Length; s++)
            {
                List<KeyDefinition> keys = new List<KeyDefinition>();
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Section == s && (_entries[i].Placed || !onlyPlaced)) keys.Add(_entries[i].Key);
                }
                KeyboardSection old = _source.Sections[s];
                sections[s] = new KeyboardSection(old.Name, old.OriginRow, old.OriginColumn, keys.ToArray());
            }
            return new KeyboardLayout(_source.Id, _source.DisplayName, sections, _source.Indicators, _look ?? _source.Look);
        }

        private void Place(Entry entry, double row, double column, double width, double height,
            string? colour, string? print, KeyShape? shape, KeyboardIndicator? lamp)
        {
            KeyboardSection section = _source.Sections[entry.Section];
            entry.Key = Changed(entry.Key, row - section.OriginRow, column - section.OriginColumn, width, height, colour, print, shape, lamp);
            entry.Placed = true;
        }

        private static string NameOf(KeyDefinition key)
        {
            string first = string.Empty;
            for (int i = 0; i < key.Legends.Count; i++)
            {
                KeyLegend legend = key.Legends[i];
                if (legend.Text.Length == 0) continue;
                if (legend.Position == LegendPosition.Center) return legend.Text.Replace('\n', ' ');
                if (first.Length == 0) first = legend.Text.Replace('\n', ' ');
            }
            return first;
        }

        private static KeyDefinition Changed(KeyDefinition key, double row, double column, double width, double height,
            string? colour, string? print, KeyShape? shape, KeyboardIndicator? lamp)
        {
            IReadOnlyList<KeyLegend> legends = print == null ? key.Legends : new[] { new KeyLegend(print, LegendPosition.Center) };
            return new KeyDefinition(row, column, width, height, key.Category, key.RenderMode, colour ?? key.ColorKey,
                key.LatchModifier, legends, key.Outputs, key.MatrixRow, key.MatrixColumn, lamp ?? key.Indicator, key.Id,
                key.PcKeys, shape ?? key.Shape);
        }

        private static KeyDefinition WithLegends(KeyDefinition key, IReadOnlyList<KeyLegend> legends) =>
            new KeyDefinition(key.Row, key.Column, key.Width, key.Height, key.Category, key.RenderMode, key.ColorKey,
                key.LatchModifier, legends, key.Outputs, key.MatrixRow, key.MatrixColumn, key.Indicator, key.Id, key.PcKeys, key.Shape);

        private sealed class Entry
        {
            public Entry(int section, KeyDefinition key)
            {
                Section = section;
                Key = key;
            }

            public int Section { get; }

            public KeyDefinition Key { get; set; }

            public bool Placed { get; set; }
        }
    }
}
