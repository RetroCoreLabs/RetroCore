//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroIO.Storage.Core;
using RetroIO.Storage.Formats.Drivers;
using RetroIO.Storage.Formats.Images;
using RetroIO.Storage.Formats.MBR.Structures;
using RetroIO.Storage.Ndfs.Drivers;

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// The files on a disk image: a floppy image (the whole image is one FAT file system) or one
    /// FAT partition of a PC hard-disk image with an MBR partition table. List folders, read,
    /// write, overwrite and delete files, make folders.
    /// </summary>
    /// <remarks>
    /// <para>The FAT12/FAT16/FAT32 code is RetroIO's (<c>RetroIO.Storage.Formats</c>, the
    /// <c>PcFloppyDriver</c> that RetroCommander also uses): it keeps every FAT copy the same,
    /// takes 8.3 names, and refuses a file that does not fit before the disk changes. This class
    /// adds what the RetroCore hosts and tests need around it: picking the partition, refusing a
    /// partition that is not FAT by its type, refusing an image another program has open, and
    /// errors that carry a <see cref="DiskImageProblem"/>.</para>
    /// <para>Changes are held in memory and written to the image file when the object is
    /// disposed; nothing is written for a refused operation.</para>
    /// <para>Partitions are numbered by their place in the table, 0 to 3, as RetroIO numbers them
    /// (the first entry is 0). Whether sector 0 is a partition table or the boot
    /// sector of a floppy is decided by the BIOS parameter block: a sector that starts with a jump
    /// (EBh or E9h) and has a valid bytes-per-sector, sectors-per-cluster, reserved-sector and
    /// FAT count is a FAT boot sector (Microsoft FAT specification 1.03, "Boot Sector and BPB");
    /// otherwise the 55h AAh signature at byte 510 marks a partition table.</para>
    /// <para>A Norsk Data (SINTRAN) disk is read too, not changed. It has no partition table; it is
    /// known by the master block in its first 2048-byte page. Its folders are the disk's users,
    /// and a file is NAME:TYPE in one of them: <c>\FLOPPY-USER\TPE-MON:BPUN</c>, or in SINTRAN's
    /// own form <c>(FLOPPY-USER)TPE-MON:BPUN</c>.</para>
    /// </remarks>
    public sealed class DiskImageFiles : IDisposable
    {
        private readonly Stream _file;
        private readonly IFileSystemDriver _driver;
        private readonly bool _writable;
        private readonly string _imagePath;
        private bool _disposed;

        private DiskImageFiles(string imagePath, Stream file, IFileSystemDriver driver, bool writable, int? partition)
        {
            _imagePath = imagePath;
            _file = file;
            _driver = driver;
            _writable = writable;
            Partition = partition;
        }

        /// <summary>
        /// Gets the partition that was opened, 0 to 3, or <c>null</c> when the image is one file
        /// system (a floppy image).
        /// </summary>
        public int? Partition { get; }

        /// <summary>
        /// Gets the file system kind, such as <c>FAT16</c>, or <c>NDFS</c> for a Norsk Data disk.
        /// </summary>
        public string FileSystemType => _driver.FileSystemType;

        /// <summary>
        /// Opens the files of a disk image.
        /// </summary>
        /// <param name="imagePath">
        /// The image file.
        /// </param>
        /// <param name="writable">
        /// True to allow changes. The file is then opened so no other program may have it open at
        /// the same time; a running machine that has it mounted makes the open fail with
        /// <see cref="DiskImageProblem.InUse"/>. For reading, other programs may keep it open.
        /// </param>
        /// <param name="partition">
        /// The partition, 0 to 3, or <c>null</c> for the whole image of a floppy, or the first FAT
        /// partition of a hard-disk image.
        /// </param>
        /// <returns>
        /// The opened files; dispose it to write the changes and close the image.
        /// </returns>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.InUse"/>, <see cref="DiskImageProblem.NoFileSystem"/>,
        /// <see cref="DiskImageProblem.NoSuchPartition"/>, <see cref="DiskImageProblem.UnknownPartitionType"/>
        /// or <see cref="DiskImageProblem.NotFound"/> when the image file does not exist.
        /// </exception>
        public static DiskImageFiles Open(string imagePath, bool writable, int? partition)
        {
            Stream file = OpenImageFile(imagePath, writable);
            try
            {
                byte[] sector0 = new byte[512];
                if (file.Length < sector0.Length)
                {
                    throw new DiskImageFilesException(DiskImageProblem.NoFileSystem,
                        "'" + imagePath + "' is shorter than one sector, so it holds no file system.");
                }
                file.ReadExactly(sector0);
                file.Position = 0;
                if (IsNorskDataDisk(file, sector0))
                {
                    return OpenNorskDataDisk(imagePath, file, writable, partition);
                }
                int? chosen = ChoosePartition(imagePath, sector0, partition);

                PcFloppyDriver driver = new PcFloppyDriver();
                if (chosen.HasValue)
                {
                    driver.SelectPartition(chosen.Value.ToString(CultureInfo.InvariantCulture));
                }
                try
                {
                    driver.Mount(file, !writable);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IOException)
                {
                    throw new DiskImageFilesException(DiskImageProblem.NoFileSystem,
                        "'" + imagePath + "'" + PartitionText(chosen) + " does not hold a FAT file system: " + ex.Message, ex);
                }
                return new DiskImageFiles(imagePath, file, driver, writable, chosen);
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Lists the used entries of an image's MBR partition table.
        /// </summary>
        /// <param name="imagePath">
        /// The image file.
        /// </param>
        /// <returns>
        /// The used entries in table order; empty for a floppy image or an image with no partition
        /// table.
        /// </returns>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.NotFound"/> when the file does not exist.
        /// </exception>
        public static IReadOnlyList<DiskImagePartition> ListPartitions(string imagePath)
        {
            using Stream file = OpenImageFile(imagePath, false);
            byte[] sector0 = new byte[512];
            List<DiskImagePartition> list = new List<DiskImagePartition>();
            if (file.Length < sector0.Length)
            {
                return list;
            }
            file.ReadExactly(sector0);
            if (LooksLikeFatBootSector(sector0))
            {
                return list;
            }
            MbrPartitionTable table = MbrPartitionTable.Parse(sector0);
            if (!table.IsValid())
            {
                return list;
            }
            for (int i = 0; i < table.Partitions.Length; i++)
            {
                MbrPartitionEntry e = table.Partitions[i];
                if (!e.IsUnused)
                {
                    list.Add(new DiskImagePartition(i, e.PartitionType, e.TypeName + " (" + Hex(e.PartitionType) + ")",
                        e.LbaStart, e.NumSectors, e.IsBootable));
                }
            }
            return list;
        }

        /// <summary>
        /// Copies an image and puts files onto the copy; the source is not changed. Meant for tests
        /// that boot a machine on a prepared copy of a real disk image.
        /// </summary>
        /// <param name="sourceImage">
        /// The image to copy; only read.
        /// </param>
        /// <param name="copyPath">
        /// The copy to make; an existing file there is replaced.
        /// </param>
        /// <param name="partition">
        /// The partition to put the files on, 0 to 3, or <c>null</c> for the whole floppy or the
        /// first FAT partition.
        /// </param>
        /// <param name="files">
        /// The files; missing folders on their paths are made, and a file already there is
        /// overwritten.
        /// </param>
        /// <exception cref="DiskImageFilesException">
        /// Thrown for the reasons <see cref="Open"/> and <see cref="WriteFile"/> give. The copy may
        /// then hold some of the files.
        /// </exception>
        public static void CopyWithFiles(string sourceImage, string copyPath, int? partition, IReadOnlyList<DiskImageFileToAdd> files)
        {
            File.Copy(sourceImage, copyPath, true);
            using DiskImageFiles image = Open(copyPath, true, partition);
            for (int i = 0; i < files.Count; i++)
            {
                string path = files[i].Path;
                int slash = Normalise(path).LastIndexOf('/');
                if (slash > 0)
                {
                    image.MakeFolders(Normalise(path).Substring(0, slash));
                }
                image.WriteFile(path, files[i].Content);
            }
        }

        /// <summary>
        /// Lists a folder.
        /// </summary>
        /// <param name="folder">
        /// The folder, with \ or / between the parts; empty or \ for the root folder.
        /// </param>
        /// <returns>
        /// The files and folders in it, without the . and .. entries.
        /// </returns>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.NotFound"/> when the folder does not exist.
        /// </exception>
        public IReadOnlyList<DiskImageEntry> List(string folder)
        {
            string path = Normalise(folder);
            if (IsNorskData && path != "/" && !(Find(path)?.IsFolder ?? false))
            {
                // The driver answers an unknown user with an empty list.
                throw new DiskImageFilesException(DiskImageProblem.NotFound, "there is no user '" + path.Substring(1) + "' on " + Describe() + ".");
            }
            DirectoryEntry[] raw;
            try
            {
                raw = _driver.ListDirectory(path);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                throw Translate(ex, path);
            }
            List<DiskImageEntry> list = new List<DiskImageEntry>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                FileMetadata m = raw[i].Metadata;
                string name = string.IsNullOrEmpty(m.Name) ? raw[i].Name : m.Name;
                if (name == "." || name == "..")
                {
                    continue;
                }
                list.Add(new DiskImageEntry(name, m.IsDirectory, m.IsDirectory ? 0 : m.Size, m.ModifiedTime));
            }
            return list;
        }

        /// <summary>
        /// Looks up one file or folder.
        /// </summary>
        /// <param name="path">
        /// The path, such as <c>\WINDOWS\WIN.INI</c>.
        /// </param>
        /// <returns>
        /// The entry, or <c>null</c> when nothing has that path.
        /// </returns>
        public DiskImageEntry? Find(string path)
        {
            string p = Normalise(path);
            FileMetadata? m;
            try
            {
                m = _driver.GetMetadata(p);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                return null;
            }
            if (m == null)
            {
                return null;
            }
            return new DiskImageEntry(m.Name, m.IsDirectory, m.IsDirectory ? 0 : m.Size, m.ModifiedTime);
        }

        /// <summary>
        /// Reads a whole file.
        /// </summary>
        /// <param name="path">
        /// The file's path.
        /// </param>
        /// <returns>
        /// The file's bytes.
        /// </returns>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.NotFound"/> or <see cref="DiskImageProblem.WrongKind"/>
        /// for a folder.
        /// </exception>
        public byte[] ReadFile(string path)
        {
            string p = Normalise(path);
            DiskImageEntry? entry = Find(p);
            if (entry.HasValue && entry.Value.IsFolder)
            {
                throw new DiskImageFilesException(DiskImageProblem.WrongKind, "'" + p + "' is a folder, not a file.");
            }
            try
            {
                return _driver.ReadFile(p);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                throw Translate(ex, p);
            }
        }

        /// <summary>
        /// Writes a file: makes it, or replaces the content of the file that has the name.
        /// </summary>
        /// <param name="path">
        /// The file's path; the folders on the way must exist. Lower case is stored as upper case.
        /// </param>
        /// <param name="content">
        /// The new content.
        /// </param>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.ReadOnly"/>, <see cref="DiskImageProblem.NotFound"/>
        /// for a missing folder, <see cref="DiskImageProblem.BadName"/>, <see cref="DiskImageProblem.WrongKind"/>
        /// when a folder has the name, or <see cref="DiskImageProblem.Refused"/> when the disk or the
        /// root folder is full. The image is not changed then.
        /// </exception>
        public void WriteFile(string path, byte[] content)
        {
            EnsureWritable();
            string p = Normalise(path);
            DiskImageEntry? entry = Find(p);
            if (entry.HasValue && entry.Value.IsFolder)
            {
                throw new DiskImageFilesException(DiskImageProblem.WrongKind, "'" + p + "' is a folder; a file cannot be written over it.");
            }
            try
            {
                _driver.WriteFile(p, content);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                throw Translate(ex, p);
            }
        }

        /// <summary>
        /// Deletes a file and frees its clusters.
        /// </summary>
        /// <param name="path">
        /// The file's path.
        /// </param>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.ReadOnly"/>, <see cref="DiskImageProblem.NotFound"/>
        /// or <see cref="DiskImageProblem.WrongKind"/> for a folder.
        /// </exception>
        public void DeleteFile(string path)
        {
            EnsureWritable();
            string p = Normalise(path);
            DiskImageEntry? entry = Find(p);
            if (!entry.HasValue)
            {
                throw new DiskImageFilesException(DiskImageProblem.NotFound, "there is no '" + p + "' on " + Describe() + ".");
            }
            if (entry.Value.IsFolder)
            {
                throw new DiskImageFilesException(DiskImageProblem.WrongKind, "'" + p + "' is a folder; only files are deleted.");
            }
            try
            {
                _driver.DeleteFile(p);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                throw Translate(ex, p);
            }
        }

        /// <summary>
        /// Makes one folder; the folders above it must exist.
        /// </summary>
        /// <param name="path">
        /// The new folder's path.
        /// </param>
        /// <returns>
        /// True when the folder was made; false when it was there already.
        /// </returns>
        /// <exception cref="DiskImageFilesException">
        /// Thrown with <see cref="DiskImageProblem.WrongKind"/> when a file has the name, and for
        /// the reasons <see cref="WriteFile"/> gives.
        /// </exception>
        public bool MakeFolder(string path)
        {
            EnsureWritable();
            string p = Normalise(path);
            DiskImageEntry? entry = Find(p);
            if (entry.HasValue)
            {
                if (entry.Value.IsFolder)
                {
                    return false;
                }
                throw new DiskImageFilesException(DiskImageProblem.WrongKind, "'" + p + "' is a file; a folder cannot be made with its name.");
            }
            try
            {
                _driver.CreateDirectory(p);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                throw Translate(ex, p);
            }
            return true;
        }

        /// <summary>
        /// Makes every missing folder of a path.
        /// </summary>
        /// <param name="path">
        /// The folder path; empty or \ does nothing.
        /// </param>
        public void MakeFolders(string path)
        {
            string p = Normalise(path);
            int at = 1;
            while (at < p.Length)
            {
                int slash = p.IndexOf('/', at);
                string part = slash < 0 ? p : p.Substring(0, slash);
                MakeFolder(part);
                at = slash < 0 ? p.Length : slash + 1;
            }
        }

        /// <summary>
        /// Writes the changes to the image file and closes it.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            // The driver's block device writes its changed sectors when it is disposed; for a
            // partition it writes through a window on the file, so the file is closed after it.
            _driver.Dispose();
            _file.Dispose();
        }

        // ---------------------------------------------------------------- helpers

        private bool IsNorskData => _driver is NdfsDriver;

        // The page size of a Norsk Data disk; the master block is in the first page.
        private const int NorskDataPageSize = 2048;

        // The score from which RetroIO's detection counts as this file system.
        private const float DetectedScore = 0.5f;

        // Whether the image is a Norsk Data disk. The file's name is not given to the detection:
        // what is on the disk decides. The stream is left at its start.
        private static bool IsNorskDataDisk(Stream file, byte[] sector0)
        {
            if (LooksLikeFatBootSector(sector0) || file.Length < NorskDataPageSize)
            {
                return false;
            }
            byte[] page = new byte[NorskDataPageSize];
            file.ReadExactly(page);
            file.Position = 0;
            return new NdfsDriverProvider().DetectConfidence(new DetectionHints { FileSize = file.Length, HeaderBytes = page }) >= DetectedScore;
        }

        private static DiskImageFiles OpenNorskDataDisk(string imagePath, Stream file, bool writable, int? partition)
        {
            if (partition.HasValue)
            {
                throw new DiskImageFilesException(DiskImageProblem.NoSuchPartition,
                    "'" + imagePath + "' is a Norsk Data disk. It has no partition table, so there is no partition " + partition.Value + ".");
            }
            if (writable)
            {
                throw new DiskImageFilesException(DiskImageProblem.ReadOnly,
                    "'" + imagePath + "' is a Norsk Data disk; its files can be listed and copied off, not changed.");
            }
            NdfsDriver driver = new NdfsDriver();
            try
            {
                driver.Mount(file, true);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IOException || ex is InvalidOperationException)
            {
                driver.Dispose();
                throw new DiskImageFilesException(DiskImageProblem.NoFileSystem,
                    "'" + imagePath + "' looks like a Norsk Data disk, but its file system cannot be read: " + ex.Message, ex);
            }
            return new DiskImageFiles(imagePath, file, driver, false, null);
        }

        // Linux: the share mode is not a lock between programs, and retrocore-cli turns .NET's own
        // file lock off (System.IO.DisableFileLocking, see RetroCore.Cli.csproj), so a writer here
        // takes the same whole-file record lock a machine's writable mount takes
        // (RetroCore.Machines.Base Storage/DiskImageFile.cs). Another program's
        // writable mount, a Docker container's included, then refuses this one. A mount by the
        // attached machine in this program is not seen by a record lock; the disk.* commands check
        // that themselves before they open the image. The stream is closed when refused.
        [System.Runtime.Versioning.SupportedOSPlatform("linux")]
        private static void LockAgainstOtherWriters(FileStream file, string imagePath)
        {
            try
            {
                file.Lock(0, long.MaxValue);
            }
            catch (IOException ex)
            {
                file.Dispose();
                throw new DiskImageFilesException(DiskImageProblem.InUse,
                    "'" + imagePath + "' is in use by another program or a running machine; stop the machine or take the disk out of it first.", ex);
            }
        }

        private const int HeldFileWaitMilliseconds = 2000;
        private const int HeldFileRetryMilliseconds = 20;

        // On Windows a file that was just written is often held for a moment by the virus scanner or
        // the search indexer, and an open that shares nothing fails then. So a held file is tried
        // again for up to two seconds; after that the error goes on unchanged.
        private static FileStream OpenWhenLetGo(string imagePath, bool writable)
        {
            long deadline = Environment.TickCount64 + HeldFileWaitMilliseconds;
            while (true)
            {
                try
                {
                    return writable
                        ? new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                        : new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                }
                catch (IOException ex) when (HeldFile.IsHeldByAnother(ex) && Environment.TickCount64 < deadline)
                {
                    System.Threading.Thread.Sleep(HeldFileRetryMilliseconds);
                }
            }
        }

        // Opens the image file; a sharing violation becomes InUse. A fixed VHD is handed back
        // without its 512-byte footer (RetroIO's DiskImageFile finds it by the footer, not the
        // name), so FAT code never sees the footer and no write can change it; a VHD that cannot
        // be used (damaged, dynamic, differencing) is NoFileSystem with the reason.
        private static Stream OpenImageFile(string imagePath, bool writable)
        {
            if (!File.Exists(imagePath))
            {
                throw new DiskImageFilesException(DiskImageProblem.NotFound, "there is no image file '" + imagePath + "'.");
            }
            FileStream file;
            try
            {
                file = OpenWhenLetGo(imagePath, writable);
            }
            catch (IOException ex) when (HeldFile.IsHeldByAnother(ex))
            {
                throw new DiskImageFilesException(DiskImageProblem.InUse,
                    "'" + imagePath + "' is in use by another program or a running machine; stop the machine or take the disk out of it first.", ex);
            }
            if (writable && OperatingSystem.IsLinux())
            {
                LockAgainstOtherWriters(file, imagePath);
            }
            try
            {
                return DiskImageFile.Wrap(file, imagePath);
            }
            catch (InvalidDataException ex)
            {
                file.Dispose();
                throw new DiskImageFilesException(DiskImageProblem.NoFileSystem, ex.Message, ex);
            }
        }

        // The partition to open, or null for the whole image.
        private static int? ChoosePartition(string imagePath, byte[] sector0, int? asked)
        {
            if (LooksLikeFatBootSector(sector0))
            {
                if (asked.HasValue)
                {
                    throw new DiskImageFilesException(DiskImageProblem.NoSuchPartition,
                        "'" + imagePath + "' has no partition table (it is one file system, like a floppy), so there is no partition " + asked.Value + ".");
                }
                return null;
            }
            MbrPartitionTable table = MbrPartitionTable.Parse(sector0);
            if (!table.IsValid())
            {
                throw new DiskImageFilesException(DiskImageProblem.NoFileSystem,
                    "'" + imagePath + "' has neither a FAT boot sector nor a partition table in its first sector.");
            }
            if (asked.HasValue)
            {
                int n = asked.Value;
                if (n < 0 || n > 3 || table.Partitions[n].IsUnused)
                {
                    throw new DiskImageFilesException(DiskImageProblem.NoSuchPartition,
                        "'" + imagePath + "' has no partition " + n + " (the table has entries 0 to 3; " + UsedEntries(table) + ").");
                }
                byte type = table.Partitions[n].PartitionType;
                if (!DiskImagePartition.IsFatType(type))
                {
                    throw new DiskImageFilesException(DiskImageProblem.UnknownPartitionType,
                        "partition " + n + " of '" + imagePath + "' is " + table.Partitions[n].TypeName + " (" + Hex(type)
                        + "), not a FAT partition (01h, 04h, 06h, 0Eh, 0Bh, 0Ch).");
                }
                return n;
            }
            for (int i = 0; i < table.Partitions.Length; i++)
            {
                if (!table.Partitions[i].IsUnused && DiskImagePartition.IsFatType(table.Partitions[i].PartitionType))
                {
                    return i;
                }
            }
            throw new DiskImageFilesException(DiskImageProblem.UnknownPartitionType,
                "'" + imagePath + "' has no FAT partition (" + UsedEntries(table) + ").");
        }

        // "entry 0 is FAT16 (06h), entry 1 is Linux (83h)", or "the table is empty".
        private static string UsedEntries(MbrPartitionTable table)
        {
            string text = string.Empty;
            for (int i = 0; i < table.Partitions.Length; i++)
            {
                if (table.Partitions[i].IsUnused)
                {
                    continue;
                }
                text += (text.Length == 0 ? "entry " : ", entry ") + i + " is " + table.Partitions[i].TypeName + " (" + Hex(table.Partitions[i].PartitionType) + ")";
            }
            return text.Length == 0 ? "the table is empty" : text;
        }

        // A FAT boot sector: a jump at byte 0 and a valid BIOS parameter block.
        private static bool LooksLikeFatBootSector(byte[] s)
        {
            if (s[0] != 0xEB && s[0] != 0xE9)
            {
                return false;
            }
            int bytesPerSector = s[11] | (s[12] << 8);
            int sectorsPerCluster = s[13];
            int reserved = s[14] | (s[15] << 8);
            int fats = s[16];
            bool bpsOk = bytesPerSector == 512 || bytesPerSector == 1024 || bytesPerSector == 2048 || bytesPerSector == 4096;
            bool spcOk = sectorsPerCluster != 0 && sectorsPerCluster <= 128 && (sectorsPerCluster & (sectorsPerCluster - 1)) == 0;
            return bpsOk && spcOk && reserved >= 1 && fats >= 1 && fats <= 4;
        }

        // RetroIO paths start with / and use / between parts; DOS names are upper case, and so are
        // SINTRAN's. SINTRAN writes (USER)FILE:TYPE; no DOS name has a bracket in it.
        private static string Normalise(string? path)
        {
            string p = (path ?? string.Empty).Replace('\\', '/').Trim().ToUpperInvariant();
            int bracket = p.StartsWith('(') ? p.IndexOf(')') : -1;
            if (bracket > 0)
            {
                p = "/" + p.Substring(1, bracket - 1) + "/" + p.Substring(bracket + 1);
            }
            while (p.Contains("//", StringComparison.Ordinal))
            {
                p = p.Replace("//", "/", StringComparison.Ordinal);
            }
            if (!p.StartsWith('/'))
            {
                p = "/" + p;
            }
            if (p.Length > 1 && p.EndsWith('/'))
            {
                p = p.Substring(0, p.Length - 1);
            }
            return p;
        }

        private static string Hex(byte value) => value.ToString("X2", CultureInfo.InvariantCulture) + "h";

        private static string PartitionText(int? partition) => partition.HasValue ? " partition " + partition.Value : string.Empty;

        private static bool IsFileSystemError(Exception ex)
        {
            return ex is IOException || ex is ArgumentException || ex is InvalidOperationException || ex is UnauthorizedAccessException;
        }

        // The file system's own errors as a DiskImageFilesException; the message is kept.
        private DiskImageFilesException Translate(Exception ex, string path)
        {
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                return new DiskImageFilesException(DiskImageProblem.NotFound, "'" + path + "' was not found on " + Describe() + ": " + ex.Message, ex);
            }
            if (ex is ArgumentException)
            {
                return new DiskImageFilesException(DiskImageProblem.BadName, "'" + path + "' is not a valid " + (IsNorskData ? "path: " : "DOS path: ") + ex.Message, ex);
            }
            return new DiskImageFilesException(DiskImageProblem.Refused, "'" + path + "' on " + Describe() + ": " + ex.Message, ex);
        }

        private string Describe() => "'" + _imagePath + "'" + PartitionText(Partition);

        private void EnsureWritable()
        {
            if (!_writable)
            {
                throw new DiskImageFilesException(DiskImageProblem.ReadOnly, Describe() + " was opened for reading only.");
            }
        }
    }
}
