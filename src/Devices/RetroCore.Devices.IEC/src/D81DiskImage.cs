//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// A 1581 disk image (<c>.d81</c>) — an 800 KB double-sided 3.5" image.
    /// </summary>
    /// <remarks>
    /// Layout per Peter Schepers' D81 documentation (the 1581 counterpart of the
    /// D64 spec cited by <see cref="CbmDiskImage"/>):
    ///  - 80 tracks, a constant 40 sectors/track, 256 bytes/sector = 819,200 bytes.
    ///    An optional 3200-byte error-info map may follow (822,400 bytes total).
    ///  - The header, BAM and directory all live on track 40, sectors 0..n.
    ///  - The header sector (40/0) holds the first-directory-sector link at bytes
    ///    0-1, the 16-byte disk name at <c>$04</c>, the disk ID at <c>$16</c> and
    ///    the DOS type ("3D") at <c>$19</c>.
    ///  - The BAM spans two sectors: 40/1 covers tracks 1-40 and 40/2 covers
    ///    tracks 41-80. Each track entry is 6 bytes starting at offset <c>$10</c>,
    ///    the first byte being the free-sector count for that track.
    ///  - The directory is a track/sector-linked chain (normally from 40/3) of
    ///    8 thirty-two-byte entries per sector — byte-for-byte identical to the
    ///    1541 directory entry, so the entry parsing is shared in spirit with
    ///    <see cref="CbmDiskImage"/> (filename at offset 5, type at offset 2,
    ///    block count at offsets 30-31).
    /// </remarks>
    public sealed class D81DiskImage : IDiskImage, IWritableDiskImage
    {
        // 1581 geometry: 80 tracks, constant 40 sectors/track, 256-byte sectors.
        private const int Tracks = 80;
        private const int SectorsPerTrack = 40;
        private const int SectorSize = 256;
        private const int SectorDataBytes = 254; // sector minus its 2-byte T/S link
        private const int ImageBytes = Tracks * SectorsPerTrack * SectorSize; // 819,200
        private const int DirTrack = 40;   // header / BAM / directory all live here

        private readonly byte[] _data;
        private readonly string? _backingPath;  // host file to persist writes to, or null

        /// <summary>Parse a 1581 disk image from its raw bytes.</summary>
        /// <param name="data">
        /// The <c>.d81</c> image bytes (819,200, or 822,400 with the trailing error map).
        /// </param>
        /// <param name="backingPath">
        /// Optional host file the image is read from; a successful <see cref="WriteFile"/>
        /// flushes the mutated image back to it. <c>null</c> keeps the image in memory only.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="data"/> is not a recognised 1581 image size.
        /// </exception>
        public D81DiskImage(byte[] data, string? backingPath = null)
        {
            if (data.Length != ImageBytes && data.Length != ImageBytes + Tracks * SectorsPerTrack)
            {
                throw new ArgumentException($"Unrecognised 1581 (.d81) image size: {data.Length} bytes", nameof(data));
            }
            _data = data;
            _backingPath = backingPath;
        }

        /// <summary>True for an image carrying the trailing error-info map.</summary>
        public bool HasErrorInfo => _data.Length == ImageBytes + Tracks * SectorsPerTrack;

        /// <inheritdoc/>
        public string DiskName => PetsciiHelper.FromField(_data, Offset(DirTrack, 0) + 0x04, 16);

        /// <inheritdoc/>
        public string DiskId => PetsciiHelper.FromField(_data, Offset(DirTrack, 0) + 0x16, 2);

        /// <inheritdoc/>
        public string DosType => PetsciiHelper.FromField(_data, Offset(DirTrack, 0) + 0x19, 2);

        /// <inheritdoc/>
        public int BlocksFree
        {
            get
            {
                int free = 0;
                // BAM 40/1 covers tracks 1-40; 40/2 covers tracks 41-80. Each track's
                // free-sector count is the first byte of its 6-byte entry, the entries
                // starting at offset $10. The directory track (40) is excluded — the
                // 1581 reports the whole directory track as unavailable, exactly as the
                // 1541 excludes track 18.
                int bam1 = Offset(DirTrack, 1);
                int bam2 = Offset(DirTrack, 2);
                for (int t = 1; t <= Tracks; t++)
                {
                    if (t == DirTrack)
                    {
                        continue;
                    }
                    if (t <= 40)
                    {
                        free += _data[bam1 + 0x10 + (t - 1) * 6];
                    }
                    else
                    {
                        free += _data[bam2 + 0x10 + (t - 41) * 6];
                    }
                }
                return free;
            }
        }

        /// <inheritdoc/>
        public IReadOnlyList<CbmFileEntry> Directory()
        {
            List<CbmFileEntry> entries = new List<CbmFileEntry>();

            // The header sector (40/0) links to the first directory sector; CBM disks
            // normally start the directory at 40/3 regardless of that link.
            int headerOff = Offset(DirTrack, 0);
            int t = _data[headerOff + 0];
            int s = _data[headerOff + 1];
            if (t == 0)
            {
                t = DirTrack;
                s = 3;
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

            ScratchIfExists(name);

            int blocks = (fileData.Length + (SectorDataBytes - 1)) / SectorDataBytes;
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
                    _data[off + 0] = 0;
                    _data[off + 1] = (byte)(chunk + 1);
                }

                for (int k = 0; k < SectorDataBytes; k++)
                {
                    _data[off + 2 + k] = k < chunk ? fileData[pos + k] : (byte)0;
                }
                pos += chunk;
            }

            _data[dirOff + 2] = 0x82;            // closed PRG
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

        // The BAM free-count byte offset for a track: 40/1 covers tracks 1-40, 40/2
        // covers 41-80; each track is a 6-byte entry (free count + 5-byte bitmap) from $10.
        private int BamEntry(int track)
        {
            return track <= 40
                ? Offset(DirTrack, 1) + 0x10 + (track - 1) * 6
                : Offset(DirTrack, 2) + 0x10 + (track - 41) * 6;
        }

        // Allocate the first free sector (any track except the directory track).
        private bool AllocateSector(out int track, out int sector)
        {
            for (int t = 1; t <= Tracks; t++)
            {
                if (t == DirTrack)
                {
                    continue;
                }
                int entry = BamEntry(t);
                if (_data[entry] == 0)
                {
                    continue;
                }
                for (int s = 0; s < SectorsPerTrack; s++)
                {
                    int byteIdx = entry + 1 + (s >> 3);
                    int bit = 1 << (s & 7);
                    if ((_data[byteIdx] & bit) != 0)
                    {
                        _data[byteIdx] &= (byte)~bit;
                        _data[entry]--;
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

        private void FreeSector(int track, int sector)
        {
            if (track < 1 || track > Tracks || track == DirTrack)
            {
                return;
            }
            int entry = BamEntry(track);
            int byteIdx = entry + 1 + (sector >> 3);
            int bit = 1 << (sector & 7);
            if ((_data[byteIdx] & bit) == 0)
            {
                _data[byteIdx] |= (byte)bit;
                _data[entry]++;
            }
        }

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

        private void ScratchIfExists(string name)
        {
            string want = name.ToUpperInvariant();
            int t = DirTrack;
            int s = 3;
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
                    if (PetsciiHelper.FromField(_data, b + 5, 16).ToUpperInvariant() == want)
                    {
                        FreeChain(_data[b + 3], _data[b + 4]);
                        _data[b + 2] = 0;
                    }
                }
                t = nextT;
                s = nextS;
            }
        }

        private bool FindFreeDirSlot(out int dirOff)
        {
            int t = DirTrack;
            int s = 3;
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

        /// <summary>
        /// True when the image comes from a file that is marked read-only on the host: a drive
        /// must treat the disk as write protected, as a write could not reach the file.
        /// </summary>
        public bool IsReadOnly => HostImageFile.IsMarkedReadOnly(_backingPath);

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
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // Byte offset of a track/sector within the image (1-based track, constant
        // 40 sectors/track — no zones, unlike the 1541/1571).
        private static int Offset(int track, int sector)
        {
            return ((track - 1) * SectorsPerTrack + sector) * SectorSize;
        }
    }
}
