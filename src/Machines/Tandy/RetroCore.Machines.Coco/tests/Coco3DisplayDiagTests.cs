//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Diagnostic for the report that the CoCo 3 does not boot to a display.
    /// </summary>
    /// <remarks>
    /// The existing tests leave a specific hole this walks into. <c>Boots_SuperExtendedColorBasic</c>
    /// proves the machine RUNS, by reading the banner out of the text page in RAM.
    /// <c>LegacyVideo_RendersBannerToFramebuffer</c> pulls <c>machine.Vdg</c> — the LEGACY chip.
    /// <c>ActiveDisplay_CapsMatchFramebuffer</c> does use the active display, but only compares
    /// its dimensions, and never boots the machine at all.
    ///
    /// So nothing checks the one thing a user sees: does the ACTIVE display — GimeVideo, which
    /// is what the host blits — contain a picture after boot? A machine that boots perfectly and
    /// renders nothing to its active display passes all three.
    ///
    /// This reports pixel content for both surfaces so the two cases separate cleanly:
    ///  - VDG has content, GimeVideo is blank: a rendering or delegation fault, machine is fine.
    ///  - both blank: the machine never got far enough to draw.
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Reports CoCo 3 display state for the no-display bug report; run by name.")]
    public class Coco3DisplayDiagTests
    {
        /// <summary>Count distinct colours and non-black pixels in a framebuffer.</summary>
        /// <param name="fb">The framebuffer, or null.</param>
        /// <param name="label">Name for the report line.</param>
        private static void ReportBuffer(uint[]? fb, string label)
        {
            if (fb == null || fb.Length == 0)
            {
                TestContext.Out.WriteLine(label + ": NO BUFFER");
                return;
            }

            int nonBlack = 0;
            uint first = fb[0];
            bool uniform = true;
            for (int i = 0; i < fb.Length; i++)
            {
                if ((fb[i] & 0x00FFFFFFu) != 0) nonBlack++;
                if (fb[i] != first) uniform = false;
            }

            TestContext.Out.WriteLine(label + ": " + fb.Length + " px, " + nonBlack + " non-black ("
                + (100.0 * nonBlack / fb.Length).ToString("F1") + "%), "
                + (uniform ? "UNIFORM colour $" + first.ToString("X8") + " — nothing drawn" : "has varied content"));
        }

        [Test]
        public void Report_Coco3_ActiveDisplayAfterBoot()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
            {
                Assert.Ignore("coco3.rom (32 KB) not present in the Coco ROMs folder.");
                return;
            }

            machine.ColdReset();
            machine.Run(maxInstructions: 3_000_000);

            TestContext.Out.WriteLine("PC after boot: $" + machine.Cpu6809.Registers.PC.ToString("X4")
                + "   (>= $8000 means it reached the ROM main loop)");

            IDisplayChip active = ((IGraphicsMachine)machine).Display;
            TestContext.Out.WriteLine("active display type: " + active.GetType().Name);

            // Pull BOTH: the active display the host blits, and the legacy VDG it delegates to.
            ReportBuffer(active.GetDisplayBuffer(), "ACTIVE (" + active.GetType().Name + ")");
            ReportBuffer(machine.Vdg.GetDisplayBuffer(), "LEGACY (MC6847VDG)");

            DisplayCapabilities caps = active.Capabilities;
            TestContext.Out.WriteLine("active caps: " + caps.Width + "x" + caps.Height);

            // Run on and pull again — a display that only renders on some later frame shows up
            // as blank-then-populated rather than permanently blank.
            machine.Run(maxInstructions: 3_000_000);
            ReportBuffer(active.GetDisplayBuffer(), "ACTIVE after more run");

            Assert.Pass("Reported.");
        }
    }
}
