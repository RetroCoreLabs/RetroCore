//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// MINIX 2.0.4 boots on the 386 PC/AT, from the floppy and from the IDE hard disk, to its
    /// <c>login:</c> prompt on the text page.
    /// </summary>
    /// <remarks>
    /// <para>The images are David Given's unofficial "Minix QD" build (github.com/davidgiven/minix2,
    /// release v1): <c>combo-1440kB.img</c> (root and /usr on one 1.44 MB floppy) and
    /// <c>hd-64MB.img</c>, both MINIX 2.0.4 with its own boot monitor. They are not in the
    /// repository; the tests read them from the PC/AT media folders as
    /// <c>Disks/minix-2.0.4-1440kB.img</c> and <c>HardDisks/unittest-minix-2.0.4-64MB.img</c>, and fail
    /// (never skip) when they are not there.</para>
    /// <para>MINIX runs its own drivers for the floppy controller, DMA, IDE, keyboard
    /// controller, timer and interrupt controllers, so this is a far wider check of the
    /// machine than a DOS boot, which leaves most of that to the BIOS.</para>
    /// <para>Explicit: an OS boot runs for minutes. Run by name.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtMinixBootTests
    {
        private const string FloppyName = "minix-2.0.4-1440kB.img";
        private const string HardDiskName = "unittest-minix-2.0.4-64MB.img";

        /// <summary>
        /// MINIX 2.0.4 boots from the 1.44 MB floppy in A: to <c>login:</c>.
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Minix_BootsFromTheFloppy_ToLogin()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt386Machine machine = NewMachineWithBios();
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True, "mount the MINIX floppy in A:");
            BootToLogin(machine, "floppy", 400, "minix-2.0.4");
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 1.44 MB floppy in A: to <c>login:</c> on the 486 PC/AT,
        /// with its default BIOS (the Bochs BIOS).
        /// </summary>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Minix_BootsFromTheFloppy_ToLogin_On486()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt486Machine machine = PcAtTestBios.New486(PcAtTestBios.Bochs);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True, "mount the MINIX floppy in A:");
            BootToLogin(machine, "floppy");
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 1.44 MB floppy in A: to <c>login:</c> on the 80286 PC/AT,
        /// with its default 4096 KB above 1 MB.
        /// </summary>
        /// <remarks>
        /// MINIX runs on the 286 in 16-bit protected mode. The floppy copies its 1440 KB root
        /// file system into a RAM disk, which fits in the 4 MB above 1 MB.
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Minix_BootsFromTheFloppy_ToLogin_On286()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            Assert.That(machine.ExtendedRamKb, Is.EqualTo(4096), "the 286 default");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True, "mount the MINIX floppy in A:");
            // A longer run than the other boots: on a 6 MHz 286 MINIX's floppy driver needs about
            // 2.5 ms from the end of one sector to its next READ command (7 result bytes, the DMA
            // set-up, 9 command bytes), the gap to the next sector is 1.28 ms, so each 512-byte
            // sector waits one turn and the 1440 KB RAM disk takes about 10 minutes of machine
            // time (measured 2026-11-09, Diagnose_Minix_RamDiskLoadStop(286)).
            BootToLogin(machine, "floppy", 1200);
        }

        /// <summary>
        /// On an 80286 PC/AT with only 1024 KB above 1 MB, the MINIX floppy starts the kernel in
        /// 16-bit protected mode, then MINIX stops with "Not enough memory for RAM disk", as a
        /// real AT with that memory does.
        /// </summary>
        /// <remarks>
        /// <para>The floppy copies its whole 1440 KB root file system (superblock: 1440 one-KB
        /// zones) into a RAM disk, and MINIX needs one free memory block that big
        /// (kernel/memory.c, MIOCRAMSIZE). With <c>ext-ram=1024</c> the 286 has 640 KB below
        /// 1 MB and 1024 KB above it, so no block fits and the panic is the correct result.</para>
        /// <para>Regression guard for the SIDT fix (2026-11-02): before it, the 80286 stored
        /// 0x00 in the 6th byte of SIDT, MINIX's getprocessor() took it for a 386, ran a 32-bit
        /// PUSHFD, and the machine looped on the invalid-opcode exception with a blank screen
        /// before the kernel ever started.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for a minute; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Minix_Floppy_On286_StartsTheKernel_ThenRunsOutOfMemoryForTheRamDisk()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.ConfigureFromArgs(new[] { "--ext-ram=1024" });
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True, "mount the MINIX floppy in A:");
            machine.Reset();
            string screen = string.Empty;
            bool started = false;
            bool panic = false;
            for (int c = 0; c < 40 && !panic; c++)
            {
                machine.Run(4_000_000);
                screen = ReadTextPage(machine);
                if (!started && screen.Contains("Start Minix"))
                {
                    ((IInputMachine)machine).TextInput('=');
                    started = true;
                }
                panic = screen.Contains("Not enough memory for RAM disk");
            }
            Assert.That(screen, Does.Contain("Executing in 16-bit protected mode"), "the MINIX kernel must start on the 286. Screen:\n" + screen);
            Assert.That(panic, Is.True, "MINIX must stop with its RAM-disk panic. Screen:\n" + screen);
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 64 MB IDE hard disk to <c>login:</c> on the 80286 PC/AT.
        /// </summary>
        /// <remarks>
        /// The hard disk runs its root file system from the disk, so it needs no RAM disk; it
        /// booted to login here with 1024 KB above 1 MB too (measured 2026-11-02, before the
        /// default became 4096 KB).
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX hard-disk image in the PC/AT HardDisks folder")]
        public void Minix_BootsFromTheHardDisk_ToLogin_On286()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", HardDiskName);
            Assert.That(File.Exists(image), Is.True, "The MINIX hard-disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-hd-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            try
            {
                PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the MINIX hard disk on IDE unit 0");
                BootToLogin(machine, "harddisk");
                machine.UnmountHardDisk(0);
            }
            finally
            {
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 64 MB IDE hard disk to <c>login:</c> on the 486 PC/AT, with
        /// its default BIOS (the Bochs BIOS).
        /// </summary>
        /// <remarks>
        /// Known to stop at the mount today: the Bochs BIOS has no fixed-disk table, so a disk
        /// over 62 MB is refused (BUGS.md, "PC/AT, hard disk bigger than every drive type").
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX hard-disk image in the PC/AT HardDisks folder")]
        public void Minix_BootsFromTheHardDisk_ToLogin_On486()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", HardDiskName);
            Assert.That(File.Exists(image), Is.True, "The MINIX hard-disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-hd-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            try
            {
                PcAt486Machine machine = PcAtTestBios.New486(PcAtTestBios.Bochs);
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the MINIX hard disk on IDE unit 0");
                BootToLogin(machine, "harddisk");
                machine.UnmountHardDisk(0);
            }
            finally
            {
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 64 MB IDE hard disk to <c>login:</c> on the 486 board
        /// (CS4031 chipset, AMI BIOS), with Hard Disk C: set in the BIOS setup to the drive type
        /// the mount chose from that BIOS's table.
        /// </summary>
        [Test]
        [Explicit("BIOS setup and an OS boot, runs for minutes; needs the MINIX hard-disk image in the PC/AT HardDisks folder")]
        public void Minix_BootsFromTheHardDisk_ToLogin_OnAmi486Board()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", HardDiskName);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-hd-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the MINIX hard disk on IDE unit 0");
                BootToLogin(machine, "harddisk");
                machine.UnmountHardDisk(0);
            }
            finally
            {
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 64 MB IDE hard disk, with no floppy in A:, to <c>login:</c>.
        /// </summary>
        /// <remarks>
        /// A temporary copy of the image is booted, so the image in the media folder is never
        /// written to.
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX hard-disk image in the PC/AT HardDisks folder")]
        public void Minix_BootsFromTheHardDisk_ToLogin()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", HardDiskName);
            Assert.That(File.Exists(image), Is.True, "The MINIX hard-disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-hd-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            try
            {
                PcAt386Machine machine = NewMachineWithBios();
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the MINIX hard disk on IDE unit 0");
                BootToLogin(machine, "harddisk", 400, "minix-2.0.4");
                machine.UnmountHardDisk(0);
            }
            finally
            {
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// MINIX 2.0.4 boots from the 64 MB IDE hard disk; root logs in on the console and turns
        /// on logins on COM1 (MINIX names it tty00); COM1's terminal (tty0) then gets the login
        /// prompt, and the name typed there is answered with the password prompt - both ways of
        /// the serial line work.
        /// </summary>
        /// <remarks>
        /// <para>Logins on a line come from its entry in <c>/etc/ttytab</c>: a line with a program
        /// (getty) in the third column gets one, and <c>init</c> reads the file again on a hang-up
        /// signal (<c>kill -1 1</c>) - MINIX manual pages ttytab(5) and init(8). The test adds a
        /// <c>tty00</c> line with getty and sends that signal.</para>
        /// <para>The test is the terminal: it reads what the port sends and types into it, the
        /// same as the terminal tab. COM1 is set to <c>terminal</c> (the default).</para>
        /// <para>Measured 2026-11-06: on tty00 login asks root for a password (on the console it
        /// did not), and an empty password gives "Login incorrect". The test stops at the password
        /// prompt: whether MINIX lets root in without a password on a serial line is its own
        /// rule, not something the serial port decides.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot, runs for minutes; needs the MINIX hard-disk image in the PC/AT HardDisks folder")]
        public void Minix_HardDisk_GetsALoginPromptOnASerialTerminal()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", HardDiskName);
            Assert.That(File.Exists(image), Is.True, "The MINIX hard-disk image must be at " + image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-minix-serial-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            PcAt386Machine machine = NewMachineWithBios();
            SerialTerminal terminal = new SerialTerminal(machine.Consoles[0]);
            StringBuilder log = new StringBuilder();
            try
            {
                Assert.That(machine.SerialConnectionOf(0), Is.EqualTo("terminal"));
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount the MINIX hard disk on IDE unit 0");
                BootToLogin(machine, "harddisk");

                TypeOnConsole(machine, "root\r");
                WaitOnConsole(machine, "#", 100, log);
                TypeOnConsole(machine, "echo 'tty00 vt100 getty' >> /etc/ttytab\r");
                TypeOnConsole(machine, "kill -1 1\r");

                terminal.WaitFor(machine, "login:", 300, log);
                terminal.Type(machine, "root\r");
                terminal.WaitFor(machine, "Password:", 100, log);
            }
            finally
            {
                log.Append("---- console:\n").Append(ReadTextPage(machine));
                log.Append("---- everything COM1 sent:\n").Append(terminal.Text);
                string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-serial.txt");
                try { File.WriteAllText(file, log.ToString()); } catch (IOException) { }
                TestContext.Progress.WriteLine("log: " + file);
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Diagnostic: boots the MINIX floppy on the 80286 to where the screen goes blank after
        /// POST, then reports where the BIOS loops and what the floppy controller saw.
        /// </summary>
        /// <remarks>
        /// Measured 2026-11-02: the Award 286 BIOS passes POST, the screen goes blank, and the
        /// CPU stays at F000:EF70-EFC0 with nothing from MINIX ever shown. This says what that
        /// loop is and what disk traffic came before it.
        /// </remarks>
        [Test]
        [Explicit("diagnostic; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Diagnose_Minix_286_FloppyStop()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True);
            int fdcCount = 0;
            int dmaCount = 0;
            string[] ring = new string[300];
            int ringNext = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                bool fdc = port >= 0x3F0 && port <= 0x3F7;
                bool dma = port <= 0x0F || (port >= 0x80 && port <= 0x8F);
                if (!fdc && !dma)
                {
                    return;
                }
                if (fdc) { fdcCount++; } else { dmaCount++; }
                ring[ringNext % ring.Length] = (isWrite ? "OUT " : "IN  ") + port.ToString("X3") + (isWrite ? " <= " : " => ")
                    + value.ToString("X2") + " @" + machine.Cpu80x86.Registers.State.CS.ToString("X4") + ':'
                    + machine.Cpu80x86.Registers.State.IP.ToString("X4");
                ringNext++;
            };
            machine.Reset();
            long total = 0;
            for (int c = 0; c < 10; c++)
            {
                total += machine.Run(4_000_000);
            }

            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            StringBuilder r = new StringBuilder();
            r.Append("instructions=").Append(total).Append(" CS:IP=").Append(st.CS.ToString("X4")).Append(':').Append(st.IP.ToString("X4"))
             .Append(" AX=").Append(st.AX.ToString("X4")).Append(" BX=").Append(st.BX.ToString("X4"))
             .Append(" CX=").Append(st.CX.ToString("X4")).Append(" DX=").Append(st.DX.ToString("X4"))
             .Append(" SI=").Append(st.SI.ToString("X4")).Append(" DI=").Append(st.DI.ToString("X4"))
             .Append(" DS=").Append(st.DS.ToString("X4")).Append(" ES=").Append(st.ES.ToString("X4"))
             .Append(" SS:SP=").Append(st.SS.ToString("X4")).Append(':').Append(st.SP.ToString("X4"))
             .Append(" BP=").Append(st.BP.ToString("X4")).Append('\n');

            // Every CS:IP the loop passes in 4000 instructions, in order of first sight.
            r.Append("loop addresses (first 4000 instructions):\n ");
            Dictionary<uint, int> seen = new Dictionary<uint, int>();
            List<uint> order = new List<uint>();
            for (int i = 0; i < 4000; i++)
            {
                uint at = ((uint)st.CS << 16) | st.IP;
                if (!seen.ContainsKey(at)) { seen[at] = 0; order.Add(at); }
                seen[at]++;
                machine.Cpu80x86.ExecuteOne();
            }
            for (int i = 0; i < order.Count && i < 120; i++)
            {
                r.Append(' ').Append((order[i] >> 16).ToString("X4")).Append(':').Append((order[i] & 0xFFFF).ToString("X4"))
                 .Append('x').Append(seen[order[i]]);
            }
            r.Append('\n');

            uint ss = (uint)st.SS << 4;
            r.Append("stack from SS:SP, 32 words:\n ");
            for (uint w = 0; w < 64; w += 2)
            {
                uint a = ss + (uint)((st.SP + w) & 0xFFFF);
                r.Append(' ').Append((machine.Bus.ReadMemory(a) | (machine.Bus.ReadMemory(a + 1) << 8)).ToString("X4"));
            }
            r.Append('\n');
            r.Append("BIOS floppy data 0x43E-0x44F and 0x48B-0x497:\n ");
            for (uint a = 0x43E; a < 0x450; a++) { r.Append(' ').Append(machine.Bus.ReadMemory(a).ToString("X2")); }
            r.Append("\n ");
            for (uint a = 0x48B; a < 0x498; a++) { r.Append(' ').Append(machine.Bus.ReadMemory(a).ToString("X2")); }
            r.Append('\n');
            r.Append("CMOS 0x10 floppy types=").Append(machine.Rtc.ReadRegisterDirect(0x10).ToString("X2"))
             .Append(" 0x14 equipment=").Append(machine.Rtc.ReadRegisterDirect(0x14).ToString("X2")).Append('\n');
            r.Append("boot sector at 0000:7C00, first 32 bytes:\n ");
            for (uint a = 0x7C00; a < 0x7C20; a++) { r.Append(' ').Append(machine.Bus.ReadMemory(a).ToString("X2")); }
            r.Append('\n');
            // The MINIX code the BIOS's unexpected-interrupt handler keeps returning to.
            r.Append("code at 1002:4240-1002:42C0 (linear 10260):\n");
            for (uint a = 0x10020u + 0x4240u; a < 0x10020u + 0x42C0u; a += 16)
            {
                r.Append("  ").Append((a - 0x10020u).ToString("X4")).Append(':');
                for (uint b = 0; b < 16; b++) { r.Append(' ').Append(machine.Bus.ReadMemory(a + b).ToString("X2")); }
                r.Append('\n');
            }
            r.Append("interrupt vectors 00-1F (segment:offset):\n");
            for (uint v = 0; v < 0x20; v++)
            {
                uint a = v * 4;
                r.Append("  ").Append(v.ToString("X2")).Append('=')
                 .Append((machine.Bus.ReadMemory(a + 2) | (machine.Bus.ReadMemory(a + 3) << 8)).ToString("X4")).Append(':')
                 .Append((machine.Bus.ReadMemory(a) | (machine.Bus.ReadMemory(a + 1) << 8)).ToString("X4"));
                if ((v & 7) == 7) { r.Append('\n'); }
            }
            r.Append("BIOS code F000:EF00-F000:F000:\n");
            for (uint a = 0xFEF00; a < 0xFF000; a += 16)
            {
                r.Append("  ").Append((a - 0xF0000).ToString("X4")).Append(':');
                for (uint b = 0; b < 16; b++) { r.Append(' ').Append(machine.Bus.ReadMemory(a + b).ToString("X2")); }
                r.Append('\n');
            }
            r.Append("floppy controller accesses=").Append(fdcCount).Append(" DMA accesses=").Append(dmaCount).Append(", last ")
             .Append(ring.Length).Append(":\n");
            int start = ringNext > ring.Length ? ringNext - ring.Length : 0;
            for (int i = start; i < ringNext; i++)
            {
                r.Append("  ").Append(ring[i % ring.Length]).Append('\n');
            }
            string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-286-diagnose.txt");
            try { File.WriteAllText(file, r.ToString()); } catch (IOException) { }
            TestContext.Progress.WriteLine(r.ToString());
            Assert.Pass("report: " + file);
        }

        /// <summary>
        /// Diagnostic: boots MINIX from the floppy to where it stops, then records every I/O
        /// access for 2 M instructions, the code bytes round the CPU and its registers.
        /// </summary>
        /// <remarks>
        /// Measured 2026-11-02: after = at the boot monitor the kernel clears the screen and the
        /// CPU stays in a loop at 0030:00000B2C-B56 with nothing printed. This says what the
        /// loop is waiting on.
        /// </remarks>
        [Test]
        [Explicit("diagnostic; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Diagnose_Minix_FloppyStop()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt386Machine machine = NewMachineWithBios();
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True);
            machine.Reset();
            bool started = false;
            long total = 0;
            for (int c = 0; c < 40; c++)
            {
                total += machine.Run(4_000_000);
                if (!started && ReadTextPage(machine).Contains("Start Minix"))
                {
                    ((IInputMachine)machine).TextInput('=');
                    started = true;
                }
            }

            int[] reads = new int[65536];
            int[] writes = new int[65536];
            byte[] lastRead = new byte[65536];
            byte[] lastWrite = new byte[65536];
            StringBuilder first = new StringBuilder();
            int firstCount = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (isWrite) { writes[port]++; lastWrite[port] = value; }
                else { reads[port]++; lastRead[port] = value; }
                if (firstCount < 60)
                {
                    first.Append("  ").Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X3"))
                         .Append(isWrite ? " <= " : " => ").Append(value.ToString("X2")).Append(' ').Append(dev).Append('\n');
                    firstCount++;
                }
            };
            total += machine.Run(2_000_000);

            StringBuilder r = new StringBuilder();
            r.Append("instructions=").Append(total).Append(" CS:EIP=").Append(machine.Cpu80x86.Registers.State.CS.ToString("X4"))
             .Append(':').Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8"))
             .Append(" linear=").Append(machine.Cpu80x86.LinearPC.ToString("X8")).Append('\n');
            r.Append("EAX=").Append(machine.Cpu80x86.Registers.State.EAX.ToString("X8"))
             .Append(" EBX=").Append(machine.Cpu80x86.Registers.State.EBX.ToString("X8"))
             .Append(" ECX=").Append(machine.Cpu80x86.Registers.State.ECX.ToString("X8"))
             .Append(" EDX=").Append(machine.Cpu80x86.Registers.State.EDX.ToString("X8"))
             .Append(" ESI=").Append(machine.Cpu80x86.Registers.State.ESI.ToString("X8"))
             .Append(" EDI=").Append(machine.Cpu80x86.Registers.State.EDI.ToString("X8"))
             .Append(" ESP=").Append(machine.Cpu80x86.Registers.State.ESP.ToString("X8"))
             .Append(" EBP=").Append(machine.Cpu80x86.Registers.State.EBP.ToString("X8")).Append('\n');
            r.Append("I/O in 2 M instructions (port: reads/last value, writes/last value):\n");
            for (int p = 0; p < 65536; p++)
            {
                if (reads[p] + writes[p] > 0)
                {
                    r.Append("  ").Append(p.ToString("X3")).Append(": in ").Append(reads[p]).Append('/').Append(lastRead[p].ToString("X2"))
                     .Append("  out ").Append(writes[p]).Append('/').Append(lastWrite[p].ToString("X2")).Append('\n');
                }
            }
            r.Append("first accesses:\n").Append(first);
            // The BIOS data area bytes MINIX's console reads (scr_init in kernel/console.c):
            // 0x449 mode, 0x44A columns, 0x463 CRT port, 0x484 rows - 1, 0x485 font lines.
            r.Append("BIOS data 0x440-0x48F:\n");
            for (uint a = 0x440; a < 0x490; a += 16)
            {
                r.Append("  ").Append(a.ToString("X3")).Append(':');
                for (uint b = 0; b < 16; b++)
                {
                    r.Append(' ').Append(machine.Bus.ReadMemory(a + b).ToString("X2"));
                }
                r.Append('\n');
            }

            // DS's base from its GDT descriptor, then the words the loop reads at DS:B550-B557.
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            uint desc = st.GdtrBase + (uint)(st.DS & ~7);
            uint dsBase = (uint)(machine.Bus.ReadMemory(desc + 2) | (machine.Bus.ReadMemory(desc + 3) << 8)
                | (machine.Bus.ReadMemory(desc + 4) << 16) | (machine.Bus.ReadMemory(desc + 7) << 24));
            r.Append("DS=").Append(st.DS.ToString("X4")).Append(" base=").Append(dsBase.ToString("X8"))
             .Append(" ES=").Append(st.ES.ToString("X4")).Append('\n');
            for (uint off = 0xB550; off < 0xB558; off += 2)
            {
                r.Append("  DS:").Append(off.ToString("X4")).Append(" = ")
                 .Append((machine.Bus.ReadMemory(dsBase + off) | (machine.Bus.ReadMemory(dsBase + off + 1) << 8)).ToString("X4")).Append('\n');
            }

            // The loop's registers each time it passes its top (EIP 0B27), for 3000 instructions.
            r.Append("each pass at 0B27 (EDX words left, EDI position, ESI source):\n");
            int passes = 0;
            for (int i = 0; i < 3000 && passes < 25; i++)
            {
                machine.Cpu80x86.ExecuteOne();
                if (st.CS == 0x30 && st.EIP == 0x0B27)
                {
                    r.Append("  EDX=").Append(st.EDX.ToString("X8")).Append(" EDI=").Append(st.EDI.ToString("X8"))
                     .Append(" ESI=").Append(st.ESI.ToString("X8")).Append(" ESP=").Append(st.ESP.ToString("X8")).Append('\n');
                    passes++;
                }
            }

            uint pc = machine.Cpu80x86.LinearPC;
            uint from = (pc & ~0xFu) - 0x40;
            r.Append("code from linear ").Append(from.ToString("X8")).Append(":\n");
            for (uint a = from; a < from + 0x80; a += 16)
            {
                r.Append("  ").Append(a.ToString("X8")).Append(':');
                for (uint b = 0; b < 16; b++)
                {
                    r.Append(' ').Append(machine.Bus.ReadMemory(a + b).ToString("X2"));
                }
                r.Append('\n');
            }
            string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-diagnose.txt");
            try { File.WriteAllText(file, r.ToString()); } catch (IOException) { }
            TestContext.Progress.WriteLine(r.ToString());
            Assert.Pass("report: " + file);
        }

        /// <summary>
        /// Diagnostic: boots MINIX from the floppy on the 386, keeps the last floppy controller,
        /// DMA and interrupt controller accesses while the RAM disk loads, and writes them out
        /// when the "Loaded:" count stops moving.
        /// </summary>
        /// <remarks>
        /// Measured 2026-11-09: since the chips move by CPU cycles, the load crawled on the 386
        /// (DTK BIOS) and on the 486 CS4031 board (AMI BIOS), one disk turn per sector; with the
        /// 386 and 486 counts from Intel's manuals it reaches login again. On the 6 MHz 286 the
        /// driver still misses the next sector and waits one turn for each (BUGS.md "PC/AT
        /// floppy, the gap after a sector on a 1.44 MB disk"). The report says what the floppy driver last
        /// asked for and what came back, with the time of each access; it goes to
        /// retrocore-minix-ramdisk-CPU.txt in the temp folder.
        /// </remarks>
        /// <param name="cpu">
        /// 286 for the 80286 PC/AT with the Award BIOS, 386 for the 80386 PC/AT with its BIOS.
        /// </param>
        [TestCase(386)]
        [TestCase(286)]
        [Explicit("diagnostic; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Diagnose_Minix_RamDiskLoadStop(int cpu)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAtMachineBase machine = cpu == 286 ? PcAtTestBios.New286(PcAtTestBios.Award286) : NewMachineWithBios();
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True);
            machine.Reset();

            const int RingSize = 3000;
            string[] ring = new string[RingSize];
            int ringNext = 0;
            long ringTotal = 0;
            long total = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                bool fdc = port >= 0x3F0 && port <= 0x3F7;
                bool dma = port <= 0x0F || port == 0x81;
                bool pic = port == 0x20 || port == 0x21 || port == 0xA0 || port == 0xA1;
                if (!fdc && !dma && !pic) return;
                RetroCore.CPU.Intelx86.CpuState8086 st = machine.Cpu80x86.Registers.State;
                double ms = machine.DeviceScheduler!.CurrentTick / (machine.CpuClockHz / 1000.0);
                ring[ringNext] = ms.ToString("F3") + " ms #" + st.TotalInstructionsExecuted + " " + (isWrite ? "OUT " : "IN  ") + port.ToString("X3")
                    + (isWrite ? " <= " : " => ") + value.ToString("X2") + " @" + st.CS.ToString("X4") + ":" + st.EIP.ToString("X8");
                ringNext = (ringNext + 1) % RingSize;
                ringTotal++;
            };

            bool started = false;
            string lastLoaded = string.Empty;
            long lastChange = 0;
            StringBuilder progress = new StringBuilder();
            for (int c = 0; c < 400; c++)
            {
                total += machine.Run(4_000_000);
                string screen = ReadTextPage(machine);
                if (!started && screen.Contains("Start Minix"))
                {
                    ((IInputMachine)machine).TextInput('=');
                    started = true;
                }
                int at = screen.IndexOf("Loaded:", System.StringComparison.Ordinal);
                string loaded = at < 0 ? string.Empty : screen.Substring(at, Math.Min(16, screen.Length - at));
                if (loaded != lastLoaded)
                {
                    progress.Append(total).Append(' ').Append(loaded).Append('\n');
                    lastLoaded = loaded;
                    lastChange = total;
                }
                if (loaded.Length > 0 && total - lastChange > 100_000_000) break;
                // Enough to see a few tracks load: the report is about the time each read takes.
                if (loaded.Contains(" 17K")) break;
                if (screen.Contains("login:")) break;
            }

            StringBuilder r = new StringBuilder();
            r.Append("instructions=").Append(total).Append(" state=").Append(machine.RunState).Append('\n');
            r.Append("progress:\n").Append(progress);
            r.Append("last ").Append(Math.Min(RingSize, ringTotal)).Append(" of ").Append(ringTotal).Append(" FDC/DMA/PIC accesses:\n");
            for (int i = 0; i < RingSize; i++)
            {
                string line = ring[(ringNext + i) % RingSize];
                if (line != null) r.Append("  ").Append(line).Append('\n');
            }
            long before = ringTotal;
            total += machine.Run(20_000_000);
            r.Append("in the next 20 M instructions: ").Append(ringTotal - before).Append(" more accesses; CS:EIP=")
             .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
             .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8"))
             .Append(" IF=").Append(machine.Cpu80x86.Registers.State.IF).Append('\n');
            string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-ramdisk-" + cpu + ".txt");
            try { File.WriteAllText(file, r.ToString()); } catch (IOException) { }
            TestContext.Progress.WriteLine("report: " + file);
            Assert.Pass("report: " + file);
        }

        /// <summary>
        /// Diagnostic: steps the CPU one instruction at a time from the = key press and records
        /// every change to MINIX's video variables (linear 0x1B550-0x1B557: kernel DS base
        /// 0x10000 plus the offsets the screen-copy loop reads), up to the first pass of that loop.
        /// </summary>
        [Test]
        [Explicit("diagnostic; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void Diagnose_Minix_VideoVariables()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", FloppyName);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt386Machine machine = NewMachineWithBios();
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), FloppyName), Is.True);
            machine.Reset();
            long total = 0;
            for (int c = 0; c < 10 && !ReadTextPage(machine).Contains("Start Minix"); c++)
            {
                total += machine.Run(1_000_000);
            }
            Assert.That(ReadTextPage(machine), Does.Contain("Start Minix"), "the boot monitor menu");
            ((IInputMachine)machine).TextInput('=');

            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            StringBuilder r = new StringBuilder();
            ulong last = ReadQword(machine, 0x1B550);
            r.Append("start at ").Append(total).Append(": 0x1B550 = ").Append(last.ToString("X16")).Append('\n');
            bool inProtected = false;
            long steps = 0;
            int changes = 0;
            RetroCore.CPU.Intelx86.CpuState8086 before = st;
            int gpReports = 0;
            for (; steps < 40_000_000; steps++)
            {
                ushort cs = st.CS;
                uint eip = st.EIP;
                before = st;
                machine.Run(1);   // one instruction with the devices (ExecuteOne alone leaves the FDC and timer still)
                if (!inProtected && st.CS == 0x30)
                {
                    inProtected = true;
                    r.Append("step ").Append(steps).Append(": first in CS 0030, from ").Append(cs.ToString("X4")).Append(':').Append(eip.ToString("X8")).Append('\n');
                }

                // Arrival at the general protection handler (IDT gate 13): report the state one
                // instruction before, which is the instruction that faulted.
                if (inProtected && gpReports < 3 && (st.CR0 & 1) != 0)
                {
                    uint gate = st.IdtrBase + 13 * 8;
                    uint handlerOff = ReadWord(machine, gate) | (ReadWord(machine, gate + 6) << 16);
                    uint handlerSel = ReadWord(machine, gate + 2);
                    if (st.CS == handlerSel && st.EIP == handlerOff && !(before.CS == handlerSel && before.EIP == handlerOff))
                    {
                        gpReports++;
                        r.Append("step ").Append(steps).Append(": entered the #GP handler ").Append(handlerSel.ToString("X4")).Append(':').Append(handlerOff.ToString("X8"))
                         .Append(" from ").Append(before.CS.ToString("X4")).Append(':').Append(before.EIP.ToString("X8")).Append('\n');
                        r.Append("   before: EAX=").Append(before.EAX.ToString("X8")).Append(" EBX=").Append(before.EBX.ToString("X8"))
                         .Append(" ECX=").Append(before.ECX.ToString("X8")).Append(" EDX=").Append(before.EDX.ToString("X8"))
                         .Append(" ESI=").Append(before.ESI.ToString("X8")).Append(" EDI=").Append(before.EDI.ToString("X8"))
                         .Append(" EBP=").Append(before.EBP.ToString("X8")).Append(" ESP=").Append(before.ESP.ToString("X8")).Append('\n');
                        r.Append("   before: DS=").Append(before.DS.ToString("X4")).Append(" ES=").Append(before.ES.ToString("X4"))
                         .Append(" SS=").Append(before.SS.ToString("X4")).Append(" FS=").Append(before.FS.ToString("X4"))
                         .Append(" GS=").Append(before.GS.ToString("X4")).Append(" EFLAGS=").Append(before.EFLAGS.ToString("X8"))
                         .Append(" CR0=").Append(before.CR0.ToString("X8")).Append(" GDT=").Append(before.GdtrBase.ToString("X8")).Append('/').Append(before.GdtrLimit.ToString("X4"))
                         .Append(" LDT=").Append(before.LdtrSelector.ToString("X4")).Append(" TR=").Append(before.TrSelector.ToString("X4")).Append('\n');
                        uint csDesc = before.GdtrBase + (uint)(before.CS & ~7);
                        uint csBase = ReadWord(machine, csDesc + 2) | ((uint)machine.Bus.ReadMemory(csDesc + 4) << 16) | ((uint)machine.Bus.ReadMemory(csDesc + 7) << 24);
                        r.Append("   code at ").Append((csBase + before.EIP).ToString("X8")).Append(':');
                        for (uint k = 0; k < 16; k++)
                        {
                            r.Append(' ').Append(machine.Bus.ReadMemory(csBase + before.EIP + k).ToString("X2"));
                        }
                        r.Append("\n   stack now (error code, EIP, CS, EFLAGS):");
                        uint ssDesc = st.GdtrBase + (uint)(st.SS & ~7);
                        uint ssBase = ReadWord(machine, ssDesc + 2) | ((uint)machine.Bus.ReadMemory(ssDesc + 4) << 16) | ((uint)machine.Bus.ReadMemory(ssDesc + 7) << 24);
                        for (uint k = 0; k < 16; k += 2)
                        {
                            r.Append(' ').Append(ReadWord(machine, ssBase + (st.ESP & 0xFFFF) + k).ToString("X4"));
                        }
                        uint popSs = ReadWord(machine, before.GdtrBase + (uint)(before.SS & ~7) + 2) | ((uint)machine.Bus.ReadMemory(before.GdtrBase + (uint)(before.SS & ~7) + 4) << 16);
                        r.Append("\n   words at the old SS:SP (what POP ES takes first):");
                        for (uint k = 0; k < 8; k += 2)
                        {
                            r.Append(' ').Append(ReadWord(machine, popSs + (before.ESP & 0xFFFF) + k).ToString("X4"));
                        }
                        r.Append("\n   LDTR cached: base=").Append(before.LdtrBase.ToString("X8")).Append(" limit=").Append(before.LdtrLimit.ToString("X8"))
                         .Append("\n   GDT entry ").Append((before.LdtrSelector & ~7).ToString("X2")).Append(':');
                        for (uint j = 0; j < 8; j++)
                        {
                            r.Append(' ').Append(machine.Bus.ReadMemory(before.GdtrBase + (uint)(before.LdtrSelector & ~7) + j).ToString("X2"));
                        }
                        r.Append("\n   LDT at the cached base:");
                        for (uint k = 0; k < 0x20; k += 8)
                        {
                            r.Append("\n     ").Append(k.ToString("X2")).Append(':');
                            for (uint j = 0; j < 8; j++)
                            {
                                r.Append(' ').Append(machine.Bus.ReadMemory(before.LdtrBase + k + j).ToString("X2"));
                            }
                        }
                        r.Append("\n   GDT:");
                        for (uint k = 0; k < (uint)before.GdtrLimit + 1 && k < 0x60; k += 8)
                        {
                            r.Append("\n     ").Append(k.ToString("X2")).Append(':');
                            for (uint j = 0; j < 8; j++)
                            {
                                r.Append(' ').Append(machine.Bus.ReadMemory(before.GdtrBase + k + j).ToString("X2"));
                            }
                        }
                        r.Append('\n');
                    }
                }
                ulong now = ReadQword(machine, 0x1B550);
                if (now != last && changes < 40)
                {
                    r.Append("step ").Append(steps).Append(": ").Append(cs.ToString("X4")).Append(':').Append(eip.ToString("X8"))
                     .Append(" wrote 0x1B550 = ").Append(now.ToString("X16")).Append('\n');
                    last = now;
                    changes++;
                }
                if (st.CS == 0x30 && st.EIP == 0x0B28 && (st.EDX & 0xFFFF) != 0)
                {
                    // Walk the BP chain: each frame's return address and first four arguments,
                    // and the text an argument points at, if any (kernel DS base 0x10000).
                    uint bp = st.EBP & 0xFFFF;
                    for (int f = 0; f < 10 && bp != 0; f++)
                    {
                        uint fa = 0x10000u + bp;
                        uint next = ReadWord(machine, fa);
                        r.Append("  frame bp=").Append(bp.ToString("X4")).Append(" ret=").Append(ReadWord(machine, fa + 2).ToString("X4")).Append(" args:");
                        for (uint k = 0; k < 4; k++)
                        {
                            uint arg = ReadWord(machine, fa + 4 + 2 * k);
                            r.Append(' ').Append(arg.ToString("X4"));
                            string text = ReadText(machine, 0x10000u + arg);
                            if (text.Length >= 4)
                            {
                                r.Append(" \"").Append(text).Append('"');
                            }
                        }
                        r.Append('\n');
                        if (next <= bp)
                        {
                            break;
                        }
                        bp = next;
                    }
                    r.Append("step ").Append(steps).Append(": reached the copy loop, EDX=").Append(st.EDX.ToString("X8"))
                     .Append(" ESP=").Append(st.ESP.ToString("X8")).Append(" stack:");
                    for (uint s = 0; s < 24; s += 2)
                    {
                        uint a = 0x10000u + (st.ESP & 0xFFFF) + s;
                        r.Append(' ').Append((machine.Bus.ReadMemory(a) | (machine.Bus.ReadMemory(a + 1) << 8)).ToString("X4"));
                    }
                    r.Append('\n');
                    break;
                }
            }
            r.Append("steps=").Append(steps).Append('\n');
            string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-videovars.txt");
            try { File.WriteAllText(file, r.ToString()); } catch (IOException) { }
            TestContext.Progress.WriteLine(r.ToString());
            Assert.Pass("report: " + file);
        }

        // A 16-bit word from a linear address, low byte first.
        private static uint ReadWord(PcAtMachineBase machine, uint address)
        {
            return (uint)(machine.Bus.ReadMemory(address) | (machine.Bus.ReadMemory(address + 1) << 8));
        }

        // Printable text from a linear address, up to 60 characters, empty when the first is not.
        private static string ReadText(PcAtMachineBase machine, uint address)
        {
            StringBuilder sb = new StringBuilder();
            for (uint i = 0; i < 60; i++)
            {
                byte ch = machine.Bus.ReadMemory(address + i);
                if (ch == 0)
                {
                    break;
                }
                if (ch == 10) { sb.Append("\\n"); continue; }
                if (ch < 0x20 || ch > 0x7E)
                {
                    return sb.Length >= 4 ? sb.ToString() : string.Empty;
                }
                sb.Append((char)ch);
            }
            return sb.ToString();
        }

        // Eight bytes from a linear address, first byte lowest.
        private static ulong ReadQword(PcAtMachineBase machine, uint address)
        {
            ulong v = 0;
            for (int i = 7; i >= 0; i--)
            {
                v = (v << 8) | machine.Bus.ReadMemory(address + (uint)i);
            }
            return v;
        }

        // A 386 PC/AT whose system BIOS is in its ROMs folder; fails the test when there is none.
        private static PcAt386Machine NewMachineWithBios()
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            bool bios = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "bios" && (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden))
                {
                    bios = true;
                }
            }
            Assert.That(bios, Is.True, "A 386 system BIOS must be in the PC/AT ROMs folder.");
            return machine;
        }

        // Reset, run in chunks and read the text page after each one. Every new screen is kept in
        // the log, so a boot that stops shows where. Passes when "login:" is on the screen.
        private static void BootToLogin(PcAtMachineBase machine, string from)
        {
            BootToLogin(machine, from, 400, null);
        }

        // The same, with the most chunks of 4 million instructions to run.
        private static void BootToLogin(PcAtMachineBase machine, string from, int chunks)
        {
            BootToLogin(machine, from, chunks, null);
        }

        // The same, where docs, when not null, is the folder of the documentation pictures of
        // the boot monitor menu and the login prompt (numbered 01-02 from the floppy, 03-04
        // from the hard disk).
        private static void BootToLogin(PcAtMachineBase machine, string from, int chunks, string? docs)
        {
            string first = from == "floppy" ? "01" : "03";
            string second = from == "floppy" ? "02" : "04";
            string where = from == "floppy" ? "floppy" : "hard-disk";
            machine.Reset();
            StringBuilder log = new StringBuilder();
            string last = string.Empty;
            string screen = string.Empty;
            long total = 0;
            bool login = false;
            bool started = false;
            for (int c = 0; c < chunks && !login; c++)
            {
                total += machine.Run(4_000_000);
                screen = ReadTextPage(machine);

                // The boot monitor waits at its menu ("Hit a key as follows: = Start Minix") with
                // no time-out, so press = once, as a person at the keyboard would.
                if (!started && screen.Contains("Start Minix"))
                {
                    if (docs != null)
                    {
                        GuestDesktopDriver.DocsPicture(machine, docs, first + "-boot-monitor-" + where);
                    }
                    ((IInputMachine)machine).TextInput('=');
                    started = true;
                    log.Append("---- pressed = at the boot monitor menu\n");
                }
                if (screen != last)
                {
                    log.Append("---- after ").Append(total).Append(" instructions, CS:EIP=")
                       .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                       .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8")).Append('\n')
                       .Append(screen);
                    last = screen;
                }
                // Where the CPU is, every 20 chunks, so a boot that stops with the screen
                // unchanged still shows whether the machine is looping, waiting or halted.
                if ((c % 20) == 0)
                {
                    log.Append("     @").Append(total).Append(" CS:EIP=")
                       .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                       .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8"))
                       .Append(" ticks@046C=").Append(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8))
                       .Append(" text-page bytes not zero=").Append(CountNonZero(machine, 0xB8000u, 4000))
                       .Append(" mono-page=").Append(CountNonZero(machine, 0xB0000u, 4000))
                       .Append('\n');
                }
                login = screen.Contains("login:");
                if (machine.RunState == MachineRunState.Halted)
                {
                    break;
                }
            }
            string report = "=== MINIX 2.0.4 on the " + machine.GetType().Name + ", from the " + from + " ===\ninstructions=" + total
                + " login=" + login + " state=" + machine.RunState + "\n" + log
                // What the BIOS wrote to its debug port (the Bochs BIOS says there why a boot
                // device was refused), so a boot that never leaves the BIOS explains itself.
                + "---- BIOS debug log:\n" + machine.BiosDebugLog + "\n"
                // The floppy controller's status register 1 as the last command left it: bit 0
                // (01h, missing address mark) is what a read at the wrong data rate ends with.
                + "---- floppy controller ST1 = " + machine.Fdc.DebugStatusRegister1.ToString("X2") + "h\n";
            string file = Path.Combine(Path.GetTempPath(), "retrocore-minix-" + machine.GetType().Name + "-" + from + ".txt");
            try { File.WriteAllText(file, report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            TestContext.Progress.WriteLine("log: " + file);

            Assert.That(login, Is.True, "MINIX did not reach login: from the " + from + ". Screens: " + file);
            if (docs != null)
            {
                GuestDesktopDriver.DocsPicture(machine, docs, second + "-login-" + where);
            }
        }

        // How many of the bytes from an address are not zero.
        private static int CountNonZero(PcAtMachineBase machine, uint start, int length)
        {
            int n = 0;
            for (int i = 0; i < length; i++)
            {
                if (machine.Bus.ReadMemory(start + (uint)i) != 0)
                {
                    n++;
                }
            }
            return n;
        }

        // Type on the console keyboard one character at a time, the machine running between keys
        // as under a typist's fingers.
        private static void TypeOnConsole(PcAtMachineBase machine, string text)
        {
            IInputMachine input = machine;
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                machine.Run(200_000);
            }
            machine.Run(4_000_000);
        }

        // Run until the text page shows the text, or fail with the page.
        private static void WaitOnConsole(PcAtMachineBase machine, string text, int maxChunks, StringBuilder log)
        {
            string screen = ReadTextPage(machine);
            for (int c = 0; c < maxChunks && !screen.Contains(text); c++)
            {
                machine.Run(4_000_000);
                screen = ReadTextPage(machine);
            }
            log.Append("---- console, waiting for \"").Append(text).Append("\":\n").Append(screen);
            Assert.That(screen.Contains(text), Is.True, "the console did not show \"" + text + "\". Screen:\n" + screen);
        }

        // The 80x25 text page at 0xB8000 as plain text.
        private static string ReadTextPage(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
