//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// A CUE sheet read from its text: the files it names, and the tracks and index points in
    /// each of them, in the order the sheet gives them. Nothing is opened here; see
    /// <see cref="CueSheetCdRomMedium"/> for the disc built from a sheet and its files.
    /// </summary>
    /// <remarks>
    /// <para>The CUE sheet format is the one of the CDRWIN program (a text file of one
    /// command a line). It has no formal standard; the rules followed here are the commonly
    /// documented ones: a time <c>mm:ss:ff</c> counts minutes, seconds and frames, 75 frames a
    /// second, one frame being one sector; an <c>INDEX</c> time is the position in the
    /// current <c>FILE</c>, counted in sectors of the track's own size; <c>PREGAP</c> and
    /// <c>POSTGAP</c> add sectors that are not in any file.</para>
    /// <para>Taken: <c>FILE</c> (type <c>BINARY</c> only), <c>TRACK</c> (types <c>AUDIO</c>,
    /// <c>MODE1/2048</c>, <c>MODE1/2352</c>, <c>MODE2/2352</c>), <c>INDEX</c>,
    /// <c>PREGAP</c>, <c>POSTGAP</c> and <c>FLAGS</c> (<c>DCP</c>, <c>4CH</c>, <c>PRE</c>,
    /// <c>SCMS</c>). <c>REM</c>, <c>CATALOG</c>, <c>CDTEXTFILE</c>, <c>TITLE</c>,
    /// <c>PERFORMER</c>, <c>SONGWRITER</c> and <c>ISRC</c> are read past: they describe the
    /// disc but do not change where anything is. Every other command, file type or track
    /// type is refused with the line number, so a sheet this reader does not understand
    /// never becomes half a disc.</para>
    /// </remarks>
    public sealed class CueSheet
    {
        // Frames (sectors) a second and seconds a minute of a CUE time.
        private const int FramesPerSecond = 75;
        private const int SecondsPerMinute = 60;

        private readonly List<CueFile> _files;
        private readonly List<CueTrack> _tracks;

        private CueSheet(List<CueFile> files, List<CueTrack> tracks)
        {
            _files = files;
            _tracks = tracks;
        }

        /// <summary>
        /// The files the sheet names, in order.
        /// </summary>
        public IReadOnlyList<CueFile> Files => _files;

        /// <summary>
        /// Every track of the sheet, in order.
        /// </summary>
        public IReadOnlyList<CueTrack> Tracks => _tracks;

        /// <summary>
        /// Read a CUE sheet.
        /// </summary>
        /// <param name="text">
        /// The whole text of the sheet.
        /// </param>
        /// <returns>
        /// The sheet.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The sheet breaks a rule; the message gives the line number and says what is wrong.
        /// </exception>
        public static CueSheet Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            List<CueFile> files = new List<CueFile>();
            List<CueTrack> tracks = new List<CueTrack>();
            List<string> words = new List<string>(8);
            CueFile? file = null;
            CueTrack? track = null;

            string[] lines = text.Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                int lineNumber = n + 1;
                SplitWords(lines[n], words, lineNumber);
                if (words.Count == 0)
                {
                    continue;
                }
                string command = words[0].ToUpperInvariant();
                switch (command)
                {
                    case "FILE":
                        Expect(words, 3, lineNumber, "FILE \"name\" BINARY");
                        string type = words[2].ToUpperInvariant();
                        if (type != "BINARY")
                        {
                            throw Fail(lineNumber, "the file type " + words[2] + " is not supported; only BINARY files are read (WAVE, MOTOROLA, AIFF and MP3 are not).");
                        }
                        file = new CueFile(words[1], files.Count);
                        files.Add(file);
                        break;

                    case "TRACK":
                        Expect(words, 3, lineNumber, "TRACK nn type");
                        if (file == null)
                        {
                            throw Fail(lineNumber, "TRACK comes before any FILE.");
                        }
                        CloseTrack(track, lineNumber);
                        int number = ParseNumber(words[1], 1, 99, lineNumber, "a track number");
                        if (tracks.Count > 0 && number != tracks[tracks.Count - 1].Number + 1)
                        {
                            throw Fail(lineNumber, "track " + number + " does not follow track " + tracks[tracks.Count - 1].Number + "; track numbers must count up by one.");
                        }
                        track = new CueTrack(number, ParseTrackType(words[2], lineNumber));
                        tracks.Add(track);
                        break;

                    case "INDEX":
                        Expect(words, 3, lineNumber, "INDEX nn mm:ss:ff");
                        if (track == null || file == null)
                        {
                            throw Fail(lineNumber, "INDEX comes before any TRACK.");
                        }
                        if (track.PostgapFrames != 0)
                        {
                            throw Fail(lineNumber, "INDEX comes after the track's POSTGAP.");
                        }
                        int index = ParseNumber(words[1], 0, 99, lineNumber, "an index number");
                        int frames = ParseTime(words[2], lineNumber);
                        AddIndex(track, file, index, frames, lineNumber);
                        break;

                    case "PREGAP":
                        Expect(words, 2, lineNumber, "PREGAP mm:ss:ff");
                        if (track == null)
                        {
                            throw Fail(lineNumber, "PREGAP comes before any TRACK.");
                        }
                        if (track.Indexes.Count != 0)
                        {
                            throw Fail(lineNumber, "PREGAP must come before the track's first INDEX.");
                        }
                        track.PregapFrames = ParseTime(words[1], lineNumber);
                        break;

                    case "POSTGAP":
                        Expect(words, 2, lineNumber, "POSTGAP mm:ss:ff");
                        if (track == null)
                        {
                            throw Fail(lineNumber, "POSTGAP comes before any TRACK.");
                        }
                        if (track.Index1 < 0)
                        {
                            throw Fail(lineNumber, "POSTGAP must come after the track's INDEX 01.");
                        }
                        track.PostgapFrames = ParseTime(words[1], lineNumber);
                        break;

                    case "FLAGS":
                        if (track == null)
                        {
                            throw Fail(lineNumber, "FLAGS comes before any TRACK.");
                        }
                        track.ControlFlags = ParseFlags(words, lineNumber);
                        break;

                    case "REM":
                    case "CATALOG":
                    case "CDTEXTFILE":
                    case "TITLE":
                    case "PERFORMER":
                    case "SONGWRITER":
                    case "ISRC":
                        break;

                    default:
                        throw Fail(lineNumber, "the command " + words[0] + " is not known.");
                }
            }
            CloseTrack(track, lines.Length);
            if (tracks.Count == 0)
            {
                throw new InvalidDataException("The CUE sheet has no TRACK.");
            }
            return new CueSheet(files, tracks);
        }

        // Every track needs INDEX 01 (the place the TOC points at).
        private static void CloseTrack(CueTrack? track, int lineNumber)
        {
            if (track != null && track.Index1 < 0)
            {
                throw Fail(lineNumber, "track " + track.Number + " has no INDEX 01.");
            }
        }

        private static void AddIndex(CueTrack track, CueFile file, int index, int frames, int lineNumber)
        {
            IReadOnlyList<CueIndex> indexes = track.Indexes;
            if (indexes.Count == 0)
            {
                if (index > 1)
                {
                    throw Fail(lineNumber, "the first INDEX of track " + track.Number + " must be 00 or 01.");
                }
            }
            else
            {
                CueIndex last = indexes[indexes.Count - 1];
                if (index != last.Number + 1)
                {
                    throw Fail(lineNumber, "INDEX " + index.ToString("D2", CultureInfo.InvariantCulture) + " does not follow INDEX " + last.Number.ToString("D2", CultureInfo.InvariantCulture) + ".");
                }
                if (last.File == file && frames < last.Frames)
                {
                    throw Fail(lineNumber, "INDEX " + index.ToString("D2", CultureInfo.InvariantCulture) + " lies before the INDEX above it.");
                }
            }
            if (file.Indexes.Count == 0 && frames != 0)
            {
                throw Fail(lineNumber, "the first INDEX in the file " + file.Name + " must be at 00:00:00, or the start of the file belongs to no track.");
            }
            if (file.Indexes.Count != 0 && frames < file.Indexes[file.Indexes.Count - 1].Frames)
            {
                throw Fail(lineNumber, "this INDEX lies before an earlier INDEX in the same file.");
            }
            if (index == 0 && track.PregapFrames != 0)
            {
                throw Fail(lineNumber, "track " + track.Number + " has both PREGAP and INDEX 00.");
            }
            CueIndex point = new CueIndex(index, frames, file, track);
            track.AddIndex(point);
            file.AddIndex(point);
        }

        private static CdTrackFormat ParseTrackType(string word, int lineNumber)
        {
            switch (word.ToUpperInvariant())
            {
                case "AUDIO":
                    return CdTrackFormat.Audio;
                case "MODE1/2048":
                    return CdTrackFormat.Mode1UserData;
                case "MODE1/2352":
                    return CdTrackFormat.Mode1Raw;
                case "MODE2/2352":
                    return CdTrackFormat.Mode2Raw;
                default:
                    throw Fail(lineNumber, "the track type " + word + " is not supported (AUDIO, MODE1/2048, MODE1/2352 and MODE2/2352 are).");
            }
        }

        // FLAGS: the control nibble bits of the track (SFF-8020i rev 2.6 Table 132): PRE bit 0,
        // DCP bit 1, 4CH bit 3. SCMS (serial copy management) is not a control bit and is read past.
        private static byte ParseFlags(List<string> words, int lineNumber)
        {
            byte flags = 0;
            for (int i = 1; i < words.Count; i++)
            {
                switch (words[i].ToUpperInvariant())
                {
                    case "PRE":
                        flags |= 0x01;
                        break;
                    case "DCP":
                        flags |= 0x02;
                        break;
                    case "4CH":
                        flags |= 0x08;
                        break;
                    case "SCMS":
                        break;
                    default:
                        throw Fail(lineNumber, "the flag " + words[i] + " is not known (DCP, 4CH, PRE and SCMS are).");
                }
            }
            return flags;
        }

        // mm:ss:ff as a frame count; ss below 60 and ff below 75.
        private static int ParseTime(string word, int lineNumber)
        {
            string[] parts = word.Split(':');
            if (parts.Length != 3)
            {
                throw Fail(lineNumber, "\"" + word + "\" is not a time mm:ss:ff.");
            }
            int m = ParseNumber(parts[0], 0, 99, lineNumber, "minutes");
            int s = ParseNumber(parts[1], 0, SecondsPerMinute - 1, lineNumber, "seconds");
            int f = ParseNumber(parts[2], 0, FramesPerSecond - 1, lineNumber, "frames");
            return (((m * SecondsPerMinute) + s) * FramesPerSecond) + f;
        }

        private static int ParseNumber(string word, int min, int max, int lineNumber, string what)
        {
            if (!int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            {
                throw Fail(lineNumber, "\"" + word + "\" is not " + what + " (" + min + " to " + max + ").");
            }
            return value;
        }

        private static void Expect(List<string> words, int count, int lineNumber, string form)
        {
            if (words.Count != count)
            {
                throw Fail(lineNumber, "the line should read " + form + ".");
            }
        }

        // Split a line into words: runs of characters between blanks, or a "quoted" run that
        // may hold blanks.
        private static void SplitWords(string line, List<string> words, int lineNumber)
        {
            words.Clear();
            int i = 0;
            int length = line.Length;
            while (i < length)
            {
                char c = line[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '﻿')
                {
                    i++;
                    continue;
                }
                if (c == '"')
                {
                    int close = line.IndexOf('"', i + 1);
                    if (close < 0)
                    {
                        throw Fail(lineNumber, "a quoted name has no closing quote.");
                    }
                    words.Add(line.Substring(i + 1, close - i - 1));
                    i = close + 1;
                    continue;
                }
                int start = i;
                while (i < length && line[i] != ' ' && line[i] != '\t' && line[i] != '\r')
                {
                    i++;
                }
                words.Add(line.Substring(start, i - start));
            }
        }

        private static InvalidDataException Fail(int lineNumber, string what)
            => new InvalidDataException("CUE sheet line " + lineNumber + ": " + what);
    }

    /// <summary>
    /// One <c>FILE</c> of a CUE sheet and the index points that lie in it.
    /// </summary>
    public sealed class CueFile
    {
        private readonly List<CueIndex> _indexes = new List<CueIndex>();

        internal CueFile(string name, int position)
        {
            Name = name;
            Position = position;
        }

        /// <summary>
        /// The file name as the sheet gives it, relative to the sheet's folder.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The place of the file in the sheet: 0 for the first <c>FILE</c>.
        /// </summary>
        public int Position { get; }

        /// <summary>
        /// The index points in this file, in order.
        /// </summary>
        public IReadOnlyList<CueIndex> Indexes => _indexes;

        internal void AddIndex(CueIndex index) => _indexes.Add(index);
    }

    /// <summary>
    /// One <c>TRACK</c> of a CUE sheet.
    /// </summary>
    public sealed class CueTrack
    {
        private readonly List<CueIndex> _indexes = new List<CueIndex>();

        internal CueTrack(int number, CdTrackFormat format)
        {
            Number = number;
            Format = format;
            Index1 = -1;
        }

        /// <summary>
        /// The track number.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// The track type.
        /// </summary>
        public CdTrackFormat Format { get; }

        /// <summary>
        /// The bytes a sector of this track takes in its file: 2048 for <c>MODE1/2048</c>,
        /// 2352 for the others.
        /// </summary>
        public int SectorSize => Format == CdTrackFormat.Mode1UserData ? 2048 : 2352;

        /// <summary>
        /// The frames of pre-gap that are not in any file (<c>PREGAP</c>).
        /// </summary>
        public int PregapFrames { get; internal set; }

        /// <summary>
        /// The frames of post-gap that are not in any file (<c>POSTGAP</c>).
        /// </summary>
        public int PostgapFrames { get; internal set; }

        /// <summary>
        /// The control bits <c>FLAGS</c> sets (pre-emphasis, digital copy, four channel);
        /// the data bit is not among them.
        /// </summary>
        public byte ControlFlags { get; internal set; }

        /// <summary>
        /// The index points of this track, in order.
        /// </summary>
        public IReadOnlyList<CueIndex> Indexes => _indexes;

        /// <summary>
        /// The place of <c>INDEX 01</c> in <see cref="Indexes"/>; -1 before it is read.
        /// </summary>
        public int Index1 { get; private set; }

        internal void AddIndex(CueIndex index)
        {
            if (index.Number == 1)
            {
                Index1 = _indexes.Count;
            }
            _indexes.Add(index);
        }
    }

    /// <summary>
    /// One <c>INDEX</c> point: its number, its place in its file, its file and its track.
    /// </summary>
    public sealed class CueIndex
    {
        internal CueIndex(int number, int frames, CueFile file, CueTrack track)
        {
            Number = number;
            Frames = frames;
            File = file;
            Track = track;
        }

        /// <summary>
        /// The index number: 0 for the pre-gap, 1 for the start of the track.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// The place in the file, in sectors of the track's size.
        /// </summary>
        public int Frames { get; }

        /// <summary>
        /// The file the point lies in.
        /// </summary>
        public CueFile File { get; }

        /// <summary>
        /// The track the point belongs to.
        /// </summary>
        public CueTrack Track { get; }
    }
}
