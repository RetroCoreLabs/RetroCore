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
    /// Sorts the test programs into three sets, each with its own test category: those that pass,
    /// those that do not pass yet, and those whose reference picture is wrong in a few dots.
    /// </summary>
    /// <remarks>
    /// The last two are the lists <c>failing-programs.tsv</c> and <c>wrong-pictures.tsv</c> in this
    /// folder. A program in neither list belongs to the first set. Two more lists say how a program is
    /// started: <c>start-delays.tsv</c> holds those whose result depends on when they are started, and
    /// <c>real-drives.tsv</c> those that need a disk drive with its own processor.
    /// </remarks>
    public sealed class C64ProgramLists
    {
        /// <summary>Category of the programs that pass.</summary>
        public const string Passing = "C64ProgramsPassing";

        /// <summary>Category of the programs that do not pass yet.</summary>
        public const string Failing = "C64ProgramsFailing";

        /// <summary>Category of the programs whose reference picture is wrong in a few dots.</summary>
        public const string WrongPicture = "C64ProgramsWrongPicture";

        private readonly HashSet<string> _failing = new HashSet<string>();
        private readonly Dictionary<string, long> _delays = new Dictionary<string, long>();
        private readonly Dictionary<string, string> _drives = new Dictionary<string, string>();
        private readonly Dictionary<string, List<DotRange>> _wrong = new Dictionary<string, List<DotRange>>();

        /// <summary>
        /// Reads the lists.
        /// </summary>
        /// <param name="folder">
        /// The folder that holds them.
        /// </param>
        /// <exception cref="InvalidDataException">
        /// Thrown when a line has no reason, or a program is in both lists.
        /// </exception>
        public C64ProgramLists(string folder)
        {
            List<string[]> failing = ReadRows(Path.Combine(folder, "failing-programs.tsv"), 2);
            for (int i = 0; i < failing.Count; i++) _failing.Add(failing[i][0]);

            List<string[]> wrong = ReadRows(Path.Combine(folder, "wrong-pictures.tsv"), 5);
            for (int i = 0; i < wrong.Count; i++)
            {
                string name = wrong[i][0];
                if (_failing.Contains(name)) throw new InvalidDataException(name + " is in both lists");
                if (!_wrong.TryGetValue(name, out List<DotRange>? ranges))
                {
                    ranges = new List<DotRange>();
                    _wrong.Add(name, ranges);
                }
                // One line, or the first and the last of some lines: 172-178.
                string[] lines = wrong[i][1].Split('-');
                int last = Number(lines[lines.Length - 1]);
                for (int line = Number(lines[0]); line <= last; line++)
                {
                    ranges.Add(new DotRange(line, Number(wrong[i][2]), Number(wrong[i][3])));
                }
            }

            List<string[]> delays = ReadRows(Path.Combine(folder, "start-delays.tsv"), 3);
            for (int i = 0; i < delays.Count; i++) _delays.Add(delays[i][0], Number(delays[i][1]));

            List<string[]> drives = ReadRows(Path.Combine(folder, "real-drives.tsv"), 3);
            for (int i = 0; i < drives.Count; i++) _drives.Add(drives[i][0], drives[i][1]);
        }

        /// <summary>
        /// Gives the category of a program.
        /// </summary>
        /// <param name="name">
        /// The program's test name.
        /// </param>
        /// <returns>
        /// One of the three category names.
        /// </returns>
        public string CategoryOf(string name)
        {
            if (_failing.Contains(name)) return Failing;
            return _wrong.ContainsKey(name) ? WrongPicture : Passing;
        }

        /// <summary>
        /// Gives the dots of the reference picture that are proven wrong and not compared.
        /// </summary>
        /// <param name="name">
        /// The program's test name.
        /// </param>
        /// <returns>
        /// The dots; none for most programs.
        /// </returns>
        public IReadOnlyList<DotRange> WrongDotsOf(string name)
            => _wrong.TryGetValue(name, out List<DotRange>? ranges) ? ranges : Array.Empty<DotRange>();

        /// <summary>
        /// Gives how long to wait at the BASIC prompt before a program is started.
        /// </summary>
        /// <param name="name">
        /// The program's test name.
        /// </param>
        /// <returns>
        /// The wait in cycles; 0 for most programs.
        /// </returns>
        public long StartDelayOf(string name) => _delays.TryGetValue(name, out long cycles) ? cycles : 0;

        /// <summary>
        /// Gives the drive that runs its own ROM a program needs as device 8.
        /// </summary>
        /// <param name="name">
        /// The program's test name.
        /// </param>
        /// <returns>
        /// The device kind (<c>IecDeviceFactory</c>); empty for most programs, which use the built-in drive.
        /// </returns>
        public string RealDriveOf(string name) => _drives.TryGetValue(name, out string? kind) ? kind : string.Empty;

        /// <summary>
        /// Gives the names in the lists.
        /// </summary>
        /// <returns>
        /// The names, those that fail first.
        /// </returns>
        public List<string> Names()
        {
            List<string> names = new List<string>(_failing);
            names.AddRange(_wrong.Keys);
            names.AddRange(_delays.Keys);
            names.AddRange(_drives.Keys);
            return names;
        }

        private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

        private static List<string[]> ReadRows(string path, int columns)
        {
            List<string[]> rows = new List<string[]>();
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0 || lines[i][0] == '#') continue;
                string[] row = lines[i].Split('\t');
                if (row.Length != columns || row[columns - 1].Trim().Length == 0)
                    throw new InvalidDataException(Path.GetFileName(path) + " line " + (i + 1) + ": " + columns + " columns expected, the last one with a reason");
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>Some dots of one line of a picture.</summary>
        /// <param name="Line">The line, from 0.</param>
        /// <param name="First">The first dot, from 0.</param>
        /// <param name="Last">The last dot.</param>
        public readonly record struct DotRange(int Line, int First, int Last);
    }
}
