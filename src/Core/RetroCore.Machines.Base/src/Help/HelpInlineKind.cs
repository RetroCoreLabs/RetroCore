//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// What a piece of text inside a paragraph is.
    /// </summary>
    public enum HelpInlineKind
    {
        /// <summary>Ordinary text.</summary>
        Text,

        /// <summary>Bold text.</summary>
        Bold,

        /// <summary>Italic text.</summary>
        Italic,

        /// <summary>A command, a file name or another thing typed as it stands.</summary>
        Code,

        /// <summary>A link to a chapter or to a web page.</summary>
        Link,

        /// <summary>A picture. It is shown as a link, because the program does not carry pictures.</summary>
        Picture,
    }
}
