//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The speed limiter of the ZX Spectrum.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumSpeedLimiterTests
    {
        /// <summary>The ZX Spectrum does not run ahead of the speed set when it is run in short slices.</summary>
        [Test]
        public void ZXSpectrum_InShortSlices_HoldsItsSpeed()
        {
            TestRoms.Require(typeof(ZXSpectrumMachine));
            SpeedLimiterCheck.HoldsTheSpeedInShortSlices(new ZXSpectrumMachine());
        }
    }
}
