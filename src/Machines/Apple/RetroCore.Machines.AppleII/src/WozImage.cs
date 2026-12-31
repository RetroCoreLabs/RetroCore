//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// A 5.25" disk in the WOZ format: the bits on every track as a flux reader recorded them,
    /// with the map from head position (in quarter tracks) to track.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The authority is the WOZ reference by John K. Morris (applesaucefdc.com, "WOZ 2.1" and
    /// "WOZ 1.0"), read 2026-11-01. All numbers are little endian. A file is a 12-byte header
    /// (<c>WOZ1</c> or <c>WOZ2</c>, then FF 0A 0D 0A, then a CRC-32 of the rest, 0 meaning none)
    /// followed by chunks of id, size and data:
    ///  - INFO (60 bytes, always first): version, disk type (1 = 5.25"), write protected, the
    ///    creator; from version 2 the optimal bit timing in 125 ns steps (32 = 4 µs for 5.25").
    ///  - TMAP (160 bytes): quarter track n to a track number, 0xFF for no track.
    ///  - TRKS: in WOZ2, 160 records of starting block (512-byte blocks from the start of the
    ///    file), block count and bit count; in WOZ1, records of 6 656 bytes, the bits first and
    ///    the bytes used and bit count at +6646 and +6648.
    /// Bits are stored high bit first. Unknown chunks are skipped by their size.
    /// </para>
    /// <para>
    /// Not read: 3.5" disks (the Disk II is a 5.25" drive), and flux tracks (WOZ 2.1 FLUX
    /// chunk), which are refused with a message rather than read as something else. The WRIT
    /// and META chunks are skipped; META is only shown text.
    /// </para>
    /// </remarks>
    public sealed class WozImage
    {
        /// <summary>
        /// Quarter-track positions in the map: 0.00 to 39.75.
        /// </summary>
        public const int QuarterTracks = 160;

        /// <summary>
        /// The map entry for a position with no track.
        /// </summary>
        public const byte NoTrack = 0xFF;

        /// <summary>
        /// The bit timing a version 1 INFO chunk implies for a 5.25" disk: 32 steps of 125 ns, 4 µs.
        /// </summary>
        public const int DefaultBitTiming = 32;

        private const int HeaderSize = 12;

        /// <summary>
        /// Where the checksum stands in the file.
        /// </summary>
        public const int ChecksumAt = 8;

        // The volume number written into the address fields of a disk made from a sector image:
        // 254, the number DOS 3.3 gives a disk when none is asked for.
        private const int SectorImageVolume = 254;

        private const int Woz1TrackRecord = 6656;

        private const int Woz1BytesUsedAt = 6646;

        private const int Woz1BitCountAt = 6648;

        private const uint InfoId = 0x4F464E49;   // "INFO"

        private const uint TmapId = 0x50414D54;   // "TMAP"

        private const uint TrksId = 0x534B5254;   // "TRKS"

        private const uint FluxId = 0x58554C46;   // "FLUX"

        private static readonly uint[] s_crcTable = BuildCrcTable();

        private readonly byte[] _map;

        private byte[][] _tracks;

        private int[] _bitCounts;

        private bool[] _changed;

        // The file the disk was read from, and where in it the bits of each track start. Null for a disk made
        // from sectors.
        private readonly byte[]? _file;

        private readonly int[]? _trackAt;

        private WozImage(int version, bool writeProtected, int bitTiming, string creator, byte[] map, byte[][] tracks, int[] bitCounts,
            byte[]? file = null, int[]? trackAt = null)
        {
            _changed = new bool[tracks.Length];
            _file = file;
            _trackAt = trackAt;
            Version = version;
            WriteProtected = writeProtected;
            BitTiming = bitTiming;
            Creator = creator;
            _map = map;
            _tracks = tracks;
            _bitCounts = bitCounts;
        }

        /// <summary>
        /// The format version: 1 for <c>WOZ1</c>, 2 for <c>WOZ2</c>.
        /// </summary>
        public int Version { get; }

        /// <summary>
        /// True when the INFO chunk says the disk is write protected.
        /// </summary>
        public bool WriteProtected { get; }

        /// <summary>
        /// The time of one bit cell in 125 ns steps (32 = 4 µs).
        /// </summary>
        public int BitTiming { get; }

        /// <summary>
        /// The program that made the file, as its INFO chunk names it.
        /// </summary>
        public string Creator { get; }

        /// <summary>
        /// The number of tracks the file holds.
        /// </summary>
        public int TrackCount => _tracks.Length;

        /// <summary>
        /// True when the bytes start with a WOZ header, so a mount can tell a WOZ from a sector image.
        /// </summary>
        /// <param name="data">
        /// The file's bytes.
        /// </param>
        /// <returns>
        /// True for <c>WOZ1</c> and <c>WOZ2</c>.
        /// </returns>
        public static bool LooksLikeWoz(ReadOnlySpan<byte> data)
        {
            return data.Length >= HeaderSize && data[0] == (byte)'W' && data[1] == (byte)'O' && data[2] == (byte)'Z'
                && (data[3] == (byte)'1' || data[3] == (byte)'2') && data[4] == 0xFF;
        }

        /// <summary>
        /// Reads a WOZ file.
        /// </summary>
        /// <param name="data">
        /// The whole file.
        /// </param>
        /// <returns>
        /// The disk.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The bytes are not a WOZ file, fail the CRC, are a 3.5" disk, hold flux tracks, or a
        /// track points outside the file.
        /// </exception>
        public static WozImage Parse(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            if (!LooksLikeWoz(data) || data[5] != 0x0A || data[6] != 0x0D || data[7] != 0x0A)
            {
                throw new InvalidDataException("Not a WOZ disk image: the file does not start with WOZ1 or WOZ2 and FF 0A 0D 0A.");
            }
            int version = data[3] - '0';
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));
            if (crc != 0)
            {
                uint actual = Crc32(data.AsSpan(HeaderSize));
                if (actual != crc)
                {
                    throw new InvalidDataException("The WOZ image is damaged: its CRC-32 says " + crc.ToString("X8") + ", the bytes give " + actual.ToString("X8") + ".");
                }
            }

            int infoAt = -1, tmapAt = -1, trksAt = -1, trksSize = 0;
            bool flux = false;
            int at = HeaderSize;
            while (at + 8 <= data.Length)
            {
                uint id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at, 4));
                long size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4, 4));
                int body = at + 8;
                if (body + size > data.Length)
                {
                    throw new InvalidDataException("The WOZ image is cut short: a chunk runs past the end of the file.");
                }
                switch (id)
                {
                    case InfoId: infoAt = body; break;
                    case TmapId: tmapAt = body; break;
                    case TrksId: trksAt = body; trksSize = (int)size; break;
                    case FluxId: flux = true; break;
                }
                at = body + (int)size;
            }
            if (infoAt < 0 || tmapAt < 0 || trksAt < 0)
            {
                throw new InvalidDataException("The WOZ image lacks its INFO, TMAP or TRKS chunk.");
            }

            int infoVersion = data[infoAt];
            if (data[infoAt + 1] != 1)
            {
                throw new InvalidDataException("This WOZ image is a 3.5\" disk; the Disk II reads 5.25\" disks only.");
            }
            bool writeProtected = data[infoAt + 2] == 1;
            string creator = Encoding.UTF8.GetString(data, infoAt + 5, 32).TrimEnd(' ', '\0');
            int bitTiming = DefaultBitTiming;
            if (version >= 2 && infoVersion >= 2 && data[infoAt + 39] != 0)
            {
                bitTiming = data[infoAt + 39];
            }
            if (version >= 2 && infoVersion >= 3 && BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(infoAt + 46, 2)) != 0)
            {
                flux = true;
            }
            if (flux)
            {
                throw new InvalidDataException("This WOZ image holds flux tracks (WOZ 2.1 FLUX chunk), which the Disk II emulation does not read yet.");
            }

            byte[] map = new byte[QuarterTracks];
            Array.Copy(data, tmapAt, map, 0, QuarterTracks);
            int highest = -1;
            for (int i = 0; i < QuarterTracks; i++)
            {
                if (map[i] != NoTrack && map[i] > highest)
                {
                    highest = map[i];
                }
            }
            int count = highest + 1;
            byte[][] tracks = new byte[count][];
            int[] bitCounts = new int[count];
            int[] trackAt = new int[count];
            for (int t = 0; t < count; t++)
            {
                int offset, bytes, bits;
                if (version == 1)
                {
                    int record = trksAt + t * Woz1TrackRecord;
                    if (record + Woz1TrackRecord > trksAt + trksSize)
                    {
                        throw new InvalidDataException("The WOZ map names track " + t + ", which the file does not hold.");
                    }
                    offset = record;
                    bytes = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(record + Woz1BytesUsedAt, 2));
                    bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(record + Woz1BitCountAt, 2));
                }
                else
                {
                    int entry = trksAt + t * 8;
                    int block = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(entry, 2));
                    bytes = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(entry + 2, 2)) * 512;
                    bits = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entry + 4, 4));
                    offset = block * 512;
                }
                if (bits <= 0 || (bits + 7) / 8 > bytes || offset + (bits + 7) / 8 > data.Length)
                {
                    throw new InvalidDataException("Track " + t + " of the WOZ image is empty or points outside the file.");
                }
                tracks[t] = new byte[(bits + 7) / 8];
                Array.Copy(data, offset, tracks[t], 0, tracks[t].Length);
                bitCounts[t] = bits;
                trackAt[t] = offset;
            }
            return new WozImage(version, writeProtected, bitTiming, creator, map, tracks, bitCounts, (byte[])data.Clone(), trackAt);
        }

        /// <summary>
        /// Builds the disk a 5.25" sector image (<c>.dsk</c>, <c>.do</c>, <c>.po</c>) stands for, as
        /// bits on 35 tracks, so it is read through the card's sequencer like any other disk.
        /// </summary>
        /// <remarks>
        /// Each track is <see cref="DiskIIGcr.EncodeTrackBits"/> of its 16 sectors, at quarter tracks
        /// 4t - 1 to 4t + 1 (the way the WOZ reference maps a whole track), with 4-microsecond bit
        /// cells.
        /// </remarks>
        /// <param name="image">
        /// The 143,360-byte sector image.
        /// </param>
        /// <param name="prodosOrder">
        /// True for ProDOS sector order (<c>.po</c>), false for DOS 3.3 order (<c>.dsk</c>, <c>.do</c>).
        /// </param>
        /// <returns>
        /// The disk.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// The image is not 143,360 bytes.
        /// </exception>
        public static WozImage FromSectorImage(byte[] image, bool prodosOrder)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }
            if (image.Length != DiskIIGcr.DiskImageSize)
            {
                throw new InvalidDataException("A 5.25\" sector image (.dsk, .do, .po) is 143,360 bytes: 35 tracks of 16 sectors of 256 bytes. This one is "
                    + image.Length.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " bytes.");
            }
            int[] interleave = prodosOrder ? DiskIIGcr.ProdosInterleave : DiskIIGcr.Dos33Interleave;
            byte[][] tracks = new byte[DiskIIGcr.Tracks][];
            int[] bitCounts = new int[DiskIIGcr.Tracks];
            byte[] map = new byte[QuarterTracks];
            map.AsSpan().Fill(NoTrack);
            for (int t = 0; t < DiskIIGcr.Tracks; t++)
            {
                tracks[t] = DiskIIGcr.EncodeTrackBits(image.AsSpan(t * DiskIIGcr.TrackImageSize, DiskIIGcr.TrackImageSize),
                    t, SectorImageVolume, interleave, out bitCounts[t]);
                for (int q = 4 * t - 1; q <= 4 * t + 1; q++)
                {
                    if (q >= 0)
                    {
                        map[q] = (byte)t;
                    }
                }
            }
            return new WozImage(2, false, DefaultBitTiming, "RetroCore, from a sector image", map, tracks, bitCounts);
        }

        /// <summary>
        /// The track under a head position.
        /// </summary>
        /// <param name="quarterTrack">
        /// The head position in quarter tracks, 0 to 159.
        /// </param>
        /// <returns>
        /// The track's index, or -1 when there is no track there.
        /// </returns>
        public int TrackAt(int quarterTrack)
        {
            if (quarterTrack < 0 || quarterTrack >= QuarterTracks || _map[quarterTrack] == NoTrack)
            {
                return -1;
            }
            return _map[quarterTrack];
        }

        /// <summary>
        /// The number of bits on a track.
        /// </summary>
        /// <param name="track">
        /// The track's index.
        /// </param>
        /// <returns>
        /// The bit count.
        /// </returns>
        public int BitCount(int track)
        {
            return _bitCounts[track];
        }

        /// <summary>
        /// One bit of a track.
        /// </summary>
        /// <param name="track">
        /// The track's index.
        /// </param>
        /// <param name="bit">
        /// The bit's index, below <see cref="BitCount"/>.
        /// </param>
        /// <returns>
        /// 0 or 1.
        /// </returns>
        public int Bit(int track, int bit)
        {
            return (_tracks[track][bit >> 3] >> (7 - (bit & 7))) & 1;
        }

        /// <summary>
        /// Writes one bit of a track.
        /// </summary>
        /// <param name="track">The track's index.</param>
        /// <param name="bit">The bit's index, below <see cref="BitCount"/>.</param>
        /// <param name="value">True for a 1.</param>
        public void SetBit(int track, int bit, bool value)
        {
            byte mask = (byte)(0x80 >> (bit & 7));
            if (value) _tracks[track][bit >> 3] |= mask;
            else _tracks[track][bit >> 3] &= (byte)~mask;
            _changed[track] = true;
        }

        /// <summary>
        /// Makes an empty track where the disk has none, for the head to write on. It covers the head position and
        /// the quarter tracks beside it that are empty too.
        /// </summary>
        /// <param name="quarterTrack">The head position in quarter tracks, 0 to 159.</param>
        /// <param name="bits">The length of the new track.</param>
        /// <returns>The track's index.</returns>
        public int AddTrack(int quarterTrack, int bits)
        {
            int track = _tracks.Length;
            Array.Resize(ref _tracks, track + 1);
            Array.Resize(ref _bitCounts, track + 1);
            Array.Resize(ref _changed, track + 1);
            _tracks[track] = new byte[(bits + 7) / 8];
            _bitCounts[track] = bits;
            for (int q = Math.Max(0, quarterTrack - 1); q <= Math.Min(QuarterTracks - 1, quarterTrack + 1); q++)
            {
                if (_map[q] == NoTrack) _map[q] = (byte)track;
            }
            return track;
        }

        /// <summary>
        /// Tells whether a track was written on since the last call, and forgets it.
        /// </summary>
        /// <param name="track">The track's index.</param>
        /// <returns>True when it was.</returns>
        public bool TakeChanged(int track)
        {
            bool changed = _changed[track];
            _changed[track] = false;
            return changed;
        }

        /// <summary>
        /// Puts a track into the bytes of the file the disk was read from.
        /// </summary>
        /// <param name="track">The track's index.</param>
        /// <param name="at">Set to where the track starts in the file.</param>
        /// <param name="bits">Set to the track's bits.</param>
        /// <param name="crc">Set to the new checksum, which stands at byte 8 of the file; 0, for none, stays 0.</param>
        /// <returns>False when the file has no room for this track.</returns>
        public bool TryPutInFile(int track, out int at, out byte[] bits, out uint crc)
        {
            bits = _tracks[track];
            at = 0;
            crc = 0;
            if (_file == null || track >= _trackAt!.Length) return false;
            at = _trackAt[track];
            Array.Copy(bits, 0, _file, at, bits.Length);
            Span<byte> stored = _file.AsSpan(ChecksumAt, 4);
            if (BinaryPrimitives.ReadUInt32LittleEndian(stored) != 0)
            {
                crc = Crc32(_file.AsSpan(HeaderSize));
                BinaryPrimitives.WriteUInt32LittleEndian(stored, crc);
            }
            return true;
        }

        /// <summary>
        /// The CRC-32 the WOZ header carries: the standard one (polynomial EDB88320, inverted on
        /// entry and exit), started from 0.
        /// </summary>
        /// <param name="data">
        /// The bytes after the header.
        /// </param>
        /// <returns>
        /// The CRC.
        /// </returns>
        public static uint Crc32(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = 0; i < data.Length; i++)
            {
                crc = s_crcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFF;
        }

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                }
                table[n] = c;
            }
            return table;
        }
    }
}
