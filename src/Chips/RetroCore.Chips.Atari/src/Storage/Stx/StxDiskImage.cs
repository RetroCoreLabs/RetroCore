//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;

namespace RetroCore.Chips.Atari.Storage.Stx
{
    /// <summary>
    /// A disk image in the Pasti format (<c>.stx</c>), which keeps what a plain sector image cannot: wrong
    /// checksums, sectors without data, fuzzy bits, changing speed and the bytes between the sectors.
    /// </summary>
    /// <remarks>
    /// The makers of the format have published no description. This reader follows J.-L. Guérin, "Pasti File
    /// Documentation" V0.5; the section numbers in the comments are his.
    /// The file is a descriptor of 16 bytes and one record for each track. All numbers have the low byte first,
    /// except the words of the timing table. A track record is, in this order:
    ///  - the track descriptor, 16 bytes;
    ///  - a descriptor of 16 bytes for each sector, when flag bit 0 is set;
    ///  - the fuzzy mask;
    ///  - the track data: the track image, when flag bit 6 is set, and the sectors that are not in it;
    ///  - the timing record, in files of revision 2 that have a sector with changing speed.
    /// </remarks>
    public sealed class StxDiskImage
    {
        /// <summary>
        /// The first four bytes of the file: "RSY" and a zero.
        /// </summary>
        public static readonly byte[] MagicRsy = { 0x52, 0x53, 0x59, 0x00 };

        private const int FileDescriptorLength = 16;
        private const int TrackDescriptorLength = 16;
        private const int SectorDescriptorLength = 16;
        private const int TimingHeaderLength = 4;

        // The one version that is described (section 2.1).
        private const int KnownVersion = 3;

        // The revision whose track records have a timing record (section 2.1).
        private const int RevisionWithTiming = 2;

        // trackFlags (section 2.2.1).
        private const int TrackHasSectorDescriptors = 0x01;
        private const int TrackHasImage = 0x40;
        private const int TrackImageHasSyncOffset = 0x80;

        // A track without sector descriptors has sectors of this kind only (section 2.2.1).
        private const int SimpleSectorSize = 512;
        private const byte SimpleSectorSizeCode = 2;

        // One timing word for every 16 data bytes (section 2.2.5.2).
        private const int BytesPerTimingWord = 16;

        // One turn of the disk in data bits: 200 ms at 250000 bits a second.
        private const int BitsPerTurn = 50_000;

        // The place of the sectors is not stored for a track without descriptors. The format of the ST ("Atari ST
        // Internals", listing of the format routine) has the first FEh at byte 75 and the others 614 bytes apart;
        // ten sectors fit on a track that way.
        private const int FirstIdMarkByte = 75;
        private const int BytesBetweenIdMarks = 614;
        private const int MostSectorsInStLayout = 10;

        private readonly StxTrack[] _tracks;

        // The tracks by side (bit 7) and number (bits 6-0), as in the track descriptor.
        private readonly StxTrack?[] _byNumber = new StxTrack?[256];

        private StxDiskImage(ushort version, ushort imagingTool, byte revision, StxTrack[] tracks)
        {
            Version = version;
            ImagingTool = imagingTool;
            Revision = revision;
            _tracks = tracks;
            for (int i = 0; i < tracks.Length; i++)
            {
                _byNumber[tracks[i].Side << 7 | tracks[i].TrackNumber] ??= tracks[i];
            }
        }

        /// <summary>
        /// The version of the format, always 3.
        /// </summary>
        public ushort Version { get; }

        /// <summary>
        /// What made the image: 01h a program on the Atari, CCh the Discovery Cartridge, CCCCh in a few early
        /// files of the cartridge.
        /// </summary>
        public ushort ImagingTool { get; }

        /// <summary>
        /// The revision of the format: 0 old, 2 new, with timing records.
        /// </summary>
        public byte Revision { get; }

        /// <summary>
        /// Number of track records; a side of a track counts as one.
        /// </summary>
        public int TrackCount => _tracks.Length;

