//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// A <c>.d81</c> image as the 1581's own disk mechanism sees it: 80 cylinders, 2 sides,
    /// 10 sectors of 512 bytes a side, read and written by byte position, with every write
    /// going to the image file at once.
    /// </summary>
    /// <remarks>
    /// The file-level <see cref="D81DiskImage"/> reads the same bytes as directory and files;
    /// this class knows nothing of the DOS. It is the disk a real-ROM drive
    /// (<see cref="Lle1581Drive"/>) puts under its WD1772.
    ///
    /// Layout. A <c>.d81</c> is 819200 bytes in the order the DOS counts blocks: track 1-80,
    /// sector 0-39, 256 bytes each (an optional 3200-byte error map may follow; it is kept
    /// and never changed here). The 1581 ROM (318045-02, Commodore source <c>msub.src</c>,
    /// routine <c>trans_ts</c>) turns a DOS block into a place on the disk like this:
    ///  - cylinder = track - 1;
    ///  - side = 0 for sectors 0-19, 1 for sectors 20-39 ("side" is the ROM's own number,
    ///    the one it writes into the ID field and puts on the SIDE SELECT pin, CIA port A
    ///    bit 0: see <see cref="Lle1581Drive"/>);
    ///  - physical sector = (sector within the side) / 2 + 1, numbers 1-10, 512 bytes;
    ///  - the even block is the first half of the 512 bytes, the odd block the second half.
    /// With that, the byte position of (cylinder, side, physical sector) in the file is
    /// <c>((cylinder * 2 + side) * 10 + sector - 1) * 512</c>: the file is also in physical
    /// order when side 0 comes first. <see cref="ToPhysical"/> and
    /// <see cref="PhysicalOffset"/> are those two rules; the test
    /// <c>D81PhysicalDiskTests</c> checks them against each other for every block.
    ///
    /// Saving. A write changes the bytes in memory and is written to the same position of
    /// the image file straight away (<see cref="Write"/>), so nothing waits to be saved when
    /// the drive is taken off the bus or the machine stops. When the file write fails the
    /// bytes stay in memory, <see cref="HasUnsavedChanges"/> turns true and
    /// <see cref="Flush"/> writes the whole image again.
    /// </remarks>
    public sealed class D81PhysicalDisk
    {
        // ── Constants ──

        /// <summary>Cylinders on a 1581 disk (DOS tracks 1-80).</summary>
        public const int Cylinders = 80;

        /// <summary>Sides of a 1581 disk.</summary>
        public const int Sides = 2;

        /// <summary>512-byte sectors on one side of one cylinder, numbered 1-10.</summary>
        public const int SectorsPerSide = 10;

        /// <summary>Bytes in one sector on the disk.</summary>
        public const int PhysicalSectorSize = 512;

        /// <summary>DOS blocks (256 bytes) on one track, numbered 0-39.</summary>
        public const int BlocksPerTrack = 40;

        /// <summary>Bytes in one DOS block.</summary>
        public const int BlockSize = 256;

        /// <summary>Bytes of disk data in a <c>.d81</c> file.</summary>
        public const int ImageBytes = Cylinders * Sides * SectorsPerSide * PhysicalSectorSize;

        /// <summary>Bytes of the optional error map after the disk data (one per DOS block).</summary>
        public const int ErrorMapBytes = Cylinders * BlocksPerTrack;

        /// <summary>The DOS track of the header, BAM and directory.</summary>
        public const int DirectoryTrack = 40;

        // ── Fields ──

        private readonly byte[] _data;
        private readonly string? _path;
        private readonly bool _readOnly;
        private bool _unsaved;

        // ── Constructors ──

        private D81PhysicalDisk(byte[] data, string? path, bool readOnly)
        {
            _data = data;
            _path = path;
            _readOnly = readOnly;
        }

        // ── Properties ──

        /// <summary>The image file the writes go to, or <see langword="null"/> for an image in memory only.</summary>
        public string? FilePath => _path;

        /// <summary>True when the disk is write protected: asked for at the mount, or the file cannot be written.</summary>
        public bool IsReadOnly => _readOnly;

        /// <summary>
        /// True when bytes changed in memory that could not be written to the image file.
        /// Always false for an image in memory only.
        /// </summary>
        public bool HasUnsavedChanges => _unsaved;

        // ── Public methods ──

        /// <summary>Tells whether a file length is a <c>.d81</c> image (with or without the error map).</summary>
        /// <param name="length">File length in bytes.</param>
        /// <returns>True for 819200 or 822400 bytes.</returns>
        public static bool IsImageLength(long length)
        {
            return length == ImageBytes || length == ImageBytes + ErrorMapBytes;
        }

        /// <summary>
        /// Wraps image bytes in memory. The array is used as it is, not copied, so the caller
        /// (a test, or file-level code on the same bytes) sees what the drive writes.
        /// </summary>
        /// <param name="image">819200 bytes, or 822400 with the error map.</param>
        /// <param name="readOnly">True for a write protected disk.</param>
        /// <returns>The disk.</returns>
        /// <exception cref="ArgumentException">The array is not a <c>.d81</c> size.</exception>
        public static D81PhysicalDisk FromBytes(byte[] image, bool readOnly = false)
        {
            if (!IsImageLength(image.Length))
            {
                throw new ArgumentException($"Not a 1581 (.d81) image size: {image.Length} bytes", nameof(image));
            }
            return new D81PhysicalDisk(image, null, readOnly);
        }

        /// <summary>
        /// Reads an image file. The disk is write protected when <paramref name="readOnly"/>
        /// is true, when the file has the read-only attribute or when it cannot be opened for
        /// writing.
        /// </summary>
        /// <param name="path">The <c>.d81</c> file.</param>
        /// <param name="readOnly">True to mount write protected whatever the file allows.</param>
        /// <returns>The disk.</returns>
        /// <exception cref="ArgumentException">The file is not a <c>.d81</c> size.</exception>
        public static D81PhysicalDisk OpenFile(string path, bool readOnly = false)
        {
            byte[] image = File.ReadAllBytes(path);
            if (!IsImageLength(image.Length))
            {
                throw new ArgumentException($"Not a 1581 (.d81) image size: {image.Length} bytes", nameof(path));
            }
            return new D81PhysicalDisk(image, path, readOnly || !CanWrite(path));
        }

        /// <summary>
        /// Makes the image of an empty, formatted disk: header sector, the two BAM sectors
        /// and one empty directory sector on track 40, every other block free and zero.
        /// </summary>
        /// <remarks>
        /// The layout is the one the 1581 ROM itself writes. The test
        /// <c>Lle1581FormatTests.FullFormat_ByTheRom_GivesTheImageNewFormattedImageMakes</c>
        /// formats a disk with the real ROM (<c>N0:NAME,ID</c>) and compares the whole
        /// image with what this method makes, byte by byte.
        /// </remarks>
        /// <param name="diskName">Disk name, up to 16 characters, one byte per char (PETSCII codes below 128).</param>
        /// <param name="id">Two-character disk ID.</param>
        /// <returns>The 819200 image bytes.</returns>
        /// <exception cref="ArgumentException">The name is longer than 16 characters or the ID is not two.</exception>
        public static byte[] NewFormattedImage(string diskName, string id)
        {
            if (diskName.Length > 16)
            {
                throw new ArgumentException("A 1581 disk name has at most 16 characters.", nameof(diskName));
            }
            if (id.Length != 2)
            {
                throw new ArgumentException("A 1581 disk ID has two characters.", nameof(id));
            }
            byte[] d = new byte[ImageBytes];

            // Header, track 40 sector 0.
            int header = LogicalOffset(DirectoryTrack, 0);
            d[header + 0x00] = DirectoryTrack;
            d[header + 0x01] = 3;
            d[header + 0x02] = (byte)'D';
            for (int i = 0; i < 16; i++)
            {
                d[header + 0x04 + i] = i < diskName.Length ? (byte)diskName[i] : (byte)0xA0;
            }
            d[header + 0x14] = 0xA0;
            d[header + 0x15] = 0xA0;
            d[header + 0x16] = (byte)id[0];
            d[header + 0x17] = (byte)id[1];
            d[header + 0x18] = 0xA0;
            d[header + 0x19] = (byte)'3';
            d[header + 0x1A] = (byte)'D';
            d[header + 0x1B] = 0xA0;
            d[header + 0x1C] = 0xA0;

            // BAM, track 40 sectors 1 (tracks 1-40) and 2 (tracks 41-80).
            for (int part = 0; part < 2; part++)
            {
                int bam = LogicalOffset(DirectoryTrack, 1 + part);
                d[bam + 0x00] = part == 0 ? (byte)DirectoryTrack : (byte)0x00;
                d[bam + 0x01] = part == 0 ? (byte)2 : (byte)0xFF;
                d[bam + 0x02] = (byte)'D';
                d[bam + 0x03] = 0xBB;   // 'D' with every bit turned over
                d[bam + 0x04] = (byte)id[0];
                d[bam + 0x05] = (byte)id[1];
                d[bam + 0x06] = 0xC0;   // I/O byte: verify on, header CRC check on
                d[bam + 0x07] = 0x00;   // no auto-boot loader
                for (int t = 0; t < 40; t++)
                {
                    int entry = bam + 0x10 + t * 6;
                    bool directoryTrack = part == 0 && t + 1 == DirectoryTrack;
                    d[entry + 0] = directoryTrack ? (byte)36 : (byte)40;
                    d[entry + 1] = directoryTrack ? (byte)0xF0 : (byte)0xFF;   // sectors 0-3 in use
                    d[entry + 2] = 0xFF;
                    d[entry + 3] = 0xFF;
                    d[entry + 4] = 0xFF;
                    d[entry + 5] = 0xFF;
                }
            }

            // First directory sector, track 40 sector 3: no next sector, no entries.
            int directory = LogicalOffset(DirectoryTrack, 3);
            d[directory + 0x00] = 0x00;
            d[directory + 0x01] = 0xFF;
            return d;
        }

        /// <summary>Byte position of a DOS block in the image.</summary>
        /// <param name="track">DOS track, 1-80.</param>
        /// <param name="sector">DOS sector, 0-39.</param>
        /// <returns>The position of the block's first byte.</returns>
        public static int LogicalOffset(int track, int sector)
        {
            return ((track - 1) * BlocksPerTrack + sector) * BlockSize;
        }

        /// <summary>Byte position of a 512-byte sector of the disk in the image.</summary>
        /// <param name="cylinder">Cylinder, 0-79.</param>
        /// <param name="side">The ROM's side number, 0 or 1 (the level of SIDE SELECT).</param>
        /// <param name="sector">Sector number on the disk, 1-10.</param>
        /// <returns>The position of the sector's first byte.</returns>
        public static int PhysicalOffset(int cylinder, int side, int sector)
        {
            return ((cylinder * Sides + side) * SectorsPerSide + (sector - 1)) * PhysicalSectorSize;
        }

        /// <summary>
        /// Where the ROM puts a DOS block on the disk (its routine <c>trans_ts</c>).
        /// </summary>
        /// <param name="track">DOS track, 1-80.</param>
        /// <param name="sector">DOS sector, 0-39.</param>
        /// <param name="cylinder">Cylinder, 0-79.</param>
        /// <param name="side">The ROM's side number, 0 or 1.</param>
        /// <param name="physicalSector">Sector number on the disk, 1-10.</param>
        /// <param name="half">0 when the block is the first 256 bytes of the sector, 1 for the second.</param>
        public static void ToPhysical(int track, int sector, out int cylinder, out int side, out int physicalSector, out int half)
        {
            int blocksPerSide = BlocksPerTrack / Sides;
            cylinder = track - 1;
            side = sector >= blocksPerSide ? 1 : 0;
            int withinSide = sector - side * blocksPerSide;
            physicalSector = withinSide / 2 + 1;
            half = withinSide & 1;
        }

        /// <summary>Reads bytes of the disk data.</summary>
        /// <param name="position">Byte position, from 0.</param>
        /// <param name="count">Number of bytes.</param>
        /// <returns>The bytes; past the end of the disk data they are 0.</returns>
        public byte[] Read(long position, int count)
        {
            byte[] result = new byte[count];
            if (position >= 0 && position < ImageBytes)
            {
                int available = (int)Math.Min(count, ImageBytes - position);
                Array.Copy(_data, position, result, 0, available);
            }
            return result;
        }

        /// <summary>
        /// Writes bytes of the disk data, in memory and to the image file. Nothing is written
        /// to a write protected disk or past the end of the disk data.
        /// </summary>
        /// <param name="position">Byte position, from 0.</param>
        /// <param name="data">The bytes.</param>
        public void Write(long position, byte[] data)
        {
            if (_readOnly || position < 0 || position >= ImageBytes)
            {
                return;
            }
            int count = (int)Math.Min(data.Length, ImageBytes - position);
            Array.Copy(data, 0, _data, position, count);
            if (_path == null)
            {
                return;
            }
            try
            {
                using (FileStream stream = new FileStream(_path, FileMode.Open, FileAccess.Write, FileShare.Read))
                {
                    stream.Seek(position, SeekOrigin.Begin);
                    stream.Write(data, 0, count);
                }
            }
            catch (IOException)
            {
                _unsaved = true;
            }
            catch (UnauthorizedAccessException)
            {
                _unsaved = true;
            }
        }

        /// <summary>
        /// Writes the whole image to its file again when an earlier write to the file failed.
        /// </summary>
        /// <returns>True when nothing is left unsaved.</returns>
        public bool Flush()
        {
            if (!_unsaved || _path == null)
            {
                return !_unsaved;
            }
            try
            {
                File.WriteAllBytes(_path, _data);
                _unsaved = false;
            }
            catch (IOException)
            {
                // Still unsaved; the caller sees false.
            }
            catch (UnauthorizedAccessException)
            {
                // Still unsaved; the caller sees false.
            }
            return !_unsaved;
        }

        // ── Private methods ──

        // True when the file can be opened for writing now.
        private static bool CanWrite(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                {
                    return false;
                }
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
                {
                    return stream.CanWrite;
                }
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
