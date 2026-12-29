//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// One chapter of a machine's help: the word it is asked for by, and its title.
    /// </summary>
    public sealed class MachineHelpChapter
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MachineHelpChapter"/> class.
        /// </summary>
        /// <param name="key">The word used in <c>machine.help</c>; also the file name without <c>.md</c>.</param>
        /// <param name="title">The title in the list of chapters.</param>
        internal MachineHelpChapter(string key, string title)
        {
            Key = key;
            Title = title;
        }

        /// <summary>
        /// Gets the word the chapter is asked for by, which is also its file name without <c>.md</c>.
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// Gets the title in the list of chapters.
        /// </summary>
        public string Title { get; }
    }
}
