//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// What a block of a help page is.
    /// </summary>
    public enum HelpBlockKind
    {
        /// <summary>A heading; <see cref="HelpBlock.Level"/> 1 is the page's own.</summary>
        Heading,

        /// <summary>A paragraph.</summary>
        Paragraph,

        /// <summary>One item of a list; <see cref="HelpBlock.Level"/> 0 is the outer list.</summary>
        ListItem,

        /// <summary>Lines shown exactly as they stand.</summary>
        Code,

        /// <summary>A table; the first row holds the headings.</summary>
        Table,
    }
}
