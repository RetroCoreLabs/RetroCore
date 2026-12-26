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
using RetroCore.Testing;
using Step = RetroCore.Machines.PCAT.Tests.PcAtScoXenix386InstallTests.Step;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// SCO Xenix 286 2.1.3 installed from its floppies onto a blank hard disk on the 286 PC/AT
    /// (Award BIOS), started from the hard disk, root logged in and a command answered.
    /// </summary>
    /// <remarks>
    /// <para>The floppies are the images in the PC/AT <c>Disks</c> media folder:
    /// <c>sco-xenix-286-2.1.3-n1.img</c> and <c>-n2.img</c> (the installation volumes) and
    /// <c>-b1.img</c> to <c>-b3.img</c> (Basic Utilities).</para>
    /// <para>Serial number and activation key: the pair PCjs publishes for its emulated copy
    /// of this release (pcjs.org/software/pcx86/sys/unix/sco/xenix/286/2.1.3).</para>
    /// <para>The answers were read off the screens of the run on 2026-11-08
    /// (<c>PcAtOtherOsBootTests.Diagnose_ScoXenix286_N1_On286</c>). The install does not ask
    /// for a root password, so root logs in without one.</para>
    /// <para>Explicit: the install runs for many minutes. Run by name.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtScoXenix286InstallTests
    {
        // Exactly drive type 2 (615 x 4 x 17 sectors, 20.4 MB), a type the Award 286 BIOS has
        // with that geometry, so the file is the whole drive and no sector past its end is
        // ever addressed.
        private const long HardDiskBytes = 615L * 4 * 17 * 512;

        // One chunk of the run, in instructions (the step runner's own chunk).
        private const int ChunkInstructions = 4_000_000;

        /// <summary>
        /// Installs SCO Xenix 286 2.1.3 onto a blank 20 MB hard disk, starts it from the hard
        /// disk, logs in as root and has the shell work out 6 x 7, then shuts Xenix down and keeps
        /// the disk as <c>sco-xenix-286-2.1.3-installed.img</c> and
        /// <c>unittest-sco-xenix-286-2.1.3-installed.img</c> in the PC/AT HardDisks folder (new
        /// files; no other image is changed).
        /// </summary>
        [Test]
        [Explicit("OS install, runs for many minutes; needs the SCO Xenix 286 2.1.3 floppies in the PC/AT Disks folder")]
        public void ScoXenix286_InstallsFromFloppies_StartsFromTheHardDisk_AndLogsIn()
        {
            Step[] steps =
            {
                // ---- The boot floppy N1, then the file-system floppy N2: hard-disk set-up.
                Step.Type("Boot", "\r").Picture("sco-xenix-286-2.1.3", "01-boot-prompt"),
                Step.MountAndType("Insert filesystem floppy", "sco-xenix-286-2.1.3-n2.img", "\r").Picture("sco-xenix-286-2.1.3", "02-insert-n2"),
                Step.Type("Do you wish to continue? (y/n)", "y\r"),
                // fdisk: 2 = use the entire disk for XENIX, look at the table, leave.
                Step.Type("Please enter your choice:", "2\r").Picture("sco-xenix-286-2.1.3", "03-fdisk"),
                Step.Type("Press <RETURN> to continue", "\r"),
                Step.Type("Please enter your choice:", "q\r"),
                // The bad-track program ends with the same "Please enter your choice:" as fdisk,
                // so this step waits for a line of its own menu; q leaves it without a scan.
                Step.Type("Delete Entries from Current Bad Track Table", "q\r"),
                // The default swap, no block-by-block layout.
                Step.Type("to get the default allocation of", "\r"),
                Step.Type("the layout of the XENIX partition? (y/n)", "n\r"),
                // "Hard disk initialization procedure completed": N1 back in, a key, and at the
                // Boot prompt what Xenix says to type.
                Step.MountAndType("Hit Any Key to Reboot", "sco-xenix-286-2.1.3-n1.img", "\r"),
                Step.Type("Boot", "xenix rootdev=hd(40,0)\r"),

                // ---- First start from the hard disk: the copy of N1, serialization, B1-B3.
                Step.Type("volume N1 is inserted", "\r"),
                Step.Type("Enter your serial number", "pcjs.org!\r").Picture("sco-xenix-286-2.1.3", "04-serial-number"),
                Step.Type("Enter your activation key", "tjmbrmbz\r"),
                Step.MountAndType("(Basic Utilities) volume B1", "sco-xenix-286-2.1.3-b1.img", "\r").Picture("sco-xenix-286-2.1.3", "05-insert-b1"),
                Step.MountAndType("volume B2", "sco-xenix-286-2.1.3-b2.img", "\r"),
                Step.MountAndType("volume B3", "sco-xenix-286-2.1.3-b3.img", "\r"),
                // Time zone: no daylight saving, North America, 2 = EST.
                Step.Type("Does daylight savings time apply", "n\r"),
                Step.Type("Are you in North America", "y\r"),
                Step.Type("Enter the number that represents your timezone", "2\r").Picture("sco-xenix-286-2.1.3", "06-time-zone"),
                // "You have now installed the Xenix minimum run time system": 1 = stop here.
                Step.Type("2. Continue installation", "1\r").Picture("sco-xenix-286-2.1.3", "07-run-time-system-installed"),
                // "Hard disk installation complete." and the shutdown: out with the floppy, or
                // the PC starts from N1 again.
                Step.EjectAndType("Hit Any Key to Reboot", "\r"),

                // ---- Second start from the hard disk: normal start-up and login.
                Step.Type("Boot", "\r"),
                Step.Chord("give root password for system maintenance", HostKey.LeftCtrl, HostKey.D),
                // "Current System Time is Thu Jan  1 00:04:00 EST 1970": Return keeps it.
                Step.Type("Enter new time", "\r"),
                Step.Type("login:", "root\r").Picture("sco-xenix-286-2.1.3", "08-login"),
            };

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt286Machine)), "Disks");
            string boot = Path.Combine(disks, "sco-xenix-286-2.1.3-n1.img");
            Assert.That(File.Exists(boot), Is.True, "The boot floppy N1 must be at " + boot);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(boot), "sco-xenix-286-2.1.3-n1.img"), Is.True, "mount N1 in A:");

            string hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-xenix286-install-" + System.Guid.NewGuid().ToString("N") + ".img");
            using (FileStream fs = new FileStream(hardDisk, FileMode.CreateNew))
            {
                fs.SetLength(HardDiskBytes);
            }
            StringBuilder log = new StringBuilder();
            string screen;
            try
            {
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount the blank 20 MB hard disk as C:");
                machine.Reset();
                // At most 500 chunks (2 billion instructions) from one prompt to the next; the
                // longest gap measured is about 210 million (a Basic Utilities volume).
                screen = PcAtScoXenix386InstallTests.Run(machine, disks, steps, 500, log);
                Assert.That(PcAtScoXenix386InstallTests.Bottom(screen).Contains("# "), Is.True,
                    "after the login the root shell must be at its prompt. Screen:\n" + screen);

                // expr prints 42 on a line of its own; the typed line holds "6 \* 7", not 42.
                const string Command = "expr 6 \\* 7\r";
                PcAtScoXenix386InstallTests.TypeText(machine, Command);
                bool answered = false;
                for (int c = 0; c < 200 && !answered; c++)
                {
                    machine.Run(ChunkInstructions);
                    screen = PcAtScoXenix386InstallTests.ReadScreen(machine);
                    answered = PcAtScoXenix386InstallTests.HasLine(screen, "42");
                }
                log.Append("---- typed ").Append(Command.Replace("\r", "<CR>")).Append('\n').Append(screen);
                Assert.That(answered, Is.True, "expr must print 42 in the root shell. Screen:\n" + screen);
                GuestDesktopDriver.DocsPicture(machine, "sco-xenix-286-2.1.3", "09-root-shell");

                // haltsys(C) closes the file systems; the disk is kept only after Xenix says it
                // has stopped, so the kept disk starts clean.
                PcAtScoXenix386InstallTests.TypeText(machine, "haltsys\r");
                bool halted = false;
                for (int c = 0; c < 200 && !halted; c++)
                {
                    machine.Run(ChunkInstructions);
                    screen = PcAtScoXenix386InstallTests.ReadScreen(machine);
                    halted = screen.Contains("eboot", System.StringComparison.Ordinal);
                }
                log.Append("---- typed haltsys<CR>\n").Append(screen);
                Assert.That(halted, Is.True, "haltsys must stop Xenix (a line asking for a key to reboot). Screen:\n" + screen);
                machine.UnmountHardDisk(0);
                string folder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt286Machine)), "HardDisks");
                string kept = Path.Combine(folder, "sco-xenix-286-2.1.3-installed.img");
                File.Copy(hardDisk, kept, true);
                File.Copy(hardDisk, Path.Combine(folder, "unittest-sco-xenix-286-2.1.3-installed.img"), true);
                OsTestReport.Current?.Note("Saved " + kept + " and its unittest- copy.");
            }
            finally
            {
                string file = Path.Combine(Path.GetTempPath(), "retrocore-xenix286-install.txt");
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                machine.UnmountHardDisk(0);
                try { File.Delete(hardDisk); } catch (IOException) { }
            }
        }
    }
}