        /// <summary>
        /// A track by its place in the file.
        /// </summary>
        /// <param name="index">
        /// 0 to <see cref="TrackCount"/> - 1.
        /// </param>
        /// <returns>
        /// The track.
        /// </returns>
        public StxTrack this[int index] => _tracks[index];

        /// <summary>
        /// Finds a track by its number and side. The records may stand in any order in the file.
        /// </summary>
        /// <param name="track">
        /// The track, 0 to 127.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <returns>
        /// The track, or null when the file does not have it.
        /// </returns>
        public StxTrack? FindTrack(int track, int side)
        {
            if ((uint)track > 0x7F || (uint)side > 1) return null;
            return _byNumber[side << 7 | track];
        }

        /// <summary>
        /// Tells whether a file is a Pasti image, by its first four bytes.
        /// </summary>
        /// <param name="data">
        /// The file, or its start.
        /// </param>
        /// <returns>
        /// True when it starts with <see cref="MagicRsy"/>.
        /// </returns>
        public static bool LooksLikeStx(ReadOnlySpan<byte> data) => data.StartsWith(MagicRsy);

        /// <summary>
        /// Reads an image.
        /// </summary>
        /// <param name="data">
        /// The whole file.
        /// </param>
        /// <returns>
        /// The image. It keeps copies, so the array may be used again.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The file is not a Pasti image.
        /// </exception>
        /// <exception cref="InvalidDataException">
        /// The file is damaged or of an unknown version. The text says where and what.
        /// </exception>
        public static StxDiskImage Parse(byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (!LooksLikeStx(data))
                throw new ArgumentException("Not a Pasti (.stx) image: it does not start with \"RSY\" and a zero byte.", nameof(data));
            if (data.Length < FileDescriptorLength)
                throw new InvalidDataException($"File descriptor: {FileDescriptorLength} bytes needed, the file has {data.Length}.");

            ReadOnlySpan<byte> file = data;
            ushort version = Word(file, 4);
            if (version != KnownVersion)
                throw new InvalidDataException($"File descriptor: version {version}, only version {KnownVersion} is known.");
            ushort tool = Word(file, 6);
            int trackCount = file[10];
            byte revision = file[11];

            StxTrack[] tracks = new StxTrack[trackCount];
            int start = FileDescriptorLength;
            for (int i = 0; i < trackCount; i++)
            {
                int left = file.Length - start;
                if (left < TrackDescriptorLength)
                    throw new InvalidDataException(
                        $"Track record {i} at byte {start}: {TrackDescriptorLength} bytes needed for its descriptor, {left} left in the file.");

                uint recordSize = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(start));
                if (recordSize < TrackDescriptorLength || recordSize > left)
                    throw new InvalidDataException(
                        $"Track record {i} at byte {start}: its length is given as {recordSize}; it must be {TrackDescriptorLength} to {left}.");

                tracks[i] = new TrackReader(file.Slice(start, (int)recordSize), i, start).Read(revision);
                start += (int)recordSize;
            }
            return new StxDiskImage(version, tool, revision, tracks);
        }

