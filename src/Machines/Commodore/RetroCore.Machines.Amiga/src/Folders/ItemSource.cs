//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.Amiga.Folders
{
    // Where a file or drawer comes from when the Amiga has not changed it. Nothing here writes.
    internal abstract class ItemSource
    {
        // Bytes in the file.
        public virtual long Size => 0;

        // Puts what is in the drawer into it.
        public virtual void Fill(FolderItem drawer)
        {
        }

        // The bytes of the file.
        public virtual Stream Open() => throw new InvalidOperationException("Only a file has bytes.");
    }
}
