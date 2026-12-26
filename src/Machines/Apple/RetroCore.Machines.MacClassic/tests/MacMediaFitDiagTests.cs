//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base.Apple;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Reports which compact Macintosh models actually boot from which installed disk image.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is measured rather than assumed</b></para>
    /// Every Macintosh model shares one folder, so they share one pile of ROMs and disk images.
    /// Which image belongs on which model is not written down anywhere, and getting it wrong is
    /// not harmless: measured 2026-09-08, a compact Macintosh 800K System floppy left mounted on
    /// a Mac IIci stopped that machine booting altogether.
    ///
    /// <para>So before any settings are written on a user's behalf, this asks each model the only
    /// question that matters — with this image mounted, does the System come up? The answer is
    /// read from the guest's own cursor globals rather than from a pixel count, because a machine
    /// stuck on a grey screen is drawing plenty of pixels.</para>
    /// </remarks>
    [TestFixture]
    public class MacMediaFitDiagTests
    {
        /// <summary>Instructions per Run call while settling the boot.</summary>
        private const int BootChunkInstructions = 130_560;

        /// <summary>Run calls allowed to reach a booted System.</summary>
        private const int BootChunks = 400;

        /// <summary>
        /// Reports, for one model and one floppy image, whether the System comes up.
        /// </summary>
        /// <param name="configId">Model id, such as "128", "512", "Plus" or "SE".</param>
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        [Category("Diagnostic")]
        [Explicit("Boots each compact Mac with the installed floppy; run by name.")]
        public void Report_DoesThisModelBootTheInstalledFloppy(string configId)
        {
            string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            uint expected = MacRomLoader.GetExpectedChecksum(configId);
            if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom))
            {
                TestContext.Out.WriteLine(configId + ": NO ROM INSTALLED — cannot judge.");
                Assert.Pass("No ROM.");
                return;
            }

            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string image = Path.Combine(home, "Media", "Disks", "SystemTools.img");
            if (!File.Exists(image))
            {
                TestContext.Out.WriteLine(configId + ": no SystemTools.img installed — cannot judge.");
                Assert.Pass("No image.");
                return;
            }

            MacClassicMachine machine = new MacClassicMachine(configId, MacFloppyMode.PatchedRom);
            if (!machine.LoadRom(rom))
            {
                TestContext.Out.WriteLine(configId + ": ROM refused to install — cannot judge.");
                Assert.Pass("Bad ROM.");
                return;
            }

            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, File.ReadAllBytes(image), readOnly: false);
            for (int i = 0; i < BootChunks; i++) machine.Run(BootChunkInstructions);

            // The System owns its cursor globals only once it is actually running. A grey screen
            // and a booted desktop both light plenty of pixels, so a pixel count cannot separate
            // them; this can.
            MacLowMemoryPointer globals = new MacLowMemoryPointer(machine.Bus, 0x00FF_FFFFu);
            bool systemUp = globals.GuestHasStarted(512, 342);
            globals.ReadCurrent(out int vertical, out int horizontal);

            TestContext.Out.WriteLine(configId + " + SystemTools.img  ->  System up = " + systemUp
                + "   (cursor globals at " + horizontal + "," + vertical + ")");
            Assert.Pass("Reported.");
        }
    }
}
