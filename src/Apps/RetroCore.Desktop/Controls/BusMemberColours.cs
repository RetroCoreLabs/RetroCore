//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Which colour of the theme each member of a bus has, the same in every part of a window: the
    /// computer the first, then one for each device in the order they are met. A colour is never the
    /// only sign: the name stands beside it.
    /// </summary>
    public sealed class BusMemberColours
    {
        private const string Rest = "SecondaryTextBrush";

        private static readonly string[] DeviceKeys = { "SectionHeader4Brush", "SectionHeader2Brush", "SectionHeader3Brush" };

        private readonly List<int> _devices = new List<int>();

        /// <summary>Gives the theme's brush of a member.</summary>
        /// <param name="member">The member; -1 for the computer, lower when it is not known.</param>
        /// <returns>The name of the brush.</returns>
        public string KeyOf(int member)
        {
            if (member < 0)
            {
                return member == -1 ? "SectionHeader1Brush" : Rest;
            }
            int at = _devices.IndexOf(member);
            if (at < 0)
            {
                at = _devices.Count;
                _devices.Add(member);
            }
            return at < DeviceKeys.Length ? DeviceKeys[at] : Rest;
        }
    }
}
