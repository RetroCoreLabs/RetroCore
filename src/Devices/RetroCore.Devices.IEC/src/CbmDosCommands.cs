//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The file commands a program sends to a Commodore drive on channel 15, carried out on a
    /// disk image: scratch (S), rename (R), copy (C), new (N), validate (V) and initialize (I).
    /// </summary>
    /// <remarks>
    /// Every answer here was measured on 2026-12-28 with the same commands on the real drive
    /// programs: 1541 ROM 251968-03, 1571 ROM 310654-05 and 1581 ROM 318045-02. The commands and
    /// their answers are the table of <c>BuiltInDriveCommandTests</c>, which can also be run on
    /// the ROMs. The 1541 and the 1571 answer the same.
    ///
    /// Not carried out: copying a relative file or a 1581 partition (answer 64), and memory and
    /// block commands.
    /// </remarks>
    internal sealed class CbmDosCommands
    {
        private const string SyntaxError = "30,SYNTAX ERROR,00,00";
        private const string UnknownCommand = "31,SYNTAX ERROR,00,00";
        private const string NoFileGiven = "34,SYNTAX ERROR,00,00";

        // The ROM takes this many source files with one copy command and does not look at the
        // ones after them (measured with five).
        private const int MaxCopySources = 4;

        private readonly DriveModel _model;

        /// <summary>Makes the command set of a drive.</summary>
        /// <param name="model">The drive, for the track numbers in its answers.</param>
        public CbmDosCommands(DriveModel model)
        {
            _model = model;
        }

        /// <summary>The answer for a file that is there but cannot be written: write protect.</summary>
        /// <remarks>
        /// The numbers are the block the ROM wanted to write: the first of the directory
        /// (18,1 or 40,3).
        /// </remarks>
        public string WriteProtectOnDirectory => WriteProtectOn(_model == DriveModel.Vic1581 ? "40,03" : "18,01");

        /// <summary>
        /// Carries out a command.
        /// </summary>
        /// <param name="text">The command without a carriage return at its end; not empty.</param>
        /// <param name="image">The disk, or <c>null</c> with no disk in.</param>
        /// <param name="refusesWrites">Whether the disk cannot be written.</param>
        /// <param name="closesChannels">
        /// Whether the command also closes every open channel, without finishing files that were
        /// being written.
        /// </param>
        /// <returns>The status line.</returns>
        public string Run(string text, IDiskImage? image, bool refusesWrites, out bool closesChannels)
        {
            IWritableDiskImage? disk = refusesWrites ? null : image as IWritableDiskImage;
            closesChannels = false;
            char command = text[0];
            int colon = text.IndexOf(':');
            switch (command)
            {
                case 'I':
                case 'V':
                    break;
                case 'S':
                case 'R':
                case 'N':
                    if (colon < 0)
                    {
                        return NoFileGiven;
                    }
                    break;
                case 'C':
                    if (colon < 0)
                    {
                        // Measured: 31 for copy where the others give 34.
                        return UnknownCommand;
                    }
                    break;
                default:
                    return UnknownCommand;
            }

            if (command != 'R' && command != 'C' && NamesDriveOne(text, colon))
            {
                // There is no second drive in these units. The 1581 answers 31 to S1:, measured;
                // for its I1, V1 and N1 the same is taken, not measured.
                if (_model == DriveModel.Vic1581)
                {
                    return UnknownCommand;
                }
                return command == 'S' ? CbmDosStatus.DriveNotReady : "74,DRIVE NOT READY,18,00";
            }

            string arguments = colon < 0 ? string.Empty : text.Substring(colon + 1);
            switch (command)
            {
                case 'S':
                    return Scratch(arguments, image, disk);
                case 'R':
                    return Rename(arguments, image, disk);
                case 'C':
                    return Copy(arguments, image, disk);
                default:
                    break;
            }

            // I, V and N read the BAM block first: with no disk that is what fails.
            if (image is null)
            {
                return _model == DriveModel.Vic1581 ? "74,DRIVE NOT READY,40,00" : "21,READ ERROR,18,00";
            }
            if (command == 'I')
            {
                // The disk is read at every open here, so there is nothing to read again.
                closesChannels = true;
                return CbmDosStatus.Ok;
            }
            if (command == 'V')
            {
                return Validate(disk, out closesChannels);
            }
            return New(arguments, disk, out closesChannels);
        }

        private string Scratch(string arguments, IDiskImage? image, IWritableDiskImage? disk)
        {
            if (image is null)
            {
                return CbmDosStatus.DriveNotReady;
            }

            // "NAME,NAME=S": the letter after = picks the files of one type.
            CbmFileType? type = null;
            int equals = arguments.IndexOf('=');
            if (equals >= 0)
            {
                type = new CbmOpenText("," + arguments.Substring(equals + 1)).Type;
                arguments = arguments.Substring(0, equals);
            }

            string[] patterns = arguments.Split(',');
            int count = 0;
            for (int i = 0; i < patterns.Length; i++)
            {
                string pattern = new CbmOpenText(patterns[i]).Name;
                if (pattern.Length == 0)
                {
                    continue;
                }
                if (disk is null)
                {
                    // Only a file that is there makes the drive write (measured: with nothing
                    // found a write-protected disk answers 01 and 00 files).
                    if (HasFileToScratch(image, pattern, type))
                    {
                        return WriteProtectOnDirectory;
                    }
                    continue;
                }
                int scratched = disk.Scratch(pattern, type);
                if (scratched < 0)
                {
                    return WriteProtectOnDirectory;
                }
                count += scratched;
            }
            return "01, FILES SCRATCHED," + (count % 100).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ",00";
        }

        private static bool HasFileToScratch(IDiskImage image, string pattern, CbmFileType? type)
        {
            IReadOnlyList<CbmFileEntry> files = image.Directory();
            for (int i = 0; i < files.Count; i++)
            {
                if (!files[i].Locked && (type == null || files[i].Type == type) && CbmFileName.Matches(files[i].Name, pattern))
                {
                    return true;
                }
            }
            return false;
        }

        // R:NEW=OLD. A locked file can be renamed (measured).
        private string Rename(string arguments, IDiskImage? image, IWritableDiskImage? disk)
        {
            if (!TakeNames(arguments, 1, out string newName, out string[] oldNames))
            {
                return SyntaxError;
            }
            if (image is null)
            {
                return CbmDosStatus.DriveNotReady;
            }
            if (image.FindFile(oldNames[0]) is null)
            {
                return CbmDosStatus.FileNotFound;
            }
            if (image.FindFile(newName) != null)
            {
                return CbmDosStatus.FileExists;
            }
            return disk != null && disk.Rename(oldNames[0], newName) ? CbmDosStatus.Ok : WriteProtectOnDirectory;
        }

        // C:NEW=A,B,...: the files one behind the other in a new one of the first file's type.
        private string Copy(string arguments, IDiskImage? image, IWritableDiskImage? disk)
        {
            if (!TakeNames(arguments, int.MaxValue, out string newName, out string[] sources))
            {
                return SyntaxError;
            }
            if (image is null)
            {
                return CbmDosStatus.DriveNotReady;
            }

            List<byte> bytes = new List<byte>();
            CbmFileType type = CbmFileType.PRG;
            for (int i = 0; i < sources.Length && i < MaxCopySources; i++)
            {
                CbmFileEntry? entry = image.FindFile(sources[i]);
                byte[]? data = image.ReadFile(sources[i]);
                if (entry is null || data is null)
                {
                    return CbmDosStatus.FileNotFound;
                }
                if (entry.Type == CbmFileType.REL || entry.Type == CbmFileType.CBM)
                {
                    return CbmDosStatus.FileTypeMismatch;
                }
                if (i == 0)
                {
                    type = entry.Type;
                }
                bytes.AddRange(data);
            }
            if (image.FindFile(newName) != null)
            {
                return CbmDosStatus.FileExists;
            }
            if (disk is null)
            {
                return WriteProtectOn(_model == DriveModel.Vic1581 ? "40,03" : "18,00");
            }
            return disk.WriteFile(newName, bytes.ToArray(), type) ? CbmDosStatus.Ok : CbmDosStatus.DiskFull;
        }

        private string Validate(IWritableDiskImage? disk, out bool closesChannels)
        {
            closesChannels = false;
            if (disk is null)
            {
                return WriteProtectOn(_model == DriveModel.Vic1581 ? "40,01" : "18,00");
            }
            closesChannels = true;
            if (disk.Validate(out int track, out int sector))
            {
                return CbmDosStatus.Ok;
            }
            if (track == 0)
            {
                // No broken file, so the host would not take the change.
                return WriteProtectOn(_model == DriveModel.Vic1581 ? "40,01" : "18,00");
            }
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"71,DIR ERROR,{track:00},{sector:00}");
        }

        private string New(string arguments, IWritableDiskImage? disk, out bool closesChannels)
        {
            int comma = arguments.IndexOf(',');
            string name = comma < 0 ? arguments : arguments.Substring(0, comma);
            string? id = comma < 0 || comma + 1 == arguments.Length ? null : arguments.Substring(comma + 1);
            closesChannels = disk != null && disk.Format(name, id);

            // A folder of the host refuses to be formatted and says so here too.
            return closesChannels ? CbmDosStatus.Ok : WriteProtectOn(_model == DriveModel.Vic1581 ? "40,00" : "18,00");
        }

        // "NEW=OLD" or "NEW=A,B": false for anything the ROM answers with 30, that is no =, a
        // pattern where a name must be, or more old names than allowed. (With nothing before
        // the = the ROM makes a file called "="; that is taken as a mistake here and gets 30.)
        private static bool TakeNames(string arguments, int maxOld, out string newName, out string[] oldNames)
        {
            int equals = arguments.IndexOf('=');
            newName = equals <= 0 ? string.Empty : arguments.Substring(0, equals);
            string rest = equals < 0 ? string.Empty : arguments.Substring(equals + 1);

            // A second = ends the names (measured: C:N=A=P copies A).
            int second = rest.IndexOf('=');
            if (second >= 0)
            {
                rest = rest.Substring(0, second);
            }
            oldNames = rest.Split(',');
            if (newName.Length == 0 || newName.Contains(',') || CbmFileName.HasWildcard(newName) || oldNames.Length > maxOld)
            {
                return false;
            }
            for (int i = 0; i < oldNames.Length; i++)
            {
                oldNames[i] = new CbmOpenText(oldNames[i]).Name;
                if (oldNames[i].Length == 0 || CbmFileName.HasWildcard(oldNames[i]))
                {
                    return false;
                }
            }
            return true;
        }

        // Whether a command names drive 1: "S1:NAME", "V1", "NEW1:NAME".
        private static bool NamesDriveOne(string text, int colon)
        {
            int end = colon < 0 ? text.Length : colon;
            return end > 1 && text[end - 1] == '1';
        }

        private static string WriteProtectOn(string place) => "26, WRITE PROTECT ON," + place;
    }
}
