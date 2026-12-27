//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND100.Lib
{
    public static class Parsing
    {
        /// <summary>
        /// Map a string to a string array
        /// </summary>
        /// <param name="inputCommand"></param>
        /// <returns></returns>
        public static string[] ParseStringToArray(string inputCommand)
        {
            // The regex pattern [\""].+?[\""]|[^ ]+ will match either a sequence of characters inside quotes ("..." or '...') or a sequence of non-space characters.
            // Trim('"') is used to remove the surrounding quotes from the matched strings.

            var parts = new List<string>();
            var matches = Regex.Matches(inputCommand, @"[\""].+?[\""]|[^ ]+");

            foreach (Match match in matches)
            {
                parts.Add(match.Value.Trim('"'));
            }

            return parts.ToArray();
        }

        /// <summary>
        /// Convert a string with hex values to an ascii string
        /// </summary>
        /// <param name="hexString"></param>
        /// <returns></returns>
        public static string HexToAscii(string hexString)
        {
            StringBuilder asciiString = new StringBuilder();
            for (int i = 0; i < hexString.Length; i += 2)
            {
                string hexChar = hexString.Substring(i, 2);
                int asciiValue = Convert.ToInt32(hexChar, 16);
                asciiString.Append((char)asciiValue);
            }
            return asciiString.ToString();
        }
    }
}
