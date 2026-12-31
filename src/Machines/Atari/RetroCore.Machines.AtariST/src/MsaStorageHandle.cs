//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using RetroCore.Machines.Base.Storage;
using RetroIO.Storage.Formats.Images;
using DiskImageFile = RetroCore.Machines.Base.Storage.DiskImageFile;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// An <c>.msa</c> floppy file, shown to the drive as the plain sectors of the disk.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tracks in the file are packed, so a changed sector can change the length of its track and move
    /// all that follows. The first write therefore stores every track as it is, which the form allows
    /// (RetroIO, <see cref="MsaImage.ToFile"/>). From then on each sector has a fixed place in the file,
    /// and a write changes only its own bytes, at once, as with an <c>.st</c> file.
    /// </para>
    /// <para>
    /// The unpacked file is longer. The part behind the old end is written first: a full host disk shows
    /// itself there, while the old content is still whole, and the file gets its old length back.
    /// </para>
    /// </remarks>
    internal sealed class MsaStorageHandle : IStorageHandle, IDisposable
    {
        // The word in front of each track that gives its length.
        private const int TrackLengthBytes = 2;

        private readonly FileStream _file;
        private readonly MsaImage _image;
        private readonly byte[] _sectors;
        private bool _unpackedInFile;

        private MsaStorageHandle(string path, FileStream file, bool readOnly, MsaImage image, byte[] sectors, bool unpackedInFile)
        {
            ResourcePath = path;
            IsReadOnly = readOnly;
            _file = file;
            _image = image;
            _sectors = sectors;
            _unpackedInFile = unpackedInFile;
        }

        /// <inheritdoc/>
        public string ResourcePath { get; }

        /// <inheritdoc/>
        public long Size => _sectors.Length;

        /// <inheritdoc/>
        public bool IsReadOnly { get; }

        /// <summary>
        /// Opens an <c>.msa</c> file.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="readOnly">
        /// Whether the disk is write-protected.
        /// </param>
        /// <returns>
        /// The disk.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file does not hold a whole disk; the message says why.
        /// </exception>
        public static IStorageHandle Open(string path, bool readOnly)
        {
            FileStream file = DiskImageFile.Open(path, readOnly);
            try
            {
                byte[] packed = new byte[file.Length];
                file.ReadExactly(packed);
                byte[]? sectors = Unpack(packed, out MsaImage? image, out string? problem);
                if (sectors == null) throw new InvalidDataException(problem);
                bool unpackedInFile = packed.AsSpan().SequenceEqual(image!.ToFile(sectors, pack: false));
                return new MsaStorageHandle(path, file, readOnly, image, sectors, unpackedInFile);
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Takes the sectors out of an <c>.msa</c> file.
        /// </summary>
        /// <param name="file">
        /// The whole file.
        /// </param>
        /// <param name="image">
        /// The shape of the disk, or <c>null</c> when this is no <c>.msa</c> file.
        /// </param>
        /// <param name="problem">
        /// Why there are no sectors, in words for the user, or <c>null</c>.
        /// </param>
        /// <returns>
        /// The sectors, track after track and side after side, or <c>null</c>.
        /// </returns>
        public static byte[]? Unpack(byte[] file, out MsaImage? image, out string? problem)
        {
            problem = null;
            image = MsaImage.ReadHeader(file);
            if (image == null)
            {
                problem = "This is not an .msa file: its header is wrong.";
                return null;
            }
            if (image.FirstTrack != 0)
            {
                problem = "This .msa file is only a part of a disk: it starts at track "
                    + image.FirstTrack.ToString(CultureInfo.InvariantCulture) + ".";
                return null;
            }
            try
            {
                return image.Unpack(file);
            }
            catch (InvalidDataException ex)
            {
                problem = ex.Message + ".";
                return null;
            }
        }

        /// <inheritdoc/>
        public byte[] ReadBlock(long position, int count)
        {
            CheckRange(position, count);
            return _sectors.AsSpan((int)position, count).ToArray();
        }

        /// <inheritdoc/>
        public int ReadByte(long position) => position < 0 || position >= _sectors.Length ? -1 : _sectors[position];

        /// <inheritdoc/>
        public int ReadBlockInto(long position, byte[] buffer, int offset, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(position);
            if (position >= _sectors.Length) return 0;
            int available = Math.Min(count, _sectors.Length - (int)position);
            _sectors.AsSpan((int)position, available).CopyTo(buffer.AsSpan(offset));
            return available;
        }

        /// <inheritdoc/>
        public void WriteByte(long position, byte value) => WriteBlock(position, new[] { value });

        /// <inheritdoc/>
        public void WriteBlock(long position, byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (IsReadOnly) throw new InvalidOperationException("Cannot write to read-only storage: " + Path.GetFileName(ResourcePath));
            CheckRange(position, data.Length);

            // The file first: when it cannot be written, the drive must not show data that is not saved.
            if (!_unpackedInFile) UnpackFile();
            int done = 0;
            while (done < data.Length)
            {
                int at = (int)position + done;
                int track = at / _image.TrackBytes;
                int count = Math.Min(data.Length - done, (track + 1) * _image.TrackBytes - at);
                _file.Position = MsaImage.HeaderBytes + (track + 1L) * TrackLengthBytes + at;
                _file.Write(data, done, count);
                done += count;
            }
            _file.Flush();
            data.CopyTo(_sectors, position);
        }

        /// <summary>
        /// Closes the file.
        /// </summary>
        public void Dispose() => _file.Dispose();

        // Stores every track as it is; see the remarks on the class for the order.
        private void UnpackFile()
        {
            byte[] unpacked = _image.ToFile(_sectors, pack: false);
            long oldLength = _file.Length;
            int kept = (int)Math.Min(oldLength, unpacked.Length);
            try
            {
                _file.Position = kept;
                _file.Write(unpacked, kept, unpacked.Length - kept);
                _file.Flush(flushToDisk: true);
            }
            catch (IOException)
            {
                _file.SetLength(oldLength);
                throw;
            }
            _file.Position = 0;
            _file.Write(unpacked, 0, kept);
            _file.SetLength(unpacked.Length);
            _file.Flush(flushToDisk: true);
            _unpackedInFile = true;
        }

        private void CheckRange(long position, int count)
        {
            if (position < 0 || count < 0 || position + count > _sectors.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(position), "Outside the disk: position " + position.ToString(CultureInfo.InvariantCulture)
                    + ", " + count.ToString(CultureInfo.InvariantCulture) + " bytes, of " + _sectors.Length.ToString(CultureInfo.InvariantCulture) + ".");
            }
        }
    }
}
