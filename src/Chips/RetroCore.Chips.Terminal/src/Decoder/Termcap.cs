//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RetroCore.Chips.Terminal.Decoder
{
    /*
        Reference
            https://en.wikipedia.org/wiki/Termcap

        The Termcap Library
            https://www.gnu.org/software/termutils/manual/termcap-1.3/termcap.html

        File format:
            https://www.daemon-systems.org/man/termcap.5.html

        Tackeling termcap
            http://www.joelhegberg.com/articles/mic1194.html
            http://www.joelhegberg.com/articles/mic1294.html
            http://www.joelhegberg.com/articles/mic0295.html

        Test
            https://invisible-island.net/vttest/
    */

    /// <summary>
    /// Termcap capability table — loads a termcap entry string and exposes
    /// individual capabilities by their two-letter key (co/li/cl/cm/...).
    /// Also maps a small set of <see cref="ConsoleKey"/> values to their
    /// ANSI escape sequence via the loaded capability table.
    /// </summary>
    public class Termcap
    {
        private readonly Dictionary<string, string> _capabilities = new Dictionary<string, string>();

        /// <summary>
        /// Returns a count of how many termcap definitions it found
        /// </summary>
        public int LoadTermcapDefinition(string termcapDefinition)
        {
            return ParseTermcap(termcapDefinition);
        }

        private int ParseTermcap(string definition)
        {
            int cnt = 0;

            string[] capabilitiesEntries = definition.Split(new[] { ':', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < capabilitiesEntries.Length; i++)
            {
                string entry = capabilitiesEntries[i];

                // Handle boolean capabilities (flags) without '='
                if (!entry.Contains('=') && !entry.Contains('#'))
                {
                    _capabilities[entry] = "true"; // Just set the value to "true" for boolean capabilities
                    continue;
                }

                string[] parts = entry.Split(new[] { '=', '#' }, 2);
                if (parts.Length == 2)
                {
                    string key = parts[0].Trim();
                    string value = parts[1].Trim();

                    // Replace the "^" and "\" sequences with their actual characters
                    if (value.StartsWith("^"))
                    {
                        value = value.Replace("^L", "\f"); // Control-L (Form Feed)
                    }
                    else if (value.StartsWith("\\E"))
                    {
                        value = value.Replace("\\E", "\x1b"); // Escape character
                    }

                    // Unescape other sequences like "\n", "\r", etc.
                    value = Regex.Unescape(value);

                    _capabilities[key] = value;

                    cnt++;
                }
            }

            return cnt;
        }

        /// <summary>Look up a termcap capability by its two-letter key. Returns null if not present.</summary>
        public string? GetCapability(string key)
        {
            if (_capabilities.TryGetValue(key, out string? value))
            {
                return value;
            }
            return null;
        }

        /// <summary>
        /// Returns the ANSI escape sequence for a given <see cref="ConsoleKeyInfo"/>
        /// based on the currently-loaded termcap entry, or an empty string if the
        /// key has no mapping.
        /// </summary>
        public string MapKeyToAnsi(ConsoleKeyInfo keyInfo)
        {
            // This method will return the ANSI escape sequence for a given ConsoleKeyInfo.
            // If the keyInfo corresponds to a special key that has an associated termcap definition,
            // it will return that. Otherwise, it will return null.

            string? ansiSequence = "";

            switch (keyInfo.Key)
            {
                case ConsoleKey.UpArrow:
                    ansiSequence = GetCapability("ku");
                    break;
                case ConsoleKey.DownArrow:
                    ansiSequence = GetCapability("kd");
                    break;
                case ConsoleKey.RightArrow:
                    ansiSequence = GetCapability("kr");
                    break;
                case ConsoleKey.LeftArrow:
                    ansiSequence = GetCapability("kl");
                    break;
                case ConsoleKey.Home:
                    ansiSequence = GetCapability("kh");
                    break;
                case ConsoleKey.End:
                    ansiSequence = GetCapability("at7"); // 'at7' is a placeholder, replace with actual termcap code for End key if available
                    break;
                case ConsoleKey.PageUp:
                    ansiSequence = GetCapability("pu"); // 'pu' is a placeholder, replace with actual termcap code for Page Up key if available
                    break;
                case ConsoleKey.PageDown:
                    ansiSequence = GetCapability("pd"); // 'pd' is a placeholder, replace with actual termcap code for Page Down key if available
                    break;
                case ConsoleKey.Insert:
                    ansiSequence = GetCapability("ic");
                    break;
                case ConsoleKey.Delete:
                    ansiSequence = GetCapability("dc");
                    break;
                case ConsoleKey.Clear:
                    ansiSequence = GetCapability("cl");
                    break;
                case ConsoleKey.F1:
                    ansiSequence = GetCapability("kf1"); // 'kf1' is a placeholder, replace with actual termcap code for F1 key if available
                    break;
                // ... Add cases for other function keys and special keys as needed.
                default:
                    // For regular alphanumeric keys, you might want to simply return the character itself.
                    // However, this method is primarily for special keys that have ANSI sequences.
                    break;
            }

            return ansiSequence ?? "";
        }
    }
}
