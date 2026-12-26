//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// Opens one file a CUE sheet names.
    /// </summary>
    /// <param name="name">
    /// The file name as the sheet gives it.
    /// </param>
    /// <returns>
    /// A readable, seekable stream of the file; the medium owns it from here on.
    /// </returns>
    public delegate Stream CueFileOpenHandler(string name);

    /// <summary>
    /// A disc of one or more tracks, made from a CUE sheet and the BIN files it names: data
    /// tracks of 2048 or 2352 bytes a sector, audio tracks, pre-gaps and post-gaps.
    /// </summary>
    /// <remarks>
    /// <para>Layout: the index points of the sheet are taken in order. Each one starts a run
    /// of sectors in its file that goes on to the next index point in the same file, or to
    /// the end of the file. The runs follow each other on the disc in the order of the sheet,
    /// with the <c>PREGAP</c> sectors of a track put in front of its first run and the
    /// <c>POSTGAP</c> sectors after its last. Logical block 0 is <c>INDEX 01</c> of the first
    /// track (MSF 00:02:00, SFF-8020i rev 2.6 section 8.2); whatever comes before it (the
    /// first track's pre-gap) is not addressable, as on a real disc. A track ends where the
    /// next one's pre-gap starts; the lead-out starts after the last sector.</para>
    /// <para>A sector that is not in any file (<c>PREGAP</c>, <c>POSTGAP</c>) reads as digital
    /// silence on an audio track. On a data track held as raw sectors it reads as a Mode 0
    /// sector, which is what a data pre-gap holds on a disc (ECMA-130, the Mode 0 sector:
    /// the sync field, the header with mode byte 00h, then 2336 zero bytes); on a track of
    /// user data only it reads as 2048 zero bytes.</para>
    /// <para>A sheet that breaks a rule, a missing file, or a file whose length does not end
    /// on a whole sector is refused when the medium is made, with the file name in the
    /// message: a disc is never mounted half way.</para>
    /// </remarks>
    public sealed class CueSheetCdRomMedium : ICdRomMedium, IDisposable
    {
        private const int RawSectorSize = 2352;
        private const int UserDataSize = 2048;
        private const int FramesPerSecond = 75;
        private const int FramesPerMinute = 75 * 60;
        private const int Lba0Frames = 150;

        private readonly Stream[] _files;
        private readonly CdTrack[] _tracks;
        private readonly Extent[] _extents;
        private readonly uint _blockCount;
        private readonly byte[] _scratch = new byte[RawSectorSize];
        private int _lastExtent;
        private bool _disposed;

        /// <summary>
        /// Build the disc a sheet describes.
        /// </summary>
        /// <param name="sheet">
        /// The sheet.
        /// </param>
        /// <param name="open">
        /// Opens each file the sheet names; the medium closes them when it is disposed.
        /// </param>
        /// <exception cref="InvalidDataException">
        /// A file ends part way through a sector, an index point lies past the end of its
        /// file, or the disc has no addressable sector.
        /// </exception>
        public CueSheetCdRomMedium(CueSheet sheet, CueFileOpenHandler open)
        {
            ArgumentNullException.ThrowIfNull(sheet);
            ArgumentNullException.ThrowIfNull(open);
            IReadOnlyList<CueFile> files = sheet.Files;
            _files = new Stream[files.Count];
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    Stream s = open(files[i].Name);
                    _files[i] = s;
                    if (!s.CanRead || !s.CanSeek)
                    {
                        throw new InvalidDataException("The file " + files[i].Name + " cannot be read from any place in it.");
                    }
                }
                Layout(sheet, out _tracks, out _extents, out _blockCount);
            }
            catch
            {
                CloseFiles();
                throw;
            }
        }

        /// <summary>
        /// The number of blocks on the disc: where the lead-out starts.
        /// </summary>
        public uint BlockCount => _blockCount;

        /// <summary>
        /// The number of tracks.
        /// </summary>
        public int TrackCount => _tracks.Length;

        /// <summary>
        /// Open a CUE sheet file and the files it names, which are looked for in the sheet's
        /// folder.
        /// </summary>
        /// <param name="cuePath">
        /// The .cue file.
        /// </param>
        /// <returns>
        /// The disc; it holds the files open until it is disposed.
        /// </returns>
        /// <exception cref="FileNotFoundException">
        /// The sheet, or a file it names, is not there; the message names the file.
        /// </exception>
        /// <exception cref="InvalidDataException">
        /// The sheet or its files break a rule; the message says which and where.
        /// </exception>
        public static CueSheetCdRomMedium OpenFile(string cuePath)
        {
            ArgumentNullException.ThrowIfNull(cuePath);
            string full = Path.GetFullPath(cuePath);
            CueSheet sheet = CueSheet.Parse(File.ReadAllText(full));
            string folder = Path.GetDirectoryName(full) ?? ".";
            string sheetName = Path.GetFileName(full);
            return new CueSheetCdRomMedium(sheet, name => OpenNamedFile(folder, sheetName, name));
        }

        /// <summary>
        /// One track of the disc.
        /// </summary>
        /// <param name="index">
        /// 0 for the first track, up to one less than <see cref="TrackCount"/>.
        /// </param>
        /// <returns>
        /// The track.
        /// </returns>
        public CdTrack GetTrack(int index) => _tracks[index];

        /// <summary>
        /// Read the 2048 bytes of user data of a block of a data track: as held for a
        /// <c>MODE1/2048</c> track, or taken out of the raw sector of a Mode 1 sector (bytes
        /// 16-2063) or of a Mode 2 Form 1 sector (bytes 24-2071).
        /// </summary>
        /// <param name="lba">
        /// The logical block address, less than <see cref="BlockCount"/>.
        /// </param>
        /// <param name="destination">
        /// Where the bytes go; at least 2048 bytes long.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The block is an audio sector, or a raw sector that holds no 2048-byte user data
        /// (Mode 0, Mode 2 Form 2).
        /// </exception>
        public void ReadBlock(uint lba, Span<byte> destination)
        {
            Extent e = FindExtent(lba);
            if (e.Format == CdTrackFormat.Mode1UserData)
            {
                ReadSector(e, lba, destination.Slice(0, UserDataSize));
                return;
            }
            if (e.Format == CdTrackFormat.Audio)
            {
                throw new InvalidOperationException("Block " + lba + " is in an audio track; it holds no user data.");
            }
            ReadRaw(e, lba, _scratch);
            int offset = UserDataOffset(_scratch);
            if (offset < 0)
            {
                throw new InvalidOperationException("Block " + lba + " holds no 2048-byte user data (data mode " + _scratch[15] + ").");
            }
            _scratch.AsSpan(offset, UserDataSize).CopyTo(destination);
        }

        /// <summary>
        /// Read the whole 2352 bytes of a sector of a raw or audio track.
        /// </summary>
        /// <param name="lba">
        /// The logical block address, less than <see cref="BlockCount"/>.
        /// </param>
        /// <param name="destination">
        /// Where the bytes go; at least 2352 bytes long.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The block is in a <c>MODE1/2048</c> track, which holds user data only.
        /// </exception>
        public void ReadRawSector(uint lba, Span<byte> destination)
        {
            Extent e = FindExtent(lba);
            if (e.Format == CdTrackFormat.Mode1UserData)
            {
                throw new InvalidOperationException("Block " + lba + " is in a track that holds only the user data of its sectors.");
            }
            ReadRaw(e, lba, destination.Slice(0, RawSectorSize));
        }

        /// <summary>
        /// Close the files.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            CloseFiles();
        }

        // Where the 2048 bytes of user data start in a raw data sector, from its header's mode
        // byte (byte 15) and, for Mode 2, the Form bit of the sub-header's submode byte (byte
        // 18, bit 5; CD-ROM XA): 16 for Mode 1, 24 for Mode 2 Form 1, -1 for anything else.
        private static int UserDataOffset(byte[] raw)
        {
            if (raw[15] == 1)
            {
                return 16;
            }
            if (raw[15] == 2 && (raw[18] & 0x20) == 0)
            {
                return 24;
            }
            return -1;
        }

        private static Stream OpenNamedFile(string folder, string sheetName, string name)
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path))
            {
                // A sheet made on another system may name its files in another case.
                string? match = FindIgnoringCase(folder, Path.GetFileName(name));
                if (match == null)
                {
                    throw new FileNotFoundException(
                        "The CUE sheet " + sheetName + " names the file " + name + ", which is not in " + folder + ".",
                        path);
                }
                path = match;
            }
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        private static string? FindIgnoringCase(string folder, string fileName)
        {
            if (!Directory.Exists(folder))
            {
                return null;
            }
            string[] names = Directory.GetFiles(folder);
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(Path.GetFileName(names[i]), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return names[i];
                }
            }
            return null;
        }

        // Lay the sheet out on the disc: the track list, the runs of sectors (extents) in
        // block order, and the lead-out.
        private void Layout(CueSheet sheet, out CdTrack[] tracks, out Extent[] extents, out uint blockCount)
        {
            IReadOnlyList<CueTrack> cueTracks = sheet.Tracks;
            List<Extent> runs = new List<Extent>();
            long[] firstPos = new long[cueTracks.Count];
            long[] index1Pos = new long[cueTracks.Count];
            long[] fileBytes = new long[_files.Length];
            for (int i = 0; i < _files.Length; i++)
            {
                fileBytes[i] = _files[i].Length;
            }

            // Disc position, in frames from the first sector of the sheet.
            long pos = 0;
            for (int t = 0; t < cueTracks.Count; t++)
            {
                CueTrack track = cueTracks[t];
                firstPos[t] = pos;
                if (track.PregapFrames != 0)
                {
                    runs.Add(new Extent(pos, track.PregapFrames, -1, 0, track.SectorSize, track.Format));
                    pos += track.PregapFrames;
                }
                IReadOnlyList<CueIndex> indexes = track.Indexes;
                for (int i = 0; i < indexes.Count; i++)
                {
                    CueIndex point = indexes[i];
                    if (point.Number == 1)
                    {
                        index1Pos[t] = pos;
                    }
                    long frames = RunFrames(point, fileBytes, out long byteOffset);
                    if (frames > 0)
                    {
                        runs.Add(new Extent(pos, frames, point.File.Position, byteOffset, track.SectorSize, track.Format));
                        pos += frames;
                    }
                }
                if (track.PostgapFrames != 0)
                {
                    runs.Add(new Extent(pos, track.PostgapFrames, -1, 0, track.SectorSize, track.Format));
                    pos += track.PostgapFrames;
                }
            }

            // Logical block 0 is INDEX 01 of the first track.
            long base0 = index1Pos[0];
            long leadOut = pos - base0;
            if (leadOut <= 0)
            {
                throw new InvalidDataException("The CUE sheet's disc has no sector at or after INDEX 01 of its first track.");
            }
            if (leadOut + Lba0Frames > (255L * FramesPerMinute) + (59L * FramesPerSecond) + 74L)
            {
                throw new InvalidDataException("The CUE sheet's disc is longer than an MSF address can reach.");
            }

            tracks = new CdTrack[cueTracks.Count];
            for (int t = 0; t < cueTracks.Count; t++)
            {
                CueTrack track = cueTracks[t];
                long pregap = firstPos[t] - base0;
                long start = index1Pos[t] - base0;
                long end = (t + 1 < cueTracks.Count ? firstPos[t + 1] : pos) - base0;
                if (start < 0 || end <= start)
                {
                    throw new InvalidDataException("Track " + track.Number + " of the CUE sheet has no sector of its own on the disc.");
                }
                byte control = (byte)(track.ControlFlags | (track.Format == CdTrackFormat.Audio ? 0 : CdTrack.ControlDataTrack));
                tracks[t] = new CdTrack(track.Number, track.Format, (uint)(pregap < 0 ? 0 : pregap), (uint)start, (uint)end, control);
            }

            extents = new Extent[runs.Count];
            for (int i = 0; i < runs.Count; i++)
            {
                Extent r = runs[i];
                extents[i] = new Extent(r.Start - base0, r.Frames, r.File, r.ByteOffset, r.SectorSize, r.Format);
            }
            blockCount = (uint)leadOut;
        }

        // The run of sectors an index point starts: up to the next index point in its file, or
        // to the end of the file. The byte offset is the sum of the runs before it in the file,
        // each in its own track's sector size.
        private static long RunFrames(CueIndex point, long[] fileBytes, out long byteOffset)
        {
            CueFile file = point.File;
            IReadOnlyList<CueIndex> inFile = file.Indexes;
            byteOffset = 0;
            int at = -1;
            for (int i = 0; i < inFile.Count; i++)
            {
                if (inFile[i] == point)
                {
                    at = i;
                    break;
                }
                long len = inFile[i + 1].Frames - inFile[i].Frames;
                byteOffset += len * inFile[i].Track.SectorSize;
            }
            int sectorSize = point.Track.SectorSize;
            if (at + 1 < inFile.Count)
            {
                long frames = inFile[at + 1].Frames - point.Frames;
                if (byteOffset + (frames * sectorSize) > fileBytes[file.Position])
                {
                    throw new InvalidDataException(
                        "The file " + file.Name + " is " + fileBytes[file.Position] + " bytes long; the CUE sheet places sectors past its end.");
                }
                return frames;
            }
            long left = fileBytes[file.Position] - byteOffset;
            if (left < 0)
            {
                throw new InvalidDataException(
                    "The file " + file.Name + " is " + fileBytes[file.Position] + " bytes long; the CUE sheet places sectors past its end.");
            }
            if (left % sectorSize != 0)
            {
                throw new InvalidDataException(
                    "The file " + file.Name + " does not end on a whole sector: track " + point.Track.Number + " has "
                    + sectorSize + "-byte sectors and " + (left % sectorSize) + " bytes are left over at the end.");
            }
            return left / sectorSize;
        }

        private Extent FindExtent(uint lba)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (lba >= _blockCount)
            {
                throw new ArgumentOutOfRangeException(nameof(lba), lba, "The block is not on the disc.");
            }
            Extent last = _extents[_lastExtent];
            if (lba >= last.Start && lba < last.Start + last.Frames)
            {
                return last;
            }
            int lo = 0;
            int hi = _extents.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                Extent e = _extents[mid];
                if (lba < e.Start)
                {
                    hi = mid - 1;
                }
                else if (lba >= e.Start + e.Frames)
                {
                    lo = mid + 1;
                }
                else
                {
                    _lastExtent = mid;
                    return e;
                }
            }
            throw new InvalidOperationException("Block " + lba + " lies in no run of the disc layout.");
        }

        // One sector exactly as the extent holds it (2048 or 2352 bytes), or a gap sector.
        private void ReadSector(Extent e, uint lba, Span<byte> destination)
        {
            if (e.File < 0)
            {
                destination.Clear();
                return;
            }
            Stream s = _files[e.File];
            s.Position = e.ByteOffset + ((lba - e.Start) * e.SectorSize);
            s.ReadExactly(destination);
        }

        private void ReadRaw(Extent e, uint lba, Span<byte> destination)
        {
            if (e.File >= 0)
            {
                ReadSector(e, lba, destination);
                return;
            }
            destination.Clear();
            if (e.Format == CdTrackFormat.Audio)
            {
                return;
            }
            // A Mode 0 sector (ECMA-130): the sync field (00h, ten FFh, 00h), then
            // the header: the block's absolute time in BCD and the mode byte 00h.
            for (int i = 1; i < 11; i++)
            {
                destination[i] = 0xFF;
            }
            uint frames = lba + Lba0Frames;
            destination[12] = ToBcd((int)(frames / FramesPerMinute));
            destination[13] = ToBcd((int)((frames / FramesPerSecond) % 60));
            destination[14] = ToBcd((int)(frames % FramesPerSecond));
            destination[15] = 0;
        }

        private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

        private void CloseFiles()
        {
            for (int i = 0; i < _files.Length; i++)
            {
                _files[i]?.Dispose();
            }
        }

        // A run of sectors in block order: from a file (File >= 0, at ByteOffset, SectorSize
        // bytes each) or not in any file (File = -1, a PREGAP or POSTGAP).
        private readonly struct Extent
        {
            public readonly long Start;
            public readonly long Frames;
            public readonly int File;
            public readonly long ByteOffset;
            public readonly int SectorSize;
            public readonly CdTrackFormat Format;

            public Extent(long start, long frames, int file, long byteOffset, int sectorSize, CdTrackFormat format)
            {
                Start = start;
                Frames = frames;
                File = file;
                ByteOffset = byteOffset;
                SectorSize = sectorSize;
                Format = format;
            }
        }
    }
}
