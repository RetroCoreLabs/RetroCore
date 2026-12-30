//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Machines.Amiga.Folders
{
    // Names that both sides can hold.
    internal static class AmigaNames
    {
        // A FileInfoBlock has room for 107 characters.
        private const int Longest = 107;
        private const string NotOnAPc = "<>:\"/\\|?*%";

        private static readonly string[] s_devicesOfWindows = { "CON", "PRN", "AUX", "NUL" };

        // An Amiga name has the characters of ISO 8859-1, without ':' and '/'.
        public static string Clean(string name)
        {
            StringBuilder clean = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length && clean.Length < Longest; i++)
            {
                char letter = name[i];
                clean.Append(letter < ' ' || letter > '\u00FF' || letter == ':' || letter == '/' ? '_' : letter);
            }
            return clean.Length == 0 ? "_" : clean.ToString();
        }

        public static bool IsValid(string name) => name.Length != 0 && name.Length <= Longest && name == Clean(name);

        // A name no longer than asked that is not in the drawer yet.
        public static string Unused(FolderItem drawer, string stem, string ending, int longest)
        {
            stem = Clean(stem);
            ending = ending.Length == 0 || ending.Length > longest / 2 ? string.Empty : Clean(ending);
            for (int number = 1; ; number++)
            {
                string tail = (number == 1 ? string.Empty : "~" + number.ToString(CultureInfo.InvariantCulture)) + ending;
                string name = stem.Substring(0, Math.Min(stem.Length, longest - tail.Length)) + tail;
                if (drawer.Find(name) == null) return name;
            }
        }

        // The name for a file on this computer: what Windows does not allow is written as % and two digits.
        public static string ToPc(string name)
        {
            StringBuilder text = new StringBuilder(name.Length);
            bool isDevice = IsDeviceOfWindows(name);
            for (int i = 0; i < name.Length; i++)
            {
                char letter = name[i];
                bool isLastDot = i == name.Length - 1 && (letter == '.' || letter == ' ');
                bool isOnlyDots = letter == '.' && name.Trim('.').Length == 0;
                if (letter < ' ' || letter == '\u007F' || NotOnAPc.Contains(letter) || isLastDot || isOnlyDots || (i == 0 && isDevice))
                    text.Append('%').Append(((int)letter).ToString("X2", CultureInfo.InvariantCulture));
                else text.Append(letter);
            }
            return text.ToString();
        }

        public static string FromPc(string text)
        {
            StringBuilder name = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '%' && i + 2 < text.Length && byte.TryParse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte code))
                {
                    name.Append((char)code);
                    i += 2;
                }
                else name.Append(text[i]);
            }
            return name.ToString();
        }

        // CON, NUL, COM1 and so on, also with an ending.
        private static bool IsDeviceOfWindows(string name)
        {
            int dot = name.IndexOf('.');
            string stem = dot < 0 ? name : name.Substring(0, dot);
            for (int i = 0; i < s_devicesOfWindows.Length; i++)
            {
                if (string.Equals(stem, s_devicesOfWindows[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return stem.Length == 4 && char.IsAsciiDigit(stem[3])
                && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
        }
    }
}
