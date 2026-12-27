//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// Opens a CD image file of any kind the drive reads: a plain .iso, or a .cue sheet with
    /// the BIN files it names. Every machine with an ATAPI CD-ROM drive mounts its discs
    /// through here, so they all take the same files and give the same messages.
    /// </summary>
    public static class CdRomImage
    {
        /// <summary>
        /// The file name extensions a drive slot offers: <c>.iso</c> and <c>.cue</c>, which
        /// <see cref="OpenFile"/> opens, and <c>.bin</c>, which it never opens alone.
        /// </summary>
        /// <remarks>
        /// A BIN file is offered so that a user who picks or drops one is told in plain words to
        /// mount its CUE sheet (<see cref="Problem"/>), instead of the file simply not being
        /// offered (Ronny, 2026-11-18). A BIN holds raw sectors and no track list; only the
        /// sheet says where each track starts and whether it is data or music.
        /// </remarks>
        public static readonly string[] FileExtensions = { ".iso", ".cue", ".bin" };

        /// <summary>
        /// Open an image file, by its extension: a <c>.cue</c> sheet with its files, or else a
        /// plain image of 2048-byte blocks.
        /// </summary>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <returns>
        /// The disc; it holds its files open, and is <see cref="IDisposable"/>.
        /// </returns>
        /// <exception cref="FileNotFoundException">
        /// The file, or a file the sheet names, is not there; the message names it.
        /// </exception>
        /// <exception cref="InvalidDataException">
        /// A CUE sheet or its files break a rule; the message says which and where.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// A plain image is not a whole number of 2048-byte blocks; or the file is a BIN, which
        /// needs its CUE sheet (the message names the sheet beside it when there is one).
        /// </exception>
        public static ICdRomMedium OpenFile(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (IsCueSheet(path))
            {
                return CueSheetCdRomMedium.OpenFile(path);
            }
            if (IsBin(path))
            {
                throw new ArgumentException(BinRefusal(path, CueSheetBeside(path)), nameof(path));
            }
            return StreamCdRomMedium.OpenFile(path);
        }

        /// <summary>
        /// Make a disc of an image held in a stream (a dropped file's bytes): a plain image of
        /// 2048-byte blocks only.
        /// </summary>
        /// <param name="stream">
        /// The image; the disc owns it from here on.
        /// </param>
        /// <param name="name">
        /// The image's file name, to tell a CUE sheet.
        /// </param>
        /// <returns>
        /// The disc.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The name is a .cue sheet, which names other files and so must be opened from its
        /// file; or the image is not a whole number of 2048-byte blocks.
        /// </exception>
        public static ICdRomMedium OpenStream(Stream stream, string name)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (IsCueSheet(name))
            {
                stream.Dispose();
                throw new ArgumentException(
                    "The CUE sheet " + name + " names other files beside it, so it must be mounted from its file on disk, not from a copy of its bytes.",
                    nameof(name));
            }
            if (IsBin(name))
            {
                // Only the bytes are here, so the folder cannot be searched for the sheet.
                stream.Dispose();
                throw new ArgumentException(BinRefusal(name, null), nameof(name));
            }
            return new StreamCdRomMedium(stream, ownsStream: true);
        }

        /// <summary>
        /// Says why an image file cannot go into the drive, by opening it the way a mount
        /// does and closing it again.
        /// </summary>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <returns>
        /// The reason in plain words, or <c>null</c> when the image opens.
        /// </returns>
        public static string? Problem(string path)
        {
            try
            {
                ICdRomMedium disc = OpenFile(path);
                (disc as IDisposable)?.Dispose();
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// One line about a disc for a log: its track count and length.
        /// </summary>
        /// <param name="disc">
        /// The disc.
        /// </param>
        /// <returns>
        /// For example "3 tracks (1 data, 2 audio), 12345 sectors".
        /// </returns>
        public static string Describe(ICdRomMedium disc)
        {
            ArgumentNullException.ThrowIfNull(disc);
            int count = disc.TrackCount;
            int audio = 0;
            for (int i = 0; i < count; i++)
            {
                if (disc.GetTrack(i).IsAudio)
                {
                    audio++;
                }
            }
            return count + (count == 1 ? " track" : " tracks") + " (" + (count - audio) + " data, " + audio + " audio), "
                + disc.BlockCount + " sectors";
        }

        /// <summary>
        /// Finds the CUE sheet in the same folder as a BIN file that names that BIN in one of its
        /// FILE lines (the name compared without regard to case, as Windows does).
        /// </summary>
        /// <param name="binPath">
        /// The BIN file.
        /// </param>
        /// <returns>
        /// The sheet's path, or <c>null</c> when no sheet beside the BIN names it (or the folder
        /// cannot be read).
        /// </returns>
        public static string? CueSheetBeside(string binPath)
        {
            ArgumentNullException.ThrowIfNull(binPath);
            string? folder = Path.GetDirectoryName(Path.GetFullPath(binPath));
            if (folder == null)
            {
                return null;
            }
            string binName = Path.GetFileName(binPath);
            string[] sheets;
            try
            {
                // Linux tells GAME.CUE and game.cue apart, so the search is told not to. The other
                // two settings are what GetFiles does without options: it also gives hidden files,
                // and it reports a folder it may not read.
                EnumerationOptions anyCase = new EnumerationOptions
                {
                    MatchCasing = MatchCasing.CaseInsensitive,
                    AttributesToSkip = 0,
                    IgnoreInaccessible = false,
                };
                sheets = Directory.GetFiles(folder, "*.cue", anyCase);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
            // The sheet whose name matches the BIN's comes first, then the others in turn.
            Array.Sort(sheets, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sheets.Length; i++)
            {
                if (NamesFile(sheets[i], binName))
                {
                    return sheets[i];
                }
            }
            return null;
        }

        // The refusal for a BIN file, naming its sheet when one was found.
        private static string BinRefusal(string binPath, string? cuePath)
        {
            string bin = Path.GetFileName(binPath);
            if (cuePath != null)
            {
                string cue = Path.GetFileName(cuePath);
                return "'" + bin + "' is the data of a CD whose track list is in the CUE sheet '" + cue
                    + "' beside it. Mount " + cue + " instead: it says where each track starts.";
            }
            return "'" + bin + "' holds raw CD sectors without a track list, and there is no CUE sheet beside it that names it. "
                + "Mount the .cue file that came with it (it must be in the same folder).";
        }

        // Whether a CUE sheet has a FILE line naming the file (quoted or not).
        private static bool NamesFile(string cuePath, string fileName)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(cuePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (!line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string rest = line.Substring(5).TrimStart();
                string named;
                if (rest.StartsWith('"'))
                {
                    int end = rest.IndexOf('"', 1);
                    named = end > 0 ? rest.Substring(1, end - 1) : rest.Substring(1);
                }
                else
                {
                    int space = rest.IndexOf(' ');
                    named = space > 0 ? rest.Substring(0, space) : rest;
                }
                if (string.Equals(Path.GetFileName(named), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsBin(string name)
            => string.Equals(Path.GetExtension(name), ".bin", StringComparison.OrdinalIgnoreCase);

        private static bool IsCueSheet(string name)
            => string.Equals(Path.GetExtension(name), ".cue", StringComparison.OrdinalIgnoreCase);
    }
}
