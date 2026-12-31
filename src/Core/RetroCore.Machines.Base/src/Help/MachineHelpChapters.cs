//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// The chapters a machine's help can have, in the order they are shown.
    /// </summary>
    public static class MachineHelpChapters
    {
        /// <summary>What the machine is.</summary>
        public static readonly MachineHelpChapter About = new MachineHelpChapter("about", "About this machine");

        /// <summary>The generated chapter. It has no file.</summary>
        public static readonly MachineHelpChapter Reference = new MachineHelpChapter("reference", "ROMs, folders, options and keys");

        private static readonly MachineHelpChapter[] s_all =
        {
            About,
            new MachineHelpChapter("start", "First start"),
            new MachineHelpChapter("media", "Disks, floppies, tapes and cartridges"),
            new MachineHelpChapter("cards", "Cards in the slots"),
            new MachineHelpChapter("install", "Install the operating system"),
            new MachineHelpChapter("login", "Log in"),
            new MachineHelpChapter("network", "Network"),
            new MachineHelpChapter("problems", "Problems"),
            Reference,
        };

        /// <summary>
        /// Gets every chapter, in the order they are shown.
        /// </summary>
        public static IReadOnlyList<MachineHelpChapter> All
        {
            get { return s_all; }
        }

        /// <summary>
        /// Finds a chapter by its key.
        /// </summary>
        /// <param name="key">The key, such as "install". Upper and lower case do not matter.</param>
        /// <returns>The chapter, or <see langword="null"/> when there is none of that name.</returns>
        public static MachineHelpChapter? Find(string? key)
        {
            for (int i = 0; i < s_all.Length; i++)
            {
                if (string.Equals(s_all[i].Key, key, StringComparison.OrdinalIgnoreCase)) return s_all[i];
            }

            return null;
        }

        /// <summary>
        /// Finds the chapter a link leads to.
        /// </summary>
        /// <param name="target">The link, such as "install.md", "../Sparcstation/install.md" or "install.md#the-cd".</param>
        /// <returns>The chapter, or <see langword="null"/> when the link does not lead to a file of the help.</returns>
        public static MachineHelpChapter? FromLink(string? target)
        {
            if (string.IsNullOrEmpty(target) || target.Contains("://", StringComparison.Ordinal)) return null;

            int hash = target.IndexOf('#');
            string file = hash < 0 ? target : target.Substring(0, hash);
            file = file.Substring(file.LastIndexOf('/') + 1);
            return file.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? Find(file.Substring(0, file.Length - 3)) : null;
        }
    }
}
