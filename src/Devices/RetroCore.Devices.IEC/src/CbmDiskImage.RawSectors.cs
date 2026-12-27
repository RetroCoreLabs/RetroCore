//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The part of <see cref="CbmDiskImage"/> a real-ROM drive needs to WRITE: one raw sector at
    /// a time, straight into the image file, and whether the disk is write protected.
    /// </summary>
    /// <remarks>
    /// The file-level <see cref="WriteFile"/> of the other part is for the drives that are
    /// emulated at file level. A real-ROM drive (<c>Lle1541Drive</c>, <c>Lle1571Drive</c>) knows
    /// nothing about files: its ROM writes sectors with the head, and each sector decoded from
    /// the track comes here.
    /// </remarks>
    public sealed partial class CbmDiskImage
    {
        // Set by the host: the disk has its write-protect notch covered.
        private bool _writeProtected;

        // True when a sector was changed in memory but could not be written to the file.
        private bool _fileIsBehind;

        /// <summary>
        /// True when the drive must treat the disk as write protected: the host said so
        /// (<see cref="WriteProtected"/>), or the image comes from a file that is marked
        /// read-only on the host.
        /// </summary>
        public bool IsReadOnly
        {
            get
            {
                return _writeProtected || HostImageFile.IsMarkedReadOnly(_backingPath);
            }
        }

        /// <summary>The host's write-protect switch for this disk (the notch on a real disk). Default off.</summary>
        public bool WriteProtected
        {
            get => _writeProtected;
            set => _writeProtected = value;
        }

        /// <summary>The host file the image is kept in, or <c>null</c> for an image that lives in memory only.</summary>
        public string? BackingPath => _backingPath;

        /// <summary>
        /// True when at least one sector was changed in memory and the write to the file failed.
        /// <see cref="Flush"/> tries again with the whole image.
        /// </summary>
        public bool FileIsBehind => _fileIsBehind;

        /// <summary>
        /// The number of sectors on a track of THIS image. Tracks 36-40 of a 40-track 1541 image
        /// have 17 sectors like tracks 31-35; tracks 36-70 of a double-sided 1571 image repeat
        /// the layout of tracks 1-35. (The static <see cref="SectorsOnTrack"/> cannot tell the
        /// two apart and answers for the double-sided layout.)
        /// </summary>
        /// <param name="track">1-based track number of the image.</param>
        /// <returns>21, 19, 18 or 17.</returns>
        public int SectorsOnImageTrack(int track)
        {
            int t = _tracks == 70 && track > 35 ? track - 35 : track;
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

        /// <summary>
        /// Replaces one raw 256-byte sector of the image and writes those 256 bytes to the image
        /// file at once (when the image has a file). Nothing is kept back for later, so a sector
        /// written here is on the host disk when the call returns.
        /// </summary>
        /// <param name="track">1-based track number (1..<see cref="TrackCount"/>).</param>
        /// <param name="sector">0-based sector number on that track.</param>
        /// <param name="source">The 256 bytes of the sector (with its link bytes).</param>
        /// <returns>
        /// <c>true</c> when the image is up to date on the host (or has no file); <c>false</c> when
        /// the file could not be written. The sector is changed in memory either way, and
        /// <see cref="FileIsBehind"/> then stays true until a <see cref="Flush"/> works.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">The track/sector is outside the image geometry.</exception>
        /// <exception cref="ArgumentException"><paramref name="source"/> is shorter than 256 bytes.</exception>
        /// <exception cref="InvalidOperationException">The image is write protected.</exception>
        public bool WriteRawSector(int track, int sector, ReadOnlySpan<byte> source)
        {
            if (track < 1 || track > _tracks)
            {
                throw new ArgumentOutOfRangeException(nameof(track), track, "track outside image geometry");
            }
            if (sector < 0 || sector >= SectorsOnImageTrack(track))
            {
                throw new ArgumentOutOfRangeException(nameof(sector), sector, "sector outside track");
            }
            if (source.Length < 256)
            {
                throw new ArgumentException("source must be at least 256 bytes", nameof(source));
            }
            if (IsReadOnly)
            {
                throw new InvalidOperationException("the disk image is write protected");
            }

            int off = Offset(track, sector);
            source.Slice(0, 256).CopyTo(_data.AsSpan(off, 256));

            if (string.IsNullOrEmpty(_backingPath))
            {
                return true;
            }
            if (_fileIsBehind)
            {
                // An earlier sector never reached the file: only the whole image puts it right.
                return Flush();
            }
            try
            {
                using (FileStream file = new FileStream(_backingPath, FileMode.Open, FileAccess.Write, FileShare.Read))
                {
                    file.Seek(off, SeekOrigin.Begin);
                    file.Write(_data, off, 256);
                }
                return true;
            }
            catch (IOException)
            {
                _fileIsBehind = true;
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                _fileIsBehind = true;
                return false;
            }
        }

        // Bytes of the sectors of one side of 35 tracks (683 sectors), and of a two-sided image.
        private const int OneSideBytes = 683 * 256;
        private const int TwoSideBytes = 2 * OneSideBytes;

        /// <summary>
        /// True when this image can be carried over into a two-sided <c>.d71</c> file: it has
        /// one side of 35 tracks and a file behind it.
        /// </summary>
        /// <remarks>
        /// A 40-track image cannot: a <c>.d71</c> file holds 35 tracks per side, and its
        /// tracks 36 to 70 are the second side (the sizes in the constructor: 349696 bytes
        /// are 2 x 683 sectors), so tracks 36 to 40 of a one-sided disk have no place in it.
        /// </remarks>
        public bool CanBecomeDoubleSided => _tracks == 35 && !string.IsNullOrEmpty(_backingPath);

        /// <summary>Gives a copy of the image's bytes as they are now (in memory).</summary>
        /// <returns>A new array with the bytes.</returns>
        public byte[] CopyBytes()
        {
            return (byte[])_data.Clone();
        }

        /// <summary>
        /// Copies the image's bytes as they are now into an array of the same length.
        /// </summary>
        /// <param name="destination">Receives the bytes; must be as long as the image.</param>
        /// <exception cref="ArgumentException"><paramref name="destination"/> has another length.</exception>
        public void CopyBytesTo(byte[] destination)
        {
            if (destination == null || destination.Length != _data.Length)
            {
                throw new ArgumentException("destination must be as long as the image", nameof(destination));
            }
            Array.Copy(_data, destination, _data.Length);
        }

        /// <summary>
        /// Makes a new two-sided <c>.d71</c> file beside this one-sided image's file and gives
        /// the image of it. Side one is this image as it is in memory now, so nothing written
        /// so far is lost; side two is all zero (never formatted).
        /// </summary>
        /// <remarks>
        /// The new file has the name of this image's file with the ending <c>.d71</c>. A file
        /// of that name that exists already is never written over: the name then gets
        /// <c> (2)</c>, <c> (3)</c> and so on in front of the ending, the first that is free.
        /// That was chosen over refusing, because refusing would make the write the user
        /// asked for fail, and nothing is lost by a second file. The error bytes some
        /// <c>.d64</c> files carry after the sectors are not carried over.
        /// </remarks>
        /// <returns>The two-sided image, with the new file behind it.</returns>
        /// <exception cref="InvalidOperationException">This image cannot become two-sided (<see cref="CanBecomeDoubleSided"/>).</exception>
        /// <exception cref="IOException">The new file could not be made.</exception>
        /// <exception cref="UnauthorizedAccessException">The folder does not allow a new file.</exception>
        public CbmDiskImage NewDoubleSidedFile()
        {
            if (!CanBecomeDoubleSided)
            {
                throw new InvalidOperationException("only a 35-track image with a file can become two-sided");
            }
            byte[] bytes = new byte[TwoSideBytes];
            Array.Copy(_data, bytes, OneSideBytes);

            string folder = Path.GetDirectoryName(_backingPath!) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(_backingPath!);
            for (int number = 1; ; number++)
            {
                string path = Path.Combine(folder, number == 1 ? name + ".d71" : name + " (" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ").d71");
                try
                {
                    // CreateNew fails when the file exists, so no file is ever written over,
                    // also when another program makes one of the same name at this moment.
                    using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        file.Write(bytes, 0, bytes.Length);
                    }
                    return new CbmDiskImage(bytes, path);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Taken: try the next number.
                }
            }
        }

        /// <summary>
        /// Writes the whole image to its file when an earlier sector write failed
        /// (<see cref="FileIsBehind"/>). Does nothing when the file is already up to date or the
        /// image has no file.
        /// </summary>
        /// <returns><c>true</c> when the file is up to date afterwards (or there is no file).</returns>
        public bool Flush()
        {
            if (!_fileIsBehind || string.IsNullOrEmpty(_backingPath))
            {
                return true;
            }
            try
            {
                File.WriteAllBytes(_backingPath, _data);
                _fileIsBehind = false;
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
