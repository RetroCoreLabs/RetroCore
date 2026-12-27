//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// Puts a disk image file, floppy or hard disk, into a drive in such a way that what the guest writes goes into the file
    /// at once, sector by sector.
    /// </summary>
    public static class DriveFile
    {
        /// <summary>
        /// Lets the drive look at the disk the storage manager now holds for it.
        /// </summary>
        /// <param name="readOnly">Whether the disk is write-protected.</param>
        /// <returns>True when the drive knows the format.</returns>
        public delegate bool InsertHandler(bool readOnly);

        /// <summary>
        /// Tells the drive that its disk is taken out.
        /// </summary>
        public delegate void RemoveHandler();

        /// <summary>
        /// Mounts a file and inserts it. A file marked read-only becomes a write-protected disk.
        /// </summary>
        /// <param name="storage">The machine's storage manager.</param>
        /// <param name="controllerId">The drive's controller.</param>
        /// <param name="device">The drive's number on its controller.</param>
        /// <param name="path">The image file.</param>
        /// <param name="readOnly">Whether the user wants the disk write-protected.</param>
        /// <param name="insert">The drive's insert, or <c>null</c> when the drive looks at the storage manager each time.</param>
        /// <param name="remove">The drive's remove, or <c>null</c>.</param>
        /// <param name="open">Opens a file that is not the plain sectors, or <c>null</c>.</param>
        /// <returns>
        /// True when the disk is in. False when the file could not be opened (the disk that was in stays;
        /// the storage manager keeps the reason) or has no known format (the drive is empty).
        /// </returns>
        public static bool Mount(MachineStorageManager storage, string controllerId, int device, string path, bool readOnly,
            InsertHandler? insert, RemoveHandler? remove, MachineStorageManager.StorageHandleOpener? open = null)
        {
            readOnly |= HostImageFile.IsMarkedReadOnly(path);

            // The same disk again: a file has one writer, so it comes out before it goes in.
            if (storage.GetDeviceInfo(controllerId, device) is DeviceInfo held && held.FilePath == path) Eject(storage, controllerId, device, remove);

            bool mounted = open == null
                ? storage.Mount(controllerId, device, path, readOnly)
                : storage.Mount(controllerId, device, path, readOnly, open);
            return mounted && Insert(storage, controllerId, device, readOnly, insert, remove);
        }

        /// <summary>
        /// Inserts what the storage manager holds for the drive. A disk of no known format is taken out
        /// again, or it would be shown as mounted.
        /// </summary>
        /// <param name="storage">The machine's storage manager.</param>
        /// <param name="controllerId">The drive's controller.</param>
        /// <param name="device">The drive's number on its controller.</param>
        /// <param name="readOnly">Whether the disk is write-protected.</param>
        /// <param name="insert">The drive's insert, or <c>null</c> when the drive looks at the storage manager each time.</param>
        /// <param name="remove">The drive's remove, or <c>null</c>.</param>
        /// <returns>True when the disk is in.</returns>
        public static bool Insert(MachineStorageManager storage, string controllerId, int device, bool readOnly, InsertHandler? insert, RemoveHandler? remove)
        {
            if (insert == null || insert(readOnly)) return true;
            Eject(storage, controllerId, device, remove);
            return false;
        }

        /// <summary>
        /// Takes the disk out and closes its file.
        /// </summary>
        /// <param name="storage">The machine's storage manager.</param>
        /// <param name="controllerId">The drive's controller.</param>
        /// <param name="device">The drive's number on its controller.</param>
        /// <param name="remove">The drive's remove, or <c>null</c>.</param>
        public static void Eject(MachineStorageManager storage, string controllerId, int device, RemoveHandler? remove)
        {
            remove?.Invoke();
            storage.Unmount(controllerId, device);
        }

        /// <summary>
        /// Why a disk is write-protected although the user did not ask for it, for
        /// <see cref="StorageSlotRegistry.SetMountNote"/>.
        /// </summary>
        /// <param name="storage">The machine's storage manager.</param>
        /// <param name="controllerId">The drive's controller.</param>
        /// <param name="device">The drive's number on its controller.</param>
        /// <returns>The note, or <c>null</c>.</returns>
        public static string? WriteProtectNote(MachineStorageManager storage, string controllerId, int device)
        {
            return storage.GetDeviceInfo(controllerId, device) is DeviceInfo disk && HostImageFile.IsMarkedReadOnly(disk.FilePath)
                ? Path.GetFileName(disk.FilePath) + " is marked read-only on this computer, so the disk is write-protected."
                : null;
        }
    }
}
