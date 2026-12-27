//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// The terminal-type table, read from the system's own VTM file.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Terminal-type names are NOT hardcoded. They are read from the real VTM terminal-definition
    /// file (DDBTABLES-*.VTM) that ships with the system, which embeds the authoritative
    /// "&lt;number&gt;: &lt;name&gt;" list. Different VTM files carry different lists - a site with
    /// DDBTABLES-D has a different set from one with DDBTABLES-G06 - so the shell must read
    /// whatever the loaded system actually has rather than assume a table.
    /// </para>
    /// <para>
    /// The file is located under the SINTRAN root (current user's directory first, then SYSTEM)
    /// and parsed on demand. The cache is dropped on login/logout because the current user changes
    /// which directory is searched first.
    /// </para>
    /// <para>Ported from nd500x src/frontend/nd500x/nd500x_shell.c (vtm_locate / vtm_load /
    /// vtm_name / vtm_list).</para>
    /// </remarks>
    public partial class Nd500Shell
    {
        /// <summary>Ceiling on entries taken from a VTM file.</summary>
        private const int VtmMax = 256;

        /// <summary>Longest terminal-type name kept; longer entries are skipped as malformed.</summary>
        private const int VtmMaxNameLength = 40;

        /// <summary>Largest VTM file we will read, as a guard against a wrong file.</summary>
        private const long VtmMaxFileSize = 8L * 1024 * 1024;

        /// <summary>Terminal-type numbers, parallel to <see cref="_vtmNames"/>.</summary>
        private readonly int[] _vtmNumbers = new int[VtmMax];

        /// <summary>Terminal-type names, parallel to <see cref="_vtmNumbers"/>.</summary>
        private readonly string[] _vtmNames = new string[VtmMax];

        /// <summary>Entries parsed so far; -1 means "not loaded yet".</summary>
        private int _vtmCount = -1;

        /// <summary>Host path of the VTM the table came from, for the listing header.</summary>
        private string _vtmPath = "";

        /// <summary>Drop the cached table so the next use re-reads it.</summary>
        /// <remarks>Called on login/logout: the current user decides which directory is searched
        /// first, so the same shell can legitimately see a different VTM after a login.</remarks>
        protected void VtmInvalidate()
        {
            _vtmCount = -1;
            _vtmPath = "";
        }

        /// <summary>Name for a terminal type, straight from the VTM.</summary>
        /// <param name="type">Terminal type number.</param>
        /// <returns>The name, or null when the type is not listed.</returns>
        protected string VtmName(int type)
        {
            VtmEnsure();
            for (int i = 0; i < _vtmCount; i++)
            {
                if (_vtmNumbers[i] == type) return _vtmNames[i];
            }
            return null;
        }

        /// <summary>Print the terminal-type list from the VTM, two per row.</summary>
        protected void VtmList()
        {
            VtmEnsure();

            if (_vtmCount <= 0)
            {
                WriteLine("No terminal-type table found - expected a *.VTM file under the SINTRAN");
                WriteLine($"root ({SintranRoot}), in the current user's directory or SYSTEM.");
                return;
            }

            WriteLine($"Terminal types are (from {_vtmPath}):");

            // Two per row, each name padded/truncated to a fixed column - the C's
            // "%4d: %-34.34s" pair per line.
            System.Text.StringBuilder row = new System.Text.StringBuilder();
            for (int i = 0; i < _vtmCount; i++)
            {
                string name = _vtmNames[i];
                if (name.Length > 34) name = name.Substring(0, 34);

                row.Append(_vtmNumbers[i].ToString().PadLeft(4));
                row.Append(": ");
                row.Append(name.PadRight(34));

                if ((i & 1) == 1 || i == _vtmCount - 1)
                {
                    WriteLine(row.ToString().TrimEnd());
                    row.Clear();
                }
            }
        }

        /// <summary>Load the table if it has not been read yet.</summary>
        private void VtmEnsure()
        {
            if (_vtmCount < 0) VtmLoad();
        }

        /// <summary>
        /// Find a *.VTM file under the SINTRAN root: current user's directory first, then SYSTEM.
        /// </summary>
        /// <param name="path">Receives the host path of the first VTM found.</param>
        /// <returns>True when one was found.</returns>
        private bool VtmLocate(out string path)
        {
            path = null;

            string root = string.IsNullOrEmpty(SintranRoot) ? "." : SintranRoot;
            string user = string.IsNullOrEmpty(CurrentUser) ? "SYSTEM" : CurrentUser;

            string[] dirs = { Path.Combine(root, user), Path.Combine(root, "SYSTEM") };

            for (int d = 0; d < dirs.Length; d++)
            {
                if (!Directory.Exists(dirs[d])) continue;

                string[] files;
                try
                {
                    files = Directory.GetFiles(dirs[d]);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                for (int i = 0; i < files.Length; i++)
                {
                    string ext = Path.GetExtension(files[i]);
                    if (string.Equals(ext, ".VTM", StringComparison.OrdinalIgnoreCase))
                    {
                        path = files[i];
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Parse the embedded "&lt;num&gt;: &lt;name&gt;" terminal list out of the VTM file.</summary>
        /// <remarks>
        /// The VTM is a binary terminal-definition file; the human-readable list sits inside it as
        /// fixed-width columns. An entry is a 1-3 digit number, a colon, spaces, then a name that
        /// ends at a run of 2+ spaces (the column padding) or at a control byte.
        /// </remarks>
        private void VtmLoad()
        {
            _vtmCount = 0;
            _vtmPath = "";

            if (!VtmLocate(out string path)) return;

            byte[] buf;
            try
            {
                FileInfo info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > VtmMaxFileSize) return;
                buf = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            _vtmPath = path;

            int size = buf.Length;
            int pos = 0;
            while (pos < size && _vtmCount < VtmMax)
            {
                // An entry only starts at a column boundary: file start, after a space, or after a
                // control byte. Without this the digits inside other binary data match too.
                bool atStart = pos == 0 || buf[pos - 1] == (byte)' ' || buf[pos - 1] < 32;
                if (atStart && IsAsciiDigit(buf[pos]))
                {
                    int j = pos;
                    while (j < size && IsAsciiDigit(buf[j])) j++;

                    if (j < size && buf[j] == (byte)':' && (j - pos) <= 3)
                    {
                        int num = ParseAsciiInt(buf, pos, j);

                        int k = j + 1;
                        while (k < size && buf[k] == (byte)' ') k++;

                        int m = k;
                        while (m < size && buf[m] >= 32)
                        {
                            // Two spaces in a row is the column padding - the name ends there.
                            if (buf[m] == (byte)' ' && m + 1 < size && buf[m + 1] == (byte)' ') break;
                            m++;
                        }

                        int len = m - k;
                        while (len > 0 && buf[k + len - 1] == (byte)' ') len--;

                        if (len > 0 && len < VtmMaxNameLength && IsAsciiLetter(buf[k]) &&
                            num >= 0 && num <= 999)
                        {
                            _vtmNumbers[_vtmCount] = num;
                            _vtmNames[_vtmCount] = System.Text.Encoding.ASCII.GetString(buf, k, len);
                            _vtmCount++;
                        }

                        pos = m;
                        continue;
                    }
                }
                pos++;
            }
        }

        /// <summary>True for an ASCII digit byte.</summary>
        /// <param name="b">Byte to test.</param>
        /// <returns>True when '0'-'9'.</returns>
        private static bool IsAsciiDigit(byte b)
        {
            return b >= (byte)'0' && b <= (byte)'9';
        }

        /// <summary>True for an ASCII letter byte.</summary>
        /// <param name="b">Byte to test.</param>
        /// <returns>True when 'A'-'Z' or 'a'-'z'.</returns>
        private static bool IsAsciiLetter(byte b)
        {
            return (b >= (byte)'A' && b <= (byte)'Z') || (b >= (byte)'a' && b <= (byte)'z');
        }

        /// <summary>Parse an ASCII decimal run without allocating a string.</summary>
        /// <param name="buf">Buffer holding the digits.</param>
        /// <param name="start">First digit index.</param>
        /// <param name="end">Index one past the last digit.</param>
        /// <returns>The parsed value.</returns>
        private static int ParseAsciiInt(byte[] buf, int start, int end)
        {
            int value = 0;
            for (int i = start; i < end; i++)
            {
                value = (value * 10) + (buf[i] - (byte)'0');
            }
            return value;
        }
    }
}
