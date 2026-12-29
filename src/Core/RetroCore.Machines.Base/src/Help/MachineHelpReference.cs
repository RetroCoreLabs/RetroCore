//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// Makes the chapter "ROMs, folders, options and keys" from what a machine states about itself.
    /// </summary>
    /// <remarks>
    /// Generated and not written, so each of these facts is in one place: the machine's attributes and its
    /// keyboard layout.
    /// </remarks>
    internal static class MachineHelpReference
    {
        // A label of one character is a letter, a digit or a sign, which everybody finds. A longer one names a
        // key of this machine: RUN/STOP, C=, RESTORE.
        private const int ShortestKeyName = 2;

        private const string RomFolder = "ROMs";

        /// <summary>
        /// Makes the chapter.
        /// </summary>
        /// <param name="machineType">The machine's class.</param>
        /// <param name="machine">The running machine, or <see langword="null"/>: the keys are left out then.</param>
        /// <returns>The blocks without the chapter's heading; empty when the machine states nothing.</returns>
        public static List<HelpBlock> Build(Type machineType, MachineBase? machine)
        {
            List<HelpBlock> blocks = new List<HelpBlock>();
            AddRoms(blocks, machineType);
            AddFolders(blocks, machineType);
            AddOptions(blocks, machineType);
            AddKeys(blocks, machineType, machine);
            return blocks;
        }

        /// <summary>
        /// Writes the ROM files of a machine as a Markdown list: name, what it is, size and MD5.
        /// </summary>
        /// <param name="machineType">The machine.</param>
        /// <returns>The list, or an empty string when the machine names no ROM file.</returns>
        internal static string RomList(Type machineType)
        {
            MachineRomAttribute[] roms = (MachineRomAttribute[])machineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            StringBuilder list = new StringBuilder();
            for (int i = 0; i < roms.Length; i++)
            {
                // The file names are looked for in this order. The sizes and the sums are lists of what is
                // accepted and do not belong to one file name each (MachineRomAttribute).
                string[] files = roms[i].Files ?? Array.Empty<string>();
                if (files.Length == 0) continue;
                list.Append("- `").AppendJoin("` or `", files).Append('`');
                if (!roms[i].Required) list.Append(", not required");
                if (!string.IsNullOrEmpty(roms[i].Description)) list.Append(": ").Append(roms[i].Description);
                string accepted = Facts(roms[i].Sizes ?? Array.Empty<int>(), roms[i].Md5 ?? Array.Empty<string>());
                string tested = Facts(
                    roms[i].TestedSize > 0 ? new[] { roms[i].TestedSize } : Array.Empty<int>(),
                    string.IsNullOrEmpty(roms[i].TestedMd5) ? Array.Empty<string>() : new[] { roms[i].TestedMd5 });
                // With sums only those very files are accepted; with a size alone any file of that size is.
                int sums = roms[i].Md5 == null ? 0 : roms[i].Md5.Length;
                if (accepted.Length > 0) list.Append(sums == 0 ? " Size: " : sums == 1 ? " Only this file is taken: " : " Only these files are taken: ").Append(accepted).Append('.');
                if (tested.Length > 0) list.Append(" Tested with: ").Append(tested).Append('.');
                list.Append('\n');
            }

            return list.ToString();
        }

        private static string Facts(int[] sizes, string[] sums)
        {
            StringBuilder facts = new StringBuilder();
            for (int i = 0; i < sizes.Length; i++)
            {
                facts.Append(i == 0 ? string.Empty : " or ").Append(sizes[i].ToString("N0", CultureInfo.InvariantCulture));
            }

            if (sizes.Length > 0) facts.Append(" bytes");
            if (sums.Length > 0) facts.Append(facts.Length > 0 ? ", " : string.Empty).Append("MD5 `").AppendJoin("` or `", sums).Append('`');
            return facts.ToString();
        }

        private static void AddRoms(List<HelpBlock> blocks, Type machineType)
        {
            string list = RomList(machineType);
            if (list.Length == 0) return;
            blocks.Add(HelpBlock.MakeHeading(2, "ROM files"));
            blocks.AddRange(HelpMarkdownReader.Read(list));
        }

        private static void AddFolders(List<HelpBlock> blocks, Type machineType)
        {
            MediaDirectoryAttribute[] media = MediaDirectoryAttribute.ForMachine(machineType);
            string? folder = machineType.GetCustomAttribute<MachineAttribute>()?.FolderName;
            if (media.Length == 0 || string.IsNullOrEmpty(folder)) return;

            List<IReadOnlyList<IReadOnlyList<HelpInline>>> rows = new List<IReadOnlyList<IReadOnlyList<HelpInline>>>();
            rows.Add(Row(HelpBlock.Plain("Folder"), "What goes there"));
            for (int i = 0; i < media.Length; i++)
            {
                rows.Add(Row(Code(MachineHelpMarks.FolderText(folder, FolderOf(media[i]))), media[i].Description ?? string.Empty));
            }

            blocks.Add(HelpBlock.MakeHeading(2, "Where this machine keeps its files"));
            blocks.Add(HelpBlock.MakeParagraph("These folders are in the RetroCore data folder."));
            blocks.Add(HelpBlock.MakeTable(rows));
        }

        // The ROM folder stands beside the Media folder and always has this name (RetroCorePaths.GetMachineRomsRoot).
        private static string FolderOf(MediaDirectoryAttribute media)
        {
            if (media.MediaType == MachineMediaType.Firmware) return RomFolder;
            return "Media/" + (string.IsNullOrEmpty(media.SubPath) ? media.MediaType.ToString() : media.SubPath);
        }

        private static void AddOptions(List<HelpBlock> blocks, Type machineType)
        {
            // Through the parser, so the options from an interface the machine implements are listed too.
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machineType);
            if (options.Count == 0) return;

            // One heading for each, not a table: some descriptions are many lines long.
            blocks.Add(HelpBlock.MakeHeading(2, "Options"));
            for (int i = 0; i < options.Count; i++)
            {
                blocks.Add(HelpBlock.MakeHeading(3, options[i].Name));
                string values = string.IsNullOrEmpty(options[i].Values) ? string.Empty : "Values: " + options[i].Values.Replace("|", ", ") + ".";
                string standard = string.IsNullOrEmpty(options[i].Default) ? string.Empty : "Default: " + options[i].Default + ".";
                string facts = (values + " " + standard).Trim();
                if (facts.Length > 0) blocks.Add(HelpBlock.MakeParagraph(facts));
                if (!string.IsNullOrEmpty(options[i].Description)) blocks.Add(HelpBlock.MakeParagraph(options[i].Description));
            }
        }

        private static void AddKeys(List<HelpBlock> blocks, Type machineType, MachineBase? machine)
        {
            string[] hints = machineType.GetCustomAttribute<MachineAttribute>()?.KeyHints ?? Array.Empty<string>();
            List<IReadOnlyList<IReadOnlyList<HelpInline>>> rows = KeyRows(machine);
            bool hasLayout = typeof(IVirtualKeyboardMachine).IsAssignableFrom(machineType);
            if (hints.Length == 0 && rows.Count == 0 && !hasLayout) return;

            blocks.Add(HelpBlock.MakeHeading(2, "Named keys"));
            for (int i = 0; i < hints.Length; i++)
            {
                blocks.Add(HelpBlock.MakeListItem(0, string.Empty, HelpBlock.Plain(hints[i])));
            }

            if (rows.Count > 0)
            {
                rows.Insert(0, Row(HelpBlock.Plain("Key of the machine"), "Key of the PC"));
                blocks.Add(HelpBlock.MakeTable(rows));
            }
            else if (hasLayout && machine == null)
            {
                blocks.Add(HelpBlock.MakeParagraph("Start the machine to see which PC key each of its named keys is on."));
            }
        }

        private static List<IReadOnlyList<IReadOnlyList<HelpInline>>> KeyRows(MachineBase? machine)
        {
            List<IReadOnlyList<IReadOnlyList<HelpInline>>> rows = new List<IReadOnlyList<IReadOnlyList<HelpInline>>>();
            KeyboardLayout? layout = (machine as IVirtualKeyboardMachine)?.GetKeyboardLayout();
            if (layout?.Sections == null) return rows;
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    string label = keys[k].Legends.Count == 0 ? string.Empty : keys[k].Legends[0].Text ?? string.Empty;
                    HostKey host = HostKeyOf(keys[k]);
                    if (label.Length >= ShortestKeyName && host != HostKey.None) rows.Add(Row(HelpBlock.Plain(label), host.ToString()));
                }
            }

            return rows;
        }

        private static HostKey HostKeyOf(KeyDefinition key)
        {
            for (int i = 0; i < key.Outputs.Count; i++)
            {
                if (key.Outputs[i].Key != HostKey.None) return key.Outputs[i].Key;
            }

            return HostKey.None;
        }

        private static IReadOnlyList<HelpInline> Code(string text)
        {
            return new[] { new HelpInline(HelpInlineKind.Code, text) };
        }

        private static IReadOnlyList<IReadOnlyList<HelpInline>> Row(IReadOnlyList<HelpInline> first, params string[] rest)
        {
            List<IReadOnlyList<HelpInline>> cells = new List<IReadOnlyList<HelpInline>>(rest.Length + 1);
            cells.Add(first);
            for (int i = 0; i < rest.Length; i++)
            {
                cells.Add(HelpBlock.Plain(rest[i] ?? string.Empty));
            }

            return cells;
        }
    }
}
