//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Terminal.Terminals;

namespace RetroCore.Desktop.Themes
{
    /// <summary>
    /// One entry in the terminal colour picker: a display name, the chip preset behind it, and a
    /// stable id for the preferences file.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists rather than binding the enum directly.</b> The chip's
    /// <see cref="ColorStyle"/> names do not describe what they paint. <c>WhiteOnBlack</c> renders
    /// BLACK on WHITE and <c>WhiteOnBlackReverse</c> is the white-on-black one; <c>BlueOnBlack</c>
    /// paints amber and <c>OrangeOnBlack</c> paints cyan — the enum's own doc comments admit the
    /// last two. Showing those names in a picker would offer the user a menu of lies.</para>
    /// <para>So each entry is labelled by what it ACTUALLY renders, verified against
    /// <c>TerminalBase.SetColor</c>, and the preferences file stores this id rather than the enum
    /// value. A later correction to the enum therefore cannot silently repaint every saved
    /// terminal.</para>
    /// </remarks>
    public sealed class TerminalColourChoice
    {
        /// <summary>Id stored in the preferences file for the free foreground/background option.</summary>
        public const string CustomId = "custom";

        /// <summary>Id used when nothing has been chosen.</summary>
        public const string DefaultId = "green";

        /// <summary>Stable id written to the preferences file.</summary>
        public string Id { get; }

        /// <summary>Name shown in the picker, describing what it actually looks like.</summary>
        public string Name { get; }

        /// <summary>The chip preset this maps onto. Ignored for <see cref="CustomId"/>.</summary>
        public ColorStyle Style { get; }

        /// <summary>Construct an entry.</summary>
        /// <param name="id">Stable preferences id.</param>
        /// <param name="name">Display name.</param>
        /// <param name="style">Chip preset.</param>
        public TerminalColourChoice(string id, string name, ColorStyle style)
        {
            Id = id;
            Name = name;
            Style = style;
        }

        /// <summary>Shown in the combo box.</summary>
        /// <returns>The display name.</returns>
        public override string ToString() => Name;

        /// <summary>
        /// The pickable colour schemes, named for what they render.
        /// </summary>
        /// <remarks>
        /// Reverse (dark-on-light) variants are deliberately omitted: they exist on the chip but a
        /// user who wants dark-on-light can pick Custom and get exactly the pair they want, rather
        /// than wading through ten entries whose names are already untrustworthy.
        /// </remarks>
        public static readonly TerminalColourChoice[] All =
        {
            new TerminalColourChoice("green",  "Green on black (soft)",  ColorStyle.GreenOnBlack),
            new TerminalColourChoice("green2", "Green on black (vivid)", ColorStyle.GreenOnBlack2),
            new TerminalColourChoice("amber",  "Amber on black",         ColorStyle.BlueOnBlack),
            new TerminalColourChoice("cyan",   "Cyan on black",          ColorStyle.OrangeOnBlack),
            new TerminalColourChoice("white",  "White on black",         ColorStyle.WhiteOnBlackReverse),
            new TerminalColourChoice(CustomId, "Custom…",                ColorStyle.GreenOnBlack),
        };

        /// <summary>Find an entry by id.</summary>
        /// <param name="id">Preferences id.</param>
        /// <returns>The matching entry, or the default when the id is unknown.</returns>
        public static TerminalColourChoice ById(string? id)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) return All[i];
            }
            // Unknown id (an older or hand-edited preferences file): fall back to the default
            // entry, and to the first entry if the default itself were ever removed.
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, DefaultId, StringComparison.OrdinalIgnoreCase)) return All[i];
            }
            return All[0];
        }

        /// <summary>Is this an id the picker knows?</summary>
        /// <param name="id">Candidate id.</param>
        /// <returns><see langword="true"/> when it matches an entry.</returns>
        public static bool IsKnownId(string? id)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
