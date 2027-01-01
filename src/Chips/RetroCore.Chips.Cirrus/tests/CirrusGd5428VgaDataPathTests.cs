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
    /// The VGA data path tests (<see cref="IbmVgaDataPathTests"/>), run against the CL-GD5428 as it
    /// comes out of reset, with its extensions locked.
    /// </summary>
    /// <remarks>
    /// Document: Cirrus Logic, CL-GD542X Technical Reference Manual (January 1994), page 9-5: locked,
    /// the chip "must look like a plain VGA".
    /// </remarks>
    [TestFixture]
    public class CirrusGd5428VgaDataPathTests : IbmVgaDataPathTests
    {
        /// <inheritdoc/>
        protected override IbmVgaCard CreateCard() => new CirrusGd5428();
    }
}
