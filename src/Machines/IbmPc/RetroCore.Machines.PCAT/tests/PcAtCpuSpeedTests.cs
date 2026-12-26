//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Speed of the x86 core on four fixed workloads on the 486 board (CS4031 chipset, AMI BIOS),
    /// and the proof that a speed change did not change what the machine does.
    /// </summary>
    /// <remarks>
    /// <para>Each workload runs the same steps every time: the same keys at the same instruction
    /// counts, and every wait is a run of whole millions of instructions until a text is on the
    /// screen. The machine has no host clock in it, so the same code gives the same run. At the
    /// end the test compares a fingerprint against the one written below: the instructions and
    /// CPU clock cycles since the start, the CPU registers, and a hash of the frame on the
    /// screen. A speed change to the CPU must leave every one of them as it was; if one moves,
    /// the change altered the emulated machine and is wrong.</para>
    /// <para>It also prints the instructions per second of the timed part (from the start of the
    /// boot to the end), by the wall clock and by the test thread's own processor time. The
    /// second is the steadier one when other programs keep the computer busy; both are noise of
    /// several per cent from run to run, so run each side at least twice before calling a gain
    /// real.</para>
    /// <para>Media in the PC/AT media folder (never in git): HardDisks/unittest-msdos-6.22-ami486.img,
    /// HardDisks/unittest-msdos-6.22-windows-3.11-ami486.img, HardDisks/unittest-minix-2.0.4-64MB.img, and for
    /// Quake HardDisks/unittest-msdos-6.22-ami486.img, CD/quake-shareware-1.01.iso and
    /// Disks/windows-95-oem-boot-cdrom.img. Every disk is used as a copy.</para>
    /// <para>The fingerprints were taken on 2026-11-18, before the CPU speed work of PC/AT plan
    /// item 5d.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtCpuSpeedTests
    {
        // The instructions the timed steps ran before their last reset (a reset of the CPU sets
        // its own count back to 0); -1 before the first reset of the timed steps.
        private static long s_instructionsBeforeReset;

        // Pinned again 2026-11-20 (all four): a REP string instruction now takes an interrupt
        // between two repetitions (80386 PRM, REP), and only finished instructions are counted,
        // so the runs reach their end on another instruction. Every frame hash is the same as
        // before; MINIX now needs 42 million instructions to its screen, not 41.
        private const string DosExpected =
            "instr=45000000 cycles=360262495 cs:eip=04B5:00001678 eax=00040100 ebx=00000000 ecx=000000F9 edx=0000007F esi=0000010D edi=000001FB ebp=00000000 esp=00000A84 frame=720x400:A58A1F2282C8A245";
        private const string Win311Expected =
            "instr=175800000 cycles=814649804 cs:eip=0487:00004F5A eax=000007B7 ebx=0000335F ecx=0000FD00 edx=00000400 esi=0000003F edi=00004000 ebp=00002004 esp=00001FFA frame=640x480:EDC9EE235C1CD628";
        private const string MinixExpected =
            "instr=42000000 cycles=176457074 cs:eip=0007:00002982 eax=0044002F ebx=0000DE5A ecx=00000024 edx=00000007 esi=0000DF20 edi=0000EBD2 ebp=0000EBB6 esp=0000EBB0 frame=720x400:273DBF2C10FC2D8D";
        // Pinned again 2026-11-19: the CD drive now reports one unit attention after a reset,
        // not two, so the first DIR D: no longer fails and no Retry key is typed. The run takes
        // a different path to the same Quake screen (the frame hash is the same as before).
        private const string QuakeExpected =
            "instr=262800000 cycles=801251533 cs:eip=00A7:00007069 eax=00CE93B4 ebx=00000005 ecx=00154717 edx=00000008 esi=00154710 edi=00000078 ebp=0015A286 esp=001191B0 frame=640x400:CFB88639F82D72F5";

        /// <summary>
        /// MS-DOS 6.22 boots from its hard disk to the C:\&gt; prompt, and runs 20 million
        /// instructions more at the prompt.
        /// </summary>
        [Test]
        [Explicit("speed measurement, about a minute; needs unittest-msdos-6.22-ami486.img in the PC/AT HardDisks folder")]
        public void Speed_DosBoot()
        {
            Workload("dos", "unittest-msdos-6.22-ami486.img", DosExpected, (PcAt486Cs4031Machine machine) =>
            {
                Wait(machine, "C:\\>", 400);
                RunMillions(machine, 20);
            });
        }

        /// <summary>
        /// MS-DOS 6.22 boots to its prompt, "win" starts Windows 3.11 in 386 enhanced mode, and
        /// 150 million instructions later Program Manager is on the screen.
        /// </summary>
        [Test]
        [Explicit("speed measurement, a few minutes; needs unittest-msdos-6.22-windows-3.11-ami486.img in the PC/AT HardDisks folder")]
        public void Speed_Windows311ToProgramManager()
        {
            Workload("win311", "unittest-msdos-6.22-windows-3.11-ami486.img", Win311Expected, (PcAt486Cs4031Machine machine) =>
            {
                Wait(machine, "C:\\>", 400);
                PcAtScoXenix386InstallTests.TypeText(machine, "win\r");
                RunMillions(machine, 150);
            });
        }

        /// <summary>
        /// MINIX 2.0.4 boots from its 64 MB hard disk to the login prompt (the disk's boot
        /// monitor starts MINIX by itself).
        /// </summary>
        [Test]
        [Explicit("speed measurement, a few minutes; needs unittest-minix-2.0.4-64MB.img in the PC/AT HardDisks folder")]
        public void Speed_MinixBoot()
        {
            Workload("minix", "unittest-minix-2.0.4-64MB.img", MinixExpected, (PcAt486Cs4031Machine machine) =>
            {
                Wait(machine, "login:", 1600);
            });
        }

        /// <summary>
        /// Quake shareware 1.01, the steps of
        /// <see cref="PcAtQuakeTests.QuakeShareware101_InstallsFromTheCd_AndRunsItsDemos"/> up to
        /// its start screen: the install from the CD, the restart from the hard disk, and Quake
        /// started until 100 million instructions after it switched to 320 x 200.
        /// </summary>
        [Test]
        [Explicit("speed measurement, many minutes; needs quake-shareware-1.01.iso, unittest-msdos-6.22-ami486.img and windows-95-oem-boot-cdrom.img in the PC/AT media folder")]
        public void Speed_QuakeToStartScreen()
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
                    new DiskImageFileToAdd("AUTOEXEC.BAT", Encoding.ASCII.GetBytes("@ECHO OFF\r\nSHSUCDX /D:FDCDX001\r\n")),
                });
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-speed-quake-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(hardDisk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", hardDisk);
            File.SetAttributes(copy, FileAttributes.Normal);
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
                Timed("quake", machine, QuakeExpected, () =>
                {
                    Reset(machine);
                    Wait(machine, "A:\\>", 400);
                    Type(machine, "DIR D:\r");
                    Wait(machine, "QUAKE_SW", 40);
                    Type(machine, "D:\r");
                    Wait(machine, "D:\\>", 40);
                    Type(machine, "CD \\QUAKE_SW\r");
                    Wait(machine, "D:\\QUAKE_SW>", 40);
                    Type(machine, "INSTALL\r");
                    Wait(machine, "Which drive to install to?", 100);
                    Type(machine, "C");
                    Wait(machine, "Enter directory name to copy into:", 40);
                    Type(machine, "\r");
                    Wait(machine, "Create it?", 40);
                    Type(machine, "Y");
                    Wait(machine, "ESC to exit", 400);
                    AmiCs4031Setup.Press(machine, HostKey.Escape);
                    Wait(machine, "Press any key to continue", 3000);
                    Type(machine, "\x03");
                    Wait(machine, "Terminate batch job (Y/N)?", 40);
                    Type(machine, "Y\r");
                    Wait(machine, ">", 40);
                    Type(machine, "COPY A:\\UDVD2.SYS C:\\\r");
                    Wait(machine, "1 file(s) copied", 40);
                    Type(machine, "COPY A:\\SHSUCDX.COM C:\\\r");
                    Wait(machine, "1 file(s) copied", 40);
                    Type(machine, "ECHO DEVICE=C:\\UDVD2.SYS /D:FDCDX001>>C:\\CONFIG.SYS\r");
                    Type(machine, "ECHO C:\\SHSUCDX /D:FDCDX001>>C:\\AUTOEXEC.BAT\r");
                    RunMillions(machine, 20);
                    machine.Unmount("floppy", 0);
                    Reset(machine);
                    Wait(machine, "C:\\>", 400);
                    Type(machine, "CD \\QUAKE_SW\r");
                    Wait(machine, "C:\\QUAKE_SW>", 40);
                    Type(machine, "QUAKE -condebug\r");
                    int toGraphics = 0;
                    while (toGraphics < 600 && FrameWidth(machine) != 640)
                    {
                        RunMillions(machine, 10);
                        toGraphics += 10;
                    }
                    Assert.That(machine.Video.Capabilities.Width, Is.EqualTo(640), "Quake's 320 x 200 mode within 600 million instructions");
                    RunMillions(machine, 100);
                });
            }
            finally
            {
                machine.Unmount("cdrom", 0);
                machine.UnmountHardDisk(0);
                machine.Dispose();
                File.Delete(copy);
            }
        }

        // Boots a copy of the named hard disk on a board whose BIOS setup has the disk's type,
        // runs the steps, and times them.
        private static void Workload(string name, string diskName, string expected, Action<PcAt486Cs4031Machine> steps)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", diskName);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-speed-" + name + "-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of " + image + " as C:");
                Timed(name, machine, expected, () =>
                {
                    Reset(machine);
                    steps(machine);
                });
            }
            finally
            {
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        // Runs the steps with a stopwatch, prints the speed, and compares the fingerprint after
        // them with the expected one (an empty expected only prints it).
        private static void Timed(string name, PcAt486Cs4031Machine machine, string expected, Action steps)
        {
            s_instructionsBeforeReset = -1;
            double cpuBefore = ThreadCpuSeconds();
            Stopwatch watch = Stopwatch.StartNew();
            steps();
            watch.Stop();
            double cpuSeconds = ThreadCpuSeconds() - cpuBefore;
            long instructions = s_instructionsBeforeReset + machine.Cpu80x86.TotalInstructionsExecuted;
            double seconds = watch.Elapsed.TotalSeconds;
            string fingerprint = Fingerprint(machine);
            TestContext.Out.WriteLine("[speed " + name + "] " + instructions.ToString("N0") + " instructions in "
                + seconds.ToString("F2") + " s = " + (instructions / seconds / 1e6).ToString("F2") + " million per second; "
                + cpuSeconds.ToString("F2") + " s of this thread's own processor time = "
                + (instructions / cpuSeconds / 1e6).ToString("F2") + " million per processor second");
            TestContext.Out.WriteLine("[speed " + name + "] fingerprint " + fingerprint);
            if (expected.Length != 0)
            {
                Assert.That(fingerprint, Is.EqualTo(expected), "the run must end in exactly the same state as before the change");
            }
        }

        // The instructions and clock cycles since the last CPU reset, the registers, and a hash of
        // the frame on the screen.
        private static string Fingerprint(PcAt486Cs4031Machine machine)
        {
            ref RetroCore.CPU.Intelx86.CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            uint[] frame = machine.Video.GetDisplayBuffer()!;
            int count = machine.Video.Capabilities.Width * machine.Video.Capabilities.Height;
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < count; i++)
            {
                hash = (hash ^ frame[i]) * 1099511628211UL;
            }
            return "instr=" + machine.Cpu80x86.TotalInstructionsExecuted
                + " cycles=" + machine.Cpu80x86.TotalCycles
                + " cs:eip=" + s.CS.ToString("X4") + ":" + s.EIP.ToString("X8")
                + " eax=" + s.EAX.ToString("X8") + " ebx=" + s.EBX.ToString("X8")
                + " ecx=" + s.ECX.ToString("X8") + " edx=" + s.EDX.ToString("X8")
                + " esi=" + s.ESI.ToString("X8") + " edi=" + s.EDI.ToString("X8")
                + " ebp=" + s.EBP.ToString("X8") + " esp=" + s.ESP.ToString("X8")
                + " frame=" + machine.Video.Capabilities.Width + "x" + machine.Video.Capabilities.Height + ":" + hash.ToString("X16");
        }

        // The processor time this thread has used, user and kernel, in seconds. Unlike the wall
        // clock it does not count time another program had the processor core, so it is the
        // steadier figure on a busy computer. Windows only; elsewhere it gives 0.
        private static double ThreadCpuSeconds()
        {
            if (!OperatingSystem.IsWindows())
            {
                return 0;
            }
            GetThreadTimes(GetCurrentThread(), out long _, out long _, out long kernel, out long user);
            return (kernel + user) / 1e7;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

        // Resets the machine, keeping the instructions the timed steps ran so far for the speed
        // figure. The first reset of the timed steps comes after the BIOS setup, which is not
        // timed, so that count is dropped.
        private static void Reset(PcAt486Cs4031Machine machine)
        {
            s_instructionsBeforeReset = s_instructionsBeforeReset < 0
                ? 0
                : s_instructionsBeforeReset + machine.Cpu80x86.TotalInstructionsExecuted;
            machine.Reset();
        }

        // Runs a million instructions at a time until the text is on the screen; fails when it
        // does not come.
        private static void Wait(PcAtMachineBase machine, string text, int millions)
        {
            string screen = string.Empty;
            for (int chunk = 0; chunk < millions; chunk++)
            {
                machine.Run(1_000_000);
                screen = PcAtScoXenix386InstallTests.ReadScreen(machine);
                if (screen.Contains(text))
                {
                    return;
                }
            }
            Assert.Fail("\"" + text + "\" did not appear in " + millions + " million instructions. Screen:\n" + screen);
        }

        private static void RunMillions(PcAtMachineBase machine, int millions)
        {
            for (int i = 0; i < millions; i++)
            {
                machine.Run(1_000_000);
            }
        }

        private static void Type(PcAtMachineBase machine, string keys)
        {
            PcAtScoXenix386InstallTests.TypeText(machine, keys);
        }

        // Draws the frame on the screen and returns its width in dots.
        private static int FrameWidth(PcAtMachineBase machine)
        {
            machine.Video.GetDisplayBuffer();
            return machine.Video.Capabilities.Width;
        }
    }
}
