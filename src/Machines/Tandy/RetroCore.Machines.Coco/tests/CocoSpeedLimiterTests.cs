//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The speed limiter of the Color Computers.
    /// </summary>
    [TestFixture]
    public sealed class CocoSpeedLimiterTests
    {
        /// <summary>The Color Computer 2 does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void Coco2_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(Coco2Machine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new Coco2Machine());
        }

        /// <summary>The Color Computer 3 does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void Coco3_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(Coco3Machine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new Coco3Machine());
        }
    }
}
