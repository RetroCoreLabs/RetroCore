//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// Why a disk image operation was refused. A test or a command can tell the cases apart by
    /// this value; the message of the <see cref="DiskImageFilesException"/> says it in words.
    /// </summary>
    public enum DiskImageProblem
    {
        /// <summary>
        /// The image file is open in another program or a running machine (a sharing violation),
        /// or a running machine has it mounted.
        /// </summary>
        InUse,

        /// <summary>
        /// The image has no partition table and is not one FAT file system either.
        /// </summary>
        NoFileSystem,

        /// <summary>
        /// The asked partition number is not 0 to 3, its entry in the table is empty, or the image
        /// has no partition table at all (a floppy image) while a number was given.
        /// </summary>
        NoSuchPartition,

        /// <summary>
        /// The partition's type byte is not a FAT type (01h, 04h, 06h, 0Eh, 0Bh, 0Ch), or no
        /// partition of the table has a FAT type.
        /// </summary>
        UnknownPartitionType,

        /// <summary>
        /// The file or folder does not exist.
        /// </summary>
        NotFound,

        /// <summary>
        /// A name is not a valid 8.3 name.
        /// </summary>
        BadName,

        /// <summary>
        /// A folder is in the way where a file is wanted, or a file where a folder is wanted.
        /// </summary>
        WrongKind,

        /// <summary>
        /// The file system refused the change: the disk or the root folder is full, among others.
        /// The message is the file system's own and names the file.
        /// </summary>
        Refused,

        /// <summary>
        /// The image was opened for reading only and a change was asked for.
        /// </summary>
        ReadOnly,
    }
}
