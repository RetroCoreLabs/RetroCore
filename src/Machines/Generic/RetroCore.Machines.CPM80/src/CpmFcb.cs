//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Machines.CPM80
{
    /// <summary>
    /// View over a 36-byte CP/M 2.2 File Control Block (FCB) in machine memory.
    /// The BDOS uses the FCB to track every aspect of an open file: drive,
    /// filename + extension (padded to 8+3 with spaces, upper-case), current
    /// extent (a 16 KB slice of the file), record count in the extent, the
    /// current record within the extent, and random-access metadata.
    ///
    /// <para>This struct does not own storage — it wraps a pointer into the
    /// 64 KB RAM bus. Every property read/write translates to a byte at a
    /// fixed offset from <see cref="Base"/>. Construction is cheap and
    /// allocation-free.</para>
    ///
    /// <para><b>Layout per CP/M 2.2 specification:</b></para>
    /// <list type="bullet">
    ///   <item><description><c>+00</c> — drive code (0 = default, 1..16 = A..P).</description></item>
    ///   <item><description><c>+01..+08</c> — filename, 8 bytes, upper-case, padded with spaces.</description></item>
    ///   <item><description><c>+09..+0B</c> — extension, 3 bytes, upper-case, padded with spaces.</description></item>
    ///   <item><description><c>+0C</c> — current extent (EX).</description></item>
    ///   <item><description><c>+0D</c> — S1 reserved.</description></item>
    ///   <item><description><c>+0E</c> — S2 reserved by BDOS.</description></item>
    ///   <item><description><c>+0F</c> — record count in current extent (RC) 0..128.</description></item>
    ///   <item><description><c>+10..+1F</c> — 16 bytes of allocation data (BDOS-reserved).</description></item>
    ///   <item><description><c>+20</c> — current record within extent (CR) 0..127.</description></item>
    ///   <item><description><c>+21..+23</c> — random access record number (R0/R1/R2, little-endian).</description></item>
    /// </list>
    /// </summary>
    public readonly struct CpmFcb
    {
        /// <summary>Total size of the FCB in bytes — 36 per CP/M 2.2 spec.</summary>
        public const int Size = 36;

        /// <summary>Backing RAM (64 KB of the CP/M machine). Reads/writes translate to byte offsets here.</summary>
        public readonly byte[] Memory;

        /// <summary>Base address of the FCB inside <see cref="Memory"/>.</summary>
        public readonly ushort Base;

        /// <summary>Construct an FCB view onto <paramref name="memory"/> at <paramref name="baseAddress"/>.</summary>
        public CpmFcb(byte[] memory, ushort baseAddress)
        {
            Memory = memory ?? throw new ArgumentNullException(nameof(memory));
            Base = baseAddress;
        }

        /// <summary>Drive code byte. 0 = default drive; 1..16 = drives A..P.</summary>
        public byte Drive
        {
            get => Memory[Base];
            set => Memory[Base] = value;
        }

        /// <summary>Current extent byte (EX). Each extent is 16 KB of file data (128 records × 128 bytes).</summary>
        public byte Extent
        {
            get => Memory[(Base + 0x0C) & 0xFFFF];
            set => Memory[(Base + 0x0C) & 0xFFFF] = value;
        }

        /// <summary>Record count within the current extent (RC). Max 128.</summary>
        public byte RecordCount
        {
            get => Memory[(Base + 0x0F) & 0xFFFF];
            set => Memory[(Base + 0x0F) & 0xFFFF] = value;
        }

        /// <summary>Current record within the extent (CR). The next sequential read/write starts here.</summary>
        public byte CurrentRecord
        {
            get => Memory[(Base + 0x20) & 0xFFFF];
            set => Memory[(Base + 0x20) & 0xFFFF] = value;
        }

        /// <summary>Random-access record number (24-bit, little-endian). R0=+0x21, R1=+0x22, R2=+0x23.</summary>
        public uint RandomRecord
        {
            get =>
                (uint)Memory[(Base + 0x21) & 0xFFFF] |
                ((uint)Memory[(Base + 0x22) & 0xFFFF] << 8) |
                ((uint)Memory[(Base + 0x23) & 0xFFFF] << 16);
            set
            {
                Memory[(Base + 0x21) & 0xFFFF] = (byte)(value & 0xFF);
                Memory[(Base + 0x22) & 0xFFFF] = (byte)((value >> 8) & 0xFF);
                Memory[(Base + 0x23) & 0xFFFF] = (byte)((value >> 16) & 0xFF);
            }
        }

        /// <summary>
        /// Decode the 8+3 name fields into a standard <c>"NAME.EXT"</c> string,
        /// uppercase, trimmed of trailing padding spaces. When the extension is
        /// all spaces, the dot is omitted — <c>"PIP"</c> rather than <c>"PIP."</c>.
        /// </summary>
        public string GetFilename()
        {
            StringBuilder sb = new StringBuilder(13);
            for (int i = 0; i < 8; i++)
            {
                byte ch = Memory[(Base + 1 + i) & 0xFFFF];
                if (ch == (byte)' ') break;
                sb.Append((char)(ch & 0x7F));    // mask high bit (CP/M uses it for read-only etc.)
            }
            // Extension
            bool hasExt = false;
            for (int i = 0; i < 3; i++)
            {
                byte ch = Memory[(Base + 9 + i) & 0xFFFF];
                if (ch != (byte)' ') { hasExt = true; break; }
            }
            if (hasExt)
            {
                sb.Append('.');
                for (int i = 0; i < 3; i++)
                {
                    byte ch = Memory[(Base + 9 + i) & 0xFFFF];
                    if (ch == (byte)' ') break;
                    sb.Append((char)(ch & 0x7F));
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Write an 8+3 filename into the name fields, padding with spaces and
        /// upper-casing. Used by tests that want to prepare an FCB in RAM
        /// before calling a BDOS function.
        /// </summary>
        /// <param name="filename">Filename in the standard <c>NAME.EXT</c> form. Case-insensitive.</param>
        public void SetFilename(string filename)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            string upper = filename.ToUpperInvariant();
            int dotIdx = upper.IndexOf('.');
            string name = dotIdx >= 0 ? upper.Substring(0, dotIdx) : upper;
            string ext = dotIdx >= 0 && dotIdx + 1 < upper.Length ? upper.Substring(dotIdx + 1) : string.Empty;

            for (int i = 0; i < 8; i++)
            {
                byte b = i < name.Length ? (byte)name[i] : (byte)' ';
                Memory[(Base + 1 + i) & 0xFFFF] = b;
            }
            for (int i = 0; i < 3; i++)
            {
                byte b = i < ext.Length ? (byte)ext[i] : (byte)' ';
                Memory[(Base + 9 + i) & 0xFFFF] = b;
            }
        }

        /// <summary>
        /// Reset all BDOS-managed bookkeeping fields (EX, RC, CR, random record,
        /// reserved bytes) to zero. Called by F_OPEN and F_MAKE when they take
        /// ownership of the FCB so a stale caller-supplied state doesn't leak
        /// into the freshly-opened file's position tracking.
        /// </summary>
        public void ResetBookkeeping()
        {
            Memory[(Base + 0x0C) & 0xFFFF] = 0; // EX
            Memory[(Base + 0x0D) & 0xFFFF] = 0; // S1
            Memory[(Base + 0x0E) & 0xFFFF] = 0; // S2
            Memory[(Base + 0x0F) & 0xFFFF] = 0; // RC
            // Allocation data +10..+1F left alone (tests may have pre-seeded).
            Memory[(Base + 0x20) & 0xFFFF] = 0; // CR
            // Random record left alone — caller manages it.
        }
    }
}
