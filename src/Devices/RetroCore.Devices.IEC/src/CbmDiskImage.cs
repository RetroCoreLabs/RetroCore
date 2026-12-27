//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// A CBM-format disk image — a <c>.d64</c> (1541, 35, 40 or 42 tracks) or a
    /// <c>.d71</c> (1571, 70 tracks, double-sided). Both store the directory and
    /// BAM on track 18, so the parsing is shared.
    /// </summary>
    /// <remarks>
    /// Layout per Peter Schepers' D64 documentation: variable sectors-per-track
    /// (21/19/18/17), the directory as a track/sector-linked chain starting from
    /// the pointer in the BAM sector (18/0), and 8 thirty-two-byte entries per
    /// directory sector. The filename is at entry offset 5 (16 bytes, <c>$A0</c>
    /// padded), the type at offset 2, and the block count at offsets 30-31.
    /// </remarks>
    public sealed partial class CbmDiskImage : IDiskImage, IWritableDiskImage
    {
        private const int DirTrack = 18;        // BAM (18/0) + directory chain (from 18/1)
        private const int SectorDataBytes = 254; // 256-byte sector minus the 2-byte T/S link

        private readonly byte[] _data;
        private readonly int _tracks;
        private readonly string? _backingPath;  // host file to persist writes to, or null (in-memory)

        /// <summary>Parse a CBM disk image from its raw bytes.</summary>
        /// <param name="data">The <c>.d64</c> / <c>.d71</c> image bytes.</param>
        /// <param name="backingPath">
        /// Optional host file the image is read from; a successful <see cref="WriteFile"/>
        /// flushes the mutated image back to it. <c>null</c> keeps the image in memory only.
        /// </param>
        /// <exception cref="ArgumentException">The image size is not a recognised CBM geometry.</exception>
        public CbmDiskImage(byte[] data, string? backingPath = null)
        {
            _data = data;
            _backingPath = backingPath;
            _tracks = data.Length switch
            {
                174848 or 175531 => 35,   // 1541 35-track (optionally + error info)
                196608 or 197376 => 40,   // 1541 40-track
                205312 or 206114 => 42,   // 1541 42-track, as far as the head can go
                349696 or 351062 => 70,   // 1571 70-track double-sided
                _ => throw new ArgumentException($"Unrecognised CBM image size: {data.Length} bytes", nameof(data))
            };
        }

        /// <summary>True for a 70-track double-sided 1571 image.</summary>
        public bool IsDoubleSided => _tracks == 70;

        /// <summary>The number of tracks in this image (35 / 40 / 42 / 70).</summary>
        public int TrackCount => _tracks;

        /// <summary>
        /// Sectors per track for a CBM GCR disk (the 21/19/18/17 zone map). Public so the GCR
        /// track builder (the LLE drive) can lay out each track's sectors in physical order.
        /// </summary>
        /// <param name="track">1-based track number.</param>
        /// <returns>The number of 256-byte sectors on that track.</returns>
        public static int SectorsOnTrack(int track) => SectorsPerTrack(track);

        /// <summary>
        /// Copy one raw 256-byte sector (the on-disk image of track/sector, INCLUDING the
        /// 2-byte track/sector link in bytes 0-1) into <paramref name="destination"/>. This is
        /// the verbatim sector content the GCR encoder turns into a data block — it is NOT the
        /// de-linked file payload that <see cref="ReadFile"/> returns.
        /// </summary>
        /// <param name="track">1-based track number (1..<see cref="TrackCount"/>).</param>
        /// <param name="sector">0-based sector number on that track.</param>
        /// <param name="destination">Target span; must be at least 256 bytes.</param>
        /// <exception cref="System.ArgumentOutOfRangeException">The track/sector is outside the image geometry.</exception>
        /// <exception cref="System.ArgumentException"><paramref name="destination"/> is shorter than 256 bytes.</exception>
        public void ReadRawSector(int track, int sector, System.Span<byte> destination)
        {
            if (track < 1 || track > _tracks)
            {
                throw new System.ArgumentOutOfRangeException(nameof(track), track, "track outside image geometry");
            }
            if (sector < 0 || sector >= SectorsOnImageTrack(track))
            {
                throw new System.ArgumentOutOfRangeException(nameof(sector), sector, "sector outside track");
            }
            if (destination.Length < 256)
            {
                throw new System.ArgumentException("destination must be at least 256 bytes", nameof(destination));
            }
            int off = Offset(track, sector);
            // Copy verbatim — explicit loop (no LINQ/Array.Copy ceremony for a fixed 256-byte block).
            for (int i = 0; i < 256; i++)
            {
                destination[i] = _data[off + i];
            }
        }

        /// <summary>
        /// The two raw disk-ID bytes (BAM offset $A2/$A3 on track 18/0). The GCR sector header
        /// carries these as <c>id1</c>/<c>id2</c>, so the LLE drive's track builder needs the
        /// raw bytes (not the PETSCII-decoded string <see cref="DiskId"/> exposes).
        /// </summary>
        /// <param name="id1">Receives the first ID byte (BAM $A2).</param>
        /// <param name="id2">Receives the second ID byte (BAM $A3).</param>
        public void GetRawDiskId(out byte id1, out byte id2)
        {
            int bamBase = Offset(18, 0);
            id1 = _data[bamBase + 0xA2];
            id2 = _data[bamBase + 0xA3];
        }

        /// <inheritdoc/>
        public string DiskName => PetsciiHelper.FromField(_data, Offset(18, 0) + 0x90, 16);

        /// <inheritdoc/>
        public string DiskId => PetsciiHelper.FromField(_data, Offset(18, 0) + 0xA2, 2);

        /// <inheritdoc/>
        public string DosType => PetsciiHelper.FromField(_data, Offset(18, 0) + 0xA5, 2);

        /// <inheritdoc/>
        public int BlocksFree
        {
            get
            {
                int bamBase = Offset(18, 0);
                int free = 0;
                // Side-1 BAM: 4 bytes per track from offset 4, first byte = free count.
                for (int t = 1; t <= 35; t++)
                {
                    if (t == 18)
                    {
                        continue; // the directory track is not counted as free
                    }
                    free += _data[bamBase + 4 + (t - 1) * 4];
                }
                if (_tracks == 70)
                {
                    // Side-2 free counts (tracks 36-70) live at BAM offset $DD, one byte each.
                    for (int t = 36; t <= 70; t++)
                    {
                        free += _data[bamBase + 0xDD + (t - 36)];
                    }
                }
                return free;
            }
        }

        /// <inheritdoc/>
        public IReadOnlyList<CbmFileEntry> Directory()
        {
            List<CbmFileEntry> entries = new List<CbmFileEntry>();

            int bamBase = Offset(18, 0);
            int t = _data[bamBase + 0];
            int s = _data[bamBase + 1];
            // CBM disks normally chain the directory from 18/1 regardless of the BAM link.
            if (t == 0)
            {
                t = 18;
                s = 1;
            }

            int guard = 0;
            while (t != 0 && guard++ < 1000)
            {
                int secOff = Offset(t, s);
                int nextT = _data[secOff + 0];
                int nextS = _data[secOff + 1];

                for (int e = 0; e < 8; e++)
                {
                    int b = secOff + e * 32;
                    byte typeByte = _data[b + 2];
                    if (typeByte == 0)
                    {
                        continue; // empty / scratched slot
                    }
                    CbmFileType type = (CbmFileType)(typeByte & 0x0F);
                    bool closed = (typeByte & 0x80) != 0;
                    bool locked = (typeByte & 0x40) != 0;
                    string name = PetsciiHelper.FromField(_data, b + 5, 16);
                    int blocks = _data[b + 30] | (_data[b + 31] << 8);
                    entries.Add(new CbmFileEntry(name, type, blocks, _data[b + 3], _data[b + 4], locked, closed));
                }

                t = nextT;
                s = nextS;
            }

            return entries;
        }

        /// <inheritdoc/>
        public byte[]? ReadFile(string name)
        {
            CbmFileEntry? match = FindEntry(name);
            if (match is null)
            {
                return null;
            }
            return ReadChain(match.StartTrack, match.StartSector);
        }

        private CbmFileEntry? FindEntry(string pattern)
        {
            string p = pattern.ToUpperInvariant();
            IReadOnlyList<CbmFileEntry> dir = Directory();
            for (int i = 0; i < dir.Count; i++)
            {
                if (Matches(dir[i].Name.ToUpperInvariant(), p))
                {
                    return dir[i];
                }
            }
            return null;
        }

        // CBM pattern: '*' matches the rest, '?' matches any one character.
        private static bool Matches(string name, string pattern)
        {
            for (int i = 0; i < pattern.Length; i++)
            {
                char pc = pattern[i];
                if (pc == '*')
                {
                    return true;
                }
                if (i >= name.Length)
                {
                    return false;
                }
                if (pc != '?' && pc != name[i])
                {
                    return false;
                }
            }
            return pattern.Length == name.Length;
        }

        private byte[] ReadChain(int track, int sector)
        {
            List<byte> bytes = new List<byte>();
            int t = track;
            int s = sector;
            int guard = 0;
            while (t != 0 && guard++ < 4000)
            {
                int off = Offset(t, s);
                int nextT = _data[off + 0];
                int nextS = _data[off + 1];
                if (nextT == 0)
                {
                    // Last sector: nextS holds the index of the last used byte.
                    int used = nextS;
                    for (int i = 2; i <= used && i < 256; i++)
                    {
                        bytes.Add(_data[off + i]);
                    }
                    break;
                }
                for (int i = 2; i < 256; i++)
                {
                    bytes.Add(_data[off + i]);
                }
                t = nextT;
                s = nextS;
            }
            return bytes.ToArray();
        }

        /// <inheritdoc/>
        public bool WriteFile(string name, byte[] fileData)
        {
            if (string.IsNullOrEmpty(name) || fileData == null || fileData.Length == 0)
            {
                return false;
            }

            // Replace an existing same-named file (free its blocks + clear its slot) so a
            // re-SAVE doesn't leak sectors or leave a stale duplicate.
            ScratchIfExists(name);

            int blocks = (fileData.Length + (SectorDataBytes - 1)) / SectorDataBytes;

            // Allocate every data sector up front so a disk-full failure rolls back cleanly.
            int[] track = new int[blocks];
            int[] sector = new int[blocks];
            for (int i = 0; i < blocks; i++)
            {
                if (!AllocateSector(out track[i], out sector[i]))
                {
                    for (int j = 0; j < i; j++)
                    {
                        FreeSector(track[j], sector[j]);
                    }
                    return false; // disk full
                }
            }

            if (!FindFreeDirSlot(out int dirOff))
            {
                for (int j = 0; j < blocks; j++)
                {
                    FreeSector(track[j], sector[j]);
                }
                return false; // directory full
            }

            // Write the data as a track/sector-linked chain.
            int pos = 0;
            for (int i = 0; i < blocks; i++)
            {
                int off = Offset(track[i], sector[i]);
                int remaining = fileData.Length - pos;
                int chunk = remaining > SectorDataBytes ? SectorDataBytes : remaining;

                if (i < blocks - 1)
                {
                    _data[off + 0] = (byte)track[i + 1];
                    _data[off + 1] = (byte)sector[i + 1];
                }
                else
                {
                    // Last sector: link track 0, and byte 1 = index of the last used byte
                    // (matches ReadChain, which reads bytes 2..thatIndex inclusive).
                    _data[off + 0] = 0;
                    _data[off + 1] = (byte)(chunk + 1);
                }

                for (int k = 0; k < SectorDataBytes; k++)
                {
                    _data[off + 2 + k] = k < chunk ? fileData[pos + k] : (byte)0;
                }
                pos += chunk;
            }

            // Write the directory entry: closed PRG, start T/S, 16-char $A0-padded name, block count.
            _data[dirOff + 2] = 0x82;            // file type: closed (bit 7) PRG (low nibble 2)
            _data[dirOff + 3] = (byte)track[0];
            _data[dirOff + 4] = (byte)sector[0];
            for (int i = 0; i < 16; i++)
            {
                _data[dirOff + 5 + i] = i < name.Length ? (byte)name[i] : (byte)0xA0;
            }
            _data[dirOff + 30] = (byte)(blocks & 0xFF);
            _data[dirOff + 31] = (byte)((blocks >> 8) & 0xFF);

            Persist();
            return true;
        }

        // Free a same-named file's blocks and clear its directory slot, so a re-SAVE
        // overwrites rather than duplicating. No-op when the name is not present.
        private void ScratchIfExists(string name)
        {
            string want = name.ToUpperInvariant();

            int bamBase = Offset(DirTrack, 0);
            int t = DirTrack;
            int s = 1;
            int guard = 0;
            while (t != 0 && guard++ < 1000)
            {
                int secOff = Offset(t, s);
                int nextT = _data[secOff + 0];
                int nextS = _data[secOff + 1];

                for (int e = 0; e < 8; e++)
                {
                    int b = secOff + e * 32;
                    if (_data[b + 2] == 0)
                    {
                        continue;
                    }
                    string entry = PetsciiHelper.FromField(_data, b + 5, 16).ToUpperInvariant();
                    if (entry == want)
                    {
                        FreeChain(_data[b + 3], _data[b + 4]);
                        _data[b + 2] = 0; // scratch the slot
                    }
                }

                t = nextT;
                s = nextS;
            }
            _ = bamBase;
        }

        // Walk and free a file's sector chain in the BAM.
        private void FreeChain(int track, int sector)
        {
            int t = track;
            int s = sector;
            int guard = 0;
            while (t != 0 && guard++ < 4000)
            {
                int off = Offset(t, s);
                int nextT = _data[off + 0];
                int nextS = _data[off + 1];
                FreeSector(t, s);
                if (nextT == 0)
                {
                    break;
                }
                t = nextT;
                s = nextS;
            }
        }

        // Allocate the first free sector (side 1, tracks 1-35, skipping the directory
        // track) by clearing its BAM bit and decrementing the track's free count. Side 2
        // of a .d71 is intentionally left unused (its BAM lives in a separate sector).
        private bool AllocateSector(out int track, out int sector)
        {
            int bamBase = Offset(DirTrack, 0);
            for (int t = 1; t <= 35; t++)
            {
                if (t == DirTrack)
                {
                    continue;
                }
                int entry = bamBase + 4 + (t - 1) * 4;
                if (_data[entry] == 0)
                {
                    continue; // no free sectors on this track
                }
                int spt = SectorsPerTrack(t);
                for (int s = 0; s < spt; s++)
                {
                    int byteIdx = entry + 1 + (s >> 3);
                    int bit = 1 << (s & 7);
                    if ((_data[byteIdx] & bit) != 0)
                    {
                        _data[byteIdx] &= (byte)~bit; // mark used (bit clear)
                        _data[entry]--;               // one fewer free
                        track = t;
                        sector = s;
                        return true;
                    }
                }
            }
            track = 0;
            sector = 0;
            return false;
        }

        // Return a sector to the BAM: set its bit and bump the track's free count.
        private void FreeSector(int track, int sector)
        {
            if (track < 1 || track > 35)
            {
                return;
            }
            int entry = Offset(DirTrack, 0) + 4 + (track - 1) * 4;
            int byteIdx = entry + 1 + (sector >> 3);
            int bit = 1 << (sector & 7);
            if ((_data[byteIdx] & bit) == 0)
            {
                _data[byteIdx] |= (byte)bit;
                _data[entry]++;
            }
        }

        // Find the first empty directory slot in the 18/1 chain. Does not extend the
        // chain — returns false when every existing slot is used.
        private bool FindFreeDirSlot(out int dirOff)
        {
            int t = DirTrack;
            int s = 1;
            int guard = 0;
            while (t != 0 && guard++ < 1000)
            {
                int secOff = Offset(t, s);
                int nextT = _data[secOff + 0];
                int nextS = _data[secOff + 1];
                for (int e = 0; e < 8; e++)
                {
                    int b = secOff + e * 32;
                    if (_data[b + 2] == 0)
                    {
                        dirOff = b;
                        return true;
                    }
                }
                t = nextT;
                s = nextS;
            }
            dirOff = 0;
            return false;
        }

        // Flush the mutated image back to its host file (best-effort; no-op in-memory).
        private void Persist()
        {
            if (string.IsNullOrEmpty(_backingPath))
            {
                return;
            }
            try
            {
                File.WriteAllBytes(_backingPath, _data);
            }
            catch (IOException)
            {
                // Best-effort — a failed flush leaves the change in memory only.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // Byte offset of a track/sector within the image (1-based track).
        private int Offset(int track, int sector)
        {
            int sectorsBefore = 0;
            for (int t = 1; t < track; t++)
            {
                sectorsBefore += SectorsOnImageTrack(t);
            }
            return (sectorsBefore + sector) * 256;
        }

        private static int SectorsPerTrack(int track)
        {
            // Side 1 (tracks 1-35) and the mirrored side 2 (36-70) share the zone map.
            int t = track > 35 ? track - 35 : track;
            if (t <= 17)
            {
                return 21;
            }
            if (t <= 24)
            {
                return 19;
            }
            if (t <= 30)
            {
                return 18;
            }
            return 17;
        }
    }
}
