//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common;
using RetroIO.Storage.Formats.Images;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Puts the tracks a drive wrote on a disk from a <c>.g64</c> file back into that file, bit for bit and with
    /// their speed. The file is written as soon as the head stops writing, for the reason
    /// <see cref="GcrImageWriteBack"/> gives: nothing written waits in memory.
    /// </summary>
    public sealed class G64WriteBack : IGcrWriteBack
    {
        private readonly GcrDisk _disk;
        private readonly G64Image _image;
        private readonly string _path;

        // The image has something the file has not: the last write of the file failed.
        private bool _fileIsBehind;

        /// <summary>Links a disk to the file it was built from.</summary>
        /// <param name="disk">The disk, from <see cref="G64Disk.Read"/>.</param>
        /// <param name="image">The file's content, from the same call.</param>
        /// <param name="path">The file.</param>
        public G64WriteBack(GcrDisk disk, G64Image image, string path)
        {
            _disk = disk;
            _image = image;
            _path = path;
        }

        /// <inheritdoc/>
        public string? FilePath => _path;

        /// <summary>Always: a <c>.g64</c> of the 1541 has one side.</summary>
        public bool SecondSideCannotBeWritten => true;

        /// <inheritdoc/>
        public void NoteWritingAfterAPause()
        {
        }

        /// <inheritdoc/>
        public void SaveTrack(int side, int physicalTrack)
        {
            if (side == 0 && TakeTrack(physicalTrack))
            {
                WriteFile();
            }
        }

        /// <inheritdoc/>
        public void SaveAll()
        {
            bool changed = _fileIsBehind;
            for (int track = 1; track <= GcrDisk.LastHeadTrack; track++)
            {
                changed |= TakeTrack(track);
            }
            if (changed)
            {
                WriteFile();
            }
        }

        // Takes a track and the half track after it into the image; false when the head changed neither.
        private bool TakeTrack(int physicalTrack)
        {
            int place = 2 * (physicalTrack - 1);
            bool onTrack = TakePlace(place, _disk.GetTrack(physicalTrack));
            bool between = TakePlace(place + 1, _disk.GetHalfTrackAfter(physicalTrack));
            return onTrack || between;
        }

        private bool TakePlace(int place, GcrTrack? track)
        {
            if (track == null || !track.IsDirty)
            {
                return false;
            }
            track.ClearDirty();
            if (place >= _image.HalfTracks || track.ByteLength > _image.LargestTrackBytes)
            {
                Logger.Log(
                    $"GCR disk: track {place / 2 + 1} was written, but the file '{_path}' has no room for it. "
                    + "What was written stays in memory until the disk is ejected and is not saved.",
                    Logger.LogLevel.Warning);
                return false;
            }

            if (track.HasOneSpeed)
            {
                _image.WriteTrack(place, track.RawData, GcrSpeedZone.OfCell(track.CellOfByte(0)));
                return true;
            }

            // Two bits for each byte, the first byte in the two highest bits (G64Track.SpeedMap).
            byte[] map = new byte[(_image.LargestTrackBytes + 3) / 4];
            for (int i = 0; i < track.ByteLength; i++)
            {
                map[i >> 2] |= (byte)(GcrSpeedZone.OfCell(track.CellOfByte(i)) << (6 - 2 * (i & 3)));
            }
            _image.WriteTrack(place, track.RawData, map);
            return true;
        }

        private void WriteFile()
        {
            try
            {
                using FileStream file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                _image.Save(file);
                _fileIsBehind = false;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _fileIsBehind = true;
                Logger.Log(
                    $"GCR disk: the file '{_path}' could not be written ({e.Message}). It is tried again at the next write and at the eject.",
                    Logger.LogLevel.Error);
            }
        }
    }
}
