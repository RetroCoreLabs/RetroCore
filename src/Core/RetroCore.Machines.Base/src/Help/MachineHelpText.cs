//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// Reads the written help of a machine out of its package.
    /// </summary>
    /// <remarks>
    /// The files are embedded resources, so they are inside the one exe file and cannot get lost. They hold
    /// only what the machine does not state itself; ROMs, folders, options and keys come from
    /// <see cref="MachineHelpReference"/>.
    /// </remarks>
    public static class MachineHelpText
    {
        /// <summary>
        /// The start of the resource names, as the project files give them in <c>LogicalName</c>.
        /// </summary>
        public const string ResourcePrefix = "MachineHelp/";

        /// <summary>
        /// Gets the help sets a machine names.
        /// </summary>
        /// <param name="machineType">The machine's class.</param>
        /// <returns>The sets; empty when the machine names none.</returns>
        public static IReadOnlyList<string> SetsOf(Type? machineType)
        {
            return machineType?.GetCustomAttribute<MachineHelpAttribute>()?.Sets ?? Array.Empty<string>();
        }

        /// <summary>
        /// Reads one file of a help set as it is written, with its marks.
        /// </summary>
        /// <param name="machineType">The machine's class; the file is looked for in its package.</param>
        /// <param name="set">The help set.</param>
        /// <param name="chapterKey">The chapter.</param>
        /// <returns>The text, or <see langword="null"/> when the set has no such chapter.</returns>
        public static string? ReadFile(Type machineType, string set, string chapterKey)
        {
            using Stream? stream = machineType.Assembly.GetManifestResourceStream(ResourcePrefix + set + "/" + chapterKey + ".md");
            if (stream == null) return null;
            using StreamReader reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        /// <summary>
        /// Reads one written chapter, put together from the machine's sets and fitted to the machine.
        /// </summary>
        /// <param name="machineType">The machine's class.</param>
        /// <param name="chapterKey">The chapter.</param>
        /// <returns>The Markdown, or <see langword="null"/> when the machine has no such written chapter.</returns>
        public static string? TryRead(Type? machineType, string chapterKey)
        {
            if (machineType == null) return null;
            IReadOnlyList<string> sets = SetsOf(machineType);
            StringBuilder? text = null;
            for (int i = 0; i < sets.Count; i++)
            {
                string? file = ReadFile(machineType, sets[i], chapterKey);
                if (file == null) continue;
                string own = MachineHelpMarks.Apply(file, machineType);

                // A chapter whose text is all for other machines is not there for this one.
                if (string.IsNullOrWhiteSpace(own)) continue;
                text = text == null ? new StringBuilder() : text.Append('\n');
                text.Append(own.Trim()).Append('\n');
            }

            return text?.ToString();
        }

        /// <summary>
        /// Reads every written chapter of a machine.
        /// </summary>
        /// <param name="machineType">The machine's class.</param>
        /// <returns>The Markdown, or <see langword="null"/> when the machine has no written help.</returns>
        public static string? TryRead(Type? machineType)
        {
            StringBuilder? all = null;
            IReadOnlyList<MachineHelpChapter> chapters = MachineHelpChapters.All;
            for (int i = 0; i < chapters.Count; i++)
            {
                string? text = TryRead(machineType, chapters[i].Key);
                if (text == null) continue;
                all = all == null ? new StringBuilder() : all.Append('\n');
                all.Append(text);
            }

            return all?.ToString();
        }

        /// <summary>
        /// Says whether a machine has written help.
        /// </summary>
        /// <param name="machineType">The machine's class.</param>
        /// <returns><see langword="true"/> when it has at least one written chapter.</returns>
        public static bool Has(Type? machineType)
        {
            return TryRead(machineType) != null;
        }
    }
}
