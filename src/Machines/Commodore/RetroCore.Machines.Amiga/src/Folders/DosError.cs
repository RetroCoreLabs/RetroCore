//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Folders
{
    // The error numbers of AmigaDOS that the folder drive uses (include file dos/dos.h).
    internal enum DosError
    {
        None = 0,
        NoFreeStore = 103,
        ObjectInUse = 202,
        ObjectExists = 203,
        ObjectNotFound = 205,
        ActionNotKnown = 209,
        InvalidComponentName = 210,
        InvalidLock = 211,
        ObjectWrongType = 212,
        DiskWriteProtected = 214,
        DirectoryNotEmpty = 216,
        SeekError = 219,
        CommentTooBig = 220,
        DiskFull = 221,
        DeleteProtected = 222,
        WriteProtected = 223,
        ReadProtected = 224,
        NoMoreEntries = 232,
    }
}
