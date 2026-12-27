//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Devices.IEC;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Reads and changes the directory of a D64 disk image file the way a test needs it: the
    /// file names in directory order, and two entries changing places. Works on the bytes of
    /// the file, never through a drive, so it shows what is really in the file.
    /// </summary>
    /// <remarks>
    /// Layout used: the directory starts at track 18 sector 1; each sector holds eight 32-byte
    /// entries; bytes 0 and 1 of a sector are the track and sector of the next directory
    /// sector (track 0 = last); in an entry byte 2 is the file type (0 = empty entry) and bytes
    /// 5 to 20 the name, filled up with $A0. Source: the 1541 user's guide, "Directory format",
    /// and <see cref="CbmDiskImage"/>, whose sector counts per track are used for the offsets.
    /// </remarks>
    internal static class Geos128Disk
    {
        // ── Constants ──

        private const int SectorSize = 256;
        private const int EntrySize = 32;
        private const int EntriesPerSector = 8;
        private const int DirectoryTrack = 18;
        private const int FirstDirectorySector = 1;
        private const int NameOffset = 5;
        private const int NameLength = 16;
        private const byte NamePadding = 0xA0;

        // GEOS additions to a directory entry and the file header block they point to (GEOS
        // source, inc/const.inc: OFF_GHDR_PTR = 19 counted from the file type byte, which is
        // byte 2 of an entry; O_GHFNAME = 77). Checked 2026-12-26 on the applications disk:
        // "GEOWRITE 128" gives "geoWrite    V2.1", its document "ReadMe128" "Write Image V2.1".
        private const int HeaderBlockOffset = 21;
        private const int ClassNameOffset = 77;
        private const int ClassNameLength = 20;

        // A 1581 disk image (.d81): 80 tracks of 40 sectors; the header is track 40 sector 0
        // and the directory starts at track 40 sector 3 (1581 user's guide, "1581 disk
        // format"; the same numbers as in D81PhysicalDisk). GEOS writes the text "GEOS format
        // V1.0" at byte $AD of the header sector when it makes a disk a GEOS disk (read from a
        // .d81 GEOS converted in the test of 2026-12-26; GEOS source inc/const.inc OFF_GS_ID).
        private const int D81SectorsPerTrack = 40;
        private const int D81DirectoryTrack = 40;
        private const int D81FirstDirectorySector = 3;
        private const int D81GeosTextOffset = 0xAD;
        private const string GeosFormatText = "GEOS format V1.0";

        // Byte 3 and 4 of an entry: track and sector of the file's first block; for a GEOS
        // file made of records (VLIR) that block is the list of the records' first blocks,
        // two bytes each, from byte 2 on (GEOS source, inc/const.inc: OFF_DE_TR_SC = 1).
        private const int FirstBlockOffset = 3;

        // ── Public methods ──

        /// <summary>
        /// Gives the names of the files of a disk image in directory order.
        /// </summary>
        /// <param name="path">Full path of the D64 file.</param>
        /// <returns>The names, bytes shown as characters.</returns>
        public static List<string> DirectoryNames(string path)
        {
            byte[] image = File.ReadAllBytes(path);
            List<int> entries = EntryOffsets(image);
            List<string> names = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                names.Add(NameAt(image, entries[i]));
            }
            return names;
        }

        /// <summary>
        /// Gives the place of a file in the directory order, from 0, or -1 when it is not there.
        /// </summary>
        /// <param name="path">Full path of the D64 file.</param>
        /// <param name="name">The file name.</param>
        /// <returns>The place.</returns>
        public static int PlaceOf(string path, string name)
        {
            return DirectoryNames(path).IndexOf(name);
        }

        /// <summary>
        /// Lets two files change places in the directory of a disk image file. Only the 30
        /// bytes of each entry after the link bytes move; the files' blocks stay where they are.
        /// Fails the test when one of the names is not in the directory.
        /// </summary>
        /// <param name="path">Full path of the D64 file (a copy, never an original).</param>
        /// <param name="nameA">One file.</param>
        /// <param name="nameB">The other file.</param>
        public static void SwapDirectoryEntries(string path, string nameA, string nameB)
        {
            byte[] image = File.ReadAllBytes(path);
            List<int> entries = EntryOffsets(image);
            int a = -1;
            int b = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                string name = NameAt(image, entries[i]);
                if (name == nameA)
                {
                    a = entries[i];
                }
                else if (name == nameB)
                {
                    b = entries[i];
                }
            }
            Assert.That(a, Is.GreaterThanOrEqualTo(0), "no file '" + nameA + "' in the directory of " + path);
            Assert.That(b, Is.GreaterThanOrEqualTo(0), "no file '" + nameB + "' in the directory of " + path);

            // Bytes 0 and 1 of an entry are the sector link in the first entry of a sector and
            // unused in the others: they belong to the place, not to the file.
            for (int i = 2; i < EntrySize; i++)
            {
                byte keep = image[a + i];
                image[a + i] = image[b + i];
                image[b + i] = keep;
            }
            File.WriteAllBytes(path, image);
        }

        /// <summary>
        /// Compares two disk image files sector by sector and names the sectors that differ.
        /// </summary>
        /// <param name="pathA">One D64 file.</param>
        /// <param name="pathB">The other D64 file.</param>
        /// <returns>The differing sectors as "track/sector", in disk order; empty when the files are alike.</returns>
        public static List<string> ChangedSectors(string pathA, string pathB)
        {
            byte[] a = File.ReadAllBytes(pathA);
            byte[] b = File.ReadAllBytes(pathB);
            List<string> changed = new List<string>();
            int at = 0;
            for (int track = 1; at + SectorSize <= a.Length && at + SectorSize <= b.Length; track++)
            {
                int sectors = CbmDiskImage.SectorsOnTrack(track);
                for (int sector = 0; sector < sectors && at + SectorSize <= a.Length && at + SectorSize <= b.Length; sector++)
                {
                    if (!a.AsSpan(at, SectorSize).SequenceEqual(b.AsSpan(at, SectorSize)))
                    {
                        changed.Add(track.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + sector.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                    at += SectorSize;
                }
            }
            return changed;
        }

        /// <summary>
        /// Gives the GEOS class name of a file ("geoWrite    V2.1", "Write Image V2.1"): the
        /// text in the file's header block that says which program made it.
        /// </summary>
        /// <param name="path">Full path of the D64 file.</param>
        /// <param name="name">The file name.</param>
        /// <returns>The class name, or <c>null</c> when the file is not there or has no header block.</returns>
        public static string? GeosClassOf(string path, string name)
        {
            byte[] image = File.ReadAllBytes(path);
            int entry = EntryOf(image, name);
            if (entry < 0 || image[entry + HeaderBlockOffset] == 0)
            {
                return null;
            }
            int header = SectorOffset(image[entry + HeaderBlockOffset], image[entry + HeaderBlockOffset + 1]);
            StringBuilder text = new StringBuilder(ClassNameLength);
            for (int i = 0; i < ClassNameLength && image[header + ClassNameOffset + i] != 0; i++)
            {
                text.Append((char)image[header + ClassNameOffset + i]);
            }
            return text.ToString();
        }

        /// <summary>
        /// Says whether a text stands in the first record of a GEOS file made of records (a
        /// geoWrite document keeps page 1 there), read block by block from the image file.
        /// </summary>
        /// <param name="path">Full path of the D64 file.</param>
        /// <param name="name">The file name.</param>
        /// <param name="text">The text to look for, in ASCII.</param>
        /// <returns>True when the bytes of the text stand in the record.</returns>
        public static bool FirstRecordHolds(string path, string name, string text)
        {
            byte[] image = File.ReadAllBytes(path);
            int entry = EntryOf(image, name);
            if (entry < 0)
            {
                return false;
            }
            int index = SectorOffset(image[entry + FirstBlockOffset], image[entry + FirstBlockOffset + 1]);
            int track = image[index + 2];
            int sector = image[index + 3];
            List<byte> record = new List<byte>();
            int guard = 0;
            while (track != 0 && guard++ < 700)
            {
                int at = SectorOffset(track, sector);
                track = image[at];
                sector = image[at + 1];

                // In the last block byte 1 is the place of the last used byte.
                int last = track == 0 ? sector : SectorSize - 1;
                for (int i = 2; i <= last; i++)
                {
                    record.Add(image[at + i]);
                }
            }
            for (int start = 0; start + text.Length <= record.Count; start++)
            {
                int same = 0;
                while (same < text.Length && record[start + same] == (byte)text[same])
                {
                    same++;
                }
                if (same == text.Length)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Gives the file names in the directory of a 1581 disk image file, in directory order.</summary>
        /// <param name="path">Full path of the D81 file.</param>
        /// <returns>The names.</returns>
        public static List<string> D81DirectoryNames(string path)
        {
            byte[] image = File.ReadAllBytes(path);
            List<string> names = new List<string>();
            int track = D81DirectoryTrack;
            int sector = D81FirstDirectorySector;
            int guard = 0;
            while (track != 0 && guard++ < 64)
            {
                int at = D81SectorOffset(track, sector);
                for (int i = 0; i < EntriesPerSector; i++)
                {
                    int entry = at + (i * EntrySize);
                    if (image[entry + 2] != 0)
                    {
                        names.Add(NameAt(image, entry));
                    }
                }
                track = image[at];
                sector = image[at + 1];
            }
            return names;
        }

        /// <summary>Says whether the header of a 1581 disk image file carries GEOS's mark "GEOS format V1.0".</summary>
        /// <param name="path">Full path of the D81 file.</param>
        /// <returns>True for a GEOS disk.</returns>
        public static bool D81IsGeosDisk(string path)
        {
            byte[] image = File.ReadAllBytes(path);
            int at = D81SectorOffset(D81DirectoryTrack, 0) + D81GeosTextOffset;
            for (int i = 0; i < GeosFormatText.Length; i++)
            {
                if (image[at + i] != (byte)GeosFormatText[i])
                {
                    return false;
                }
            }
            return true;
        }

        // ── Private methods ──

        // File offsets of all used directory entries, in directory order.
        private static List<int> EntryOffsets(byte[] image)
        {
            List<int> offsets = new List<int>();
            int track = DirectoryTrack;
            int sector = FirstDirectorySector;
            int guard = 0;
            while (track != 0 && guard++ < 32)
            {
                int at = SectorOffset(track, sector);
                for (int i = 0; i < EntriesPerSector; i++)
                {
                    int entry = at + (i * EntrySize);
                    if (image[entry + 2] != 0)
                    {
                        offsets.Add(entry);
                    }
                }
                track = image[at];
                sector = image[at + 1];
            }
            return offsets;
        }

        private static int D81SectorOffset(int track, int sector)
        {
            return (((track - 1) * D81SectorsPerTrack) + sector) * SectorSize;
        }

        // File offset of the directory entry with a name, or -1.
        private static int EntryOf(byte[] image, string name)
        {
            List<int> entries = EntryOffsets(image);
            for (int i = 0; i < entries.Count; i++)
            {
                if (NameAt(image, entries[i]) == name)
                {
                    return entries[i];
                }
            }
            return -1;
        }

        private static int SectorOffset(int track, int sector)
        {
            int sectors = 0;
            for (int t = 1; t < track; t++)
            {
                sectors += CbmDiskImage.SectorsOnTrack(t);
            }
            return (sectors + sector) * SectorSize;
        }

        private static string NameAt(byte[] image, int entry)
        {
            StringBuilder name = new StringBuilder(NameLength);
            for (int i = 0; i < NameLength; i++)
            {
                byte b = image[entry + NameOffset + i];
                if (b == NamePadding)
                {
                    break;
                }
                name.Append((char)b);
            }
            return name.ToString();
        }
    }
}
