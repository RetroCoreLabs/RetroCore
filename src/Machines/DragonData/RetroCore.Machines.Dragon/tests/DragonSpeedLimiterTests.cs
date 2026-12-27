//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The speed limiter of the Dragon 32 and 64.
    /// </summary>
    [TestFixture]
    public sealed class DragonSpeedLimiterTests
    {
        /// <summary>The Dragon 32 does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void Dragon32_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(Dragon32Machine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new Dragon32Machine());
        }

        /// <summary>The Dragon 64 does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void Dragon64_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(Dragon64Machine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new Dragon64Machine());
        }
    }
}