        private static ushort Word(ReadOnlySpan<byte> bytes, int offset) =>
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset));

        /// <summary>
        /// Reads one track record and checks every length against it.
        /// </summary>
        private readonly ref struct TrackReader
        {
            private readonly ReadOnlySpan<byte> _record;
            private readonly int _index;
            private readonly int _fileOffset;

            /// <summary>
            /// Makes the reader.
            /// </summary>
            /// <param name="record">
            /// The whole record, at least its descriptor.
            /// </param>
            /// <param name="index">
            /// Which record of the file it is, for error texts.
            /// </param>
            /// <param name="fileOffset">
            /// Where it starts in the file, for error texts.
            /// </param>
            public TrackReader(ReadOnlySpan<byte> record, int index, int fileOffset)
            {
                _record = record;
                _index = index;
                _fileOffset = fileOffset;
            }

            /// <summary>
            /// Reads the track.
            /// </summary>
            /// <param name="revision">
            /// The revision of the file.
            /// </param>
            /// <returns>
            /// The track.
            /// </returns>
            public StxTrack Read(byte revision)
            {
                uint fuzzyCount = BinaryPrimitives.ReadUInt32LittleEndian(_record.Slice(4));
                int sectorCount = Word(_record, 8);
                int flags = Word(_record, 10);
                ushort trackLength = Word(_record, 12);
                int track = _record[14] & 0x7F;
                int side = _record[14] >> 7;
                byte type = _record[15];

                bool hasDescriptors = (flags & TrackHasSectorDescriptors) != 0;
                int descriptorBytes = hasDescriptors ? sectorCount * SectorDescriptorLength : 0;
                ReadOnlySpan<byte> descriptors = Part(TrackDescriptorLength, descriptorBytes, "sector descriptors");
                ReadOnlySpan<byte> fuzzyMasks = Part(TrackDescriptorLength + descriptorBytes, fuzzyCount, "fuzzy mask");
                ReadOnlySpan<byte> trackData = _record.Slice(TrackDescriptorLength + descriptorBytes + (int)fuzzyCount);

                byte[]? image = null;
                int end = 0;    // of what is known of the track data
                if ((flags & TrackHasImage) != 0) image = ReadTrackImage(trackData, flags, out end);

                StxSector[] sectors = hasDescriptors
                    ? ReadSectors(descriptors, fuzzyMasks, trackData, ref end)
                    : ReadSimpleSectors(trackData.Slice(end), sectorCount, (byte)track, (byte)side, end);
                if (hasDescriptors) ReadTiming(sectors, trackData, end, revision);

                return new StxTrack(track, side, trackLength, type, sectors, image);
            }

            // Section 2.2.4.1: the length of the image, with the place of the first sync byte in front of it when
            // flag bit 7 is set. The length here counts, not the one in the track descriptor.
            private byte[] ReadTrackImage(ReadOnlySpan<byte> trackData, int flags, out int end)
            {
                int headerLength = (flags & TrackImageHasSyncOffset) != 0 ? 4 : 2;
                if (trackData.Length < headerLength)
                    throw Damaged($"the header of the track image needs {headerLength} bytes, the record has {trackData.Length} left");
                int length = Word(trackData, headerLength - 2);
                if (length > trackData.Length - headerLength)
                    throw Damaged($"the track image is given as {length} bytes, the record has {trackData.Length - headerLength} left");
                end = headerLength + length;
                return trackData.Slice(headerLength, length).ToArray();
            }

            // Section 2.2.1, flag bit 0 clear: ordinary sectors of 512 bytes, numbers 1, 2, 3 ...
            private StxSector[] ReadSimpleSectors(ReadOnlySpan<byte> data, int count, byte track, byte side, int dataStart)
            {
                if (count > byte.MaxValue) throw Damaged($"{count} sectors without descriptors");
                if (count * SimpleSectorSize > data.Length)
                    throw Damaged($"{count} sectors of {SimpleSectorSize} bytes, the record has {data.Length} bytes left");

                StxSector[] sectors = new StxSector[count];
                for (int i = 0; i < count; i++)
                {
                    int bit = count <= MostSectorsInStLayout
                        ? (FirstIdMarkByte + i * BytesBetweenIdMarks) * 8
                        : i * BitsPerTurn / count;    // no layout is known: evenly over the turn
                    int offset = i * SimpleSectorSize;
                    sectors[i] = StxSector.CreateSimple(
                        (uint)(dataStart + offset), (ushort)bit, track, side, (byte)(i + 1), SimpleSectorSizeCode,
                        data.Slice(offset, SimpleSectorSize).ToArray());
                }
                return sectors;
            }

            // Section 2.2.2. The masks stand one after the other in the order of the descriptors, only for sectors
            // with fuzzy bits (section 2.2.3).
            private StxSector[] ReadSectors(
                ReadOnlySpan<byte> descriptors, ReadOnlySpan<byte> fuzzyMasks, ReadOnlySpan<byte> trackData, ref int end)
            {
                StxSector[] sectors = new StxSector[descriptors.Length / SectorDescriptorLength];
                int maskStart = 0;
                for (int i = 0; i < sectors.Length; i++)
                {
                    ReadOnlySpan<byte> d = descriptors.Slice(i * SectorDescriptorLength, SectorDescriptorLength);
                    uint dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(d);
                    byte flags = d[14];
                    int size = 128 << (d[11] & 0x03);

                    byte[]? data = null;
                    byte[]? mask = null;
                    if ((flags & StxSector.FlagRnf) == 0)
                    {
                        if (dataOffset > trackData.Length || size > trackData.Length - (int)dataOffset)
                            throw Damaged($"sector {i}: {size} bytes from byte {dataOffset} of the track data, which have {trackData.Length}");
                        data = trackData.Slice((int)dataOffset, size).ToArray();
                        end = Math.Max(end, (int)dataOffset + size);

                        if ((flags & StxSector.FlagFuzzy) != 0)
                        {
                            if (size > fuzzyMasks.Length - maskStart)
                                throw Damaged($"sector {i}: {size} bytes of fuzzy mask needed, {fuzzyMasks.Length - maskStart} left");
                            mask = fuzzyMasks.Slice(maskStart, size).ToArray();
                            maskStart += size;
                        }
                    }

                    sectors[i] = new StxSector(
                        dataOffset, Word(d, 4), Word(d, 6), d[8], d[9], d[10], d[11],
                        BinaryPrimitives.ReadUInt16BigEndian(d.Slice(12)),    // in the order of the disk
                        flags, d[15], data, mask);
                }
                return sectors;
            }

            // Section 2.2.5. The words stand in the order of the descriptors, only for sectors whose speed changes.
            private void ReadTiming(StxSector[] sectors, ReadOnlySpan<byte> trackData, int end, byte revision)
            {
                int needed = 0;
                for (int i = 0; i < sectors.Length; i++) needed += TimingLength(sectors[i]);
                if (needed == 0) return;

                if (revision != RevisionWithTiming)
                {
                    for (int i = 0; i < sectors.Length; i++)
                    {
                        int length = TimingLength(sectors[i]);
                        if (length != 0) sectors[i].SetTimingData(TimingOfOldFiles(length));
                    }
                    return;
                }

                // The record follows the track data, which are filled up to an even length (section 2.2.4.1.2).
                int start = end + (end & 1);
                int left = trackData.Length - start;
                if (left < TimingHeaderLength)
                    throw Damaged($"the timing record needs {TimingHeaderLength + needed} bytes, {Math.Max(left, 0)} left");
                int recordLength = Word(trackData, start + 2);    // with its header (section 2.2.5.1)
                if (recordLength > left)
                    throw Damaged($"the timing record is given as {recordLength} bytes, {left} left");
                if (recordLength < TimingHeaderLength + needed)
                    throw Damaged($"the timing record is given as {recordLength} bytes, its sectors need {TimingHeaderLength + needed}");

                int from = start + TimingHeaderLength;
                for (int i = 0; i < sectors.Length; i++)
                {
                    int length = TimingLength(sectors[i]);
                    if (length == 0) continue;
                    sectors[i].SetTimingData(trackData.Slice(from, length).ToArray());
                    from += length;
                }
            }

            private static int TimingLength(StxSector sector) =>
                sector.HasVariableTime && !sector.IsRecordNotFound ? sector.SectorSize / BytesPerTimingWord * 2 : 0;

            // Section 2.2.5.3: old files say only that the speed changes. It is the one protection that was known
            // then, with a value for each quarter of the sector.
            private static byte[] TimingOfOldFiles(int length)
            {
                ReadOnlySpan<byte> quarters = [127, 133, 121, 127];
                byte[] timing = new byte[length];
                for (int i = 1; i < length; i += 2) timing[i] = quarters[i * 4 / length];
                return timing;
            }

            private ReadOnlySpan<byte> Part(int start, uint length, string what)
            {
                int left = _record.Length - start;
                if (length > left) throw Damaged($"{length} bytes of {what}, {left} left in the record");
                return _record.Slice(start, (int)length);
            }

            private ReadOnlySpan<byte> Part(int start, int length, string what) => Part(start, (uint)length, what);

            private InvalidDataException Damaged(string reason) =>
                new InvalidDataException($"Track record {_index} at byte {_fileOffset}: {reason}.");
        }
    }
}
