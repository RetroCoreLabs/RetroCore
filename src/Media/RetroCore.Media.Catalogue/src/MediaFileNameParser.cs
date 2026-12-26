//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Splits the archive naming style <c>Title (1983)(Publisher)[!].cas</c> into its parts.
    /// </summary>
    /// <remarks>
    /// Shapes seen on World of Dragon and in Internet Archive titles, with the parts each one yields:
    ///  - <c>Lode Runner (1983)(Dragon Data Ltd)[!].cas</c>: title, year, publisher, flags <c>[!]</c>.
    ///  - <c>Arkanoid (1987) (26-3043) (Taito) [b1].zip</c>: the <c>26-3043</c> group is a Tandy catalogue number and is skipped, publisher is Taito.
    ///  - <c>CCTools 1.0 (coco 3).zip</c>: no year; the group is kept as the publisher field because there is nothing better to put it in.
    ///  - <c>Lode Runner</c> (a folder): title only.
    ///  - <c>Championship Lode Runner (1984)(Broderbund)[cr]</c>: an Internet Archive item title in the same style.
    /// </remarks>
    public static class MediaFileNameParser
    {
        /// <summary>
        /// The parts of a name.
        /// </summary>
        public readonly struct ParsedName
        {
            /// <summary>
            /// Creates the parts.
            /// </summary>
            /// <param name="title">The title.</param>
            /// <param name="year">The year, or 0.</param>
            /// <param name="publisher">The publisher, or empty.</param>
            /// <param name="flags">The bracket groups joined, or empty.</param>
            public ParsedName(string title, int year, string publisher, string flags)
            {
                Title = title;
                Year = year;
                Publisher = publisher;
                Flags = flags;
            }

            /// <summary>
            /// The text before the first bracket, trimmed.
            /// </summary>
            public string Title { get; }

            /// <summary>
            /// The first four-digit group in parentheses that reads as a year 1970 to 2099, or 0.
            /// </summary>
            public int Year { get; }

            /// <summary>
            /// The first parentheses group that is neither the year nor a catalogue number, or empty.
            /// </summary>
            public string Publisher { get; }

            /// <summary>
            /// Every square-bracket group, as written, or empty.
            /// </summary>
            public string Flags { get; }
        }

        /// <summary>
        /// Parses a file or folder name. The extension is removed first when <paramref name="stripExtension"/> is set.
        /// </summary>
        /// <param name="name">The file or folder name without any folder path.</param>
        /// <param name="stripExtension">True for a file name, false for a folder name.</param>
        /// <returns>The parts.</returns>
        public static ParsedName Parse(string name, bool stripExtension)
        {
            string work = name ?? string.Empty;
            if (stripExtension)
            {
                int dot = work.LastIndexOf('.');
                // A dot followed by one to four letters or digits is an extension; "CCTools 1.0" has none.
                if (dot > 0 && work.Length - dot - 1 >= 1 && work.Length - dot - 1 <= 4 && IsAlphaNumeric(work, dot + 1))
                {
                    work = work.Substring(0, dot);
                }
            }

            int firstBracket = IndexOfAnyBracket(work);
            string title = (firstBracket < 0 ? work : work.Substring(0, firstBracket)).Trim();

            int year = 0;
            string publisher = string.Empty;
            string flags = string.Empty;

            int i = firstBracket < 0 ? work.Length : firstBracket;
            while (i < work.Length)
            {
                char open = work[i];
                if (open == '(')
                {
                    int close = work.IndexOf(')', i + 1);
                    if (close < 0)
                    {
                        break;
                    }
                    string group = work.Substring(i + 1, close - i - 1).Trim();
                    if (year == 0 && TryParseYear(group, out int parsedYear))
                    {
                        year = parsedYear;
                    }
                    else if (publisher.Length == 0 && !IsCatalogueNumber(group) && group.Length > 0)
                    {
                        publisher = group;
                    }
                    i = close + 1;
                }
                else if (open == '[')
                {
                    int close = work.IndexOf(']', i + 1);
                    if (close < 0)
                    {
                        break;
                    }
                    flags += work.Substring(i, close - i + 1);
                    i = close + 1;
                }
                else
                {
                    i++;
                }
            }

            return new ParsedName(title, year, publisher, flags);
        }

        private static int IndexOfAnyBracket(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '(' || s[i] == '[')
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool TryParseYear(string group, out int year)
        {
            year = 0;
            // "1983" or "19xx"-style with a trailing letter is not a year here; keep it strict.
            if (group.Length != 4)
            {
                return false;
            }
            if (!int.TryParse(group, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            {
                return false;
            }
            if (value < 1970 || value > 2099)
            {
                return false;
            }
            year = value;
            return true;
        }

        /// <summary>
        /// A Tandy catalogue number looks like <c>26-3160</c>: digits, one dash, digits.
        /// </summary>
        private static bool IsCatalogueNumber(string group)
        {
            int dash = group.IndexOf('-');
            if (dash <= 0 || dash == group.Length - 1)
            {
                return false;
            }
            for (int i = 0; i < group.Length; i++)
            {
                if (i == dash)
                {
                    continue;
                }
                if (group[i] < '0' || group[i] > '9')
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsAlphaNumeric(string s, int from)
        {
            for (int i = from; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (!ok)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
