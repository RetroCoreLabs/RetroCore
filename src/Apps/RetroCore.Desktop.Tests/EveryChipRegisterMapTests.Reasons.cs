//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Desktop.Tests
{
    public sealed partial class EveryChipRegisterMapTests
    {
        /// <summary>
        /// The chip classes that have no register map, each with the reason.
        /// </summary>
        private static readonly Dictionary<string, string> s_withoutMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
        };
    }
}
