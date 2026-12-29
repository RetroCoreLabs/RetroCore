//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The text a program sends with OPEN on channels 0 to 14, taken apart:
    /// <c>@0:NAME,S,W</c> is drive number, name, file type and mode.
    /// </summary>
    /// <remarks>
    /// Measured 2026-12-27 and 2026-12-28 on the 1541 and 1571 ROMs run by
    /// <c>LleGcrDriveBoard</c>: type and mode may come in either order, only their first letter
    /// counts (<c>,SEQ,WRITE</c>), and a part that is neither is passed over. The <c>@</c> asks
    /// for replacing only with a drive part behind it: <c>@A,P,W</c> makes a file called @A.
    /// </remarks>
    public readonly struct CbmOpenText
    {
        /// <summary>Takes the text apart.</summary>
        /// <param name="text">The text sent with OPEN.</param>
        public CbmOpenText(string text)
        {
            bool at = text.Length > 0 && text[0] == '@';
            int start = at ? 1 : 0;
            if (start < text.Length && text[start] == ':')
            {
                start++;
            }
            else if (start + 1 < text.Length && char.IsAsciiDigit(text[start]) && text[start + 1] == ':')
            {
                start += 2;
            }
            else
            {
                // No drive part, so an @ belongs to the name.
                at = false;
                start = 0;
            }
            Replace = at;

            int end = text.IndexOf(',', start);
            Name = end < 0 ? text.Substring(start) : text.Substring(start, end - start);
            Type = null;
            Mode = CbmOpenMode.None;
            while (end >= 0 && end + 1 < text.Length)
            {
                switch (text[end + 1])
                {
                    case 'P': Type = CbmFileType.PRG; break;
                    case 'S': Type = CbmFileType.SEQ; break;
                    case 'U': Type = CbmFileType.USR; break;
                    case 'L': Type = CbmFileType.REL; break;
                    case 'R': Mode = CbmOpenMode.Read; break;
                    case 'W': Mode = CbmOpenMode.Write; break;
                    case 'A': Mode = CbmOpenMode.Append; break;
                }
                end = text.IndexOf(',', end + 1);
            }
        }

        /// <summary>The file name or pattern.</summary>
        public string Name { get; }

        /// <summary>Whether a file of that name is to be replaced (<c>@</c> in front).</summary>
        public bool Replace { get; }

        /// <summary>The file type asked for, or <c>null</c> when the text gives none.</summary>
        public CbmFileType? Type { get; }

        /// <summary>The mode asked for.</summary>
        public CbmOpenMode Mode { get; }
    }
}
