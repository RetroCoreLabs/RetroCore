//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// The help of one machine: the chapters it has, and the blocks of each.
    /// </summary>
    /// <remarks>
    /// Made from the machine's class, so the machine need not run. With a running machine the generated
    /// chapter also lists its keys.
    /// </remarks>
    public sealed class MachineHelp
    {
        private readonly Type _machineType;

        private readonly MachineBase? _machine;

        private readonly List<MachineHelpChapter> _chapters = new List<MachineHelpChapter>();

        /// <summary>
        /// Initializes a new instance of the <see cref="MachineHelp"/> class.
        /// </summary>
        /// <param name="machineType">The machine's class.</param>
        /// <param name="machine">The running machine, or <see langword="null"/>. One of another class is not used.</param>
        public MachineHelp(Type machineType, MachineBase? machine = null)
        {
            _machineType = machineType ?? throw new ArgumentNullException(nameof(machineType));
            _machine = machine != null && machine.GetType() == machineType ? machine : null;
            string? name = machineType.GetCustomAttribute<MachineAttribute>()?.DisplayName;
            Name = string.IsNullOrWhiteSpace(name) ? machineType.Name : name;

            IReadOnlyList<MachineHelpChapter> all = MachineHelpChapters.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (IsThere(all[i])) _chapters.Add(all[i]);
            }
        }

        /// <summary>
        /// Gets the machine's name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the chapters this machine has, in order. "About this machine" is always the first.
        /// </summary>
        public IReadOnlyList<MachineHelpChapter> Chapters
        {
            get { return _chapters; }
        }

        /// <summary>
        /// Gets the blocks of a chapter.
        /// </summary>
        /// <param name="chapter">The chapter.</param>
        /// <returns>The blocks, the heading first; empty when this machine does not have the chapter.</returns>
        public IReadOnlyList<HelpBlock> Read(MachineHelpChapter chapter)
        {
            if (!_chapters.Contains(chapter)) return Array.Empty<HelpBlock>();
            if (chapter == MachineHelpChapters.Reference)
            {
                List<HelpBlock> reference = MachineHelpReference.Build(_machineType, _machine);
                reference.Insert(0, HelpBlock.MakeHeading(1, chapter.Title));
                return reference;
            }

            string? written = MachineHelpText.TryRead(_machineType, chapter.Key);
            return chapter == MachineHelpChapters.About && written == null ? AboutFromMetadata() : HelpMarkdownReader.Read(written!);
        }

        /// <summary>
        /// Gives a chapter, or every chapter, as plain text.
        /// </summary>
        /// <param name="chapter">The chapter, or <see langword="null"/> for all of them.</param>
        /// <returns>The text, its lines ended as the operating system does.</returns>
        public string ToPlainText(MachineHelpChapter? chapter)
        {
            string id = _machineType.GetCustomAttribute<MachineAttribute>()?.Id ?? string.Empty;
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < _chapters.Count; i++)
            {
                if (chapter != null && _chapters[i] != chapter) continue;
                if (text.Length > 0) text.AppendLine();
                IReadOnlyList<string> lines = HelpConsoleText.Write(Read(_chapters[i]), id);
                for (int l = 0; l < lines.Count; l++)
                {
                    text.AppendLine(lines[l]);
                }
            }

            return text.ToString();
        }

        private bool IsThere(MachineHelpChapter chapter)
        {
            if (chapter == MachineHelpChapters.About) return true;
            if (chapter == MachineHelpChapters.Reference) return MachineHelpReference.Build(_machineType, _machine).Count > 0;
            return MachineHelpText.TryRead(_machineType, chapter.Key) != null;
        }

        private IReadOnlyList<HelpBlock> AboutFromMetadata()
        {
            List<HelpBlock> blocks = new List<HelpBlock> { HelpBlock.MakeHeading(1, Name) };
            MachineAttribute? machine = _machineType.GetCustomAttribute<MachineAttribute>();
            if (!string.IsNullOrWhiteSpace(machine?.Description)) blocks.Add(HelpBlock.MakeParagraph(machine.Description));
            return blocks;
        }
    }
}
