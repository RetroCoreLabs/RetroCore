//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Help
{
    /// <summary>
    /// One group of commands in the help.
    /// </summary>
    public sealed class HelpGroup
    {
        // How many first words the line "machine, setup, ..." names.
        private const int MaxWords = 5;

        /// <summary>
        /// Initializes a new instance of the <see cref="HelpGroup"/> class.
        /// </summary>
        /// <param name="title">The group's name.</param>
        /// <param name="commands">Its commands, sorted by name.</param>
        public HelpGroup(string title, IReadOnlyList<ICommandDescriptor> commands)
        {
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Commands = commands ?? throw new ArgumentNullException(nameof(commands));
            Words = FirstWords(commands);
        }

        /// <summary>Gets the group's name.</summary>
        public string Title { get; }

        /// <summary>Gets the commands, sorted by name.</summary>
        public IReadOnlyList<ICommandDescriptor> Commands { get; }

        /// <summary>Gets the first words its commands start with, such as "machine, setup".</summary>
        public string Words { get; }

        private static string FirstWords(IReadOnlyList<ICommandDescriptor> commands)
        {
            List<string> words = new List<string>();
            for (int i = 0; i < commands.Count; i++)
            {
                string path = commands[i].Path;
                int dot = path.IndexOf('.', StringComparison.Ordinal);
                string word = dot > 0 ? path.Substring(0, dot) : path;
                if (!words.Contains(word)) words.Add(word);
            }

            if (words.Count <= MaxWords) return string.Join(", ", words);
            return string.Join(", ", words.GetRange(0, MaxWords)) + " ...";
        }
    }
}
