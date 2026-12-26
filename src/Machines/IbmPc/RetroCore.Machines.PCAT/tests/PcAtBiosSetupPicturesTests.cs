//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Opens the BIOS setup program of the 286 and the 386 board the way a person does, checks
    /// that it shows the drives, and takes the pictures for the docs index (with the docs
    /// pictures switch on, see <see cref="GuestDesktopDriver.DocsPicture"/>). The CS4031 board's
    /// setup pictures are taken by <see cref="AmiCs4031Setup"/>.
    /// </summary>
    /// <remarks>
    /// Added 2026-11-18 with the "BIOS settings" tables of the OS pages. The ways in were read
    /// out of the BIOS files first: the Award 286 BIOS prints "&lt;PRESS CTRL-ALT-ESC FOR SETUP&gt;"
    /// while it starts and its setup is "AWARD SOFTWARE CMOS SETUP"; the DTK 386 BIOS has a
    /// "ROM SETUP PROGRAM VERSION 2.0" and asks "Press F1 key to enter SETUP program" when it
    /// stops on a setup problem.
    /// </remarks>
    [TestFixture]
    public class PcAtBiosSetupPicturesTests
    {
        // Drive type 1 (306 x 4 x 17) and a 360 KB diskette: what hd10.img and pcdos330.img are.
        private const int Type1Bytes = 306 * 4 * 17 * 512;
        private const int Bytes360 = 368640;

        /// <summary>
        /// The 286 board as it comes, with the printer card in slot 3: Ctrl+Alt+Esc while the
        /// Award BIOS starts should open its CMOS setup.
        /// </summary>
        /// <remarks>
        /// RED on purpose (2026-11-18): the key press makes the BIOS drive the printer port in a
        /// way the printer model fails on, "STROBE still low when ACKNLG is due" (Nuget/BUGS.md,
        /// row "Parallel printer card on the PC/AT and its printer", case 4). It stays red until
        /// that is modelled.
        /// </remarks>
        [Test]
        [Explicit("runs the Award 286 BIOS for its setup screen; needs sweep_award286.rom; red, see BUGS.md")]
        public void AwardBios286_CtrlAltEsc_OpensTheCmosSetup()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            string screen = OpenAwardSetup(machine);
            Assert.That(screen, Does.Contain("AWARD SOFTWARE CMOS SETUP"), "Ctrl+Alt+Esc opens the setup");
        }

        /// <summary>
        /// The 286 board without the printer card: Ctrl+Alt+Esc while the Award BIOS starts opens
        /// its CMOS setup, which shows the hard disk's 306 cylinders and 4 heads. Takes the
        /// setup picture for the docs index.
        /// </summary>
        /// <remarks>
        /// Without the printer card because of the defect <see cref="AwardBios286_CtrlAltEsc_OpensTheCmosSetup"/>
        /// keeps red: this one shows what the setup program is, that one that the board as it
        /// comes does not reach it yet.
        /// </remarks>
        [Test]
        [Explicit("runs the Award 286 BIOS for its setup screen; needs sweep_award286.rom")]
        public void AwardBios286_WithoutThePrinterCard_CtrlAltEsc_OpensTheCmosSetup()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.ConfigureFromArgs(new[] { "--isa3=empty" });
            string screen = OpenAwardSetup(machine);
            Assert.That(screen, Does.Contain("AWARD SOFTWARE CMOS SETUP"), "Ctrl+Alt+Esc opens the setup");
            Assert.That(screen, Does.Contain("306"), "the setup shows the hard disk's 306 cylinders");
            GuestDesktopDriver.DocsPicture(machine, "board-286-award/bios-setup", "01-cmos-setup");
        }
        /// <summary>
        /// The 386 board: with a wrong CMOS checksum the DTK BIOS stops and offers its setup; F1
        /// opens the ROM SETUP PROGRAM, and item 1 shows the drives.
        /// </summary>
        [Test]
        [Explicit("runs the DTK 386 BIOS for its setup screens; needs 3cto001.bin")]
        public void DtkBios386_F1AtTheSetupStop_OpensTheRomSetupProgram()
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountFloppy(0, new byte[Bytes360], "pcdos330.img"), Is.True);
            // A wrong checksum over CMOS 10h-2Dh, as after a flat coin cell: the BIOS stops with
            // "Display card mismatch, run SETUP" and offers its setup program. Measured 2026-11-18:
            // with a good CMOS it does not stop, and no key that opens the setup at any start was
            // found in the BIOS's texts. The setup then shows the defaults (NO / NONE).
            machine.Rtc.WriteRegisterDirect(0x2F, (byte)(machine.Rtc.ReadRegisterDirect(0x2F) ^ 0xFF));
            machine.Reset();

            string screen = AmiCs4031Setup.RunUntil(machine, "Press F1", 300);
            TestContext.Progress.WriteLine(screen);
            Assert.That(screen, Does.Contain("Press F1"), "the BIOS offers its setup");

            screen = AmiCs4031Setup.PressAndRunUntil(machine, HostKey.F1, "CHOOSE ITEM NUMBER", 300);
            TestContext.Progress.WriteLine(screen);
            Assert.That(screen, Does.Contain("ROM SETUP PROGRAM"), "F1 opens the setup program");
            GuestDesktopDriver.DocsPicture(machine, "board-386-dtk/bios-setup", "01-setup-menu");

            // The number is typed into "[ ]"; Enter takes it.
            AmiCs4031Setup.Press(machine, HostKey.D1);
            screen = AmiCs4031Setup.PressAndRunUntil(machine, HostKey.Return, "FIXED DISK TYPE C", 50);
            TestContext.Progress.WriteLine(screen);
            Assert.That(screen, Does.Contain("FIXED DISK TYPE C"), "item 1 shows the system configuration");
            GuestDesktopDriver.DocsPicture(machine, "board-386-dtk/bios-setup", "02-system-configuration");
        }

        // With a type 1 hard disk and a 360 KB diskette in: runs the Award BIOS to its setup
        // prompt, holds Ctrl+Alt and presses Esc, and runs until the setup shows.
        private static string OpenAwardSetup(PcAt286Machine machine)
        {
            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountFloppy(0, new byte[Bytes360], "pcdos330.img"), Is.True);
            machine.Reset();

            string screen = AmiCs4031Setup.RunUntil(machine, "PRESS CTRL-ALT-ESC FOR SETUP", 300);
            TestContext.Progress.WriteLine(screen);
            Assert.That(screen, Does.Contain("PRESS CTRL-ALT-ESC FOR SETUP"), "the BIOS offers its setup while it starts");

            IInputMachine input = machine;
            input.KeyDown(HostKey.LeftCtrl);
            input.KeyDown(HostKey.LeftAlt);
            machine.Run(200_000);
            input.KeyDown(HostKey.Escape);
            machine.Run(200_000);
            input.KeyUp(HostKey.Escape);
            input.KeyUp(HostKey.LeftAlt);
            input.KeyUp(HostKey.LeftCtrl);
            screen = AmiCs4031Setup.RunUntil(machine, "AWARD SOFTWARE CMOS SETUP", 300);
            TestContext.Progress.WriteLine(screen);
            return screen;
        }
    }
}
