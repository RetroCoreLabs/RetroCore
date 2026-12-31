//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The speed limiter of the Apple II.
    /// </summary>
    [TestFixture]
    public sealed class AppleIISpeedLimiterTests
    {
        /// <summary>The Apple II does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void AppleII_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(AppleIIPlusMachine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new AppleIIPlusMachine());
        }
    }
}
