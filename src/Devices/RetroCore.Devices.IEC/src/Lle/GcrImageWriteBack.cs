//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Carries what the drive's write head put on a <see cref="GcrDisk"/> back into the
    /// <see cref="CbmDiskImage"/> the disk was built from, sector by sector.
    /// </summary>
    /// <remarks>
    /// <para><b>When.</b> The drive calls <see cref="SaveTrack"/> each time the head stops
    /// writing (and before it leaves a track it wrote on). The track is decoded
    /// (<see cref="GcrTrackDecoder"/>) and every sector whose bytes differ from the image is
    /// written into the image, which puts those 256 bytes into the image file at once
    /// (<see cref="CbmDiskImage.WriteRawSector"/>). So there is never a written sector waiting
    /// in memory: an eject, a detach or the program ending loses nothing. This was chosen over
    /// "save when the motor stops" or "save on eject" because those leave a window in which a
    /// stopped machine loses work, and one sector write is small.</para>
    ///
    /// <para><b>A sector that does not decode</b> (no header found, a GCR code that does not
    /// exist, a checksum that does not fit) is NOT written to the image: the image keeps the
    /// sector as it was. The bits stay on the GCR track in memory, so the running drive reads
    /// back exactly what it wrote, and the sector is counted in <see cref="SectorsNotInImage"/>
    /// and reported once in the log. When the disk is ejected those bits are gone. The same
    /// holds for a track the image has no room for: tracks past the end of the image, and the
    /// second side of a one-sided image that has no file.</para>
    ///
    /// <para><b>Side two of a disk that came from a <c>.d64</c> file</b> (Ronny's decision of
    /// 2026-12-26; before it, side two stayed in memory and was lost at the eject without a
    /// word). A <c>.d64</c> file has no room for a second side. At the first write to side two
    /// (the 1571's format in 1571 mode does that):</para>
    /// <list type="bullet">
    ///   <item><description>a new <c>.d71</c> file is made beside the <c>.d64</c>
    ///   (<see cref="CbmDiskImage.NewDoubleSidedFile"/>: same name, never over a file that
    ///   exists). Its side one is the disk as the drive holds it at that moment, so nothing
    ///   written is lost;</description></item>
    ///   <item><description>the <c>.d64</c> file is put back to what it held before the run
    ///   of writes that reached side two, and nothing more is written into it. A format
    ///   writes tracks of side one before its new directory, so without this the
    ///   <c>.d64</c> would be left half formatted. "Before the run of writes" is the last
    ///   time the head started to write after not writing for 2 seconds
    ///   (<see cref="NoteWritingAfterAPause"/>): a format never pauses that long, and a file
    ///   saved earlier, with the user typing in between, stays in the <c>.d64</c>. (The
    ///   drive's motor is no use for this: the 1571 ROM was measured to keep it on for up
    ///   to 23 seconds after a save.);</description></item>
    ///   <item><description>the drive goes on with the <c>.d71</c> file, and
    ///   <see cref="ImageFileChanged"/> and one log line name both files.</description></item>
    /// </list>
    /// <para>A 40- or 42-track image cannot become a <c>.d71</c>
    /// (<see cref="CbmDiskImage.CanBecomeDoubleSided"/>); the drive mechanism does not write
    /// side two of such a disk at all (<see cref="SecondSideCannotBeWritten"/>).</para>
    /// </remarks>
    public sealed class GcrImageWriteBack : IGcrWriteBack
    {
        // Most sectors on a track (zone 3).
        private const int MaxSectors = 21;

        private readonly GcrDisk _disk;

        // The image that receives the sectors. Changes once, when a one-sided image becomes a
        // two-sided file (BecomeTwoSided).
        private CbmDiskImage _image;

        // The one-sided image's bytes as they were when the head last started to write after
        // a pause (or at the mount); null for an image that cannot become two-sided. See the
        // class remarks.
        private readonly byte[]? _beforeTheseWrites;

        // True after making the two-sided file failed, so it is tried (and reported) once.
        private bool _twoSidedFileFailed;

        // Per side, track and sector: true while what is on the GCR track is not in the image.
        private readonly bool[] _notInImage;

        // Work buffers, kept so a save allocates nothing.
        private readonly byte[] _decoded = new byte[MaxSectors * GcrCodec.SectorDataSize];
        private readonly bool[] _good = new bool[MaxSectors];
        private readonly byte[] _current = new byte[GcrCodec.SectorDataSize];

        private int _sectorsNotInImage;
        private long _sectorsWritten;

        /// <summary>Links a GCR disk to the image it was built from.</summary>
        /// <param name="disk">The GCR disk the drive reads and writes.</param>
        /// <param name="image">The image the disk was built from; it receives the changed sectors.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public GcrImageWriteBack(GcrDisk disk, CbmDiskImage image)
        {
            _disk = disk ?? throw new ArgumentNullException(nameof(disk));
            _image = image ?? throw new ArgumentNullException(nameof(image));
            _notInImage = new bool[2 * GcrDisk.LastHeadTrack * MaxSectors];
            if (image.CanBecomeDoubleSided && !image.IsReadOnly)
            {
                _beforeTheseWrites = image.CopyBytes();
            }
        }

        /// <summary>
        /// Raised once, when the disk's one-sided image file was left and the drive went on
        /// with a new two-sided file (see the class remarks). Arguments: the file left as it
        /// was, the new file. The host shows the new file as the disk's file from then on.
        /// </summary>
        public event Action<string, string>? ImageFileChanged;

        /// <summary>The image that receives the sectors.</summary>
        public CbmDiskImage Image => _image;

        /// <summary>The image's file, or <see langword="null"/> when it has none.</summary>
        public string? FilePath => _image.BackingPath;

        /// <summary>
        /// True when side two of this disk can never be kept: the image has 40 tracks, and a
        /// two-sided image file holds 35 per side. The drive mechanism then leaves side two
        /// unwritten, so the drive's ROM reports an error where a write would be lost.
        /// </summary>
        public bool SecondSideCannotBeWritten => !_image.IsDoubleSided && _image.TrackCount > GcrDisk.TracksPerSideOfDoubleSidedDisk;

        /// <summary>
        /// Told by the drive mechanism each time the head starts to write after a pause of 2
        /// seconds or more (and so at the first write to a disk): the one-sided image's bytes
        /// of this moment are what its file is put back to if side two is written before the
        /// next such pause.
        /// </summary>
        public void NoteWritingAfterAPause()
        {
            if (_beforeTheseWrites != null && !_image.IsDoubleSided)
            {
                _image.CopyBytesTo(_beforeTheseWrites);
            }
        }

        /// <summary>
        /// How many sectors now hold something on the GCR track that could not be put into the
        /// image (see the class remarks). 0 means the image holds everything that was written.
        /// </summary>
        public int SectorsNotInImage => _sectorsNotInImage;

        /// <summary>How many sector writes have gone into the image since the disk was mounted.</summary>
        public long SectorsWritten => _sectorsWritten;

        /// <summary>
        /// Decodes one track, when the write head changed it, and writes its changed sectors into
        /// the image.
        /// </summary>
        /// <param name="side">0 or 1.</param>
        /// <param name="physicalTrack">The head position of the track, 1-based.</param>
        public void SaveTrack(int side, int physicalTrack)
        {
            GcrTrack track = _disk.GetTrack(side, physicalTrack);
            if (!track.IsDirty)
            {
                return;
            }
            track.ClearDirty();

            if (side == 1 && !_image.IsDoubleSided && _beforeTheseWrites != null && !_twoSidedFileFailed)
            {
                BecomeTwoSided();
            }

            int imageTrack = GcrDisk.ImageTrackNumber(side, physicalTrack);
            bool imageHasTrack = imageTrack <= _image.TrackCount && (side == 0 || _image.IsDoubleSided);
            int flagBase = (side * GcrDisk.LastHeadTrack + (physicalTrack - 1)) * MaxSectors;
            if (!imageHasTrack)
            {
                if (!_notInImage[flagBase])
                {
                    _notInImage[flagBase] = true;
                    _sectorsNotInImage++;
                    Logger.Log(
                        $"GCR disk: side {side} track {physicalTrack} was written, but the image has no such track. "
                        + "What was written stays in memory until the disk is ejected and is not saved.",
                        Logger.LogLevel.Warning);
                }
                return;
            }

            int sectors = _image.SectorsOnImageTrack(imageTrack);
            GcrTrackDecoder.DecodeSectors(track, imageTrack, sectors, _decoded, _good);

            int newlyLost = 0;
            int firstLost = -1;
            for (int s = 0; s < sectors; s++)
            {
                if (!_good[s])
                {
                    if (!_notInImage[flagBase + s])
                    {
                        _notInImage[flagBase + s] = true;
                        _sectorsNotInImage++;
                        newlyLost++;
                        if (firstLost < 0)
                        {
                            firstLost = s;
                        }
                    }
                    continue;
                }

                if (_notInImage[flagBase + s])
                {
                    _notInImage[flagBase + s] = false;
                    _sectorsNotInImage--;
                }

                ReadOnlySpan<byte> decoded = _decoded.AsSpan(s * GcrCodec.SectorDataSize, GcrCodec.SectorDataSize);
                _image.ReadRawSector(imageTrack, s, _current);
                if (decoded.SequenceEqual(_current))
                {
                    continue;
                }

                _sectorsWritten++;
                if (!_image.WriteRawSector(imageTrack, s, decoded))
                {
                    Logger.Log(
                        $"GCR disk: track {imageTrack} sector {s} could not be written to the image file "
                        + $"'{_image.BackingPath}'. The image in memory has it; the file will be written whole at the next write or on eject.",
                        Logger.LogLevel.Error);
                }
            }

            if (newlyLost > 0)
            {
                Logger.Log(
                    $"GCR disk: after a write, {newlyLost} sector(s) on track {imageTrack} do not decode (first: sector {firstLost}). "
                    + "The image keeps their old content; what was written stays in memory until the disk is ejected.",
                    Logger.LogLevel.Warning);
            }
        }

        // Side two of a disk from a one-sided image file was written: makes the two-sided file,
        // puts the one-sided file back to what it held before this run of writes, and goes on
        // with the new file (see the class remarks). When the new file cannot be made, nothing
        // changes: side two then stays in memory as before, which the caller logs.
        private void BecomeTwoSided()
        {
            string oldPath = _image.BackingPath!;
            CbmDiskImage twoSided;
            try
            {
                twoSided = _image.NewDoubleSidedFile();
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                _twoSidedFileFailed = true;
                Logger.Log(
                    $"GCR disk: side two of the disk from '{oldPath}' was written, but a .d71 file could not be made beside it ({e.Message}). "
                    + "Side two stays in memory until the disk is ejected and is not saved.",
                    Logger.LogLevel.Error);
                return;
            }

            // The new file holds everything now, so the one-sided file can go back.
            bool putBack = true;
            try
            {
                System.IO.File.WriteAllBytes(oldPath, _beforeTheseWrites!);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                putBack = false;
                Logger.Log(
                    $"GCR disk: '{oldPath}' could not be put back to what it held before side two was written ({e.Message}); it holds what was written to side one since.",
                    Logger.LogLevel.Error);
            }

            _image = twoSided;
            Logger.Log(
                $"GCR disk: side two of the one-sided disk '{oldPath}' was written. A .d64 file has no room for it, so the disk is now kept in the new file "
                + $"'{twoSided.BackingPath}' (both sides)." + (putBack ? $" '{oldPath}' is left as it was before." : string.Empty),
                Logger.LogLevel.Warning);
            ImageFileChanged?.Invoke(oldPath, twoSided.BackingPath!);
        }

        /// <summary>
        /// Saves every track the write head changed and, when an earlier write to the image file
        /// failed, writes the whole image file. Called when the disk is ejected.
        /// </summary>
        public void SaveAll()
        {
            for (int side = 0; side < 2; side++)
            {
                if (side == 1 && !_disk.HasSecondSide)
                {
                    break;
                }
                for (int t = 1; t <= GcrDisk.LastHeadTrack; t++)
                {
                    SaveTrack(side, t);
                }
            }

            if (!_image.Flush())
            {
                Logger.Log(
                    $"GCR disk: the image file '{_image.BackingPath}' could not be written on eject; changed sectors are lost.",
                    Logger.LogLevel.Error);
            }
        }
    }
}
