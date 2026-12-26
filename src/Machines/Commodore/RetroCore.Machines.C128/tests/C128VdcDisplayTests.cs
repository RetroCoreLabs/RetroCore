//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// End-to-end validation that the MOS 8563 VDC (the C128's secondary 80-column
    /// display) actually produces pixels once the native KERNAL has initialised it.
    /// </summary>
    /// <remarks>
    /// The C128 KERNAL programmes the VDC for an 80x25 text screen during cold-start
    /// (R0-R36 geometry + character-definition copy into VDC VRAM) and prints the
    /// BASIC 7.0 "READY." prompt onto the 80-column editor screen. After running the
    /// real ROM, the VDC's framebuffer should contain non-background pixels (the
    /// rendered editor text), proving the 80-column output works end-to-end.
    ///
    /// The (Commodore-copyright) ROMs are not shipped; the fixture self-skips when
    /// they are absent from the repository ROM library, so it never fails CI.
    /// </remarks>
    [TestFixture]
    public class C128VdcDisplayTests
    {
        // The VDC is the SECONDARY display head; the VIC-IIe (primary) is index 0.
        private static IDisplayChip GetVdc(C128Machine c128)
        {
            IReadOnlyList<IDisplayChip> displays = ((IMultiDisplayMachine)c128).Displays;
            Assert.That(displays.Count, Is.GreaterThanOrEqualTo(2), "C128 exposes two display heads");
            for (int i = 0; i < displays.Count; i++)
            {
                if (displays[i].Capabilities.Type == DisplayType.Secondary)
                {
                    return displays[i];
                }
            }
            Assert.Fail("No secondary (VDC) display head found.");
            return displays[0];
        }

        // Count the distinct colours in the framebuffer — a blank screen is a single
        // colour (all background), a rendered editor screen has at least two.
        private static int DistinctColours(uint[] fb)
        {
            HashSet<uint> seen = new HashSet<uint>();
            for (int i = 0; i < fb.Length; i++)
            {
                seen.Add(fb[i]);
                if (seen.Count > 1)
                {
                    break;
                }
            }
            return seen.Count;
        }

        /// <summary>
        /// Boot the real C128 ROMs in 80-COLUMN mode, run far enough for the editor to
        /// set up the VDC and print the BASIC banner, then assert the VDC framebuffer is
        /// non-blank (more than one colour) — proving the 80-column display rendered the
        /// editor screen with a REAL font.
        /// </summary>
        /// <remarks>
        /// Must boot in 80-column mode: in the default 40-column boot the BASIC banner
        /// goes to the VIC and the 80-column VDC screen is a cleared editor, which — now
        /// that the VDC font renders correctly (the character ROM is readable at
        /// $D000-$DFFF in native mode) — is a genuinely BLANK screen. (Before that fix
        /// this test passed on the *garbage* the broken font produced, which was a false
        /// positive.) Forcing 80 columns puts the "COMMODORE BASIC V7.0" banner on the
        /// VDC so a non-blank framebuffer proves real text was rendered.
        /// </remarks>
        [Test]
        public void Vdc_AfterBoot_FramebufferIsNonBlank()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not found in the repository ROM library — VDC display probe skipped.");
                return;
            }

            // Boot into 80-column mode so the BASIC banner renders on the VDC (display 1).
            c128.ConfigureFromArgs(new[] { "--column=80" });
            c128.Reset();

            IDisplayChip vdc = GetVdc(c128);

            // Run the KERNAL cold-start in batches; the VDC renders a frame every time
            // its scheduler crosses a frame boundary inside Run(). Stop early once the
            // 80-column screen is non-blank.
            bool nonBlank = false;
            for (int batch = 0; batch < 120 && !nonBlank; batch++)
            {
                c128.Run(100_000);
                uint[]? fb = vdc.GetDisplayBuffer();
                if (fb != null && fb.Length > 0 && DistinctColours(fb) > 1)
                {
                    nonBlank = true;
                }
            }

            uint[]? finalFb = vdc.GetDisplayBuffer();
            Assert.That(finalFb, Is.Not.Null, "the VDC produced a framebuffer");
            Assert.That(finalFb!.Length, Is.GreaterThan(0), "the framebuffer has pixels");
            Assert.That(nonBlank, Is.True,
                "the VDC 80-column display rendered a non-blank editor screen after boot");
        }
    }
}
