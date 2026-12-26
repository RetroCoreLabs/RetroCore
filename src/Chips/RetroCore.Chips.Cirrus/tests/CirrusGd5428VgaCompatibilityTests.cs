//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Ibm.Tests;
using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// Every IBM VGA test, run against the CL-GD5428 as it comes out of reset (extensions
    /// locked): locked, the chip "must look like a plain VGA" (TRM 9-5).
    /// </summary>
    [TestFixture]
    public class CirrusGd5428VgaCompatibilityTests : IbmVgaCardTests
    {
        /// <inheritdoc/>
        protected override string ExpectedPartNumber => "CL-GD5428";

        /// <inheritdoc/>
        protected override IbmVgaCard CreateCard(string name = "IBM VGA", bool cgaCompatiblePowerUp = false)
        {
            return new CirrusGd5428(name, cgaCompatiblePowerUp);
        }
    }
}
