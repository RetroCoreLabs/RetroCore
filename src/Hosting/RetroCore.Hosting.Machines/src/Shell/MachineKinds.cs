//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// Decides a machine's family from what its own machine attribute says: its tags, and for the
    /// Norsk Data machines its maker. No machine id is named here, so a new machine gets its family
    /// from its tags without a change in any host.
    /// </summary>
    /// <remarks>
    /// The rules run in this order and the first that fits wins, because some machines carry more
    /// than one of the words (the TDV 2215 terminal is tagged "norsk-data" too):
    /// <list type="number">
    /// <item><description>tag "terminal": <see cref="MachineKind.Terminal"/>;</description></item>
    /// <item><description>tag "mainframe": <see cref="MachineKind.Mainframe"/>;</description></item>
    /// <item><description>tag "games-console" or "console": <see cref="MachineKind.GamesConsole"/>;</description></item>
    /// <item><description>tag "workstation": <see cref="MachineKind.Workstation"/>;</description></item>
    /// <item><description>tag "macintosh" or "mac": <see cref="MachineKind.Mac"/>;</description></item>
    /// <item><description>tag "pc": <see cref="MachineKind.PersonalComputer"/>;</description></item>
    /// <item><description>tag "minicomputer", "nd" or "norsk-data", or the maker "Norsk Data": <see cref="MachineKind.Minicomputer"/>;</description></item>
    /// <item><description>tag "home-computer", "micro", "8-bit" or "laptop": <see cref="MachineKind.HomeComputer"/>;</description></item>
    /// <item><description>anything else: <see cref="MachineKind.OtherMachine"/>.</description></item>
    /// </list>
    /// Tags are compared without regard to case. <c>ui.machines.kinds</c> prints the answer for
    /// every machine in both hosts.
    /// </remarks>
    public static class MachineKinds
    {
        /// <summary>The maker name of the Norsk Data machines.</summary>
        private const string NorskData = "Norsk Data";

        /// <summary>
        /// The family of a machine.
        /// </summary>
        /// <param name="entry">The machine.</param>
        /// <returns>Its family; <see cref="MachineKind.OtherMachine"/> when nothing fits.</returns>
        public static MachineKind Of(MachineCatalogueEntry entry)
        {
            IReadOnlyList<string> tags = entry.Tags;
            if (Has(tags, "terminal")) return MachineKind.Terminal;
            if (Has(tags, "mainframe")) return MachineKind.Mainframe;
            if (Has(tags, "games-console") || Has(tags, "console")) return MachineKind.GamesConsole;
            if (Has(tags, "workstation")) return MachineKind.Workstation;
            if (Has(tags, "macintosh") || Has(tags, "mac")) return MachineKind.Mac;
            if (Has(tags, "pc")) return MachineKind.PersonalComputer;
            if (Has(tags, "minicomputer") || Has(tags, "nd") || Has(tags, "norsk-data")
                || string.Equals(entry.Vendor, NorskData, StringComparison.OrdinalIgnoreCase))
            {
                return MachineKind.Minicomputer;
            }

            if (Has(tags, "home-computer") || Has(tags, "micro") || Has(tags, "8-bit") || Has(tags, "laptop"))
            {
                return MachineKind.HomeComputer;
            }

            return MachineKind.OtherMachine;
        }

        /// <summary>
        /// The words for a family, as <c>ui.machines.kinds</c> prints them.
        /// </summary>
        /// <param name="kind">The family.</param>
        /// <returns>"home computer", "mainframe" and so on.</returns>
        public static string Label(MachineKind kind)
        {
            switch (kind)
            {
                case MachineKind.HomeComputer: return "home computer";
                case MachineKind.PersonalComputer: return "personal computer";
                case MachineKind.Mac: return "Mac";
                case MachineKind.Workstation: return "workstation";
                case MachineKind.Minicomputer: return "minicomputer";
                case MachineKind.Mainframe: return "mainframe";
                case MachineKind.Terminal: return "terminal";
                case MachineKind.GamesConsole: return "games console";
                default: return "other machine";
            }
        }

        /// <summary>Whether a tag list holds a word, case not counted.</summary>
        /// <param name="tags">The tags.</param>
        /// <param name="word">The word.</param>
        /// <returns>True when it does.</returns>
        private static bool Has(IReadOnlyList<string> tags, string word)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i], word, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }
    }
}
