//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

namespace RetroCore.Devices.IEC
{
    /// <summary>One file in a CP/M directory: its user area, name, and size.</summary>
    public sealed class CpmFileEntry
    {
        /// <summary>CP/M user area (0-15).</summary>
        public int User { get; }

        /// <summary>The 8.3 file name (e.g. <c>PIP.COM</c>).</summary>
        public string Name { get; }

        /// <summary>Total 128-byte records across all extents.</summary>
        public int Records { get; }

        /// <summary>Size in bytes (records x 128).</summary>
        public int SizeBytes => Records * 128;

        /// <summary>Construct a CP/M directory entry.</summary>
        /// <param name="user">User area.</param>
        /// <param name="name">8.3 name.</param>
        /// <param name="records">Total 128-byte records.</param>
        public CpmFileEntry(int user, string name, int records)
        {
            User = user;
            Name = name;
            Records = records;
        }
    }

    /// <summary>
    /// Reads a CP/M directory from its raw 32-byte-entry region — used to list the
    /// C128's 1571 CP/M disks. The entry format is filesystem-version independent;
    /// only the directory region's location on a specific disk depends on that
    /// disk's parameter block.
    /// </summary>
    /// <remarks>
    /// Each 32-byte entry: byte 0 = user area (<c>$E5</c> = empty), bytes 1-8 =
    /// name, 9-11 = extension (top bits are R/O, System, Archive attributes), byte
    /// 12/14 = extent number, byte 15 = record count in this extent. A file may
    /// span several extents; the records are summed across them.
    ///
    /// NOTE: this parses a directory region handed to it. Mapping a whole C128
    /// CP/M <c>.d71</c> down to that region needs the 1571 CP/M disk-parameter
    /// block (the GCR-block-to-CP/M-block translation), which is a follow-up — this
    /// type deliberately does not guess that geometry.
    /// </remarks>
    public static class CpmDirectory
    {
        private const byte EmptyEntry = 0xE5;

        /// <summary>
        /// Parse a CP/M directory region (a multiple of 32 bytes) into a file list,
        /// coalescing multi-extent files.
        /// </summary>
        /// <param name="directory">The raw directory bytes.</param>
        /// <returns>The files, in first-seen order.</returns>
        public static IReadOnlyList<CpmFileEntry> Parse(byte[] directory)
        {
            // Accumulate record counts per (user, name) across extents.
            List<string> order = new List<string>();
            Dictionary<string, int> records = new Dictionary<string, int>();
            Dictionary<string, int> users = new Dictionary<string, int>();
            Dictionary<string, string> names = new Dictionary<string, string>();

            int entries = directory.Length / 32;
            for (int e = 0; e < entries; e++)
            {
                int b = e * 32;
                byte user = directory[b];
                if (user == EmptyEntry || user > 15)
                {
                    continue;
                }

                string name = DecodeName(directory, b);
                string key = user + ":" + name;
                int rc = directory[b + 15];

                if (!records.ContainsKey(key))
                {
                    order.Add(key);
                    records[key] = 0;
                    users[key] = user;
                    names[key] = name;
                }
                records[key] += rc;
            }

            List<CpmFileEntry> result = new List<CpmFileEntry>(order.Count);
            for (int i = 0; i < order.Count; i++)
            {
                string key = order[i];
                result.Add(new CpmFileEntry(users[key], names[key], records[key]));
            }
            return result;
        }

        private static string DecodeName(byte[] dir, int b)
        {
            StringBuilder sb = new StringBuilder(12);
            for (int i = 1; i <= 8; i++)
            {
                char c = (char)(dir[b + i] & 0x7F); // mask the attribute high bit
                if (c != ' ')
                {
                    sb.Append(c);
                }
            }
            StringBuilder ext = new StringBuilder(3);
            for (int i = 9; i <= 11; i++)
            {
                char c = (char)(dir[b + i] & 0x7F);
                if (c != ' ')
                {
                    ext.Append(c);
                }
            }
            if (ext.Length > 0)
            {
                sb.Append('.');
                sb.Append(ext);
            }
            return sb.ToString();
        }
    }
}
