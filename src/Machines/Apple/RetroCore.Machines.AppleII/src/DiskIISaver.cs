//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using RetroCore.Common;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Puts what the head of a Disk II drive has written into the file of the disk, each time it stops writing,
    /// so nothing that was written waits in memory.
    /// </summary>
    /// <remarks>
    /// <para>A disk of sectors (<c>.dsk</c>, <c>.do</c>, <c>.po</c>) gets the sectors of the track that changed. A sector
    /// that cannot be read back (another format, a copy protection) is not in the file: it stays on the disk in the
    /// drive until that is taken out, and the log says so. The volume number is not in such a file either.</para>
    /// <para>A <c>.woz</c> file gets the bits of the whole track and a new checksum. It has no room for a track that
    /// it did not have.</para>
    /// </remarks>
    public sealed class DiskIISaver
    {
        private readonly MachineStorageManager _storage;
        private readonly string _controllerId;
        private readonly int _drive;
        private readonly int[]? _interleave;

        private readonly byte[] _sectors = new byte[DiskIIGcr.TrackImageSize];
        private readonly byte[] _inFile = new byte[DiskIIGcr.TrackImageSize];
        private bool _saidWhatIsNotSaved;

        /// <summary>Makes the saver of the disk in a drive.</summary>
        /// <param name="storage">Holds the disk's file.</param>
        /// <param name="controllerId">The name of the controller there.</param>
        /// <param name="drive">The drive, 0 or 1.</param>
        /// <param name="interleave">Which sector of the file each sector of a track is, or null for a <c>.woz</c> file.</param>
        public DiskIISaver(MachineStorageManager storage, string controllerId, int drive, int[]? interleave)
        {
            _storage = storage;
            _controllerId = controllerId;
            _drive = drive;
            _interleave = interleave;
        }

        /// <summary>Saves the tracks that were written on.</summary>
        /// <param name="disk">The disk.</param>
        public void Save(WozImage disk)
        {
            for (int t = 0; t < disk.TrackCount; t++)
            {
                if (!disk.TakeChanged(t)) continue;
                try
                {
                    bool saved = _interleave != null ? SaveSectors(disk, t) : SaveBits(disk, t);
                    if (!saved) SayWhatIsNotSaved(t);
                }
                catch (Exception e) when (e is IOException || e is InvalidOperationException)
                {
                    Logger.Log($"[Apple II] Drive {_drive + 1}: what was written could not be saved: {e.Message}", Logger.LogLevel.Error);
                }
            }
        }

        private bool SaveSectors(WozImage disk, int track)
        {
            if (track >= DiskIIGcr.Tracks) return false;
            int read = DiskIIGcr.DecodeTrack(disk, track, track, _sectors);
            long start = (long)track * DiskIIGcr.TrackImageSize;
            _storage.ReadBlockInto(_controllerId, _drive, start, _inFile, 0, _inFile.Length);
            for (int s = 0; s < DiskIIGcr.SectorsPerTrack; s++)
            {
                if ((read & (1 << s)) == 0) continue;
                int at = _interleave![s] * DiskIIGcr.SectorSize;
                ReadOnlySpan<byte> sector = _sectors.AsSpan(s * DiskIIGcr.SectorSize, DiskIIGcr.SectorSize);
                if (sector.SequenceEqual(_inFile.AsSpan(at, DiskIIGcr.SectorSize))) continue;
                _storage.WriteBlock(_controllerId, _drive, start + at, sector.ToArray());
            }
            return read == (1 << DiskIIGcr.SectorsPerTrack) - 1;
        }

        private bool SaveBits(WozImage disk, int track)
        {
            if (!disk.TryPutInFile(track, out int at, out byte[] bits, out uint crc)) return false;
            _storage.WriteBlock(_controllerId, _drive, at, bits);
            if (crc == 0) return true;
            byte[] checksum = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(checksum, crc);
            _storage.WriteBlock(_controllerId, _drive, WozImage.ChecksumAt, checksum);
            return true;
        }

        private void SayWhatIsNotSaved(int track)
        {
            if (_saidWhatIsNotSaved) return;
            _saidWhatIsNotSaved = true;
            Logger.Log(
                $"[Apple II] Drive {_drive + 1}: something was written on track {track} that the disk file has no place for. "
                + "It stays on the disk in the drive until that is taken out. A .woz disk keeps every format on the tracks it has.",
                Logger.LogLevel.Warning);
        }
    }
}
