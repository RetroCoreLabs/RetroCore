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
    /// Fluent builder that authors a <see cref="KeyboardLayout"/> in key-units.
    /// </summary>
    /// <remarks>
    /// Open a <see cref="Section"/>, then add keys row by row with <see cref="Row"/>; the builder
    /// auto-advances the column by each key's width, so a row reads left to right like the real
    /// keyboard. Staggering is a row offset; gaps are a <see cref="Spacer"/>. Rich keys (C64
    /// four-corner, ZX keyword) use <see cref="Rich"/> with explicit legends and outputs. The same
    /// builder is used by the per-family keyboard packages and by the matrix auto-projection.
    /// </remarks>
    public sealed class KeyboardLayoutBuilder
    {
        /// <summary>Layout id.</summary>
        private readonly string _id;

        /// <summary>Layout display name.</summary>
        private readonly string _displayName;

        /// <summary>Completed sections.</summary>
        private readonly List<KeyboardSection> _sections = new List<KeyboardSection>();

        /// <summary>Keys accumulated for the section currently being built, or <c>null</c>.</summary>
        private List<KeyDefinition>? _sectionKeys;

        /// <summary>Name of the section currently being built.</summary>
        private string _sectionName = "main";

        /// <summary>Row origin of the section currently being built.</summary>
        private double _sectionOriginRow;

        /// <summary>Column origin of the section currently being built.</summary>
        private double _sectionOriginColumn;

        /// <summary>Current row position within the section (in key-units); -1 before the first row.</summary>
        private double _currentRow = -1;

        /// <summary>Running column position for the next key in the current row.</summary>
        private double _currentColumn;

        /// <summary>
        /// Initializes a new <see cref="KeyboardLayoutBuilder"/>.
        /// </summary>
        /// <param name="id">
        /// A stable layout id.
        /// </param>
        /// <param name="displayName">
        /// A human-readable layout name.
        /// </param>
        public KeyboardLayoutBuilder(string id, string displayName)
        {
            _id = id;
            _displayName = displayName;
        }

        /// <summary>
        /// Begins a new key cluster at the given origin (in key-units).
        /// </summary>
        /// <param name="name">
        /// The cluster name (for example <c>main</c> or <c>keypad</c>).
        /// </param>
        /// <param name="originRow">
        /// Row offset of the cluster.
        /// </param>
        /// <param name="originColumn">
        /// Column offset of the cluster.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Section(string name, double originRow = 0, double originColumn = 0)
        {
            FlushSection();
            _sectionName = name;
            _sectionOriginRow = originRow;
            _sectionOriginColumn = originColumn;
            _sectionKeys = new List<KeyDefinition>();
            _currentRow = -1;
            _currentColumn = 0;
            return this;
        }

        /// <summary>
        /// Starts a new row in the current section.
        /// </summary>
        /// <param name="offset">
        /// A starting column offset in key-units (for keyboard stagger).
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Row(double offset = 0)
        {
            EnsureSection();
            _currentRow += 1;
            _currentColumn = offset;
            return this;
        }

        /// <summary>
        /// Adds a single-character key.
        /// </summary>
        /// <param name="character">
        /// The character the key sends and shows.
        /// </param>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Char(char character, double width = 1.0)
        {
            KeyLegend[] legends = { new KeyLegend(character.ToString(), LegendPosition.Center) };
            KeyOutput[] outputs = { KeyOutput.Char(character) };
            return Place(width, KeyCategory.Alphanumeric, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }

        /// <summary>
        /// Adds a dual-legend character key (unshifted plus shifted symbol).
        /// </summary>
        /// <param name="character">
        /// The unshifted character (centre legend).
        /// </param>
        /// <param name="shifted">
        /// The shifted character (top legend), sent when Shift is latched.
        /// </param>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder CharShift(char character, char shifted, double width = 1.0)
        {
            KeyLegend[] legends =
            {
                new KeyLegend(shifted.ToString(), LegendPosition.Top, KeyModifier.Shift, LegendStyle.Small),
                new KeyLegend(character.ToString(), LegendPosition.Center),
            };
            KeyOutput[] outputs =
            {
                KeyOutput.Char(character),
                KeyOutput.Char(shifted, KeyModifier.Shift),
            };
            return Place(width, KeyCategory.Alphanumeric, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }

        /// <summary>
        /// Adds a special key that sends a host key (Enter, Backspace, BREAK, arrows, …).
        /// </summary>
        /// <param name="label">
        /// The key label.
        /// </param>
        /// <param name="key">
        /// The host key the key sends as a press and release.
        /// </param>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <param name="category">
        /// The key category (for theming).
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Special(string label, HostKey key, double width = 1.0, KeyCategory category = KeyCategory.Special)
        {
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            KeyOutput[] outputs = { KeyOutput.Host(key) };
            return Place(width, category, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }

        /// <summary>
        /// Adds a character key whose key cap shows a custom label.
        /// </summary>
        /// <param name="label">
        /// The centre legend text.
        /// </param>
        /// <param name="character">
        /// The character the key sends.
        /// </param>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Labeled(string label, char character, double width = 1.0)
        {
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            KeyOutput[] outputs = { KeyOutput.Char(character) };
            return Place(width, KeyCategory.Alphanumeric, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }

        /// <summary>
        /// Adds a latch-only modifier key (the machine forms shifted output from the chosen modifier).
        /// </summary>
        /// <param name="label">
        /// The key label.
        /// </param>
        /// <param name="modifier">
        /// The modifier this key latches.
        /// </param>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Mod(string label, KeyModifier modifier, double width = 1.0)
        {
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            return Place(width, KeyCategory.Modifier, KeyRenderMode.Text, modifier, null, legends, Array.Empty<KeyOutput>());
        }

        /// <summary>
        /// Adds a modifier key that also holds a host key down while latched (for machines that form
        /// control combinations from a physical modifier, such as the Apple II Ctrl key).
        /// </summary>
        /// <param name="label">
        /// The key label.
        /// </param>
        /// <param name="modifier">
        /// The modifier this key latches.
        /// </param>
        /// <param name="hostKey">
        /// The host key held down while the modifier is latched.
        /// </param>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Mod(string label, KeyModifier modifier, HostKey hostKey, double width = 1.0)
        {
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            KeyOutput[] outputs = { KeyOutput.Host(hostKey) };
            return Place(width, KeyCategory.Modifier, KeyRenderMode.Text, modifier, null, legends, outputs);
        }

        /// <summary>
        /// Adds a blank spacer of the given width.
        /// </summary>
        /// <param name="width">
        /// Spacer width in key-units.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Spacer(double width = 1.0)
        {
            return Place(width, KeyCategory.Spacer, KeyRenderMode.Text, KeyModifier.None, null, Array.Empty<KeyLegend>(), Array.Empty<KeyOutput>());
        }

        /// <summary>
        /// Adds a fully-specified key (for rich multi-legend keys such as C64 or ZX Spectrum).
        /// </summary>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <param name="category">
        /// The key category.
        /// </param>
        /// <param name="renderMode">
        /// The render mode.
        /// </param>
        /// <param name="latchModifier">
        /// The modifier the key latches, or <see cref="KeyModifier.None"/>.
        /// </param>
        /// <param name="colorKey">
        /// An optional theme colour token.
        /// </param>
        /// <param name="legends">
        /// The printed legends.
        /// </param>
        /// <param name="outputs">
        /// The per-modifier outputs.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        public KeyboardLayoutBuilder Rich(double width, KeyCategory category, KeyRenderMode renderMode, KeyModifier latchModifier, string? colorKey, IReadOnlyList<KeyLegend> legends, IReadOnlyList<KeyOutput> outputs)
        {
            return Place(width, category, renderMode, latchModifier, colorKey, legends, outputs);
        }

        /// <summary>
        /// Builds the finished layout.
        /// </summary>
        /// <returns>
        /// The authored <see cref="KeyboardLayout"/>.
        /// </returns>
        public KeyboardLayout Build()
        {
            FlushSection();
            return new KeyboardLayout(_id, _displayName, _sections.ToArray());
        }

        /// <summary>
        /// Places a key at the current row/column and advances the column by its width.
        /// </summary>
        /// <param name="width">
        /// Key width in key-units.
        /// </param>
        /// <param name="category">
        /// The key category.
        /// </param>
        /// <param name="renderMode">
        /// The render mode.
        /// </param>
        /// <param name="latchModifier">
        /// The latched modifier, or <see cref="KeyModifier.None"/>.
        /// </param>
        /// <param name="colorKey">
        /// An optional theme colour token.
        /// </param>
        /// <param name="legends">
        /// The legends.
        /// </param>
        /// <param name="outputs">
        /// The outputs.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        private KeyboardLayoutBuilder Place(double width, KeyCategory category, KeyRenderMode renderMode, KeyModifier latchModifier, string? colorKey, IReadOnlyList<KeyLegend> legends, IReadOnlyList<KeyOutput> outputs)
        {
            EnsureSection();
            if (_currentRow < 0)
            {
                // Allow keys before an explicit Row() — treat as the first row.
                _currentRow = 0;
            }

            KeyDefinition key = new KeyDefinition(
                _currentRow,
                _currentColumn,
                width,
                1.0,
                category,
                renderMode,
                colorKey,
                latchModifier,
                legends,
                outputs,
                -1,
                -1);

            _sectionKeys!.Add(key);
            _currentColumn += width;
            return this;
        }

        /// <summary>
        /// Ensures a section is open, starting a default one if needed.
        /// </summary>
        private void EnsureSection()
        {
            if (_sectionKeys == null)
            {
                _sectionKeys = new List<KeyDefinition>();
                _sectionName = "main";
                _sectionOriginRow = 0;
                _sectionOriginColumn = 0;
                _currentRow = -1;
                _currentColumn = 0;
            }
        }

        /// <summary>
        /// Finalizes the section currently being built, if any, into the section list.
        /// </summary>
        private void FlushSection()
        {
            if (_sectionKeys != null && _sectionKeys.Count > 0)
            {
                _sections.Add(new KeyboardSection(_sectionName, _sectionOriginRow, _sectionOriginColumn, _sectionKeys.ToArray()));
            }

            _sectionKeys = null;
        }
    }
}
