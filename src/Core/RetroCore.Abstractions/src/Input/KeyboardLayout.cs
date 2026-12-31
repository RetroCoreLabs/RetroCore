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
    /// A complete, machine-neutral virtual-keyboard definition: positioned sections of keys.
    /// </summary>
    /// <remarks>
    /// The single definition every machine provides (matrix or latch) and every front end consumes
    /// (Avalonia today, Blazor later). A matrix machine can auto-project one from its matrix; a
    /// latch machine authors one (often shared across a family) with the keyboard-layout builder.
    /// All geometry is in key-units, so the renderer scales to any size and applies a theme.
    /// </remarks>
    public sealed class KeyboardLayout
    {
        /// <summary>
        /// Initializes a new <see cref="KeyboardLayout"/>.
        /// </summary>
        /// <param name="id">
        /// A stable id (for example <c>apple2</c> or <c>c64</c>).
        /// </param>
        /// <param name="displayName">
        /// A human-readable name shown in the UI.
        /// </param>
        /// <param name="sections">
        /// The key clusters making up the keyboard.
        /// </param>
        /// <param name="indicators">
        /// The free-standing indicator lamps on this keyboard (cassette / power /
        /// drive lamps disconnected from any key), or <c>null</c> when there are none.
        /// On-key lamps are not listed here — they live on their <see cref="KeyDefinition.Indicator"/>.
        /// </param>
        /// <param name="look">
        /// The case, the moulding of the keys and the lettering, or null when they are not known.
        /// </param>
        public KeyboardLayout(string id, string displayName, IReadOnlyList<KeyboardSection> sections,
            IReadOnlyList<KeyboardIndicator>? indicators = null, KeyboardLook? look = null)
        {
            Id = id;
            DisplayName = displayName;
            Sections = sections;
            Indicators = indicators ?? Array.Empty<KeyboardIndicator>();
            Look = look;
        }

        /// <summary>
        /// The case, the moulding of the keys and the lettering, or null when they are not known.
        /// </summary>
        public KeyboardLook? Look { get; }

        /// <summary>Gets the stable layout id.</summary>
        /// <value>The layout id.</value>
        public string Id { get; }

        /// <summary>Gets the human-readable layout name.</summary>
        /// <value>The display name.</value>
        public string DisplayName { get; }

        /// <summary>Gets the key clusters making up the keyboard.</summary>
        /// <value>The layout sections.</value>
        public IReadOnlyList<KeyboardSection> Sections { get; }

        /// <summary>Gets the free-standing indicator lamps (never <c>null</c>; empty when there are none).</summary>
        /// <value>The standalone indicator lamps.</value>
        public IReadOnlyList<KeyboardIndicator> Indicators { get; }

        /// <summary>
        /// Tells whether any key of this keyboard lists <paramref name="key"/> among the PC keys
        /// that press it (with any modifiers).
        /// </summary>
        /// <param name="key">
        /// The PC key.
        /// </param>
        /// <returns>
        /// <c>true</c> when a key lists it in <see cref="KeyDefinition.PcKeys"/>.
        /// </returns>
        public bool ClaimsPcKey(HostKey key)
        {
            for (int s = 0; s < Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    IReadOnlyList<PcKey> pcKeys = keys[k].PcKeys;
                    for (int p = 0; p < pcKeys.Count; p++)
                    {
                        if (pcKeys[p].Key == key)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }
    }
}
