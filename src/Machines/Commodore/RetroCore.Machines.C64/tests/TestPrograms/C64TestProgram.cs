//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RetroCore.Machines.C64.Tests.TestPrograms
{
    /// <summary>
    /// One line of the test program list: which program to run, how it reports, and what it needs.
    /// </summary>
    /// <remarks>
    /// A line is <c>folder,program,type,cycle limit,options...</c>. The format is described in
    /// <c>testprogs/testbench/readme.txt</c> of the collection.
    /// </remarks>
    public sealed class C64TestProgram
    {
        // How a comment in the list asks for a real LOAD: the program looks at what LOAD leaves behind.
        private const string LoadComment = "comment:load the test using \"";

        // Hardware an option asks for that C64Machine does not have. The machine is a PAL C64 with
        // a 6569 or 8565, two 6526 (the first version, interrupt one cycle later than the 6526A) and a 6581.
        private static readonly string[] MissingHardware =
        {
            "vicii-ntsc", "vicii-ntscold", "vicii-drean", "cia-new", "sid-new",
            "reu", "geo512k", "plus60k", "plus256k", "dqbb", "ramcart", "isepic",
            "mountp64:",
        };

        private C64TestProgram(string root, string folder, string program, bool isPicture, long cycleLimit)
        {
            Folder = folder;
            Program = program;
            IsPicture = isPicture;
            CycleLimit = cycleLimit;
            FolderPath = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
        }

        /// <summary>Gets the folder inside the collection, such as <c>VICII/spritesteal</c>.</summary>
        public string Folder { get; }

        /// <summary>Gets the full path of <see cref="Folder"/>.</summary>
        public string FolderPath { get; }

        /// <summary>Gets the program file name; empty when the cartridge itself is the test.</summary>
        public string Program { get; }

        /// <summary>Gets a value indicating whether the picture decides, not the exit code.</summary>
        public bool IsPicture { get; }

        /// <summary>Gets the number of cycles after power-on at which the program counts as hung.</summary>
        public long CycleLimit { get; }

        /// <summary>Gets the disk image to put in drive 8, or empty.</summary>
        public string Disk { get; private set; } = string.Empty;

        /// <summary>Gets the cartridge image to insert, or empty.</summary>
        public string Cartridge { get; private set; } = string.Empty;

        /// <summary>Gets the name to LOAD the program by from drive 8; empty when it is put into memory.</summary>
        public string LoadName { get; private set; } = string.Empty;

        /// <summary>Gets a value indicating whether real hardware reports a failure here.</summary>
        public bool ExpectsError { get; private set; }

        /// <summary>Gets a value indicating whether real hardware never finishes this program.</summary>
        public bool ExpectsTimeout { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the program tests the 1541 itself, and so needs one that runs its
        /// own ROM.
        /// </summary>
        public bool TestsTheDrive { get; private set; }

        /// <summary>Gets a value indicating whether the program is for the later video chip, the 8565.</summary>
        public bool NeedsLaterVideoChip { get; private set; }

        /// <summary>Gets the option naming hardware the machine lacks, or empty when it can run.</summary>
        public string Missing { get; private set; } = string.Empty;

        /// <summary>Gets the name the test is shown and filtered by.</summary>
        public string Name
        {
            get
            {
                string name = Folder + "/" + (Program.Length > 0 ? Program : Cartridge);
                // The same program is listed once per cartridge or disk; keep the names apart.
                if (Program.Length > 0 && Cartridge.Length > 0) name += "+" + Cartridge;
                if (Disk.Length > 0) name += "+" + Disk;
                // Some programs are listed twice, once for the exit code and once for the picture.
                if (IsPicture) name += " (picture)";
                // And some for each of the two video chips.
                if (NeedsLaterVideoChip) name += " (8565)";
                return name;
            }
        }

        /// <summary>Gets the reference picture, or null when the collection has none for the video chip.</summary>
        public string? ReferencePicture
        {
            get
            {
                string stem = Path.Combine(FolderPath, "references", Program.Length > 0 ? Program : Cartridge);
                // A picture made for this exact chip wins over the general one.
                string exact = stem + (NeedsLaterVideoChip ? "-8565.png" : "-6569.png");
                if (File.Exists(exact)) return exact;
                return File.Exists(stem + ".png") ? stem + ".png" : null;
            }
        }

        /// <summary>
        /// Reads the list, leaving out the programs a person has to judge.
        /// </summary>
        /// <param name="root">
        /// The folder <c>get-test-programs.sh</c> filled.
        /// </param>
        /// <returns>
        /// The programs in list order, including those with <see cref="Missing"/> set.
        /// </returns>
        public static List<C64TestProgram> ReadList(string root)
        {
            List<C64TestProgram> programs = new List<C64TestProgram>();
            string[] lines = File.ReadAllLines(Path.Combine(root, "testbench", "c64-testlist.in"));
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(',');
                if (lines[i].StartsWith('#') || parts.Length < 4) continue;
                bool isPicture = parts[2] == "screenshot";
                if (!isPicture && parts[2] != "exitcode") continue;

                // Folders are given relative to testprogs/testbench.
                string folder = parts[0].TrimEnd('/');
                folder = folder.StartsWith("../", StringComparison.Ordinal)
                    ? folder.Substring(3)
                    : "testbench/" + (folder.StartsWith("./", StringComparison.Ordinal) ? folder.Substring(2) : folder);

                C64TestProgram program = new C64TestProgram(root, folder, parts[1], isPicture,
                    long.Parse(parts[3], CultureInfo.InvariantCulture));
                program.TestsTheDrive = folder.StartsWith("drive/", StringComparison.Ordinal);
                for (int p = 4; p < parts.Length; p++) program.ApplyOption(parts[p].Trim());
                programs.Add(program);
            }
            return programs;
        }

        private void ApplyOption(string option)
        {
            for (int i = 0; i < MissingHardware.Length; i++)
            {
                if (option.StartsWith(MissingHardware[i], StringComparison.Ordinal))
                {
                    Missing = option;
                    return;
                }
            }

            if (option == "vicii-new") NeedsLaterVideoChip = true;
            else if (option == "expect:error") ExpectsError = true;
            else if (option == "expect:timeout") ExpectsTimeout = true;
            else if (option.StartsWith(LoadComment, StringComparison.Ordinal))
            {
                int end = option.IndexOf('"', LoadComment.Length);
                LoadName = option.Substring(LoadComment.Length, end - LoadComment.Length);
            }
            else if (option.StartsWith("mountcrt:", StringComparison.Ordinal)) Cartridge = option.Substring(9);
            else if (option.StartsWith("mountd", StringComparison.Ordinal) || option.StartsWith("mountg64:", StringComparison.Ordinal)) Disk = option.Substring(option.IndexOf(':') + 1);
        }
    }
}
