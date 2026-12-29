//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// The name a heading has in a link, the same as on GitHub, so a link works in both places.
    /// </summary>
    public static class HelpAnchor
    {
        /// <summary>
        /// Makes the name of a heading: small letters, a dash for a space, no other signs.
        /// </summary>
        /// <param name="heading">The heading's text.</param>
        /// <returns>The name without the "#", such as "the-cd".</returns>
        public static string Of(string heading)
        {
            StringBuilder name = new StringBuilder(heading.Length);
            for (int i = 0; i < heading.Length; i++)
            {
                char c = heading[i];
                if (c == ' ') name.Append('-');
                else if (char.IsLetterOrDigit(c) || c == '-' || c == '_') name.Append(char.ToLowerInvariant(c));
            }

            return name.ToString();
        }

        /// <summary>
        /// Gets the heading's name out of a link.
        /// </summary>
        /// <param name="target">The link, such as "install.md#the-cd" or "#the-cd".</param>
        /// <returns>The name, or an empty string when the link names no heading.</returns>
        public static string FromLink(string target)
        {
            int hash = target.IndexOf('#');
            return hash < 0 ? string.Empty : target.Substring(hash + 1);
        }
    }
}
