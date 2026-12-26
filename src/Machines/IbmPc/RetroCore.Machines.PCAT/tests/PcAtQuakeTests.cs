//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.ATA;
using RetroCore.Abstractions.Input;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Quake from its CD on the 486 board (CS4031 chipset, AMI BIOS) with the math unit fitted:
    /// install from the CD to the MS-DOS 6.22 hard disk, then start it from the hard disk.
    /// </summary>
    /// <remarks>
    /// <para>Media in the PC/AT media folder (Ronny's own discs, never in git):
    /// CD/quake-shareware-1.01.iso (the id Software Quake shareware 1.01 CD, label QUAKE101),
    /// HardDisks/unittest-msdos-6.22-ami486.img (the MS-DOS 6.22 disk of the MS-DOS page) and
    /// Disks/windows-95-oem-boot-cdrom.img (the floppy with the free UDVD2 CD-ROM driver and
    /// SHSUCDX). The hard disk and the floppy are used as copies; the files are only read.</para>
    /// <para>The floppy's AUTOEXEC.BAT starts the Windows 95 setup program; the in-memory copy
    /// has an AUTOEXEC.BAT that only starts SHSUCDX, so the floppy ends at the A:\&gt; prompt with
    /// the CD as drive D:.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtQuakeTests
    {
        private const string CdDriverName = "FDCDX001";

        // The folder under docs/images for this page's pictures.
        private const string DocsFolder = "quake-shareware-1.01";

        // The second disk of the Quake 1.06 run: AMI BIOS type 32 (127.5 MB).
        private const int BigDiskType = 32;
        private const int BigDiskCylinders = 1024;
        private const int BigDiskHeads = 15;
        private const int BigDiskSectors = 17;

        /// <summary>
        /// The shareware CD: install Quake to C:, put the CD driver on the hard disk, start from
        /// the hard disk and run Quake's demos.
        /// </summary>
        /// <remarks>
        /// <para>Proves: the start screen in 320 x 200 (a frame with lit pixels), twelve demo
        /// frames that each differ from the one before, and Quake's console log
        /// (<c>-condebug</c>, ID1\QCONSOLE.LOG) showing the first demo playing on until quit.</para>
        /// <para>Two emulator faults were found and fixed on the way, each with its own unit test:
        /// mode 13h drawn twice in the top half of the screen (the VGA renderer,
        /// <c>IbmVgaCardTests.Mode13h_shows_each_pixel_two_dots_wide_and_each_row_on_two_lines</c>),
        /// and a 32-bit-address dword at offset FFFD that put its last byte at offset 0 of the
        /// segment instead of 10000 (the CPU, <c>RealModeCachedBaseTests.UnrealMode_Movsd_32BitAddress_DwordAcrossOffsetFFFF_EndsAt10000</c>).
        /// The second one made a DOS read of demo1.dem come back with one wrong byte at linear
        /// 10000, and Quake stopped with "Demo message &gt; MAX_MSGLEN".</para>
        /// <para>Parameters: <c>shots</c>, a folder for a PNG of each step; <c>keepDisk</c>, a file to
        /// keep the installed hard disk in; <c>DocsPictures</c> = 1 for the docs page's pictures.</para>
        /// </remarks>
        [Test]
        [Explicit("installs and runs Quake, many minutes; needs quake-shareware-1.01.iso, unittest-msdos-6.22-ami486.img and windows-95-oem-boot-cdrom.img in the PC/AT media folder")]
        public void QuakeShareware101_InstallsFromTheCd_AndRunsItsDemos()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string iso = Path.Combine(media, "CD", "quake-shareware-1.01.iso");
            string hardDisk = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-ami486.img");
            string floppyPath = Path.Combine(media, "Disks", "windows-95-oem-boot-cdrom.img");
            Assert.That(File.Exists(iso), Is.True, "This test needs the Quake shareware 1.01 CD at " + iso);
            Assert.That(File.Exists(hardDisk), Is.True, "This test needs the MS-DOS 6.22 hard disk at " + hardDisk);
            Assert.That(File.Exists(floppyPath), Is.True, "This test needs the CD boot floppy at " + floppyPath);

            byte[] floppy = File.ReadAllBytes(floppyPath);
            floppy = FloppyFiles.Change(floppy,
                new[] { "AUTOEXEC.BAT" },
                new[]
                {
                    new DiskImageFileToAdd("AUTOEXEC.BAT", Encoding.ASCII.GetBytes("@ECHO OFF\r\nSHSUCDX /D:" + CdDriverName + "\r\n")),
                });
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-quake-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(hardDisk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", hardDisk);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            StringBuilder? cdLog = null;
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            try
            {
                machine.ConfigureFromArgs(new[] { "--fpu=true", "--cdrom=true" });
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the MS-DOS 6.22 disk as C:");
                int nibble = machine.Rtc.ReadRegisterDirect(0x12) >> 4;
                int type = nibble == 15 ? machine.Rtc.ReadRegisterDirect(0x19) : nibble;
                AmiCs4031Setup.SetDrivesAndRestart(machine, "1.44", type, true, "Numeric Processor", 60);
                Assert.That(machine.MountFloppy(0, floppy, "windows-95-oem-boot-cdrom-quake.img"), Is.True, "the CD boot floppy in A:");
                Assert.That(machine.MountFile("cdrom", 0, iso, true), Is.True, "put the Quake CD in the CD-ROM drive");
                machine.Reset();
                Wait(machine, "A:\\>", 400, log);

                // The first read of the CD after the start. The drive reports one unit attention
                // for the reset (the disc going in adds no second one), UDVD2 takes it and the
                // read works with no "General failure" and no Retry.
                cdLog = RecordCdPackets(machine);
                Type(machine, "DIR D:\r", log);
                string dir = Wait(machine, "QUAKE_SW", 40, log);
                Assert.That(dir, Does.Not.Contain("General failure"), "the first read of the CD works");
                Type(machine, "D:\r", log);
                Wait(machine, "D:\\>", 40, log);
                Type(machine, "CD \\QUAKE_SW\r", log);
                Wait(machine, "D:\\QUAKE_SW>", 40, log);
                Type(machine, "INSTALL\r", log);
                Wait(machine, "Which drive to install to?", 100, log);
                Type(machine, "C", log);
                Wait(machine, "Enter directory name to copy into:", 40, log);
                Type(machine, "\r", log);
                Wait(machine, "Create it?", 40, log);
                Type(machine, "Y", log);
                Wait(machine, "ESC to exit", 400, log);
                // DEICE shows README.TXT and leaves it on the Esc key.
                AmiCs4031Setup.Press(machine, HostKey.Escape);
                log.Append("pressed Esc\n");
                // The CD's INSTALL.BAT unpacks QSW101.EXE (LHA) and then pauses before it
                // starts plain QUAKE. Ctrl-C ends the batch there, so Quake can be started
                // with -condebug, which writes the console to ID1\QCONSOLE.LOG.
                Wait(machine, "Press any key to continue", 3000, log);
                Type(machine, "\x03", log);
                Wait(machine, "Terminate batch job (Y/N)?", 40, log);
                Type(machine, "Y\r", log);
                Wait(machine, ">", 40, log);

                // The CD driver onto the hard disk, so C: starts DOS with the CD drive as D:.
                // C:'s own AUTOEXEC.BAT also sets PATH C:\DOS: Quake's DJGPP start code
                // (go32stub v2.00) cannot find its own file name when PATH is set but empty,
                // as it is under the boot floppy, and stops with "OMPT=: cannot open".
                Type(machine, "COPY A:\\UDVD2.SYS C:\\\r", log);
                Wait(machine, "1 file(s) copied", 40, log);
                Type(machine, "COPY A:\\SHSUCDX.COM C:\\\r", log);
                Wait(machine, "1 file(s) copied", 40, log);
                Type(machine, "ECHO DEVICE=C:\\UDVD2.SYS /D:" + CdDriverName + ">>C:\\CONFIG.SYS\r", log);
                Type(machine, "ECHO C:\\SHSUCDX /D:" + CdDriverName + ">>C:\\AUTOEXEC.BAT\r", log);
                Watch(machine, 20, log);
                machine.Unmount("floppy", 0);
                machine.Reset();
                Wait(machine, "C:\\>", 400, log);
                Type(machine, "CD \\QUAKE_SW\r", log);
                Wait(machine, "C:\\QUAKE_SW>", 40, log);
                Type(machine, "QUAKE -condebug\r", log);
                string shots = TestContext.Parameters.Get("shots", string.Empty);
                // Quake sets 320 x 200 (mode 13h: each pixel two dots wide, each row on two scan
                // lines, so a 640 x 400 frame); how long it takes to get there differs between
                // runs. With no BLASTER setting it then says sound effects are off and waits
                // for a key. The display reports its frame size only after it has drawn a frame,
                // so each check draws one first.
                int toGraphics = 0;
                while (toGraphics < 600 && FrameWidth(machine) != 640)
                {
                    RunMillions(machine, 10);
                    toGraphics += 10;
                }
                log.Append("graphics after ").Append(toGraphics).Append(" M\n");
                if (machine.Video.Capabilities.Width != 640)
                {
                    log.Append("---- still text mode\n").Append(PcAtScoXenix386InstallTests.ReadScreen(machine));
                }
                Assert.That(machine.Video.Capabilities.Width, Is.EqualTo(640), "Quake's 320 x 200 mode, two dots per pixel, within 600 million instructions");
                Assert.That(machine.Video.Capabilities.Height, Is.EqualTo(400), "Quake's 320 x 200 mode, two lines per row");
                RunMillions(machine, 100);
                SaveShot(machine, shots, "start", log);
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "quake-shareware-1.01-start", 0.25);
                GuestDesktopDriver.DocsPicture(machine, DocsFolder, "01-start");
                AmiCs4031Setup.Press(machine, HostKey.Enter);
                log.Append("pressed Enter\n");

                // The demos: twelve frames, 100 million instructions apart. A demo that plays
                // changes the picture every time; one that stopped would repeat a frame.
                const int Frames = 12;
                ulong[] frameHashes = new ulong[Frames];
                for (int i = 0; i < Frames; i++)
                {
                    RunMillions(machine, 100);
                    frameHashes[i] = HashFrame(machine);
                    if (shots.Length > 0)
                    {
                        Sun4m.Tests.FrameProof.WritePng(Path.Combine(shots, "q" + i.ToString("D2") + ".png"), machine.Video.GetDisplayBuffer()!, machine.Video.Capabilities.Width, machine.Video.Capabilities.Height);
                    }
                    if (i == 2)
                    {
                        Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "quake-shareware-1.01-demo", 0.25);
                        GuestDesktopDriver.DocsPicture(machine, DocsFolder, "02-demo");
                    }
                }
                int different = 0;
                for (int i = 1; i < Frames; i++)
                {
                    if (frameHashes[i] != frameHashes[i - 1])
                    {
                        different++;
                    }
                }
                Assert.That(different, Is.EqualTo(Frames - 1), "every demo frame differs from the one before");

                // Quake's own console over the demo, then quit; Quake goes back to DOS.
                Type(machine, "`", log);
                RunMillions(machine, 100);
                SaveShot(machine, shots, "console", log);
                GuestDesktopDriver.DocsPicture(machine, DocsFolder, "03-console");
                Type(machine, "quit\r", log);
                Wait(machine, "C:\\QUAKE_SW>", 300, log);

                // What Quake wrote to its console while the demo played (-condebug).
                Type(machine, "TYPE ID1\\QCONSOLE.LOG\r", log);
                RunMillions(machine, 60);
                string console = PcAtScoXenix386InstallTests.ReadScreen(machine);
                log.Append("---- QCONSOLE.LOG\n").Append(console);
                Assert.That(console, Does.Contain("Playing demo from demo1.dem."), "Quake started its first demo");
                Assert.That(console, Does.Contain("You got the"), "the demo player picked items up, so the demo ran on");
                Assert.That(console, Does.Contain("]quit"), "the log ends with the quit typed in the console");
                Assert.That(console, Does.Not.Contain("MAX_MSGLEN"), "no demo read went wrong");
            }
            finally
            {
                TestContext.Out.WriteLine(log.ToString());
                if (cdLog != null)
                {
                    TestContext.Out.WriteLine("CD packets:\n" + (cdLog.Length > 8000 ? cdLog.ToString(cdLog.Length - 8000, 8000) : cdLog.ToString()));
                }
                machine.Unmount("cdrom", 0);
                machine.UnmountHardDisk(0);
                machine.Dispose();
                string keep = TestContext.Parameters.Get("keepDisk", string.Empty);
                if (keep.Length > 0)
                {
                    File.Copy(copy, keep, true);
                }
                File.Delete(copy);
            }
        }

        /// <summary>
        /// Quake 1.06 from its CUE/BIN disc (one data track and ten music tracks): a second,
        /// empty hard disk of 127.5 MB is partitioned and formatted by MS-DOS 6.22 as D:, Quake is
        /// installed from the CD to D:\QUAKE with the disc's own INSTALL, and its demos run.
        /// </summary>
        /// <remarks>
        /// <para>Why a second disk: the installer copies a 24.7 MB archive to the disk and unpacks
        /// 53.6 MB from it (RESOURCE.DAT on the disc), about 78 MB at once, and the MS-DOS 6.22
        /// disk is 68 MB. The new disk is BIOS type 32 of the AMI table (1024 cylinders, 15 heads,
        /// 17 sectors), the type the board gives a file of that size; both types are set in the
        /// BIOS setup.</para>
        /// <para>Only the data track is read; CD music is not part of this test.</para>
        /// <para>Proves: FDISK and FORMAT on D: (screen text), the install to D: (screen text),
        /// Quake's 320 x 200 start screen (lit pixels), twelve demo frames that each differ from
        /// the one before, and Quake's console log showing demo1 playing on until quit. Each step
        /// is a PNG in Screenshots/quake-1.06 and a frame of its steps.gif.</para>
        /// </remarks>
        [Test]
        [Explicit("installs and runs Quake 1.06, many minutes; needs QUAKE106.CUE + QUAKE106.BIN, unittest-msdos-6.22-ami486.img and windows-95-oem-boot-cdrom.img in the PC/AT media folder")]
        public void Quake106_FromItsCueBinDisc_InstallsOnABiggerDisk_AndRunsItsDemos()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string cue = Path.Combine(media, "CD", "QUAKE106.CUE");
            string hardDisk = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-ami486.img");
            string floppyPath = Path.Combine(media, "Disks", "windows-95-oem-boot-cdrom.img");
            Assert.That(File.Exists(cue), Is.True, "This test needs the Quake 1.06 CUE sheet (and its BIN beside it) at " + cue);
            Assert.That(File.Exists(hardDisk), Is.True, "This test needs the MS-DOS 6.22 hard disk at " + hardDisk);
            Assert.That(File.Exists(floppyPath), Is.True, "This test needs the CD boot floppy at " + floppyPath);
            OsTestReport.Current?.Media("CD (CUE sheet; the BIN beside it is read, never written)", cue);
            OsTestReport.Current?.Media("disk image C: (the run used a temp copy)", hardDisk);
            OsTestReport.Current?.Media("floppy, only UDVD2.SYS and SHSUCDX.COM are copied from it (the run used a copy in memory)", floppyPath);

            string folder = Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Screenshots", "quake-1.06");
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            byte[] floppy = File.ReadAllBytes(floppyPath);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-quake106-c-" + Guid.NewGuid().ToString("N") + ".img");
            string bigDisk = Path.Combine(Path.GetTempPath(), "retrocore-quake106-d-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(hardDisk, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            // An empty disk of exactly AMI type 32: 1024 x 15 x 17 sectors of 512 bytes.
            using (FileStream blank = new FileStream(bigDisk, FileMode.CreateNew))
            {
                blank.SetLength(BigDiskCylinders * BigDiskHeads * BigDiskSectors * 512L);
            }
            OsTestReport.Current?.Option("Hard disk D:", "new empty disk, " + BigDiskCylinders + " cylinders, " + BigDiskHeads + " heads, " + BigDiskSectors + " sectors (127.5 MB), BIOS type " + BigDiskType);
            StringBuilder log = new StringBuilder();
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            try
            {
                machine.ConfigureFromArgs(new[] { "--fpu=true", "--cdrom=true" });
                OsTestReport.Current?.Option("Machine arguments", "--fpu=true --cdrom=true");
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the MS-DOS 6.22 disk as C:");
                int nibble = machine.Rtc.ReadRegisterDirect(0x12) >> 4;
                int typeC = nibble == 15 ? machine.Rtc.ReadRegisterDirect(0x19) : nibble;
                Assert.That(machine.MountHardDiskFile(1, bigDisk), Is.True, "mount the new empty disk as D:");
                int nibbleD = machine.Rtc.ReadRegisterDirect(0x12) & 0x0F;
                int typeD = nibbleD == 15 ? machine.Rtc.ReadRegisterDirect(0x1A) : nibbleD;
                Assert.That(typeD, Is.EqualTo(BigDiskType), "the board gives the new disk AMI type 32");
                OsTestReport.Current?.Option("BIOS setup", "Hard Disk C: type " + typeC + ", Hard Disk D: type " + typeD + ", Floppy Drive A: 1.44 MB, Numeric Processor: Present");
                AmiCs4031Setup.SetDrivesAndRestart(machine, "1.44", typeC, typeD, false, "Numeric Processor", 60);
                Assert.That(machine.MountFile("cdrom", 0, cue, true), Is.True, "put the Quake 1.06 CUE/BIN disc in the CD-ROM drive");
                GuestDesktopDriver keys = new GuestDesktopDriver(machine, folder, null);
                machine.Reset();
                Wait(machine, "C:\\>", 400, log);
                keys.Shot("dos-on-c");

                // FDISK of MS-DOS 6.22 on the second disk: 5 picks the disk, then a primary DOS
                // partition of the whole disk.
                keys.Type("FDISK\r");
                Wait(machine, "Change current fixed disk drive", 60, log);
                keys.Type("5\r");
                Wait(machine, "Enter Fixed Disk Drive Number", 40, log);
                keys.Type("2\r");
                Wait(machine, "Current fixed disk drive: 2", 40, log);
                keys.Type("1\r");
                Wait(machine, "Create Primary DOS Partition", 40, log);
                keys.Type("1\r");
                Wait(machine, "maximum available size", 100, log);
                keys.Type("\r");
                Wait(machine, "Press Esc to continue", 200, log);
                keys.Shot("fdisk-partition-on-disk-2");
                keys.Key(HostKey.Escape);
                Wait(machine, "Change current fixed disk drive", 40, log);
                keys.Key(HostKey.Escape);
                // FDISK asks for a restart after a change ("System will now restart / Press any
                // key when ready"); the restart comes back to C:.
                Wait(machine, "Press any key when ready", 40, log);
                keys.Shot("fdisk-restart");
                keys.Key(HostKey.Enter);
                string restart = Wait(machine, "C:\\>", 600, log);
                log.Append("---- after FDISK\n").Append(restart);

                keys.Type("FORMAT D: /V:QUAKE106\r");
                Wait(machine, "(Y/N)", 60, log);
                keys.Type("Y\r");
                string formatted = Wait(machine, "bytes available on disk", 3000, log);
                Wait(machine, "C:\\>", 100, log);
                keys.Shot("format-d");
                Assert.That(formatted, Does.Contain("Format complete"), "FORMAT D: ended");

                // The CD driver from the floppy onto C:, so C: starts DOS with the CD drive (E:,
                // after C: and D:).
                Assert.That(machine.MountFloppy(0, floppy, "windows-95-oem-boot-cdrom-copy.img"), Is.True, "the CD boot floppy in A:");
                keys.Type("COPY A:\\UDVD2.SYS C:\\\r");
                Wait(machine, "1 file(s) copied", 60, log);
                keys.Type("COPY A:\\SHSUCDX.COM C:\\\r");
                Wait(machine, "1 file(s) copied", 60, log);
                keys.Type("ECHO DEVICE=C:\\UDVD2.SYS /D:" + CdDriverName + ">>C:\\CONFIG.SYS\r");
                keys.Type("ECHO C:\\SHSUCDX /D:" + CdDriverName + ">>C:\\AUTOEXEC.BAT\r");
                Watch(machine, 20, log);
                machine.Unmount("floppy", 0);
                machine.Reset();
                Wait(machine, "C:\\>", 400, log);
                keys.Type("DIR E:\r");
                string dir = Wait(machine, "INSTALL", 60, log);
                keys.Shot("cd-directory");
                Assert.That(dir, Does.Contain("QUAKE106"), "the CD's volume label");
                Assert.That(dir, Does.Not.Contain("General failure"), "the data track reads");

                keys.Type("E:\r");
                Wait(machine, "E:\\>", 40, log);
                keys.Type("INSTALL\r");
                Wait(machine, "Which drive to install to?", 200, log);
                keys.Type("D");
                Wait(machine, "Enter directory name to copy into:", 40, log);
                keys.Type("\r");
                Wait(machine, "Create it?", 40, log);
                keys.Type("Y");
                // Unlike the 1.01 CD, DEICE shows no README here: RESOURCE.EXE (LHA's SFX 2.13L)
                // unpacks at once (seen 2026-11-21).
                Wait(machine, "LHA's SFX", 400, log);
                keys.Shot("unpacking");
                string unpacked = Wait(machine, "Press any key to continue", 6000, log);
                keys.Shot("installed");
                Assert.That(unpacked, Does.Contain("Prepare to enter Quake!"), "the install ended without a write error");
                Assert.That(unpacked, Does.Not.Contain("Error installing"), "the install ended without a write error");
                keys.Type("\x03");
                Wait(machine, "Terminate batch job (Y/N)?", 40, log);
                keys.Type("Y\r");
                Wait(machine, ">", 40, log);

                // The installer leaves the prompt at D:\QUAKE (seen 2026-11-21); CD makes sure.
                keys.Type("CD \\QUAKE\r");
                Wait(machine, "D:\\QUAKE>", 40, log);
                keys.Type("QUAKE -condebug\r");
                int toGraphics = 0;
                while (toGraphics < 600 && FrameWidth(machine) != 640)
                {
                    RunMillions(machine, 10);
                    toGraphics += 10;
                }
                log.Append("graphics after ").Append(toGraphics).Append(" M\n");
                if (machine.Video.Capabilities.Width != 640)
                {
                    log.Append("---- still text mode\n").Append(PcAtScoXenix386InstallTests.ReadScreen(machine));
                }
                Assert.That(machine.Video.Capabilities.Width, Is.EqualTo(640), "Quake's 320 x 200 mode, two dots per pixel, within 600 million instructions");
                Assert.That(machine.Video.Capabilities.Height, Is.EqualTo(400), "Quake's 320 x 200 mode, two lines per row");
                RunMillions(machine, 100);
                keys.Shot("quake-start");
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "quake-1.06-start", 0.25);
                keys.Key(HostKey.Enter);

                const int Frames = 12;
                ulong[] frameHashes = new ulong[Frames];
                for (int i = 0; i < Frames; i++)
                {
                    RunMillions(machine, 100);
                    frameHashes[i] = HashFrame(machine);
                    if (i == 2 || i == 8)
                    {
                        keys.Shot("demo-" + i);
                    }
                    if (i == 2)
                    {
                        Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "quake-1.06-demo", 0.25);
                    }
                }
                int different = 0;
                for (int i = 1; i < Frames; i++)
                {
                    if (frameHashes[i] != frameHashes[i - 1])
                    {
                        different++;
                    }
                }
                OsTestReport.Current?.Measure("demo frames that differ from the one before", (Frames - 1).ToString(), different.ToString(), different == Frames - 1);
                Assert.That(different, Is.EqualTo(Frames - 1), "every demo frame differs from the one before");

                keys.Type("`");
                RunMillions(machine, 100);
                keys.Shot("console");
                keys.Type("quit\r");
                Wait(machine, "D:\\QUAKE>", 300, log);

                keys.Type("TYPE ID1\\QCONSOLE.LOG\r");
                RunMillions(machine, 60);
                string console = PcAtScoXenix386InstallTests.ReadScreen(machine);
                keys.Shot("qconsole-log");
                log.Append("---- QCONSOLE.LOG\n").Append(console);
                OsTestReport.Current?.ScreenText("ID1\\QCONSOLE.LOG after quit", console);
                Assert.That(console, Does.Contain("Playing demo from demo1.dem."), "Quake started its first demo");
                Assert.That(console, Does.Contain("]quit"), "the log ends with the quit typed in the console");
                Assert.That(console, Does.Not.Contain("MAX_MSGLEN"), "no demo read went wrong");
            }
            finally
            {
                TestContext.Out.WriteLine(log.ToString());
                machine.Unmount("cdrom", 0);
                machine.UnmountHardDisk(1);
                machine.UnmountHardDisk(0);
                machine.Dispose();
                string keep = TestContext.Parameters.Get("keepDisk", string.Empty);
                if (keep.Length > 0)
                {
                    File.Copy(bigDisk, keep, true);
                }
                File.Delete(copy);
                File.Delete(bigDisk);
            }
        }

        // Records every PACKET command the CD drive gets, with its twelve command bytes, and the
        // first bytes the drive sends back for it.
        private static StringBuilder RecordCdPackets(PcAtMachineBase machine)
        {
            StringBuilder cdLog = new StringBuilder();
            int packetWord = -1;
            int replyWords = 0;
            AtaBusSniffer sniffer = new AtaBusSniffer();
            sniffer.OnCommand += (byte command, string name) =>
            {
                if (command != 0xA0)
                {
                    cdLog.Append("command ").Append(command.ToString("X2")).Append(' ').Append(name).Append('\n');
                }
                packetWord = command == 0xA0 ? 0 : -1;
                replyWords = 0;
            };
            sniffer.OnData += (ushort data, bool isWrite, int index) =>
            {
                if (isWrite && packetWord >= 0 && packetWord < 6)
                {
                    if (packetWord == 0) cdLog.Append("packet");
                    cdLog.Append(' ').Append((data & 0xFF).ToString("X2")).Append(' ').Append((data >> 8).ToString("X2"));
                    packetWord++;
                    if (packetWord == 6) cdLog.Append('\n');
                }
                else if (!isWrite && replyWords < 9)
                {
                    if (replyWords == 0) cdLog.Append("  reply");
                    cdLog.Append(' ').Append((data & 0xFF).ToString("X2")).Append(' ').Append((data >> 8).ToString("X2"));
                    replyWords++;
                    if (replyWords == 9) cdLog.Append('\n');
                }
            };
            machine.SecondaryIdeChannel.AttachMonitor(sniffer);
            // Every register access but the data port, with repeats folded into a count; the
            // data words are counted.
            string lastLine = string.Empty;
            int repeats = 0;
            int dataWords = 0;
            machine.SecondaryIdeChannel.OnBusActivity += (AtaRegister register, ushort value, bool isWrite) =>
            {
                if (cdLog.Length > 400_000)
                {
                    return;
                }
                if (register == AtaRegister.Data)
                {
                    dataWords++;
                    return;
                }
                string line = (isWrite ? "  W " : "  R ") + ((int)register).ToString() + " " + value.ToString("X2");
                if (line == lastLine)
                {
                    repeats++;
                    return;
                }
                if (repeats > 0) cdLog.Append("    (x").Append(repeats + 1).Append(")\n");
                if (dataWords > 0) cdLog.Append("    data words ").Append(dataWords).Append('\n');
                repeats = 0;
                dataWords = 0;
                cdLog.Append(line).Append('\n');
                lastLine = line;
            };
            return cdLog;
        }

        // Runs a million instructions at a time until the text is on the screen; fails with the
        // log when it does not come. Every new screen goes in the log.
        private static string Wait(PcAtMachineBase machine, string text, int millions, StringBuilder log)
        {
            string last = string.Empty;
            for (int chunk = 0; chunk < millions; chunk++)
            {
                machine.Run(1_000_000);
                string screen = PcAtScoXenix386InstallTests.ReadScreen(machine);
                if (screen != last)
                {
                    log.Append("---- ").Append(chunk).Append(" M, waiting for \"").Append(text).Append("\"\n").Append(screen);
                    last = screen;
                }
                if (screen.Contains(text))
                {
                    return screen;
                }
            }
            Assert.Fail("\"" + text + "\" did not appear in " + millions + " million instructions. Log:\n" + log);
            return last;
        }

        // Runs and logs every new screen, for finding out what a program shows.
        private static void Watch(PcAtMachineBase machine, int millions, StringBuilder log)
        {
            string last = string.Empty;
            for (int chunk = 0; chunk < millions; chunk++)
            {
                machine.Run(1_000_000);
                string screen = PcAtScoXenix386InstallTests.ReadScreen(machine);
                if (screen != last)
                {
                    log.Append("---- watch ").Append(chunk).Append(" M\n").Append(screen);
                    last = screen;
                }
            }
        }

        private static void RunMillions(PcAtMachineBase machine, int millions)
        {
            for (int i = 0; i < millions; i++)
            {
                machine.Run(1_000_000);
            }
        }

        // Draws the frame on the screen and returns its width in dots.
        private static int FrameWidth(PcAtMachineBase machine)
        {
            machine.Video.GetDisplayBuffer();
            return machine.Video.Capabilities.Width;
        }

        // A 64-bit FNV-1a hash of the frame on the screen, to tell two frames apart.
        private static ulong HashFrame(PcAtMachineBase machine)
        {
            uint[] frame = machine.Video.GetDisplayBuffer()!;
            int count = machine.Video.Capabilities.Width * machine.Video.Capabilities.Height;
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < count; i++)
            {
                hash = (hash ^ frame[i]) * 1099511628211UL;
            }
            return hash;
        }

        private static void SaveShot(PcAtMachineBase machine, string folder, string name, StringBuilder log)
        {
            if (folder.Length == 0)
            {
                return;
            }
            Sun4m.Tests.FrameProof.WritePng(Path.Combine(folder, name + ".png"), machine.Video.GetDisplayBuffer()!, machine.Video.Capabilities.Width, machine.Video.Capabilities.Height);
            log.Append("shot ").Append(name).Append('\n');
        }

        private static void Type(PcAtMachineBase machine, string keys, StringBuilder log)
        {
            PcAtScoXenix386InstallTests.TypeText(machine, keys);
            log.Append("typed ").Append(keys.Replace("\r", "<CR>")).Append('\n');
        }
    }
}
