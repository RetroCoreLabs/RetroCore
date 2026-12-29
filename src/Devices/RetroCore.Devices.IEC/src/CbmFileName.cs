//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// How Commodore DOS compares file names: the one place all disk images and the built-in
    /// drive use.
    /// </summary>
    /// <remarks>
    /// Measured 2026-12-28 on the 1541 and 1571 ROMs run by <c>LleGcrDriveBoard</c>: <c>*</c>
    /// matches the rest of a name, <c>?</c> exactly one character (<c>A?</c> matches AB, not A),
    /// and only the first 16 characters of a name count, when a file is made and when it is
    /// looked for.
    /// </remarks>
    public static class CbmFileName
    {
        /// <summary>The number of characters a directory entry holds.</summary>
        public const int MaxLength = 16;

        /// <summary>Cuts a name to the 16 characters that count.</summary>
        /// <param name="name">The name as the program sent it.</param>
        /// <returns>The first 16 characters.</returns>
        public static string Shorten(string name)
        {
            return name.Length > MaxLength ? name.Substring(0, MaxLength) : name;
        }

        /// <summary>Whether a name holds <c>*</c> or <c>?</c>.</summary>
        /// <param name="name">The name.</param>
        /// <returns><c>true</c> for a pattern.</returns>
        public static bool HasWildcard(string name)
        {
            return name.Contains('*') || name.Contains('?');
        }

        /// <summary>
        /// Whether a file name matches a pattern. Small and capital letters are the same here,
        /// because names typed on the host come in small letters.
        /// </summary>
        /// <param name="name">The name in the directory.</param>
        /// <param name="pattern">The name or pattern looked for.</param>
        /// <returns><c>true</c> when it matches.</returns>
        public static bool Matches(string name, string pattern)
        {
            string wanted = Shorten(pattern);
            for (int i = 0; i < wanted.Length; i++)
            {
                char c = wanted[i];
                if (c == '*')
                {
                    return true;
                }
                if (i >= name.Length)
                {
                    return false;
                }
                if (c != '?' && char.ToUpperInvariant(c) != char.ToUpperInvariant(name[i]))
                {
                    return false;
                }
            }
            return wanted.Length == name.Length;
        }
    }
}
