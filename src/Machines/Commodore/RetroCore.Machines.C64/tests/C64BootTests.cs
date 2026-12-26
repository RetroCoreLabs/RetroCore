//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Boot regression: with the genuine C64 ROMs the KERNAL cold-start prints the
    /// "COMMODORE 64 BASIC V2" banner into screen RAM, proving the CPU + banking +
    /// I/O chips execute the real boot code correctly.
    /// </summary>
    /// <remarks>
    /// The BASIC/KERNAL/CHARGEN ROMs are Commodore copyright and are not shipped in
    /// this package; the test loads them from the repository's ROM library if
    /// present and is skipped otherwise.
    /// </remarks>
    [TestFixture]
    public class C64BootTests
    {
        // The screen codes for "COMMODORE" — scanned in the $0400 screen matrix.
        private static readonly byte[] CommodoreScreenCodes = { 3, 15, 13, 13, 15, 4, 15, 18, 5 };

        /// <summary>The real KERNAL boots and prints the BASIC banner into screen RAM.</summary>
        [Test]
        public void Boot_RealRoms_PrintsBasicBanner()
        {
            C64Machine? c64 = C64TestSupport.BuildBootMachine();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found in the repository ROM library — boot test skipped.");
                return;
            }

            // Run enough cycles for RESET → RAMTAS → IOINIT → CINT → BASIC cold start.
            for (int batch = 0; batch < 50; batch++)
            {
                c64.Run(100_000);
                if (C64TestSupport.ScreenContains(c64, CommodoreScreenCodes))
                {
                    Assert.Pass("Banner reached after boot.");
                    return;
                }
            }

            Assert.That(C64TestSupport.ScreenContains(c64, CommodoreScreenCodes), Is.True,
                "KERNAL should have printed COMMODORE 64 BASIC V2 into screen RAM");
        }

        /// <summary>
        /// The VIC-II renders the boot screen: the blue background fills the display
        /// window and the light-blue banner text appears inside it (proving the
        /// video fetcher reads screen RAM + colour RAM + character ROM).
        /// </summary>
        [Test]
        public void Boot_RealRoms_RendersScreen()
        {
            C64Machine? c64 = C64TestSupport.BuildBootMachine();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found in the repository ROM library — render test skipped.");
                return;
            }

            // Boot, then run more so the VIC scans complete frames of the banner.
            for (int i = 0; i < 60; i++)
            {
                c64.Run(100_000);
            }

            uint[]? fb = c64.Framebuffer;
            Assert.That(fb, Is.Not.Null, "VIC framebuffer present");

            uint blue = VicPalette.Colors[6];        // background
            uint lightBlue = VicPalette.Colors[14];  // border + text

            bool sawBackground = false;
            for (int i = 0; i < fb!.Length; i++)
            {
                if (fb[i] == blue) { sawBackground = true; break; }
            }
            Assert.That(sawBackground, Is.True, "VIC rendered the blue boot-screen background");

            // Count light-blue (text) pixels well inside the 320x200 display window,
            // away from the light-blue border — these can only be rendered characters.
            const int Width = 392;
            int textPixels = 0;
            for (int y = 60; y < 190; y++)
            {
                for (int x = 80; x < 312; x++)
                {
                    if (fb[y * Width + x] == lightBlue)
                    {
                        textPixels++;
                    }
                }
            }
            Assert.That(textPixels, Is.GreaterThan(200),
                "the VIC fetcher rendered the banner text into the display window");
        }
    }
}
