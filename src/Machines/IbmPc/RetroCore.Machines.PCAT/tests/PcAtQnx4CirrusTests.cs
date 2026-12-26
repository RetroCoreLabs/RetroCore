//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The QNX 4.0 demo floppy with the Cirrus Logic CL-GD5428 card (Nuget/TODO.md item 19):
    /// which graphics drivers Photon's display set-up offers when the card is the screen.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PcAtQnx4CirrusTests
    {
        /// <summary>
        /// Exploration: the demo on the 386 with the Cirrus card in slot 5 and a serial mouse on
        /// COM1, up to Photon's display set-up; frames saved in retrocore-qnx4-cirrus in the
        /// temp folder, the Driver Family list opened with the mouse.
        /// </summary>
        [Test]
        [Explicit("exploration; needs the QNX 4.0 demo image and the Cirrus BIOS")]
        public void Explore_Qnx4Demo_WithTheCirrusCard_DisplaySetup()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            byte[] floppy = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Disks", "qnx-4.0-demo.img"));
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-qnx4-cirrus");
            Directory.CreateDirectory(folder);
            StringBuilder log = new StringBuilder();
            PcAt386Machine machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa5=gd5428", "--tty0=mouse" });
                Assert.That(machine.CardSetupProblems(), Is.Empty);
                Assert.That(machine.MountFloppy(0, floppy, "qnx-4.0-demo.img"), Is.True);
                machine.Reset();
                GuestDesktopDriver keys = new GuestDesktopDriver(machine, folder);
                PcAtNe2000OsTests.RunUntil(machine, "Press the spacebar to continue", 2000, log);
                keys.Type(" ");
                PcAtNe2000OsTests.RunUntil(machine, "Please select a keyboard", 2000, log);
                keys.Key(HostKey.F1);
                PcAtNe2000OsTests.RunUntil(machine, "without a modem", 6000, log);
                keys.Shot("modem-screen");
                keys.Type(" ");
                keys.Settle(200, 2000);
                keys.Shot("after-modem");
                keys.Key(HostKey.Enter);
                keys.Settle(100, 2000);
                keys.Shot("display-setup");
                keys.MouseHome();
                keys.MouseTo(160, 144);
                keys.Click();
                keys.Settle(20, 200);
                keys.Shot("driver-family-list");
                // The list holds "vga4" and "all" (frame seen 2026-11-22); "all" shows every mode
                // of every driver the floppy has.
                keys.MouseTo(90, 184);
                keys.Click();
                keys.Settle(20, 200);
                keys.Shot("driver-family-all");
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "text-log.txt"), log.ToString());
                machine.Dispose();
            }
        }
    }
}
