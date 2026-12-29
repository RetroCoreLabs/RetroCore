//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// One directory entry exposed by an <see cref="IDiskImage"/> — a file's name,
    /// type, size and (for CBM images) its starting block.
    /// </summary>
    public sealed class CbmFileEntry
    {
        /// <summary>The file name (PETSCII-as-ASCII, trailing padding stripped).</summary>
        public string Name { get; }

        /// <summary>The CBM file type.</summary>
        public CbmFileType Type { get; }

        /// <summary>Size in 254-byte CBM blocks.</summary>
        public int Blocks { get; }

        /// <summary>Track of the first data block (CBM images), or 0.</summary>
        public int StartTrack { get; }

        /// <summary>Sector of the first data block (CBM images), or 0.</summary>
        public int StartSector { get; }

        /// <summary>True when the file is locked (shown with a trailing <c>&lt;</c>).</summary>
        public bool Locked { get; }

        /// <summary>True when the file is properly closed (an unclosed file lists with a <c>*</c> splat).</summary>
        public bool Closed { get; }

        /// <summary>Construct a directory entry.</summary>
        /// <param name="name">File name.</param>
        /// <param name="type">CBM file type.</param>
        /// <param name="blocks">Size in CBM blocks.</param>
        /// <param name="startTrack">First-block track (or 0).</param>
        /// <param name="startSector">First-block sector (or 0).</param>
        /// <param name="locked">Locked flag.</param>
        /// <param name="closed">Closed flag.</param>
        public CbmFileEntry(string name, CbmFileType type, int blocks, int startTrack = 0, int startSector = 0, bool locked = false, bool closed = true)
        {
            Name = name;
            Type = type;
            Blocks = blocks;
            StartTrack = startTrack;
            StartSector = startSector;
            Locked = locked;
            Closed = closed;
        }

        /// <summary>The three-letter type mnemonic (PRG/SEQ/USR/REL/CBM/DEL).</summary>
        public string TypeName => Type switch
        {
            CbmFileType.SEQ => "SEQ",
            CbmFileType.PRG => "PRG",
            CbmFileType.USR => "USR",
            CbmFileType.REL => "REL",
            CbmFileType.CBM => "CBM",
            _ => "DEL"
        };
    }
}
