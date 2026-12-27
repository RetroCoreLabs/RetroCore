//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// The speed limiter of the Tiki-100.
    /// </summary>
    [TestFixture]
    public sealed class Tiki100SpeedLimiterTests
    {
        /// <summary>The Tiki-100 does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void Tiki100_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(Tiki100Machine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new Tiki100Machine());
        }
    }
}
