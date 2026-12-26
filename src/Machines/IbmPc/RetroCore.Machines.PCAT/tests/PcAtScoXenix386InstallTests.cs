//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// SCO Xenix 386 2.3.4 installed from its floppies onto a blank 62 MB hard disk on the
    /// 386 PC/AT, started from that hard disk, logged in to, the rest of the Operating System
    /// set and the whole Development System added with <c>custom</c>, and a C program compiled
    /// and run - every answer typed as a person at the machine did.
    /// </summary>
    /// <remarks>
    /// <para>The answers were recorded from a complete install in the RetroCore window on
    /// 2026-11-04: each step is the prompt text that was on the screen and the keys typed at
    /// it. A step runs the first time its text is on the last two lines of the screen that
    /// hold text - where the prompt and the cursor are - so a prompt still visible further up
    /// never answers twice, and keys are only typed once the program is waiting for them.</para>
    /// <para>The floppies come from the Internet Archive item
    /// <c>sco-xenix-86-286-3860-collection</c> ("Sco Xenix 386 Operating System Vers 2.3.4 -
    /// 3.5 1.44Mb Disks"); they are not in the repository and are read from the PC/AT
    /// <c>Disks</c> media folder. The test fails, never skips, when one is missing. Each
    /// floppy's own volume label (the <c>vol=</c> field of its first tar header) names it:
    /// N01 boot, B01 basic utilities, X01-X04 extended utilities.</para>
    /// <para>The Development System 2.3.0d floppies D1-D6 come from WinWorld ("SCO Xenix
    /// Development System 2.3.0d (3.5) (5.25)", the 3.5 folder). Each image there is 1024 bytes
    /// longer than a 1.44 MB disk: the tail is a note added by OnTrack Disk Manager 9.57 when
    /// the disk was copied, not disk data. The files in the media folder are those images
    /// without that tail, named <c>sco-xenix-386-devsys-2.3.0d-d1.img</c> to <c>-d6.img</c>.
    /// Their volume labels read <c>prd=xds/typ=n386/rel=2.3.0d/vol=D01</c> to <c>D06</c>.</para>
    /// <para>Serial number and activation key: the pair PCjs publishes for its emulated copy
    /// of this release (pcjs.org/software/pcx86/sys/unix/sco/xenix/386/2.3.4h); the
    /// Development System's pair is the one in the readme of its download.</para>
    /// <para>The test passwords are <c>root!root</c> for root and for backup (the installer
    /// wants at least five characters).</para>
    /// <para>Explicit: the install runs for many minutes. Run by name.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtScoXenix386InstallTests
    {
        // A drive type 4 disk: 940 cylinders x 8 heads x 17 sectors x 512 bytes = 62 MB, the
        // size the visible install used. Made at exactly a type's size, so the BIOS type
        // matches the file and no sector past its end is ever addressed.
        private const long HardDiskBytes = 940L * 8 * 17 * 512;

        // One chunk of the run, in instructions.
        private const int ChunkInstructions = 4_000_000;

        // Instructions run after each typed character, so the keyboard has sent its bytes
        // (about 1 ms each on the keyboard line) and the 16-byte keyboard buffer never fills.
        private const int KeyGapInstructions = 200_000;

        // The test password for root, backup and sysadm.
        private const string Password = "root!root";

        /// <summary>
        /// Installs SCO Xenix 386 2.3.4 onto a blank 62 MB hard disk, starts it from the hard
        /// disk, logs in as root, adds the whole Operating System and Development System sets
        /// with <c>custom</c>, then compiles and runs a C program that prints 6 x 7.
        /// </summary>
        [Test]
        [Explicit("OS install, runs for many minutes; needs the SCO Xenix 386 2.3.4 and Development System floppies in the PC/AT Disks folder")]
        public void ScoXenix386_InstallsFromFloppies_StartsFromTheHardDisk_AndCompilesC()
        {
            Step[] steps =
            {
                // ---- The boot floppy N1: hard-disk initialisation.
                // Enter on the "Boot" line, not on the banner above it: the banner is up before
                // /boot reads the keyboard, and an Enter typed then is lost.
                Step.Type("Boot", "\r").Picture("sco-xenix-386-2.3.4/install", "01-boot-prompt"),
                Step.Type("Please press <RETURN>", "\r"),
                // Keyboard: 1 = the first of the listed keyboards (US).
                Step.Type("to select one of the above options", "1\r").Picture("sco-xenix-386-2.3.4/install", "02-keyboard"),
                // Hard disk controller: 1 = the standard AT (ST506/ESDI/IDE) one.
                Step.Type("Enter 1, 2, 3 or enter q to quit", "1\r"),
                Step.Type("Do you wish to continue? (y/n)", "y\r"),
                // dkinit: the drive parameters the BIOS gives are kept as they are.
                Step.Type("Enter an option or 'q' to quit", "q\r"),
                // fdisk: 2 = use the entire disk for XENIX, look at the table, leave.
                Step.Type("Enter your choice or q to quit", "2\r").Picture("sco-xenix-386-2.3.4/install", "03-fdisk"),
                Step.Type("Press <RETURN> to continue", "\r"),
                Step.Type("Enter your choice or q to quit", "q\r"),
                // badtrack: no surface scan; the default room for bad tracks.
                Step.Type("Enter your choice or `q' to quit", "q\r"),
                Step.Type("number of bad tracks", "\r"),
                // divvy: the default swap, no /u, no manual changes.
                Step.Type("swap-space allocation", "\r").Picture("sco-xenix-386-2.3.4/install", "04-divvy-swap"),
                Step.Type("separate /u filesystem", "n\r"),
                // "Do you wish to make any manual adjustments ..." runs over three lines; its
                // last line is the one with the cursor.
                Step.Type("on the hard disk? (y/n)", "n\r"),
                Step.Type("Enter your serial number", "pcjs.org!\r").Picture("sco-xenix-386-2.3.4/install", "05-serial-number"),
                Step.Type("Enter your activation key", "khrpljip\r"),
                // Measured headless: this line is followed at once by the shutdown, without
                // waiting for the Return it asks for - so the step is skipped when the
                // "Press Any Key to Reboot" line is there first.
                Step.Optional("to reboot and continue the installation", "\r"),
                // Out with the boot floppy BEFORE the restart, or the PC starts the installer
                // from it again.
                Step.EjectAndType("Press Any Key to Reboot", "\r"),

                // ---- First start from the hard disk: the run-time system from B1.
                // Skipped when B1 is asked for first: in the recorded install this start was
                // a power cycle, and nobody watched whether /boot waited at its prompt.
                Step.Optional("Boot", "\r"),
                Step.MountAndType("volume B1", "sco-xenix-386-2.3.4-b1.img", "\r").Picture("sco-xenix-386-2.3.4/install", "06-insert-b1"),
                Step.Type("New password:", Password + "\r"),
                Step.Type("Re-enter new password:", Password + "\r"),
                Step.Type("Are you in North America?", "n\r"),
                Step.Type("abbreviation of your standard time zone", "CET\r"),
                // "How many hours west of Greenwich ..." runs over three lines too.
                Step.Type("east of GMT) or enter q to quit", "-1\r"),
                Step.Type("summer time", "n\r"),
                // Stop here; the rest of the set comes in through custom below, as it did in
                // the recorded install.
                Step.Type("Continue installation", "1\r").Picture("sco-xenix-386-2.3.4/install", "07-run-time-system-installed"),
                Step.EjectAndType("Press Any Key to Reboot", "\r"),

                // ---- Second start from the hard disk: normal start-up and login.
                Step.Optional("Boot", "\r"),
                Step.Chord("give root password for system maintenance", HostKey.LeftCtrl, HostKey.D),
                Step.Type("Enter new time", "\r"),
                Step.Type("login:", "root\r"),
                Step.Type("Password:", Password + "\r").Picture("sco-xenix-386-2.3.4/install", "08-login"),

                // ---- custom: the whole Operating System set from X1-X4.
                Step.Type("# ", "custom\r"),
                Step.Type("Select a set to customize", "1\r").Picture("sco-xenix-386-2.3.4/install", "09-custom"),
                Step.MountAndType("volume X1", "sco-xenix-386-2.3.4-x1.img", "\r"),
                Step.Type("Select an option or enter q to quit", "1\r"),
                Step.Type("Enter the package(s) to install", "ALL\r").Picture("sco-xenix-386-2.3.4/install", "10-custom-packages"),
                Step.Type("volume X1", "\r"),
                Step.MountAndType("volume X2", "sco-xenix-386-2.3.4-x2.img", "\r"),
                Step.MountAndType("volume X3", "sco-xenix-386-2.3.4-x3.img", "\r"),
                Step.MountAndType("volume X4", "sco-xenix-386-2.3.4-x4.img", "\r"),
                Step.Type("only a root filesystem?", "y\r"),
                // The "backup" login's password; the manual pages are packed after it.
                Step.Type("New password:", Password + "\r"),
                Step.Type("Re-enter new password:", Password + "\r"),
                // The "sysadm" login's password; the terminal database is built after it.
                Step.Type("New password:", Password + "\r"),
                Step.Type("Re-enter new password:", Password + "\r"),
                // The installation volumes N1 and N2 last.
                Step.MountAndType("volume N1", "sco-xenix-386-2.3.4-n1.img", "\r"),
                Step.MountAndType("volume N2", "sco-xenix-386-2.3.4-n2.img", "\r"),
                // The link kit has its own serialization; the same pair is accepted.
                Step.Type("Enter your serial number", "pcjs.org!\r"),
                Step.Type("Enter your activation key", "khrpljip\r"),

                // ---- custom: the whole Development System set from D1-D6.
                Step.Type("Select an option or enter q to quit", "6\r"),
                Step.Type("Select a set to customize", "2\r"),
                Step.MountAndType("Development System volume D1", "sco-xenix-386-devsys-2.3.0d-d1.img", "\r").Picture("sco-xenix-386-2.3.4/install", "11-insert-d1"),
                Step.Type("Select an option or enter q to quit", "1\r"),
                Step.Type("Enter the package(s) to install", "ALL\r"),
                Step.Type("Development System volume D1", "\r"),
                Step.MountAndType("Development System volume D2", "sco-xenix-386-devsys-2.3.0d-d2.img", "\r"),
                Step.MountAndType("Development System volume D3", "sco-xenix-386-devsys-2.3.0d-d3.img", "\r"),
                Step.MountAndType("Development System volume D4", "sco-xenix-386-devsys-2.3.0d-d4.img", "\r"),
                Step.MountAndType("Development System volume D5", "sco-xenix-386-devsys-2.3.0d-d5.img", "\r"),
                Step.MountAndType("Development System volume D6", "sco-xenix-386-devsys-2.3.0d-d6.img", "\r"),
                // The pair in the Development System download's own readme.
                Step.Type("Enter your serial number or enter q", "sco005715\r"),
                Step.Type("Enter your activation key or enter q", "eyxtnkko\r"),
                // 2 = terminfo curses as the default (the System V one).
                Step.Type("Make a selection or enter q to quit", "2\r").Picture("sco-xenix-386-2.3.4/install", "12-curses-choice"),
                Step.MountAndType("volume N2", "sco-xenix-386-2.3.4-n2.img", "\r"),
                // Out of custom, back to the root shell.
                Step.Type("Select an option or enter q to quit", "q\r"),
            };

            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            string boot = Path.Combine(disks, "sco-xenix-386-2.3.4-n1.img");
            Assert.That(File.Exists(boot), Is.True, "The boot floppy N1 must be at " + boot);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(boot), "sco-xenix-386-2.3.4-n1.img"), Is.True, "mount N1 in A:");

            string hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-install-" + System.Guid.NewGuid().ToString("N") + ".img");
            using (FileStream fs = new FileStream(hardDisk, FileMode.CreateNew))
            {
                fs.SetLength(HardDiskBytes);
            }
            StringBuilder log = new StringBuilder();
            string screen;
            try
            {
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount the blank 62 MB hard disk as C:");
                machine.Reset();
                // At most 2500 chunks (10 billion instructions) from one prompt to the next:
                // the longest gaps are the manual-page packing and the terminfo build.
                screen = Run(machine, disks, steps, 2500, log);
                Assert.That(Bottom(screen).Contains("# "), Is.True,
                    "after the last step the root shell must be back at its prompt. Last screen:\n" + screen);

                // A C program written, compiled, linked and run on the installed system: it
                // prints 6 x 7. The answer is on a line of its own, and nothing typed contains
                // "42", so only the compiled program can put it there. No backslash in the
                // source: the System V echo turns "\n" into a real line break.
                const string Compile = "cd /tmp; echo 'main(){printf(\"%d%c\",6*7,10);}' > h.c; cc -o h h.c && ./h\r";
                TypeText(machine, Compile);
                bool answered = false;
                for (int c = 0; c < 2000 && !answered; c++)
                {
                    machine.Run(ChunkInstructions);
                    screen = ReadScreen(machine);
                    answered = HasLine(screen, "42");
                }
                log.Append("---- typed ").Append(Compile.Replace("\r", "<CR>")).Append('\n').Append(screen);
                Assert.That(answered, Is.True, "the compiled C program must print 42. Screen:\n" + screen);
                GuestDesktopDriver.DocsPicture(machine, "sco-xenix-386-2.3.4/install", "13-c-program-runs");
            }
            finally
            {
                string file = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-install.txt");
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                machine.UnmountHardDisk(0);
                try { File.Delete(hardDisk); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Starts the ready-installed standard SCO Xenix 386 disk (the one kept in the PC/AT
        /// <c>HardDisks</c> media folder, backed up under <c>Backups</c>) from a temporary copy,
        /// logs in as root and runs a command - proof that the kept disk starts and logs in.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void ScoXenix386_StandardDisk_StartsAndLogsIn()
        {
            StandardDiskStartsAndLogsIn(PcAtTestBios.New386(PcAtTestBios.Dtk386), "retrocore-xenix386-standard.txt", "sco-xenix-386-2.3.4/standard-disk");
        }

        /// <summary>
        /// The standard SCO Xenix 386 disk on the 486 with its default BIOS (the Bochs BIOS): the
        /// same start, root login and command as <see cref="ScoXenix386_StandardDisk_StartsAndLogsIn"/>.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void ScoXenix386_StandardDisk_StartsAndLogsIn_On486()
        {
            StandardDiskStartsAndLogsIn(PcAtTestBios.New486(PcAtTestBios.Bochs), "retrocore-xenix386-standard-486.txt", null);
        }

        /// <summary>
        /// The standard SCO Xenix 386 disk on the 486 board (CS4031 chipset, AMI BIOS), with Hard
        /// Disk C: set in the BIOS setup to the drive type the mount chose: the same start, root
        /// login and command as <see cref="ScoXenix386_StandardDisk_StartsAndLogsIn"/>.
        /// </summary>
        [Test]
        [Explicit("BIOS setup and an OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void ScoXenix386_StandardDisk_StartsAndLogsIn_OnAmi486Board()
        {
            string kept = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-sco-xenix-386-2.3.4-standard.img");
            StandardDiskStartsAndLogsIn(AmiCs4031Setup.PreparedBoard("1.44", kept), "retrocore-xenix386-standard-ami486.txt", null);
        }

        // Start a temporary copy of the standard disk on machine, log in as root and run a command;
        // logName is the screen log in the temp folder, docs the folder of the documentation
        // pictures (null for none).
        private static void StandardDiskStartsAndLogsIn(PcAtMachineBase machine, string logName, string? docs)
        {
            Step[] steps =
            {
                Step.Optional("Boot", "\r"),
                Step.Chord("give root password for system maintenance", HostKey.LeftCtrl, HostKey.D),
                Step.Type("Enter new time", "\r"),
                Step.Type("login:", "root\r"),
                Step.Type("Password:", Password + "\r"),
            };
            if (docs != null)
            {
                steps[1].Picture(docs, "01-start-up");
                steps[3].Picture(docs, "02-login");
            }

            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string kept = Path.Combine(media, "HardDisks", "unittest-sco-xenix-386-2.3.4-standard.img");
            Assert.That(File.Exists(kept), Is.True, "The standard Xenix disk must be at " + kept);
            string hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-standard-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(kept, hardDisk);
            File.SetAttributes(hardDisk, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            try
            {
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount the copy of the standard disk as C:");
                machine.Reset();
                string screen = Run(machine, Path.Combine(media, "Disks"), steps, 500, log);
                Assert.That(Bottom(screen).Contains("# "), Is.True, "after the login the root shell must be at its prompt. Screen:\n" + screen);

                // expr prints 42 on a line of its own; the typed line holds "6 \* 7", not 42.
                const string Command = "expr 6 \\* 7\r";
                TypeText(machine, Command);
                bool answered = false;
                for (int c = 0; c < 200 && !answered; c++)
                {
                    machine.Run(ChunkInstructions);
                    screen = ReadScreen(machine);
                    answered = HasLine(screen, "42");
                }
                log.Append("---- typed ").Append(Command.Replace("\r", "<CR>")).Append('\n').Append(screen);
                Assert.That(answered, Is.True, "expr must print 42 in the root shell. Screen:\n" + screen);
                if (docs != null)
                {
                    GuestDesktopDriver.DocsPicture(machine, docs, "03-root-shell");
                }
            }
            finally
            {
                string file = Path.Combine(Path.GetTempPath(), logName);
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                machine.UnmountHardDisk(0);
                try { File.Delete(hardDisk); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Starts the standard SCO Xenix 386 disk, turns on logins on COM1 from the console
        /// (<c>enable tty1a</c>: COM1 without modem control, SCO Xenix System Administrator's
        /// Guide, "Adding Terminals"), then logs in as root on COM1's terminal (tty0) and runs a
        /// command there - proof that a serial terminal on the PC/AT carries a whole session.
        /// </summary>
        /// <remarks>
        /// The test is the terminal: it reads what the port sends and types into it, exactly as
        /// the terminal tab does. COM1 is set to <c>terminal</c> (the default), so DCD, DSR and CTS
        /// are active.
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void ScoXenix386_StandardDisk_LogsInOnASerialTerminal()
        {
            Step[] steps =
            {
                Step.Optional("Boot", "\r"),
                Step.Chord("give root password for system maintenance", HostKey.LeftCtrl, HostKey.D),
                Step.Type("Enter new time", "\r"),
                Step.Type("login:", "root\r"),
                Step.Type("Password:", Password + "\r"),
            };

            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string kept = Path.Combine(media, "HardDisks", "unittest-sco-xenix-386-2.3.4-standard.img");
            Assert.That(File.Exists(kept), Is.True, "The standard Xenix disk must be at " + kept);
            string hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-serial-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(kept, hardDisk);
            File.SetAttributes(hardDisk, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            SerialTerminal terminal = new SerialTerminal(machine.Consoles[0]);
            try
            {
                Assert.That(machine.SerialConnectionOf(0), Is.EqualTo("terminal"));
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount the copy of the standard disk as C:");
                machine.Reset();
                string screen = Run(machine, Path.Combine(media, "Disks"), steps, 500, log);
                Assert.That(Bottom(screen).Contains("# "), Is.True, "the console login must reach the root shell. Screen:\n" + screen);

                // enable tty1a turns on getty for COM1 (/etc/ttys). The disk's
                // /usr/lib/uucp/Devices lists COM1 with a Hayes 2400 modem
                // ("ACU tty1A - 1200-2400 /usr/lib/uucp/dialHA24"), and getty runs that dialer
                // with -h ("getty calls the dialer with -h whenever it starts up on a line enabled
                // in /etc/ttys and listed in Devices with this dialer", dialer source notes on the
                // disk). Measured 2026-11-06: the dialer sends +++ and ATQ0H twice at 2400 baud and
                // waits for the modem's answer; a Return from the terminal ends that wait, the
                // dialer drops DTR and closes the line, and getty opens it again at 9600 baud,
                // reading out and dropping the byte that waited, and waits for a key before the
                // login prompt. So a person at the terminal presses Return twice.
                TypeText(machine, "enable tty1a\r");
                for (int w = 0; w < 30; w++) machine.Run(ChunkInstructions);
                terminal.Type(machine, "\r");
                for (int w = 0; w < 30; w++) machine.Run(ChunkInstructions);
                terminal.Type(machine, "\r");
                terminal.WaitFor(machine, "login:", 200, log);
                terminal.Type(machine, "root\r");
                terminal.WaitFor(machine, "Password:", 200, log);
                terminal.Type(machine, Password + "\r");
                // Root's login asks for the terminal type, "TERM = (ansi)"; Return keeps it.
                terminal.WaitFor(machine, "TERM = ", 300, log);
                terminal.Type(machine, "\r");
                terminal.WaitFor(machine, "# ", 300, log);
                terminal.Type(machine, "expr 6 \\* 7\r");
                terminal.WaitFor(machine, "\n42\r", 200, log);
            }
            finally
            {
                log.Append("---- everything COM1 sent:\n").Append(terminal.Text);
                string file = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-serial.txt");
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                machine.UnmountHardDisk(0);
                try { File.Delete(hardDisk); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Starts the standard SCO Xenix 386 disk with a Hayes Smartmodem 2400 on COM1, turns on
        /// logins on COM1 (<c>enable tty1a</c>), and calls in: the dialer Xenix runs sets the
        /// modem up, the modem answers the call, root logs in over it and runs a command, and
        /// logging out hangs the call up.
        /// </summary>
        /// <remarks>
        /// <para>Measured 2026-11-07 with the modem's trace: on <c>enable tty1a</c> Xenix raises DTR
        /// and RTS and its dialer (the disk's <c>/usr/lib/uucp/Devices</c> lists "ACU tty1A -
        /// 1200-2400 /usr/lib/uucp/dialHA24") sends <c>+++ATQ0H</c>, then ATQ0E0T, ampersand-D2,
        /// ampersand-C1 and S0=0X4S2=043 on one line, then <c>ATS2=128</c> and <c>ATS0=1Q1</c>:
        /// every result OK until Q1 turns results off, S0=1 answers on the first ring,
        /// ampersand-C1 makes DCD follow the carrier and ampersand-D2 makes a DTR drop hang up.</para>
        /// <para>The test is the caller: a TCP connection to the modem's incoming-call port, which
        /// reads what the modem sends over the call and types into it.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void ScoXenix386_StandardDisk_AnswersACallOnTheModem_AndLogsIn()
        {
            Step[] steps =
            {
                Step.Optional("Boot", "\r"),
                Step.Chord("give root password for system maintenance", HostKey.LeftCtrl, HostKey.D),
                Step.Type("Enter new time", "\r"),
                Step.Type("login:", "root\r"),
                Step.Type("Password:", Password + "\r"),
            };

            int port = ModemTestPort();
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            machine.ConfigureFromArgs(new[] { "--tty0=modem:" + port });
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string kept = Path.Combine(media, "HardDisks", "unittest-sco-xenix-386-2.3.4-standard.img");
            Assert.That(File.Exists(kept), Is.True, "The standard Xenix disk must be at " + kept);
            string hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-modem-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(kept, hardDisk);
            File.SetAttributes(hardDisk, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            HayesSmartmodem2400 modem = machine.SerialLine(0).Modem!;
            ModemDialogue dialogue = new ModemDialogue(machine);
            ModemCaller? caller = null;
            try
            {
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount the copy of the standard disk as C:");
                machine.Reset();
                string screen = Run(machine, Path.Combine(media, "Disks"), steps, 500, log);
                Assert.That(Bottom(screen).Contains("# "), Is.True, "the console login must reach the root shell. Screen:\n" + screen);
                dialogue.Mark("root shell on the console");

                TypeText(machine, "enable tty1a\r");
                dialogue.Mark("typed enable tty1a");
                for (int w = 0; w < 200 && modem.Register(0) != 1; w++)
                {
                    machine.Run(ChunkInstructions);
                    dialogue.Sample();
                }
                Assert.That(dialogue.Text, Does.Contain(">> guest: +\n<< modem: +"), "the dialer's escape reached the modem");
                Assert.That(dialogue.Text, Does.Contain("OK<CR><LF>"), "the modem answered the dialer");
                Assert.That(modem.Register(0), Is.EqualTo(1), "the dialer set the modem to answer on the first ring (S0=1)");
                Assert.That(modem.Dcd, Is.False, "ampersand-C1: no carrier without a call");
                // Let the dialer finish and getty open the line.
                for (int w = 0; w < 30; w++)
                {
                    machine.Run(ChunkInstructions);
                    dialogue.Sample();
                }

                dialogue.Mark("calling in");
                caller = new ModemCaller(port);
                for (int w = 0; w < 200 && !modem.Online; w++)
                {
                    machine.Run(ChunkInstructions);
                    dialogue.Sample();
                }
                Assert.That(modem.Online, Is.True, "the modem answered the call");
                Assert.That(modem.Dcd, Is.True, "carrier while the call is up");

                // getty waits for a key before the login prompt, as on a terminal.
                caller.Type("\r");
                caller.WaitFor(machine, dialogue, "login:", 300);
                caller.Type("root\r");
                caller.WaitFor(machine, dialogue, "Password:", 200);
                caller.Type(Password + "\r");
                // Root's login asks for the terminal type, "TERM = (ansi)"; Return keeps it.
                caller.WaitFor(machine, dialogue, "TERM = ", 300);
                caller.Type("\r");
                caller.WaitFor(machine, dialogue, "# ", 300);
                caller.Type("expr 6 \\* 7\r");
                caller.WaitFor(machine, dialogue, "\n42\r", 200);

                // Logging out closes the line: getty drops DTR, and under ampersand-D2 the modem
                // hangs up, which ends the TCP connection.
                dialogue.Mark("logging out");
                caller.Type("exit\r");
                for (int w = 0; w < 300 && !caller.Closed; w++)
                {
                    machine.Run(ChunkInstructions);
                    dialogue.Sample();
                    caller.Poll();
                }
                Assert.That(caller.Closed, Is.True, "logging out hangs up the call");
                Assert.That(modem.InCommandState, Is.True, "the modem is back in command state");
                dialogue.Mark("end");
            }
            finally
            {
                caller?.Close();
                log.Append("---- modem dialogue:\n").Append(dialogue.Text);
                log.Append("\n---- the TCP caller got:\n").Append(caller?.Text ?? string.Empty);
                log.Append("\n---- last screen:\n").Append(ReadScreen(machine));
                string file = Path.Combine(Path.GetTempPath(), "retrocore-xenix386-modem.txt");
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(hardDisk); } catch (IOException) { }
            }
        }

        // A free TCP port on this computer for a modem's incoming calls.
        private static int ModemTestPort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        // The far end of a call into the modem: a TCP connection to its incoming-call port that
        // reads what comes over the call (bit 7 dropped, as SerialTerminal does) and types into it.
        private sealed class ModemCaller
        {
            private readonly Socket _socket;
            private readonly byte[] _buffer = new byte[512];
            private readonly StringBuilder _received = new StringBuilder();
            private readonly StringBuilder _record = new StringBuilder();

            // Where the search for the next expected text starts: the end of what had come when
            // the caller last typed, so an earlier prompt does not count.
            private int _searchFrom;

            public ModemCaller(int port)
            {
                _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                _socket.Connect(IPAddress.Loopback, port);
            }

            public bool Closed { get; private set; }

            public string Text => _record.ToString();

            public void Type(string text)
            {
                _searchFrom = _received.Length;
                _socket.Send(Encoding.ASCII.GetBytes(text));
            }

            // Takes whatever has come, without waiting; notices the far end closing the call.
            public void Poll()
            {
                if (Closed)
                {
                    return;
                }
                if (_socket.Poll(0, SelectMode.SelectRead) && _socket.Available == 0)
                {
                    Closed = true;
                    _record.Append("\n[call ended]\n");
                    return;
                }
                while (_socket.Available > 0)
                {
                    int n = _socket.Receive(_buffer);
                    for (int i = 0; i < n; i++)
                    {
                        _received.Append((char)(_buffer[i] & 0x7F));
                        _record.Append(Printable(_buffer[i]));
                    }
                }
            }

            // Runs the machine a chunk at a time until the text has come over the call since the
            // caller last typed; fails with everything received when it has not after maxChunks.
            public void WaitFor(PcAt386Machine machine, ModemDialogue dialogue, string text, int maxChunks)
            {
                for (int w = 0; w < maxChunks; w++)
                {
                    Poll();
                    if (_received.ToString().IndexOf(text, _searchFrom, System.StringComparison.Ordinal) >= 0)
                    {
                        return;
                    }
                    machine.Run(ChunkInstructions);
                    dialogue.Sample();
                }
                Assert.Fail("\"" + text.Replace("\r", "<CR>").Replace("\n", "<LF>") + "\" did not come over the call. The caller got:\n" + Text);
            }

            public void Close()
            {
                _socket.Close();
            }
        }

        // One character as it reads in a record: control characters by name or in hex.
        private static string Printable(byte b)
        {
            int c = b & 0x7F;
            if (c == '\r')
            {
                return "<CR>";
            }
            if (c == '\n')
            {
                return "<LF>\n";
            }
            if (c < 0x20 || c == 0x7F)
            {
                return "<" + b.ToString("X2") + ">";
            }
            return ((char)c).ToString();
        }

        // Records, in order, what COM1's guest and its modem say to each other, and every change
        // of the modem control lines: DTR and RTS from the guest's MCR (a read of MCR changes
        // nothing), DCD, DSR, CTS and RI from the modem itself (reading the chip's MSR would
        // clear the change bits the guest waits on).
        private sealed class ModemDialogue
        {
            private readonly PcAt386Machine _machine;
            private readonly HayesSmartmodem2400 _modem;
            private readonly StringBuilder _text = new StringBuilder();
            private int _direction;       // 1 guest to modem, 2 modem to guest
            private string _lastLines = string.Empty;

            public ModemDialogue(PcAt386Machine machine)
            {
                _machine = machine;
                _modem = machine.SerialLine(0).Modem!;
                _modem.OnCharacterFromComputer += b => Add(1, b);
                _modem.OnCharacterToComputer += b => Add(2, b);
            }

            public string Text => _text.ToString();

            public void Mark(string what)
            {
                _direction = 0;
                _text.Append("\n== ").Append(what).Append(" (").Append(_modem.InCommandState ? "command state" : "online").Append(")\n");
            }

            public void Sample()
            {
                int mcr = _machine.Bus.ReadIO(0x3FC) & 0x1F;
                string lines = "MCR " + mcr.ToString("X2")
                    + ((mcr & 1) != 0 ? " DTR" : " no-DTR") + ((mcr & 2) != 0 ? " RTS" : " no-RTS")
                    + "; modem" + (_modem.Dcd ? " DCD" : " no-DCD") + (_modem.Dsr ? " DSR" : " no-DSR")
                    + (_modem.Cts ? " CTS" : " no-CTS") + (_modem.Ri ? " RI" : string.Empty)
                    + (_modem.InCommandState ? ", command state" : ", online");
                if (lines != _lastLines)
                {
                    _direction = 0;
                    _text.Append("\n   lines: ").Append(lines).Append('\n');
                    _lastLines = lines;
                }
            }

            private void Add(int direction, byte b)
            {
                if (direction != _direction)
                {
                    _text.Append(direction == 1 ? "\n>> guest: " : "\n<< modem: ");
                    _direction = direction;
                }
                _text.Append(Printable(b));
            }
        }

        // Run in chunks, reading the screen after each, and do each step in turn the first
        // time its text is in the last two lines that hold text. Every new screen goes in the
        // log. Fails, with the last screen, when a step's prompt has not come maxChunks chunks
        // after the step before it. Returns the screen after the last step has been answered and the program
        // has moved on (its prompt is gone from the bottom of the screen).
        internal static string Run(PcAtMachineBase machine, string disks, Step[] steps, int maxChunks, StringBuilder log)
        {
            string last = string.Empty;
            string screen = string.Empty;
            long total = 0;
            int next = 0;
            // Chunks since the last step was done: the limit is per step, so one stuck prompt
            // fails in maxChunks chunks however long the whole install is.
            int sinceStep = 0;
            for (; sinceStep < maxChunks && next < steps.Length; sinceStep++)
            {
                total += machine.Run(ChunkInstructions);
                screen = ReadScreen(machine);
                if (screen != last)
                {
                    log.Append("---- after ").Append(total).Append(" instructions\n").Append(screen);
                    last = screen;
                    // Still writing: a person reads a prompt before answering it, and answers
                    // once the screen has stopped changing. Measured 2026-11-04: "root" typed in
                    // the same chunk that getty's "xenix386!login:" first appeared in was read
                    // from the keyboard controller (its last byte, the Return's release code
                    // 0x9C, was taken and IRQ1 was clear) but never echoed or answered, while a
                    // Return typed later at the same prompt was. Measured again 2026-11-21 in the
                    // desktop app (PcAtXenix386SerialLoginTests): typed one second after the
                    // prompt the keys were lost, typed five seconds after it they were answered.
                    // SCO's getty throws away what is typed for about a second after it shows
                    // the prompt, so modem noise is not read as a user name (Digi knowledge base,
                    // "Problem Seen in SCO OpenServer With the getty Flushing Data After the
                    // Login: Prompt": getty -n turns it off). That page is for OpenServer; the
                    // Xenix 2.3.4 getty(M) page was not found, so it is not verified for Xenix.
                    // Nuget/BUGS.md row "PC/AT 386, SCO Xenix 386 2.3.4: keys lost at the first
                    // login".
                    continue;
                }
                string bottom = Bottom(screen);
                // A step that may not come: skipped when the step after it is already due.
                if (steps[next].MayNotCome && next + 1 < steps.Length && bottom.Contains(steps[next + 1].When))
                {
                    log.Append("---- \"").Append(steps[next].When).Append("\" did not come; skipped\n");
                    next++;
                }
                if (bottom.Contains(steps[next].When))
                {
                    Do(machine, disks, steps[next], log);
                    next++;
                    sinceStep = 0;
                }
                Assert.That(machine.RunState, Is.Not.EqualTo(MachineRunState.Halted), "the machine halted. Screen:\n" + screen);
            }
            Assert.That(next, Is.EqualTo(steps.Length),
                "stopped waiting for \"" + (next < steps.Length ? steps[next].When : string.Empty) + "\" after " + total
                + " instructions. Keyboard controller status 0x"
                + machine.KeyboardController.PeekPort(0x64).ToString("X2") + ", output buffer 0x"
                + machine.KeyboardController.PeekPort(0x60).ToString("X2") + "; master PIC "
                + machine.MasterPic.GetDebugState() + "; slave PIC " + machine.SlavePic.GetDebugState()
                + ". Screen:\n" + screen);

            // Let the program take the last answer and move on, so the caller sees what came of it.
            string answeredAt = steps[steps.Length - 1].When;
            for (int w = 0; w < 2000 && Bottom(screen).Contains(answeredAt); w++)
            {
                total += machine.Run(ChunkInstructions);
                screen = ReadScreen(machine);
            }
            // The last step can start a long job (the manual pages are packed after the backup
            // password); wait for the shell prompt to come back.
            for (int w = 0; w < maxChunks && !Bottom(screen).Contains("# "); w++)
            {
                total += machine.Run(ChunkInstructions);
                screen = ReadScreen(machine);
                if (screen != last)
                {
                    log.Append("---- after ").Append(total).Append(" instructions\n").Append(screen);
                    last = screen;
                }
            }
            return screen;
        }

        // Do one step: eject or mount the floppy it names, then type its text or press its chord.
        private static void Do(PcAtMachineBase machine, string disks, Step step, StringBuilder log)
        {
            if (step.PictureFolder != null)
            {
                GuestDesktopDriver.DocsPicture(machine, step.PictureFolder, step.PictureName);
            }
            log.Append("---- saw \"").Append(step.When).Append("\": ");
            if (step.Eject)
            {
                machine.EjectFloppyDisk(0);
                log.Append("ejected A:, ");
            }
            if (step.Floppy != null)
            {
                string image = Path.Combine(disks, step.Floppy);
                Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
                Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), step.Floppy), Is.True, "mount " + step.Floppy + " in A:");
                log.Append("put ").Append(step.Floppy).Append(" in A:, ");
            }
            if (step.Modifier != HostKey.None)
            {
                // A chord such as Ctrl+D: hold the modifier, press the key, let the machine run
                // a short while as a finger on the keys would, release both.
                IInputMachine input = machine;
                input.KeyDown(step.Modifier);
                machine.Run(200_000);
                input.KeyDown(step.Key);
                machine.Run(200_000);
                input.KeyUp(step.Key);
                machine.Run(200_000);
                input.KeyUp(step.Modifier);
                log.Append("pressed ").Append(step.Modifier).Append('+').Append(step.Key).Append('\n');
                return;
            }
            TypeText(machine, step.Keys);
            log.Append("typed ").Append(step.Keys.Replace("\r", "<CR>")).Append('\n');
        }

        // Type a string one character at a time, with the machine running between them as it
        // would under a typist's fingers. Typed all at once the keys overrun the keyboard: an
        // AT keyboard holds 16 scan-code bytes and puts an overrun code in place of the 17th
        // (IBM 7531/7532 Technical Reference, pages 4-3 and 4-13), and a key is 2 bytes, 4 with
        // Shift - "pcjs.org" is already 16, so the "!" and the Return after it were lost.
        internal static void TypeText(PcAtMachineBase machine, string text)
        {
            IInputMachine input = machine;
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                machine.Run(KeyGapInstructions);
            }
        }

        // The 80x25 text screen as the card shows it - from the CRTC start address, so a console
        // that scrolls by moving the start address is read where its text is.
        internal static string ReadScreen(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Video.PeekTextCharacter(row, col);
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // The last two lines of the screen that hold text, joined: where a prompt and the
        // cursor are. Trailing blanks are kept off, so "# " still ends with its space only when
        // the prompt line is the last one (the cursor sits after it).
        internal static string Bottom(string screen)
        {
            string[] lines = screen.Split('\n');
            string lastLine = string.Empty;
            string before = string.Empty;
            int found = 0;
            for (int i = lines.Length - 1; i >= 0 && found < 2; i--)
            {
                string line = lines[i].TrimEnd();
                if (line.Length == 0)
                {
                    continue;
                }
                if (found == 0)
                {
                    // Keep one trailing blank on the prompt line, so "# " matches the root
                    // prompt and not a "#" inside other text.
                    lastLine = lines[i].Length > line.Length ? line + " " : line;
                }
                else
                {
                    before = line;
                }
                found++;
            }
            return before + "\n" + lastLine;
        }

        // Whether the screen has a line that is exactly the text, blanks around it aside.
        internal static bool HasLine(string screen, string text)
        {
            string[] lines = screen.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim() == text)
                {
                    return true;
                }
            }
            return false;
        }

        // One thing a person did at the machine when a prompt was on the screen.
        internal sealed class Step
        {
            private Step(string when, string keys, string? floppy, bool eject, HostKey modifier, HostKey key, bool mayNotCome = false)
            {
                When = when;
                Keys = keys;
                Floppy = floppy;
                Eject = eject;
                Modifier = modifier;
                Key = key;
                MayNotCome = mayNotCome;
            }

            // The prompt text that starts this step.
            public string When { get; }

            // The text typed.
            public string Keys { get; }

            // The floppy put in A: first, or null.
            public string? Floppy { get; }

            // Whether A: is emptied first.
            public bool Eject { get; }

            // The key held for a chord (Ctrl), or None.
            public HostKey Modifier { get; }

            // The key pressed in a chord.
            public HostKey Key { get; }

            // Whether the prompt may never come (the step after it is then done instead).
            public bool MayNotCome { get; }

            // The documentation picture taken when the prompt comes, before the step acts: the
            // folder under docs/images (null for none) and the file name.
            public string? PictureFolder { get; private set; }

            public string PictureName { get; private set; } = string.Empty;

            // Takes a documentation picture of the prompt this step answers (see
            // GuestDesktopDriver.DocsPicture; written only when the docs switch is on).
            public Step Picture(string folder, string name)
            {
                PictureFolder = folder;
                PictureName = name;
                return this;
            }

            // Type the text when the prompt comes; skipped when the next step's prompt comes first.
            public static Step Optional(string when, string keys) => new Step(when, keys, null, false, HostKey.None, HostKey.None, true);

            // Type the text.
            public static Step Type(string when, string keys) => new Step(when, keys, null, false, HostKey.None, HostKey.None);

            // Put the floppy in A:, then type the text.
            public static Step MountAndType(string when, string floppy, string keys) => new Step(when, keys, floppy, false, HostKey.None, HostKey.None);

            // Empty A:, then type the text.
            public static Step EjectAndType(string when, string keys) => new Step(when, keys, null, true, HostKey.None, HostKey.None);

            // Hold the modifier and press the key.
            public static Step Chord(string when, HostKey modifier, HostKey key) => new Step(when, string.Empty, null, false, modifier, key);
        }
    }
}
