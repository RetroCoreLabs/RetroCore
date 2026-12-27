//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The speed limiter of the TDV 2215, and with it of the other TDV terminals.
    /// </summary>
    [TestFixture]
    public sealed class Tdv2215SpeedLimiterTests
    {
        /// <summary>The TDV 2215 does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void Tdv2215_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(TDV2215Machine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new TDV2215Machine());
        }
    }
}
