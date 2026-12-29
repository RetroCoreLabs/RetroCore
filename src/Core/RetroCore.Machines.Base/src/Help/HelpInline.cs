//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// A piece of text inside a paragraph, a list item, a heading or a table cell.
    /// </summary>
    public sealed class HelpInline
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="HelpInline"/> class.
        /// </summary>
        /// <param name="kind">What the piece is.</param>
        /// <param name="text">The text shown.</param>
        /// <param name="target">Where a link or a picture leads, else empty.</param>
        public HelpInline(HelpInlineKind kind, string text, string target = "")
        {
            Kind = kind;
            Text = text;
            Target = target;
        }

        /// <summary>
        /// Gets what the piece is.
        /// </summary>
        public HelpInlineKind Kind { get; }

        /// <summary>
        /// Gets the text shown.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets where a link or a picture leads, or an empty string.
        /// </summary>
        public string Target { get; }
    }
}
