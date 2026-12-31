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
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Storage;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>disk.*</c> commands: the files on a disk image file - a floppy image, or a FAT partition
    /// of a PC hard-disk image with an MBR partition table. List the partitions and folders, put a
    /// host file onto the image, get one off it, delete a file, make a folder; convert a hard-disk
    /// image between raw (.img, .hdd) and fixed VHD (.vhd). A fixed VHD is found by the footer at
    /// its end, not by its name, and the commands see only the disk bytes before that footer.
    /// </summary>
    /// <remarks>
    /// <para>The work is done by <see cref="DiskImageFiles"/> (package RetroCore.Media.DiskFiles,
    /// built on RetroIO's FAT code), so the commands, the tests and any other host share one
    /// implementation.</para>
    /// <para>A change is refused while the image is in use: when the attached machine has a disk
    /// with the same file name mounted (a floppy is read into memory, so no file lock shows it),
    /// and when any program holds the file open. The commands work with or without a machine.</para>
    /// <para>Each command is one line, so it can stand in a machine's startup script (.ini), for
    /// example <c>disk.put hd.img DRIVER.SYS \DRIVERS --part=0</c> before the machine mounts
    /// <c>hd.img</c>.</para>
    /// </remarks>
    [CommandModule(Name = "disk", Category = CommandCategories.Media, Description = "Files on disk image files: list partitions and folders, put files on, get files off, delete files, make folders (floppy images and FAT partitions of hard-disk images, raw or fixed VHD); convert a hard-disk image between raw and fixed VHD. Norsk Data disks: list and get.")]
    public sealed class DiskFilesCommandModule
    {
        private readonly IMachineSession? _session;

        /// <summary>
        /// The help text of the partition option, shared by every command that takes it.
        /// </summary>
        private const string PartHelp = "Partition 0-3: its place in the MBR partition table, the first entry being 0. Omit for a floppy image, or for the first FAT partition of a hard disk.";

        /// <summary>
        /// Builds the module with no session; the in-use check then only sees file locks. Used by
        /// the reflection discoverer.
        /// </summary>
        public DiskFilesCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Builds the module on the shared machine session, so a change to a disk the attached
        /// machine has mounted is refused.
        /// </summary>
        /// <param name="session">
        /// The session whose current machine is the attached one.
        /// </param>
        public DiskFilesCommandModule(IMachineSession session)
        {
            _session = session;
        }

        /// <summary>
        /// Lists the partition table of an image.
        /// </summary>
        /// <param name="image">
        /// The image file.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.parts", Description = "List the partition table of a hard-disk image: number, type, start, size, boot flag, and whether disk.* can open it. A floppy image says it is one file system.")]
        public void Parts(
            [Arg(Name = "image", Description = "The disk image file.")] string image,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.parts", "image", image))
            {
                return;
            }
            IReadOnlyList<DiskImagePartition> parts;
            try
            {
                parts = DiskImageFiles.ListPartitions(image);
            }
            catch (DiskImageFilesException ex)
            {
                ctx.Output.WriteError("disk.parts: " + ex.Message);
                return;
            }
            if (parts.Count == 0)
            {
                ctx.Output.WriteLine(image + " has no partition table: it is one file system (a floppy image), or not a PC disk.");
                return;
            }
            TableModel table = new TableModel("Part", "Type", "First sector", "Size", "Boot", "FAT");
            for (int i = 0; i < parts.Count; i++)
            {
                DiskImagePartition p = parts[i];
                table.AddRow(
                    p.Number.ToString(CultureInfo.InvariantCulture),
                    p.TypeName,
                    p.FirstSector.ToString(CultureInfo.InvariantCulture),
                    Size(p.SectorCount * 512),
                    p.Bootable ? "yes" : "",
                    p.IsFat ? "yes" : "no");
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>
        /// Lists a folder of an image.
        /// </summary>
        /// <param name="image">
        /// The image file.
        /// </param>
        /// <param name="folder">
        /// The folder; the root folder when omitted.
        /// </param>
        /// <param name="part">
        /// The partition number, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.dir", Description = "List a folder of a disk image (the root folder when none is given): names, sizes, folders. On a Norsk Data disk the folders are its users.")]
        public void Dir(
            [Arg(Name = "image", Description = "The disk image file.")] string image,
            [Arg(Name = "folder", Description = "The folder on the image, such as \\WINDOWS, or a user of a Norsk Data disk. Omit for the root folder.", Required = false)] string folder,
            [Opt(Name = "part", Description = PartHelp)] string part,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.dir", "image", image) || !TryPart(ctx, "disk.dir", part, out int? partition))
            {
                return;
            }
            try
            {
                using DiskImageFiles files = DiskImageFiles.Open(image, false, partition);
                IReadOnlyList<DiskImageEntry> list = files.List(folder ?? string.Empty);
                TableModel table = new TableModel("Name", "Size", "Written");
                for (int i = 0; i < list.Count; i++)
                {
                    DiskImageEntry e = list[i];
                    table.AddRow(
                        e.Name,
                        e.IsFolder ? "<folder>" : e.Size.ToString(CultureInfo.InvariantCulture),
                        e.Written.HasValue ? e.Written.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "");
                }
                ctx.Output.WriteLine(Where(image, files) + ", folder " + (string.IsNullOrEmpty(folder) ? "\\" : folder) + ": "
                    + list.Count.ToString(CultureInfo.InvariantCulture) + " entries.");
                ctx.Output.WriteTable(table);
            }
            catch (DiskImageFilesException ex)
            {
                ctx.Output.WriteError("disk.dir: " + ex.Message);
            }
        }

        /// <summary>
        /// Copies a host file onto an image.
        /// </summary>
        /// <param name="image">
        /// The image file.
        /// </param>
        /// <param name="file">
        /// The host file to copy.
        /// </param>
        /// <param name="target">
        /// Where it goes on the image: a full path, or an existing folder; omitted means the root
        /// folder under the host file's own name.
        /// </param>
        /// <param name="part">
        /// The partition number, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.put", Description = "Copy a host file onto a disk image (8.3 names; a file of the same name is overwritten; missing folders on the way are made). Refused when the disk is full, the partition is not FAT, or the image is in use by a running machine or another program.")]
        public void Put(
            [Arg(Name = "image", Description = "The disk image file.")] string image,
            [Arg(Name = "file", Description = "The host file to copy.")] string file,
            [Arg(Name = "target", Description = "Where it goes on the image: a full path such as \\DOS\\EDIT.COM, or an existing folder. Omit for the root folder under the file's own name.", Required = false)] string target,
            [Opt(Name = "part", Description = PartHelp)] string part,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.put", "image", image) || !RequireArg(ctx, "disk.put", "file", file)
                || !TryPart(ctx, "disk.put", part, out int? partition) || !NotMounted(ctx, "disk.put", image))
            {
                return;
            }
            byte[] content;
            try
            {
                content = File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ctx.Output.WriteError("disk.put: cannot read '" + file + "': " + ex.Message);
                return;
            }
            try
            {
                using DiskImageFiles files = DiskImageFiles.Open(image, true, partition);
                string path = TargetPath(files, target, Path.GetFileName(file));
                int slash = path.LastIndexOf('\\');
                if (slash > 0)
                {
                    files.MakeFolders(path.Substring(0, slash));
                }
                files.WriteFile(path, content);
                ctx.Output.WriteLine("disk.put: wrote " + path.ToUpperInvariant() + " (" + content.Length.ToString(CultureInfo.InvariantCulture)
                    + " bytes) to " + Where(image, files) + ".");
            }
            catch (DiskImageFilesException ex)
            {
                ctx.Output.WriteError("disk.put: nothing written: " + ex.Message);
            }
        }

        /// <summary>
        /// Copies a file off an image to a new host file.
        /// </summary>
        /// <param name="image">
        /// The image file.
        /// </param>
        /// <param name="path">
        /// The file on the image.
        /// </param>
        /// <param name="file">
        /// The host file to make; it must not exist.
        /// </param>
        /// <param name="part">
        /// The partition number, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.get", Description = "Copy a file off a disk image to a new host file (an existing host file is not overwritten).")]
        public void Get(
            [Arg(Name = "image", Description = "The disk image file.")] string image,
            [Arg(Name = "path", Description = "The file on the image, such as \\CONFIG.SYS, or (USER)NAME:TYPE on a Norsk Data disk.")] string path,
            [Arg(Name = "file", Description = "The host file to make.")] string file,
            [Opt(Name = "part", Description = PartHelp)] string part,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.get", "image", image) || !RequireArg(ctx, "disk.get", "path", path)
                || !RequireArg(ctx, "disk.get", "file", file) || !TryPart(ctx, "disk.get", part, out int? partition))
            {
                return;
            }
            if (File.Exists(file))
            {
                ctx.Output.WriteError("disk.get: '" + file + "' exists already; delete it first or name another file.");
                return;
            }
            try
            {
                byte[] content;
                using (DiskImageFiles files = DiskImageFiles.Open(image, false, partition))
                {
                    content = files.ReadFile(path);
                }
                File.WriteAllBytes(file, content);
                ctx.Output.WriteLine("disk.get: wrote " + file + " (" + content.Length.ToString(CultureInfo.InvariantCulture) + " bytes).");
            }
            catch (DiskImageFilesException ex)
            {
                ctx.Output.WriteError("disk.get: " + ex.Message);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ctx.Output.WriteError("disk.get: cannot write '" + file + "': " + ex.Message);
            }
        }

        /// <summary>
        /// Deletes a file on an image.
        /// </summary>
        /// <param name="image">
        /// The image file.
        /// </param>
        /// <param name="path">
        /// The file on the image.
        /// </param>
        /// <param name="part">
        /// The partition number, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.del", Description = "Delete a file on a disk image and free its room.")]
        public void Delete(
            [Arg(Name = "image", Description = "The disk image file.")] string image,
            [Arg(Name = "path", Description = "The file on the image.")] string path,
            [Opt(Name = "part", Description = PartHelp)] string part,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.del", "image", image) || !RequireArg(ctx, "disk.del", "path", path)
                || !TryPart(ctx, "disk.del", part, out int? partition) || !NotMounted(ctx, "disk.del", image))
            {
                return;
            }
            try
            {
                using DiskImageFiles files = DiskImageFiles.Open(image, true, partition);
                files.DeleteFile(path);
                ctx.Output.WriteLine("disk.del: deleted " + path.ToUpperInvariant() + " on " + Where(image, files) + ".");
            }
            catch (DiskImageFilesException ex)
            {
                ctx.Output.WriteError("disk.del: " + ex.Message);
            }
        }

        /// <summary>
        /// Makes a folder on an image, with any missing folders above it.
        /// </summary>
        /// <param name="image">
        /// The image file.
        /// </param>
        /// <param name="path">
        /// The folder on the image.
        /// </param>
        /// <param name="part">
        /// The partition number, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.mkdir", Description = "Make a folder on a disk image, with any missing folders above it. A folder that is there already is left as it is.")]
        public void MakeFolder(
            [Arg(Name = "image", Description = "The disk image file.")] string image,
            [Arg(Name = "path", Description = "The folder on the image, such as \\DRIVERS\\CIRRUS.")] string path,
            [Opt(Name = "part", Description = PartHelp)] string part,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.mkdir", "image", image) || !RequireArg(ctx, "disk.mkdir", "path", path)
                || !TryPart(ctx, "disk.mkdir", part, out int? partition) || !NotMounted(ctx, "disk.mkdir", image))
            {
                return;
            }
            try
            {
                using DiskImageFiles files = DiskImageFiles.Open(image, true, partition);
                files.MakeFolders(path);
                ctx.Output.WriteLine("disk.mkdir: " + path.ToUpperInvariant() + " is on " + Where(image, files) + ".");
            }
            catch (DiskImageFilesException ex)
            {
                ctx.Output.WriteError("disk.mkdir: " + ex.Message);
            }
        }

        /// <summary>
        /// Converts a PC hard-disk image between raw (.img, .hdd) and fixed VHD (.vhd), into a new file.
        /// </summary>
        /// <remarks>
        /// The work is RetroIO's <c>DiskImageConverter</c>, the same code RetroCommander and the
        /// desktop app's Convert button use. The direction comes from what the source holds: a file
        /// that ends in a fixed VHD footer becomes raw, any other becomes a fixed VHD. For raw to VHD
        /// the disk shape written into the footer is read from the partition table or boot sector,
        /// or given with <c>--chs</c>. The source is never changed and an existing file is never
        /// overwritten.
        /// </remarks>
        /// <param name="image">
        /// The image to convert.
        /// </param>
        /// <param name="target">
        /// The new file; it must not exist.
        /// </param>
        /// <param name="chs">
        /// The disk shape as cylinders/heads/sectors, or empty to read it from the disk.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("disk.convert", Description = "Convert a PC hard-disk image into a new file: raw (.img, .hdd) to fixed VHD (.vhd), or a fixed VHD back to raw (chosen by what the file holds, not its name). The source is not changed; an existing file is not overwritten. For raw to VHD the disk shape is read from the partition table or boot sector, or given with --chs.")]
        public void Convert(
            [Arg(Name = "image", Description = "The disk image to convert.")] string image,
            [Arg(Name = "newfile", Description = "The new file to write; it must not exist.")] string target,
            [Opt(Name = "chs", Description = "Raw to VHD only: the disk shape as cylinders/heads/sectors, such as 615/4/17. Omit to read it from the disk's partition table or boot sector.")] string chs,
            ICommandContext ctx)
        {
            if (!RequireArg(ctx, "disk.convert", "image", image) || !RequireArg(ctx, "disk.convert", "newfile", target)
                || !NotMounted(ctx, "disk.convert", image))
            {
                return;
            }

            RetroIO.Storage.Formats.Images.DiskGeometry? geometry = null;
            if (!string.IsNullOrWhiteSpace(chs))
            {
                string[] parts = chs.Split('/');
                if (parts.Length != 3
                    || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) || c < 1 || c > 65535
                    || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) || h < 1 || h > 255
                    || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) || s < 1 || s > 255)
                {
                    ctx.Output.WriteError("disk.convert: --chs must be cylinders/heads/sectors, such as 615/4/17 (cylinders 1-65535, heads and sectors 1-255). Got '" + chs + "'.");
                    return;
                }
                geometry = new RetroIO.Storage.Formats.Images.DiskGeometry(c, h, s);
            }

            try
            {
                bool toVhd = RetroIO.Storage.Formats.Images.DiskImageConverter.Convert(image, target, geometry);
                ctx.Output.WriteLine("disk.convert: wrote " + target + (toVhd ? " (fixed VHD)." : " (raw image)."));
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                ctx.Output.WriteError("disk.convert: nothing written: " + ex.Message);
            }
        }

        // The path on the image: the target as given, or inside it when it is a folder, or the
        // host file's name in the root folder.
        private static string TargetPath(DiskImageFiles files, string? target, string hostName)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                return "\\" + hostName;
            }
            string t = target.Replace('/', '\\');
            if (t.EndsWith('\\'))
            {
                return t + hostName;
            }
            DiskImageEntry? entry = files.Find(t);
            if (entry.HasValue && entry.Value.IsFolder)
            {
                return t + "\\" + hostName;
            }
            return t;
        }

        // Refuses a change to an image the attached machine has mounted. A mount gives the file
        // name only, so a disk of the same name in another folder is refused too; the message says so.
        private bool NotMounted(ICommandContext ctx, string command, string image)
        {
            if (_session == null || !_session.IsAttached || _session.Current is not IStorageMountable mountable)
            {
                return true;
            }
            string name = Path.GetFileName(image);
            IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
            for (int s = 0; s < slots.Count; s++)
            {
                for (int unit = 0; unit < slots[s].MaxUnits; unit++)
                {
                    MountedMediaInfo? info = mountable.GetMountInfo(slots[s].SlotId, unit);
                    if (info.HasValue && string.Equals(info.Value.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Output.WriteError(command + ": nothing changed: a disk named " + name + " is mounted in slot "
                            + slots[s].SlotId + " unit " + unit.ToString(CultureInfo.InvariantCulture)
                            + " of the running machine. Take it out (machine.unmount) or stop the machine first.");
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool RequireArg(ICommandContext ctx, string command, string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return true;
            }
            ctx.Output.WriteError(command + " requires a <" + name + "> argument. See: help " + command);
            return false;
        }

        private static bool TryPart(ICommandContext ctx, string command, string? part, out int? partition)
        {
            partition = null;
            if (string.IsNullOrWhiteSpace(part))
            {
                return true;
            }
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0 || n > 3)
            {
                ctx.Output.WriteError(command + ": --part must be 0, 1, 2 or 3. Got '" + part + "'.");
                return false;
            }
            partition = n;
            return true;
        }

        private static string Where(string image, DiskImageFiles files)
        {
            return image + (files.Partition.HasValue
                ? " partition " + files.Partition.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty) + " (" + files.FileSystemType + ")";
        }

        private static string Size(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }
}
