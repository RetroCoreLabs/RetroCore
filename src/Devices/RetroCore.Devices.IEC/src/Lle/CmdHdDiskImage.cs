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
using RetroCore.Buses.IEC;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>The CMD HD models by the size of the hard disk inside.</summary>
    /// <remarks>
    /// CMD HD user's manual, Appendix I "Drive Specifications", Storage: "System Capacity
    /// (typical) >20,000,000 bytes (HD-20), >40,000,000 bytes (HD-40), >100,000,000 bytes
    /// (HD-100), >200,000,000 bytes (HD-200)". The manual gives no exact count and does not
    /// name the disk mechanisms.
    /// </remarks>
    public enum CmdHdModel
    {
        /// <summary>HD-20: more than 20,000,000 bytes.</summary>
        Hd20,

        /// <summary>HD-40: more than 40,000,000 bytes.</summary>
        Hd40,

        /// <summary>HD-100: more than 100,000,000 bytes.</summary>
        Hd100,

        /// <summary>HD-200: more than 200,000,000 bytes.</summary>
        Hd200,
    }

    /// <summary>
    /// The hard disk of a CMD HD as a file: the sectors of the SCSI disk one after the other,
    /// 512 bytes each, sector 0 first, nothing before and nothing after (a <c>.dhd</c> file).
    /// </summary>
    /// <remarks>
    /// The 512-byte sector is what the boot ROM works with: it reads one "system block" of 256
    /// bytes as half of a disk sector (the address is halved at $D5A6, and the low bit picks
    /// the half at $D885). The layout of the file (plain sectors) is our choice and the same
    /// as other programs use for this drive; it has no header to check.
    /// A read or write that reaches past the end of the file fails; it never makes the file
    /// longer. The size of the file is the size of the disk.
    /// </remarks>
    public sealed class CmdHdDiskImage : IDisposable
    {
        // ── Fields ──

        private readonly Stream _stream;

        private readonly long _length;

        // ── Constants ──

        /// <summary>Bytes in one sector of the SCSI disk.</summary>
        public const int SectorSize = 512;

        /// <summary>File name ending of a CMD HD disk file.</summary>
        public const string FileExtension = ".dhd";

        // The manual's "more than" figures, in bytes (Appendix I).
        private const long Hd20MoreThanBytes = 20_000_000;

        private const long Hd40MoreThanBytes = 40_000_000;

        private const long Hd100MoreThanBytes = 100_000_000;

        private const long Hd200MoreThanBytes = 200_000_000;

        // One entry a model: what a new disk file can be.
        private static readonly StorageImageSize[] s_newDiskSizes =
        {
            NewDiskSize("HD-20", CmdHdModel.Hd20),
            NewDiskSize("HD-40", CmdHdModel.Hd40),
            NewDiskSize("HD-100", CmdHdModel.Hd100),
            NewDiskSize("HD-200", CmdHdModel.Hd200),
        };

        // ── Constructors ──

        private CmdHdDiskImage(Stream stream, string? path, bool readOnly)
        {
            _stream = stream;
            _length = stream.Length - (stream.Length % SectorSize);
            FilePath = path;
            IsReadOnly = readOnly;
        }

        // ── Properties ──

        /// <summary>The file behind the image, or null for an image kept in memory.</summary>
        public string? FilePath { get; }

        /// <summary>The sizes a new disk file can have: one for each model CMD sold.</summary>
        public static IReadOnlyList<StorageImageSize> NewDiskSizes => s_newDiskSizes;

        /// <summary>True when the file is open for reading only.</summary>
        public bool IsReadOnly { get; }

        /// <summary>Size of the disk in bytes: whole sectors only.</summary>
        public long LengthInBytes => _length;

        /// <summary>Number of 512-byte sectors on the disk.</summary>
        public long SectorCount => _length / SectorSize;

        // ── Public methods ──

        /// <summary>Whether a file is taken for the hard disk of a CMD HD, by its name.</summary>
        /// <param name="path">The file.</param>
        /// <returns><c>true</c> when the name ends in <c>.dhd</c>; letter case does not matter.</returns>
        public static bool HasItsName(string path) => path.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Says why a drive cannot use a file, in words for the user: a CMD HD takes its own disk files
        /// only, and no other drive takes those.
        /// </summary>
        /// <param name="drive">The drive, or <see langword="null"/> when there is none.</param>
        /// <param name="path">The file.</param>
        /// <returns>The reason, or <see langword="null"/> when nothing here stands in the way.</returns>
        public static string? Problem(IECDevice? drive, string path)
        {
            if (drive is not CmdHdDrive hardDrive)
            {
                return HasItsName(path)
                    ? "A .dhd file is the hard disk of a CMD HD. Attach the CMD HD hard drive (kind cmdhd) on this number first."
                    : null;
            }
            if (!HasItsName(path))
            {
                return "A CMD HD takes a hard disk file with a name ending in .dhd, no floppy disk and no folder. A new one is made with New disk, or with machine.newdisk.";
            }
            if (hardDrive.HoldsFile(path))
            {
                return null;
            }
            try
            {
                using CmdHdDiskImage image = Open(path);
                return image.SectorCount == 0 ? "The file is empty; a disk has at least one sector of 512 bytes." : null;
            }
            catch (IOException ex)
            {
                // Another program, or another machine, that has the file open for writing ends up here.
                return ex.Message;
            }
            catch (UnauthorizedAccessException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// The number of sectors of a model: the first whole number of 512-byte sectors that
        /// holds MORE than the manual's figure. Our choice; see <see cref="CmdHdModel"/>.
        /// </summary>
        /// <param name="model">The model.</param>
        /// <returns>The sector count.</returns>
        public static long SectorsOf(CmdHdModel model)
        {
            long moreThan;
            switch (model)
            {
                case CmdHdModel.Hd20:
                    moreThan = Hd20MoreThanBytes;
                    break;
                case CmdHdModel.Hd40:
                    moreThan = Hd40MoreThanBytes;
                    break;
                case CmdHdModel.Hd100:
                    moreThan = Hd100MoreThanBytes;
                    break;
                default:
                    moreThan = Hd200MoreThanBytes;
                    break;
            }
            return (moreThan / SectorSize) + 1;
        }

        /// <summary>The size in bytes of a model's disk.</summary>
        /// <param name="model">The model.</param>
        /// <returns>The byte count, a whole number of sectors.</returns>
        public static long BytesOf(CmdHdModel model)
        {
            return SectorsOf(model) * SectorSize;
        }

        /// <summary>
        /// Reads a model name as written in a setting: "HD-20", "HD-40", "HD-100", "HD-200",
        /// with or without the hyphen, in any letter case.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="model">The model found.</param>
        /// <returns>True when the text names a model.</returns>
        public static bool TryParseModel(string? text, out CmdHdModel model)
        {
            model = CmdHdModel.Hd200;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            string plain = text.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
            switch (plain)
            {
                case "HD20":
                    model = CmdHdModel.Hd20;
                    return true;
                case "HD40":
                    model = CmdHdModel.Hd40;
                    return true;
                case "HD100":
                    model = CmdHdModel.Hd100;
                    return true;
                case "HD200":
                    model = CmdHdModel.Hd200;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Makes a new disk file of a model's size, every byte 0: a disk that has never been
        /// formatted. Fails when the file is already there, so no disk is ever wiped by this.
        /// </summary>
        /// <param name="path">The file to make.</param>
        /// <param name="model">The model that gives the size.</param>
        public static void CreateBlank(string path, CmdHdModel model)
        {
            CreateBlank(path, SectorsOf(model));
        }

        /// <summary>Makes a new disk file of a given number of sectors, every byte 0.</summary>
        /// <param name="path">The file to make.</param>
        /// <param name="sectorCount">Number of 512-byte sectors, at least 1.</param>
        public static void CreateBlank(string path, long sectorCount)
        {
            if (sectorCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(sectorCount), "A disk has at least one sector.");
            }
            using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                // Setting the length gives a file that reads as zeros; where the file system
                // can, it takes no room on the host disk until sectors are written.
                file.SetLength(sectorCount * SectorSize);
            }
        }

        /// <summary>
        /// Opens a disk file. A file that cannot be written is opened for reading only. One writer at a
        /// time: a file that another drive or program writes to is refused (<see cref="DiskImageFile"/>).
        /// </summary>
        /// <param name="path">The file.</param>
        /// <param name="readOnly">Open it for reading only, whatever the file allows.</param>
        /// <returns>The image.</returns>
        public static CmdHdDiskImage Open(string path, bool readOnly = false)
        {
            if (readOnly)
            {
                return OpenForReading(path);
            }
            try
            {
                return new CmdHdDiskImage(DiskImageFile.Open(path, readOnly: false), path, readOnly: false);
            }
            catch (UnauthorizedAccessException)
            {
                return OpenForReading(path);
            }
        }

        /// <summary>Opens a disk file, making a blank one of the model's size when there is none.</summary>
        /// <param name="path">The file.</param>
        /// <param name="model">The size to make it when it is not there.</param>
        /// <returns>The image.</returns>
        public static CmdHdDiskImage OpenOrCreate(string path, CmdHdModel model)
        {
            if (!File.Exists(path))
            {
                CreateBlank(path, model);
            }
            return Open(path);
        }

        /// <summary>A blank disk kept in memory, for tests.</summary>
        /// <param name="sectorCount">Number of 512-byte sectors.</param>
        /// <returns>The image.</returns>
        public static CmdHdDiskImage InMemory(long sectorCount)
        {
            if (sectorCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(sectorCount), "A disk has at least one sector.");
            }
            MemoryStream memory = new MemoryStream();
            memory.SetLength(sectorCount * SectorSize);
            return new CmdHdDiskImage(memory, null, readOnly: false);
        }

        /// <summary>Reads bytes of the disk.</summary>
        /// <param name="position">First byte, counted from the start of the disk.</param>
        /// <param name="count">Number of bytes.</param>
        /// <returns>The bytes.</returns>
        /// <exception cref="IOException">The range is not wholly on the disk.</exception>
        public byte[] Read(long position, int count)
        {
            CheckRange(position, count);
            byte[] data = new byte[count];
            _stream.Position = position;
            _stream.ReadExactly(data, 0, count);
            return data;
        }

        /// <summary>Writes bytes of the disk.</summary>
        /// <param name="position">First byte, counted from the start of the disk.</param>
        /// <param name="data">The bytes.</param>
        /// <exception cref="IOException">The range is not wholly on the disk, or the file is read-only.</exception>
        public void Write(long position, byte[] data)
        {
            CheckRange(position, data.Length);
            if (IsReadOnly)
            {
                throw new IOException("The CMD HD disk file is read-only: " + FilePath);
            }
            _stream.Position = position;
            _stream.Write(data, 0, data.Length);
        }

        /// <summary>Hands what was written to the host file system.</summary>
        public void Flush()
        {
            _stream.Flush();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            _stream.Dispose();
        }

        // ── Private methods ──

        private static StorageImageSize NewDiskSize(string name, CmdHdModel model)
        {
            return new StorageImageSize(name, "CMD " + name, SectorsOf(model), FileExtension);
        }

        private static CmdHdDiskImage OpenForReading(string path)
        {
            return new CmdHdDiskImage(DiskImageFile.Open(path, readOnly: true), path, readOnly: true);
        }

        private void CheckRange(long position, int count)
        {
            if (position < 0 || count < 0 || position + count > _length)
            {
                throw new IOException("Past the end of the CMD HD disk: byte " + position + " + " + count
                    + " of " + _length + ".");
            }
        }
    }
}
