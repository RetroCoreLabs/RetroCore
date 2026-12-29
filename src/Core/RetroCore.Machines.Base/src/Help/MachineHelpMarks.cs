//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// Fits a help text that several machines share to one of them.
    /// </summary>
    /// <remarks>
    /// The marks are HTML comments, which GitHub does not show, so the same file reads well there:
    /// <c>src/docs/architecture/machine-help.md</c> lists them.
    /// </remarks>
    public static class MachineHelpMarks
    {
        private const string CommentEnd = "-->";
        private const string FieldStart = "<!--=";
        private const string FieldEnd = "<!--/-->";
        private const string OnlyStart = "<!--only:";
        private const string BlockEnd = "<!--end-->";
        private const string FolderField = "folder:";
        private const string RomsStart = "<!--=roms-->";

        /// <summary>
        /// Leaves out what is for other machines, and puts this machine's own names in.
        /// </summary>
        /// <param name="markdown">The text of a help file.</param>
        /// <param name="machineType">The machine.</param>
        /// <returns>The Markdown for this machine.</returns>
        public static string Apply(string markdown, Type machineType)
        {
            string id = machineType.GetCustomAttribute<MachineAttribute>()?.Id ?? string.Empty;
            string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            StringBuilder result = new StringBuilder(markdown.Length);
            bool isCode = false;
            bool isForOthers = false;
            bool isReplaced = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                if (isReplaced)
                {
                    isReplaced = trimmed != FieldEnd;
                    continue;
                }

                if (!isCode && trimmed == BlockEnd)
                {
                    isForOthers = false;
                    continue;
                }

                // The end mark of a list the machine does not have.
                if (!isCode && trimmed == FieldEnd) continue;

                int only = isCode ? -1 : line.IndexOf(OnlyStart, StringComparison.Ordinal);
                bool isForThis = only < 0 || Names(line, only, id);
                if (only >= 0 && trimmed.StartsWith(OnlyStart, StringComparison.Ordinal))
                {
                    // Alone on its line: it holds until the end mark.
                    isForOthers = !isForThis;
                    continue;
                }

                if (isForOthers || !isForThis) continue;
                if (!isCode && trimmed == RomsStart)
                {
                    // A whole paragraph: GitHub shows what is written, the program the list from the metadata.
                    string roms = MachineHelpReference.RomList(machineType);
                    result.Append(roms);
                    isReplaced = roms.Length > 0;
                    continue;
                }

                if (HelpMarkdownReader.IsFence(trimmed)) isCode = !isCode;
                result.Append(isCode ? line : FillFields(line, machineType)).Append('\n');
            }

            return result.ToString();
        }

        /// <summary>
        /// Gives the text of a field for a machine.
        /// </summary>
        /// <param name="field">"name", "id", "start", "rom", or "folder:" with a sub-folder.</param>
        /// <param name="machineType">The machine.</param>
        /// <returns>The text, or <see langword="null"/> when there is no such field or the machine does not state it.</returns>
        public static string? Field(string field, Type machineType)
        {
            MachineAttribute? machine = machineType.GetCustomAttribute<MachineAttribute>();
            if (machine == null) return null;
            if (field.StartsWith(FolderField, StringComparison.Ordinal))
            {
                return FolderText(machine.FolderName, field.Substring(FolderField.Length));
            }

            switch (field)
            {
                case "name":
                    return Stated(machine.DisplayName);
                case "id":
                    return Stated(machine.Id);
                case "start":
                    return string.IsNullOrWhiteSpace(machine.Id) ? null : "machine.start " + machine.Id;
                case "rom":
                    return FirstRom(machineType);
                default:
                    return null;
            }
        }

        /// <summary>
        /// A folder of a machine as the help writes it, below the data folder.
        /// </summary>
        /// <param name="machineFolder">The machine's folder name.</param>
        /// <param name="sub">The folder below it, or empty.</param>
        /// <returns>The path with forward slashes, such as "Machines/Sun4m/ROMs".</returns>
        internal static string FolderText(string machineFolder, string sub)
        {
            string path = "Machines/" + machineFolder;
            return sub.Length == 0 ? path : path + "/" + sub.Replace('\\', '/');
        }

        private static string? Stated(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        private static string? FirstRom(Type machineType)
        {
            MachineRomAttribute[] roms = (MachineRomAttribute[])machineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            for (int i = 0; i < roms.Length; i++)
            {
                if (roms[i].Required && roms[i].Files != null && roms[i].Files.Length > 0) return roms[i].Files[0];
            }

            return null;
        }

        // Whether the list of ids in an "only" mark has this machine's.
        private static bool Names(string line, int at, string id)
        {
            int start = at + OnlyStart.Length;
            int end = line.IndexOf(CommentEnd, start, StringComparison.Ordinal);
            if (end < 0) return true;
            string[] ids = line.Substring(start, end - start).Split(',');
            for (int i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i].Trim(), id, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private static string FillFields(string line, Type machineType)
        {
            int at = line.IndexOf(FieldStart, StringComparison.Ordinal);
            while (at >= 0)
            {
                int nameEnd = line.IndexOf(CommentEnd, at, StringComparison.Ordinal);
                int close = nameEnd < 0 ? -1 : line.IndexOf(FieldEnd, nameEnd, StringComparison.Ordinal);
                if (close < 0) return line;

                string field = line.Substring(at + FieldStart.Length, nameEnd - at - FieldStart.Length).Trim();
                string written = line.Substring(nameEnd + CommentEnd.Length, close - nameEnd - CommentEnd.Length);
                string? own = Field(field, machineType);
                string text = own == null ? written : written.StartsWith('`') ? "`" + own + "`" : own;
                line = line.Substring(0, at) + text + line.Substring(close + FieldEnd.Length);
                at = line.IndexOf(FieldStart, at + text.Length, StringComparison.Ordinal);
            }

            return line;
        }
    }
}
