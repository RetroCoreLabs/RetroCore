//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.ATA;
using RetroCore.Common;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Boots of the old protected-mode systems other than MINIX on the 286 and 386 PC/AT:
    /// SCO Xenix 286 and 386, IBM PC Xenix and QNX.
    /// </summary>
    /// <remarks>
    /// <para>The images come from the Internet Archive and are not in the repository; the
    /// tests read them from the PC/AT <c>Disks</c> media folder and fail (never skip) when
    /// they are not there. Archive items: <c>sco-xenix-86-286-3860-collection</c>,
    /// <c>ibm-pc-xenix-2.00</c>, <c>qnx-v4.0-demo-disc</c>.</para>
    /// <para>Every test writes each new text screen to a log file in the temp folder, so a
    /// boot that stops shows where it stopped.</para>
    /// <para>Explicit: an OS boot runs for minutes. Run by name.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtOtherOsBootTests
    {
        /// <summary>SCO Xenix 286 2.1.3, boot disk N1 (360 KB), on the 286.</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the SCO Xenix 286 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix286_N1_On286()
        {
            Watch(PcAtTestBios.New286(PcAtTestBios.Award286), "sco-xenix-286-2.1.3-n1.img", "scoxenix286", 900, ScoXenix286DiskBytes,
                ScoXenix286InstallSteps());
        }

        /// <summary>
        /// The same SCO Xenix 286 2.1.3 install on the 386 (DTK BIOS), with the same hard disk: Xenix
        /// 286 runs on a 386, and Xenix 386 already installs there with tar working, so a stop that
        /// shows on the 286 machine only points at what differs between the two machines.
        /// </summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the SCO Xenix 286 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix286_N1_On386()
        {
            Watch(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-286-2.1.3-n1.img", "scoxenix286on386", 900, ScoXenix286DiskBytes,
                ScoXenix286InstallSteps());
        }

        // The hard disk for the SCO Xenix 286 install: exactly drive type 2 (615 x 4 x 17 sectors,
        // 20.4 MB), which the Award 286 and the DTK 386 BIOS both have with that geometry, so a file
        // of this size is the same drive on both machines and none of it is missing (2026-11-08: with
        // a 20 MB file the drive was type 13, 656 sectors longer than the file).
        private const long ScoXenix286DiskBytes = 615L * 4 * 17 * 512;

        // A person's answers to the SCO Xenix 286 2.1.3 install, read off its screens on 2026-11-08.
        // fdisk's menu: option 2 is "Use Entire Disk for XENIX"; it shows the new partition table
        // and "Press <RETURN> to continue", then the menu again, where q leaves fdisk.
        private static Step[] ScoXenix286InstallSteps()
        {
            return new Step[]
            {
                new Step("XENIX System V", null, "\r"),
                new Step("Insert filesystem floppy", "sco-xenix-286-2.1.3-n2.img", "\r"),
                new Step("Do you wish to continue? (y/n)", null, "y\r"),
                new Step("Please enter your choice:", null, "2\r"),
                new Step("Press <RETURN> to continue", null, "\r"),
                new Step("Please enter your choice:", null, "q\r", 2),
                // Then the bad-track program; q leaves it without a surface scan.
                new Step("Print  Current Bad Track Table", null, "q\r", 2),
                // The swap area: Return takes Xenix's default.
                new Step("to get the default allocation of", null, "\r"),
                new Step("the layout of the XENIX partition? (y/n)", null, "n\r"),
                // "Hard disk initialization procedure completed": put N1 back, press a key, and at
                // the new Boot prompt type what Xenix says. "Boot" is already on the screen in its
                // instructions, so that answer waits 12 chunks for the restart (the first boot
                // showed its banner after 6).
                new Step("** Hit Any Key to Reboot **", "sco-xenix-286-2.1.3-n1.img", "\r"),
                new Step("Boot", null, "xenix rootdev=hd(40,0)\r", 12),
                // Started from the hard disk: the root file system checks clean, then the copy from
                // the floppies begins with N1, which is still in A:.
                new Step("volume N1 is inserted", null, "\r"),
                // The copy of N1 runs (it failed with "tar: directory checksum error" until the
                // floppy controller ran in real time, 2026-11-08), then serialization. The pair is
                // the one PCjs publishes for its emulated copy of this release
                // (pcjs.org/software/pcx86/sys/unix/sco/xenix/286/2.1.3).
                new Step("Enter your serial number", null, "pcjs.org!\r"),
                new Step("Enter your activation key", null, "tjmbrmbz\r"),
                // Measured 2026-11-08: serialization is accepted and the Basic Utilities set
                // follows. The order after B1 is not known yet; the run shows the next request.
                new Step("(Basic Utilities) volume B1", "sco-xenix-286-2.1.3-b1.img", "\r"),
                new Step("volume B2", "sco-xenix-286-2.1.3-b2.img", "\r"),
                new Step("volume B3", "sco-xenix-286-2.1.3-b3.img", "\r"),
                // Then the time zone questions (measured 2026-11-08: daylight saving comes first,
                // at about 1 540 million instructions, then "Are you in North America? (y/n)" and a menu of eight
                // North American zones; 2 is EST).
                new Step("Does daylight savings time apply", null, "n\r"),
                new Step("Are you in North America", null, "y\r"),
                new Step("Enter the number that represents your timezone", null, "2\r"),
                // Measured 2026-11-08: then "Setting up system directories.", "You have now installed the
                // Xenix minimum run time system." and a menu "1. Stop installation now / 2. Continue
                // installation". 1 is the shortest way to a login.
                new Step("2. Continue installation", null, "1\r"),
                // Measured 2026-11-08: then "Hard disk installation complete." and Xenix's own
                // instructions: after "** Normal System Shutdown **" open the floppy door and press
                // a key, and at the "Boot" prompt press Return to start from the hard disk. With N1
                // left in A: the machine started from the floppy again. Out with it first.
                new Step("Hard disk installation complete", Step.EjectFloppy, string.Empty),
                new Step("Hit Any Key to Reboot", null, "\r"),
                // The BIOS banner first, so the "Boot" in Xenix's instructions above is gone.
                new Step("Award Software", null, string.Empty),
                new Step("Boot", null, "\r"),
                // Measured 2026-11-08: the start from the hard disk reaches "Type CONTROL-d to
                // proceed with normal startup, (or give root password for system maintenance)".
                new Step("Type CONTROL-d to proceed", null, "\u0004"),
                // Then "Current System Time is Thu Jan  1 00:04:00 EST 1970", "Enter new time
                // ([yymmdd]hhmm):"; Return keeps it.
                new Step("Enter new time", null, "\r"),
                new Step("login:", null, "root\r"),
            };
        }

        /// <summary>
        /// SCO Xenix 286 2.1.3 up to the Return at "Insert filesystem floppy" only, so the
        /// keyboard and interrupt-controller ring stops at that key: the lone "Z" Xenix prints
        /// after it (BUGS.md, "lost keys at the first login, the lone Z").
        /// </summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the SCO Xenix 286 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix286_LoneZ_On286()
        {
            Watch(PcAtTestBios.New286(PcAtTestBios.Award286), "sco-xenix-286-2.1.3-n1.img", "scoxenix286z", 60, 20,
                new Step("XENIX System V", null, "\r"),
                new Step("Insert filesystem floppy", "sco-xenix-286-2.1.3-n2.img", "\r"));
        }

        /// <summary>IBM PC Xenix 2.00, INSTALL disk (1.2 MB), on the 286.</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the IBM Xenix images in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_Install_On286()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            Watch(machine, "ibm-xenix-2.00-install.img", "ibmxenix", 60, 20,
                new Step("Press Enter for default", null, "\r").Picture("ibm-xenix-2.00", "01-boot-prompt"),
                new Step("Loaded, press Enter to start", null, "\r").Picture("ibm-xenix-2.00", "02-loaded"));
            GuestDesktopDriver.DocsPicture(machine, "ibm-xenix-2.00", "03-maintenance-prompt");
        }

        /// <summary>
        /// IBM PC Xenix 2.00, INSTALL disk (1.2 MB), on the 386 (DTK BIOS): whether the stop seen
        /// on the 486 board (a list walk at 0028:BCCF that never ends, no banner) comes with
        /// every 386-class CPU or with the 486 only.
        /// </summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the IBM Xenix images in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_Install_On386()
        {
            Watch(PcAtTestBios.New386(PcAtTestBios.Dtk386), "ibm-xenix-2.00-install.img", "ibmxenix386", 60, 20,
                new Step("Press Enter for default", null, "\r"),
                new Step("Loaded, press Enter to start", null, "\r"));
        }

        /// <summary>IBM PC Xenix 2.00, INSTALL disk (1.2 MB), on the 486 with its default BIOS (the Bochs BIOS).</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the IBM Xenix images in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_Install_On486()
        {
            Watch(PcAtTestBios.New486(PcAtTestBios.Bochs), "ibm-xenix-2.00-install.img", "ibmxenix486", 60, 20,
                new Step("Press Enter for default", null, "\r"),
                new Step("Loaded, press Enter to start", null, "\r"));
        }

        /// <summary>SCO Xenix 386 2.3.4, boot disk N1 (1.44 MB), on the 486 with its default BIOS (the Bochs BIOS).</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the SCO Xenix 386 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_N1_On486()
        {
            Watch(PcAtTestBios.New486(PcAtTestBios.Bochs), "sco-xenix-386-2.3.4-n1.img", "scoxenix386on486", 200, 40,
                new Step("Boot", null, "\r"),
                new Step("Please press <RETURN>", null, "\r"),
                new Step("to select one of the above options", null, "1\r"),
                new Step("Enter 1, 2, 3 or enter q to quit", null, "1\r"),
                new Step("Do you wish to continue? (y/n)", null, "y\r"));
        }

        /// <summary>
        /// The standard SCO Xenix 386 disk (a temporary copy of the one in the PC/AT
        /// <c>HardDisks</c> folder), with no floppy in A:, on the 486 with its default BIOS (the
        /// Bochs BIOS): Enter at the "Boot :" prompt of /boot, then the screens, the CPU position
        /// every 10 chunks, the keyboard and interrupt-controller ring and the hard-disk log.
        /// </summary>
        /// <remarks>
        /// Written 2026-11-08 for <c>ScoXenix386_StandardDisk_StartsAndLogsIn_On486</c>, which stops
        /// with "XENIX System V / Boot / :" on the screen for 2 billion instructions after the Enter,
        /// while the 386 shows the kernel banner 8 million instructions after it. That test keeps no
        /// CPU position and no port log, so it cannot say whether /boot took the key or where it
        /// is. "XENIX System V" is the step's text because the Bochs BIOS prints "Booting from ..."
        /// first, which a step on "Boot" would answer.
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS boot; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void Diagnose_ScoXenix386_StandardDisk_On486()
        {
            Watch(PcAtTestBios.New486(PcAtTestBios.Bochs), null, "scoxenix386disk486", 120, 0L, StandardXenix386Disk(),
                new Step("XENIX System V", null, "\r", 2));
        }

        /// <summary>
        /// The same start of the standard SCO Xenix 386 disk on the 386 (DTK BIOS), where it is
        /// known to work: the good run to read <see cref="Diagnose_ScoXenix386_StandardDisk_On486"/>
        /// against.
        /// </summary>
        [Test]
        [Explicit("diagnostic OS boot; needs unittest-sco-xenix-386-2.3.4-standard.img in the PC/AT HardDisks folder")]
        public void Diagnose_ScoXenix386_StandardDisk_On386()
        {
            Watch(PcAtTestBios.New386(PcAtTestBios.Dtk386), null, "scoxenix386disk386", 120, 0L, StandardXenix386Disk(),
                new Step("XENIX System V", null, "\r", 2));
        }

        /// <summary>
        /// MS-DOS 6.22 Setup disk 1 on the 486 board (CS4031 chipset, AMI BIOS) with a blank
        /// 68 MB hard disk: Setup makes the partition and restarts the computer with disk 1
        /// still in A:.
        /// </summary>
        /// <remarks>
        /// <para>Written 2026-11-09: in the live session the restart ended at "NO ROM BASIC -
        /// SYSTEM HALTED". The report (retrocore-os-msdos622ami486 in the temp folder) showed
        /// why: the BIOS read the hard disk's first sector before the floppy. Setup had written a
        /// partition table there with no partition marked active, so the start code on that
        /// sector gave up and the BIOS stopped. The BIOS tries C: first because that is its own
        /// default (System Boot Up Sequence "C:, A:" on the ADVANCED CMOS SETUP page), so the
        /// board here is set to A: first, as a person installing DOS on it would.</para>
        /// <para>The run goes on to the screen Setup shows after the restart.</para>
        /// </remarks>
        [Test]
        [Explicit("diagnostic BIOS setup and OS install start; needs msdos-6.22-disk1.img in the PC/AT Disks folder")]
        public void Diagnose_MsDos622_SetupRestart_OnAmi486Board()
        {
            string screen = Watch(AmiCs4031Setup.PreparedBoard("1.44", null, true), "msdos-6.22-disk1.img", "msdos622ami486", 150, 1024L * 8 * 17 * 512,
                new Step("To set up MS-DOS now, press ENTER.", null, "\r").Picture("ms-dos-6.22", "01-setup-welcome"),
                new Step("Configure unallocated disk space", null, "\r").Picture("ms-dos-6.22", "02-configure-disk-space"),
                new Step("Setup will restart your computer now.", null, "\r").Picture("ms-dos-6.22", "03-setup-restarts"),
                new Step("Starting MS-DOS", null, string.Empty, 0).Picture("ms-dos-6.22", "04-starting-ms-dos"));
            Assert.That(screen.Contains("NO ROM BASIC"), Is.False, "the restart must start from the floppy. Screen:\n" + screen);
        }

        /// <summary>
        /// Windows 3.11 in standard mode on the 486 board: DOSX.EXE started by hand from
        /// C:\WINDOWS\SYSTEM on a disk where Windows Setup has copied its first three floppies,
        /// with every processor exception raised in protected mode written to
        /// retrocore-os-win311dosx-faults.txt in the temp folder.
        /// </summary>
        /// <remarks>
        /// <para>Written 2026-11-09: Windows Setup's graphics stage (SYSTEM.INI shell=setup.exe,
        /// run under DOSX and KRNL286) stopped at "Standard Mode: Fault outside of MS-DOS
        /// Extender. EC=0000 CS=0387 IP=2AC0", and DOSX started by hand stops at the same
        /// place. The disk is the one from that live session, kept as unittest-win311-stage2.img in
        /// the PC/AT HardDisks media folder.</para>
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS start; needs unittest-win311-stage2.img, the disk Windows 3.11 Setup left, in the PC/AT HardDisks folder")]
        public void Diagnose_Win311_StandardModeFault_OnAmi486Board()
        {
            string disk = Win311Stage2Disk();
            DiagnoseWin311StandardMode(AmiCs4031Setup.PreparedBoard("1.44", disk), disk, "win311dosx");
        }

        /// <summary>
        /// The same as <see cref="Diagnose_Win311_StandardModeFault_OnAmi486Board"/> on the 386
        /// model (DTK BIOS, 16 MB), to tell a fault of the 486 board from one of the CPU code
        /// both share. The report is retrocore-os-win311dosx386-faults.txt.
        /// </summary>
        [Test]
        [Explicit("diagnostic OS start; needs unittest-win311-stage2.img, the disk Windows 3.11 Setup left, in the PC/AT HardDisks folder")]
        public void Diagnose_Win311_StandardModeFault_On386()
        {
            string disk = Win311Stage2Disk();
            DiagnoseWin311StandardMode(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), disk, "win311dosx386");
        }

        // The disk Windows 3.11 Setup left after its first stage, in the PC/AT HardDisks media
        // folder. A missing file fails the test by name.
        private static string Win311Stage2Disk()
        {
            string disk = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-win311-stage2.img");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            return disk;
        }

        // DOSX started by hand from C:\WINDOWS\SYSTEM of disk, with every protected-mode
        // processor exception, the writes above 1 MB and the protected-mode DOS calls written to
        // retrocore-os-TAG-faults.txt in the temp folder.
        private static void DiagnoseWin311StandardMode(PcAtMachineBase machine, string disk, string tag)
        {
            StringBuilder faults = new StringBuilder();
            int faultLines = 0;
            // Every instruction from the first protected-mode event on, in a ring that stops at
            // the first fetch of eight zero bytes (a jump into empty memory).
            PcAtDerailFinderTests.Ring386Tracer tracer = new PcAtDerailFinderTests.Ring386Tracer(machine, 6000);
            // Writes above 1 MB: how many in each 64 KB block, and the first 40 into the block
            // that holds segment 0387 (linear 003A5140) with the code that made them.
            int[] highWrites = new int[256];
            StringBuilder segWrites = new StringBuilder();
            int segWriteLines = 0;
            // Every read and write of LDT entry 70h (selector 0387), with the code that made it:
            // LAR's own read of the descriptor shows the bytes it saw.
            StringBuilder ldtLog = new StringBuilder();
            int ldtLines = 0;
            machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string dev, RetroCore.Abstractions.Memory.MemoryAccessType at) =>
            {
                ref RetroCore.CPU.Intelx86.CpuState8086 ls = ref machine.Cpu80x86.Registers.State;
                if ((ls.CR0 & 1u) != 0 && ls.LdtrBase != 0 && address - ls.LdtrBase - 0x380u < 8u && ldtLines < 400)
                {
                    ldtLog.Append(isWrite ? "W " : "R ").Append(address.ToString("X8")).Append(" (entry 70h byte ").Append(address - ls.LdtrBase - 0x380u)
                        .Append(") ").Append(value.ToString("X2")).Append(" by ").Append(ls.CS.ToString("X4")).Append(':')
                        .Append(ls.InstructionStartEip.ToString("X4")).Append(" instr ").Append(ls.TotalInstructionsExecuted).Append('\n');
                    ldtLines++;
                }
            };
            machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string dev, RetroCore.Abstractions.Memory.MemoryAccessType at) =>
            {
                // After the BIOS memory test and DOS start: DOSX runs from about instruction
                // 56 million on.
                if (!isWrite || address < 0x100000 || address >= 0x1000000 || machine.Cpu80x86.Registers.State.TotalInstructionsExecuted < 50_000_000)
                {
                    return;
                }
                highWrites[address >> 16]++;
                if (address >= 0x3A5140 && address < 0x3A8140 && segWriteLines < 200)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 ws = ref machine.Cpu80x86.Registers.State;
                    // The kernel's zero fill of the new segment (037F:3D90) is left out.
                    if (ws.CS == 0x037F && ws.InstructionStartEip == 0x3D90)
                    {
                        return;
                    }
                    segWrites.Append("W ").Append(address.ToString("X8")).Append(" <= ").Append(value.ToString("X2"))
                        .Append(" by ").Append(ws.CS.ToString("X4")).Append(':').Append(ws.InstructionStartEip.ToString("X4"))
                        .Append((ws.CR0 & 1u) != 0 ? " prot" : " real").Append('\n');
                    segWriteLines++;
                }
            };
            // Every BIOS block move (INT 15h, AH=87h) in real mode: count, source and
            // destination bases from the caller's descriptor table at ES:SI.
            StringBuilder moves = new StringBuilder();
            int moveLines = 0;
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = (byte vector) =>
            {
                ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                // Every DOS call made in protected mode (DOSX passes them down to DOS).
                if ((st.CR0 & 1u) != 0 && vector == 0x21 && moveLines < 600)
                {
                    moves.Append("INT 21h AX=").Append((st.EAX & 0xFFFF).ToString("X4")).Append(" BX=").Append((st.EBX & 0xFFFF).ToString("X4"))
                        .Append(" CX=").Append((st.ECX & 0xFFFF).ToString("X4")).Append(" DX=").Append((st.EDX & 0xFFFF).ToString("X4"))
                        .Append(" DS=").Append(st.DS.ToString("X4")).Append(" base ").Append(st.DsBase.ToString("X8"))
                        .Append(" from ").Append(st.CS.ToString("X4")).Append(':').Append(st.InstructionStartEip.ToString("X4"))
                        .Append(" instr ").Append(st.TotalInstructionsExecuted).Append('\n');
                    moveLines++;
                }
                if ((st.CR0 & 1u) == 0 && vector == 0x15 && ((st.EAX >> 8) & 0xFF) == 0x87 && moveLines < 600)
                {
                    uint table = ((uint)st.ES << 4) + (st.ESI & 0xFFFF);
                    uint src = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, table + 0x12) | (PcAtXenixDiagnosticTests.ReadLinear(machine, table + 0x13) << 8) | (PcAtXenixDiagnosticTests.ReadLinear(machine, table + 0x14) << 16));
                    uint dst = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, table + 0x1A) | (PcAtXenixDiagnosticTests.ReadLinear(machine, table + 0x1B) << 8) | (PcAtXenixDiagnosticTests.ReadLinear(machine, table + 0x1C) << 16));
                    moves.Append("INT 15h AH=87h words=").Append((st.ECX & 0xFFFF).ToString("X4")).Append(" src=").Append(src.ToString("X6"))
                        .Append(" dst=").Append(dst.ToString("X6")).Append(" from ").Append(st.CS.ToString("X4")).Append(':').Append(st.InstructionStartEip.ToString("X4"))
                        .Append(" instr ").Append(st.TotalInstructionsExecuted).Append('\n');
                    moveLines++;
                }
                // Only protected mode, and only the vectors the processor itself raises (0-31);
                // a hardware interrupt on IRQ 0-7 also arrives as 08h-0Fh while the master
                // controller keeps its real-mode base, so each line says which it was by the
                // instruction it stopped at.
                if ((st.CR0 & 1u) == 0 || vector >= 0x20 || faultLines >= 400)
                {
                    return;
                }
                if (!machine.Cpu80x86.TracingEnabled)
                {
                    machine.Cpu80x86.Tracer = tracer;
                    machine.Cpu80x86.TracingEnabled = true;
                }
                // At the #GP: the descriptor tables and entry 70h of each (selectors 0380 in
                // the GDT and 0387 in the LDT, the segment the kernel called).
                if (vector == 0x0D)
                {
                    faults.Append("GDTR base ").Append(st.GdtrBase.ToString("X8")).Append(" limit ").Append(st.GdtrLimit.ToString("X4"))
                        .Append(", LDTR ").Append(st.LdtrSelector.ToString("X4")).Append(" base ").Append(st.LdtrBase.ToString("X8"))
                        .Append(" limit ").Append(st.LdtrLimit.ToString("X8")).Append('\n');
                    faults.Append("GDT+0380:");
                    for (uint b = 0; b < 8; b++)
                    {
                        faults.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.GdtrBase + 0x380 + b).ToString("X2"));
                    }
                    faults.Append("\nLDT+0380:");
                    for (uint b = 0; b < 8; b++)
                    {
                        faults.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.LdtrBase + 0x380 + b).ToString("X2"));
                    }
                    faults.Append('\n');
                }
                faultLines++;
                faults.Append("vector ").Append(vector.ToString("X2")).Append(" at ").Append(st.CS.ToString("X4")).Append(':')
                    .Append(st.EIP.ToString("X4")).Append(" (start ").Append(st.InstructionStartEip.ToString("X4")).Append(") base ")
                    .Append(st.CsBase.ToString("X8")).Append(" code");
                for (uint b = 0; b < 12; b++)
                {
                    faults.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + st.EIP + b).ToString("X2"));
                }
                faults.Append(" | AX=").Append(st.EAX.ToString("X8")).Append(" BX=").Append(st.EBX.ToString("X8"))
                    .Append(" CX=").Append(st.ECX.ToString("X8")).Append(" DX=").Append(st.EDX.ToString("X8"))
                    .Append(" SI=").Append(st.ESI.ToString("X8")).Append(" DI=").Append(st.EDI.ToString("X8"))
                    .Append(" BP=").Append(st.EBP.ToString("X8")).Append(" SP=").Append(st.ESP.ToString("X8"))
                    .Append(" DS=").Append(st.DS.ToString("X4")).Append(" ES=").Append(st.ES.ToString("X4"))
                    .Append(" SS=").Append(st.SS.ToString("X4"))
                    .Append(" instr ").Append(st.TotalInstructionsExecuted).Append('\n');
            };
            string screen;
            try
            {
                screen = Watch(machine, null, tag, 300, 0, disk,
                    new Step("C:\\>", null, "cd windows\\system\r", 2),
                    new Step("C:\\WINDOWS\\SYSTEM>", null, "dosx\r", 2),
                    new Step("Standard Mode", null, string.Empty, 0));
            }
            finally
            {
                RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;
                machine.Cpu80x86.TracingEnabled = false;
                faults.Append("==== writes above 1 MB per 64 KB block:\n");
                for (int k = 16; k < 256; k++)
                {
                    if (highWrites[k] != 0)
                    {
                        faults.Append("  ").Append((k << 16).ToString("X6")).Append(": ").Append(highWrites[k]).Append('\n');
                    }
                }
                faults.Append("==== first writes into segment 0387 (003A5140-003A813F):\n").Append(segWrites);
                faults.Append("==== BIOS block moves:\n").Append(moves);
                faults.Append("==== LDT entry 70h reads and writes:\n").Append(ldtLog);
                System.Collections.Generic.List<string> ring = tracer.Snapshot();
                faults.Append("==== instructions before the first all-zero fetch (each CS:EIP at most 8 times), ").Append(ring.Count).Append(":\n");
                for (int i = 0; i < ring.Count; i++)
                {
                    faults.Append(ring[i]).Append('\n');
                }
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + "-faults.txt"), faults.ToString());
            }

            TestContext.Progress.WriteLine(screen);
        }

        /// <summary>
        /// IBM PC Xenix 2.00, INSTALL disk (1.2 MB), on the 486 board (CS4031 chipset, AMI BIOS)
        /// with drive A set to 1.2 MB in the BIOS setup.
        /// </summary>
        [Test]
        [Explicit("diagnostic BIOS setup and OS boot; needs the IBM Xenix images in the PC/AT Disks folder")]
        public void Diagnose_IbmXenix200_Install_OnAmi486Board()
        {
            Watch(AmiCs4031Setup.PreparedBoard("1.2", null), "ibm-xenix-2.00-install.img", "ibmxenixami486", 60, 20,
                new Step("Press Enter for default", null, "\r"),
                new Step("Loaded, press Enter to start", null, "\r"));
        }

        /// <summary>
        /// SCO Xenix 386 2.3.4, boot disk N1 (1.44 MB), on the 486 board (CS4031 chipset, AMI
        /// BIOS) with drive A set to 1.44 MB in the BIOS setup.
        /// </summary>
        [Test]
        [Explicit("diagnostic BIOS setup and OS boot; needs the SCO Xenix 386 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_N1_OnAmi486Board()
        {
            Watch(AmiCs4031Setup.PreparedBoard("1.44", null), "sco-xenix-386-2.3.4-n1.img", "scoxenix386onami486", 200, 40,
                new Step("Boot", null, "\r"),
                new Step("Please press <RETURN>", null, "\r"),
                new Step("to select one of the above options", null, "1\r"),
                new Step("Enter 1, 2, 3 or enter q to quit", null, "1\r"),
                new Step("Do you wish to continue? (y/n)", null, "y\r"));
        }

        // The ready-installed standard SCO Xenix 386 disk in the PC/AT HardDisks media folder.
        private static string StandardXenix386Disk()
        {
            return Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-sco-xenix-386-2.3.4-standard.img");
        }

        /// <summary>SCO Xenix 386 2.3.4, boot disk N1 (1.44 MB), on the 386.</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the SCO Xenix 386 images in the PC/AT Disks folder")]
        public void Diagnose_ScoXenix386_N1_On386()
        {
            // Enter on the "Boot" line of the prompt, not on the banner above it: the banner
            // is on the screen before /boot reads the keyboard, and an early Enter is lost.
            Watch(PcAtTestBios.New386(PcAtTestBios.Dtk386), "sco-xenix-386-2.3.4-n1.img", "scoxenix386", 200, 40,
                new Step("Boot", null, "\r"),
                new Step("Please press <RETURN>", null, "\r"),
                new Step("to select one of the above options", null, "1\r"),
                new Step("Enter 1, 2, 3 or enter q to quit", null, "1\r"),
                new Step("Do you wish to continue? (y/n)", null, "y\r"));
        }

        /// <summary>
        /// ELKS 0.9.2 (Linux for 8086 and 286 machines) from its 1.44 MB MINIX-filesystem floppy,
        /// on the 286: the kernel boots to <c>login:</c>, root logs in with no password, and the
        /// shell runs a command.
        /// </summary>
        /// <remarks>
        /// <para>The image is the release asset <c>fd1440-minix.img</c> of github.com/ghaerr/elks
        /// tag v0.9.2 (sha256 36e7cb1e..., checked when it was put in the Disks folder), kept as
        /// <c>elks-0.9.2-fd1440-minix.img</c>.</para>
        /// <para>The shell is proven by its answer, not by the prompt: <c>echo RC-SHELL-OK</c>
        /// puts a line on the screen that starts with <c>RC-SHELL-OK</c>, which the typed command
        /// line (<c># echo RC-SHELL-OK</c>) does not.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot; needs the ELKS 0.9.2 floppy in the PC/AT Disks folder")]
        public void Elks092_On286_BootsToLoginAndRootGetsAShell()
        {
            ElksBootsToLoginAndRootGetsAShell(PcAtTestBios.New286(PcAtTestBios.Award286), "elks", "elks-0.9.2");
        }

        /// <summary>
        /// ELKS 0.9.2 on the 486 with its default BIOS (the Bochs BIOS): the same boot, login and
        /// shell answer as <see cref="Elks092_On286_BootsToLoginAndRootGetsAShell"/>.
        /// </summary>
        [Test]
        [Explicit("OS boot; needs the ELKS 0.9.2 floppy in the PC/AT Disks folder")]
        public void Elks092_On486_BootsToLoginAndRootGetsAShell()
        {
            ElksBootsToLoginAndRootGetsAShell(PcAtTestBios.New486(PcAtTestBios.Bochs), "elks486", null);
        }

        /// <summary>
        /// ELKS 0.9.2 on the 486 board (CS4031 chipset, AMI BIOS), with drive A set to 1.44 MB in
        /// the BIOS setup: the same boot, login and shell answer as
        /// <see cref="Elks092_On286_BootsToLoginAndRootGetsAShell"/>.
        /// </summary>
        [Test]
        [Explicit("BIOS setup and an OS boot; needs the ELKS 0.9.2 floppy in the PC/AT Disks folder")]
        public void Elks092_OnAmi486Board_BootsToLoginAndRootGetsAShell()
        {
            ElksBootsToLoginAndRootGetsAShell(AmiCs4031Setup.PreparedBoard("1.44", null), "elksami486", null);
        }

        /// <summary>
        /// FreeDOS 1.3 from its Legacy CD on the 486 board (CS4031 chipset, AMI BIOS): the Legacy
        /// CD boot floppy in A:, the CD in the IDE CD-ROM drive on the second channel, and a blank
        /// hard disk for the installer.
        /// </summary>
        /// <remarks>
        /// <para>The media is FD13-LegacyCD.zip of ibiblio.org/pub/micro/pc-stuff/freedos/files/
        /// distributions/1.3/official/ (checked against that folder's verify.txt), kept as
        /// Disks/freedos-1.3-legacy-cd-boot.img and CD/freedos-1.3-legacy-cd.iso in the PC/AT
        /// media folder. The boot floppy loads a free ATAPI CD-ROM driver and installs from the
        /// CD, so this is the first run of the CD-ROM drive under a real driver.</para>
        /// <para>Seen 2026-11-10, in this order: "attempting to use the UDVD2 CD driver,
        /// success", then "successfully started the CD driver and extenstions for drive D:
        /// (FDCDX001)" (FreeDOS's own spelling), then the installer's first screen, "FreeDOS 1.3
        /// - Install" and "What is your preferred language?", at about 340 million
        /// instructions. The test checks the driver line and the installer screen.</para>
        /// </remarks>
        [Test]
        [Explicit("BIOS setup and an OS install start; needs the FreeDOS 1.3 Legacy CD images in the PC/AT media folder")]
        public void FreeDos13_LegacyCd_OnAmi486Board_FindsTheCdAndStartsTheInstaller()
        {
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", null);
            InsertCd(machine, "freedos-1.3-legacy-cd.iso");
            Step driver = new Step("started the CD driver and extenstions for drive D:", null, string.Empty, 0).Picture("freedos-1.3", "01-cd-driver");
            Step installer = new Step("What is your preferred language?", null, string.Empty, 0).Picture("freedos-1.3", "02-installer-language");
            string screen = Watch(machine, "freedos-1.3-legacy-cd-boot.img", "freedoscd", 150, 0, driver, installer);

            Assert.That(driver.Done, Is.True, "the DOS CD-ROM driver did not find the drive; last screen:\n" + screen);
            Assert.That(installer.Done, Is.True, "the installer on the CD did not start; last screen:\n" + screen);
        }

        /// <summary>
        /// The same FreeDOS 1.3 Legacy CD as a mixed-mode CUE/BIN disc: the data track as raw
        /// 2352-byte Mode 1 sectors, followed by an audio track with a 2-second pre-gap. The DOS
        /// CD-ROM driver reads the table of contents with the audio track in it and the
        /// installer is read from the data track.
        /// </summary>
        /// <remarks>
        /// <para>The disc is built from the .iso in a temporary folder (deleted at the end): each
        /// 2048-byte block gets the 12-byte sync and the 4-byte header (BCD address of the block
        /// plus 150, mode 1) in front, and 288 zero bytes behind in place of the EDC and ECC.
        /// Not from the standard: the zero EDC/ECC is chosen for this test disc. The drive model
        /// sends the user data of a READ (10) and never checks those bytes.</para>
        /// </remarks>
        [Test]
        [Explicit("BIOS setup and an OS install start; needs the FreeDOS 1.3 Legacy CD images in the PC/AT media folder")]
        public void FreeDos13_LegacyCdAsCueBin_WithAnAudioTrack_StartsTheInstallerFromTheDataTrack()
        {
            string iso = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "CD", "freedos-1.3-legacy-cd.iso");
            Assert.That(File.Exists(iso), Is.True, "The CD image must be at " + iso);
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-freedos-cue-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", null);
            try
            {
                string cue = WriteMixedModeDisc(iso, folder);
                machine.ConfigureFromArgs(new[] { "--cdrom=true" });
                Assert.That(machine.MountFile("cdrom", 0, cue, true), Is.True, "put the CUE sheet in the CD-ROM drive");
                Assert.That(machine.CdRomDrive!.Medium!.TrackCount, Is.EqualTo(2), "a data track and an audio track");

                Step driver = new Step("started the CD driver and extenstions for drive D:", null, string.Empty, 0);
                Step installer = new Step("What is your preferred language?", null, string.Empty, 0);
                string screen = Watch(machine, "freedos-1.3-legacy-cd-boot.img", "freedoscue", 150, 0, driver, installer);

                Assert.That(driver.Done, Is.True, "the DOS CD-ROM driver did not take the mixed-mode disc; last screen:\n" + screen);
                Assert.That(installer.Done, Is.True, "the installer on the data track did not start; last screen:\n" + screen);
            }
            finally
            {
                // The drive holds the BIN files open while the disc is in it; let go of them first.
                machine.Unmount("cdrom", 0);
                Directory.Delete(folder, true);
            }
        }

        // Write iso as track 1 (MODE1/2352) of a CUE/BIN disc in folder, with track 2 an audio
        // track (INDEX 00 for 2 seconds, then 2 seconds of INDEX 01) in a second file; returns
        // the CUE sheet's path.
        private static string WriteMixedModeDisc(string iso, string folder)
        {
            byte[] block = new byte[2048];
            byte[] sector = new byte[2352];
            using (FileStream input = File.OpenRead(iso))
            using (FileStream output = new FileStream(Path.Combine(folder, "freedos (Track 1).bin"), FileMode.CreateNew))
            {
                Assert.That(input.Length % 2048, Is.EqualTo(0L), "the .iso is whole 2048-byte blocks");
                long blocks = input.Length / 2048;
                for (long lba = 0; lba < blocks; lba++)
                {
                    input.ReadExactly(block, 0, 2048);
                    Array.Clear(sector);
                    // Sync: 00h, ten FFh, 00h; header: minute, second, frame in BCD, then mode 1.
                    for (int i = 1; i < 11; i++)
                    {
                        sector[i] = 0xFF;
                    }
                    long frames = lba + 150;
                    sector[12] = ToBcd((int)(frames / (60 * 75)));
                    sector[13] = ToBcd((int)(frames / 75 % 60));
                    sector[14] = ToBcd((int)(frames % 75));
                    sector[15] = 0x01;
                    Buffer.BlockCopy(block, 0, sector, 16, 2048);
                    output.Write(sector, 0, 2352);
                }
            }
            using (FileStream audio = new FileStream(Path.Combine(folder, "freedos (Track 2).bin"), FileMode.CreateNew))
            {
                // 4 seconds of a quiet square wave, so the audio sectors are not all zero.
                for (int s = 0; s < 300; s++)
                {
                    for (int i = 0; i < 2352; i++)
                    {
                        sector[i] = (byte)(((i / 64) & 1) == 0 ? 0x10 : 0xF0);
                    }
                    audio.Write(sector, 0, 2352);
                }
            }
            string cue = Path.Combine(folder, "freedos.cue");
            File.WriteAllText(cue,
                "FILE \"freedos (Track 1).bin\" BINARY\r\n  TRACK 01 MODE1/2352\r\n    INDEX 01 00:00:00\r\n" +
                "FILE \"freedos (Track 2).bin\" BINARY\r\n  TRACK 02 AUDIO\r\n    INDEX 00 00:00:00\r\n    INDEX 01 00:02:00\r\n");
            return cue;
        }

        private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

        /// <summary>
        /// OS/2 Warp 3 from its CD on the AMI 486 board: both CD boot floppies load, OS/2's
        /// CD drivers talk to the ATAPI drive and the installer reaches its partition-table screen.
        /// </summary>
        /// <remarks>
        /// <para>The media are Disks/os2-warp3-cd-boot-disk0.img, os2-warp3-cd-boot-disk1.img
        /// and CD/os2-warp3-blue-8200-en.iso in the PC/AT media folder (plan item 7b). Disk 1's
        /// CONFIG.SYS loads IBM1S506.ADD, the ATAPI filter IBMIDECD.FLT and CDFS.IFS.</para>
        /// <para>Seen in the visible window 2026-11-10: the installation program starts, then
        /// stops with "SYS0318: Message file OSO001.MSG cannot be found for message 3175".
        /// This test records every command the second IDE channel (the CD drive) receives, with
        /// the SCSI operation code of each packet, and fails when the drive gets no packet at
        /// all.</para>
        /// <para>Measured 2026-11-10: the drive is identified (EC, then A1) and gets TEST UNIT
        /// READY (00), REQUEST SENSE (03), INQUIRY (12), MODE SENSE (5A), MODE SELECT (55), READ
        /// CAPACITY (25) and many READ(10) (28) packets, so the CD file system reads the disc.
        /// Message 3175 is SYS3175, a program stopped by an access violation; OSO001.MSG is not
        /// a plain file on either boot floppy or on the CD (CONFIG.SYS sets DPATH to the boot
        /// floppy only), so OS/2 cannot print the text.</para>
        /// <para>The access violation, found with <see cref="UserFaultWatcher"/>: a far CALL at
        /// 003F:359F through call gate 002F to 0016:0000, a level-2 code segment whose present
        /// bit was clear (LDT entry 4B 04 6C 5B 01 5A 00 00). OS/2 loads such a segment in its
        /// segment-not-present handler; the CPU raised general protection there instead
        /// (fixed 2026-11-10, CallGate.cs, test
        /// CallGate_TargetNotPresent_RaisesSegmentNotPresentNamingTheTarget). Since then no
        /// program faults and the installer reaches "The existing partition table on your hard
        /// disk was created by an earlier version of the operating system", which asks for a
        /// restart. The test asserts both.</para>
        /// <para>This board has no hard disk. The first IDE channel gets one command, F0, and
        /// no IDENTIFY (measured 2026-11-10), so OS/2 does not take the empty channel for a
        /// drive; why the installer still speaks of "your hard disk" is not known.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install start; needs the OS/2 Warp 3 CD and its two boot floppies in the PC/AT media folder")]
        public void Os2Warp3_Cd_OnAmi486Board_TheCdDriversTalkToTheDrive()
        {
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", null);
            InsertCd(machine, "os2-warp3-blue-8200-en.iso");

            StringBuilder cdLog = new StringBuilder();
            int packets = 0;
            int packetWord = -1;
            AtaBusSniffer sniffer = new AtaBusSniffer();
            sniffer.OnCommand += (byte command, string name) =>
            {
                cdLog.Append("command ").Append(command.ToString("X2")).Append(' ').Append(name).Append('\n');
                packetWord = command == 0xA0 ? 0 : -1;
            };
            sniffer.OnData += (ushort data, bool isWrite, int index) =>
            {
                // The first word written after PACKET (A0) carries the SCSI operation code in
                // its low byte.
                if (packetWord == 0 && isWrite)
                {
                    cdLog.Append("    packet opcode ").Append((data & 0xFF).ToString("X2")).Append('\n');
                    packets++;
                    packetWord = -1;
                }
            };
            machine.SecondaryIdeChannel.AttachMonitor(sniffer);

            // The first channel has no drive in this test; record what OS/2 sends it.
            StringBuilder primaryLog = new StringBuilder();
            AtaBusSniffer primarySniffer = new AtaBusSniffer();
            primarySniffer.OnCommand += (byte command, string name) =>
                primaryLog.Append("command ").Append(command.ToString("X2")).Append(' ').Append(name).Append('\n');
            machine.IdeChannel.AttachMonitor(primarySniffer);

            UserFaultWatcher faults = new UserFaultWatcher(machine);
            machine.Cpu80x86.Debugger = faults;

            Step disk1 = new Step("Insert the OS/2 Diskette 1", "os2-warp3-cd-boot-disk1.img", "\r", 2);
            string screen = Watch(machine, "os2-warp3-cd-boot-disk0.img", "os2warp3cd", 600, 0, disk1);

            TestContext.Progress.WriteLine("commands to the CD drive:\n" + cdLog);
            TestContext.Progress.WriteLine("commands to the first IDE channel (no drive):\n" + primaryLog);
            TestContext.Progress.WriteLine("level-3 faults: " + faults.UserFaults + ", level-3 page faults: "
                + faults.UserPageFaults + "\n" + faults.Log);
            Assert.That(disk1.Done, Is.True, "OS/2 never asked for Diskette 1; last screen:\n" + screen);
            Assert.That(packets, Is.GreaterThan(0), "OS/2 sent the CD drive no packet; last screen:\n" + screen);
            Assert.That(faults.UserFaults, Is.EqualTo(0),
                "a program took an invalid-opcode or general-protection fault:\n" + faults.Log);
            Assert.That(screen, Does.Contain("partition table"),
                "the installer did not reach its partition-table screen; last screen:\n" + screen);
        }

        /// <summary>
        /// OS/2 Warp 3 from its CD with a blank 120 MB hard disk on the AMI 486 board: Enter on
        /// the installer's Welcome screen starts Easy Installation.
        /// </summary>
        /// <remarks>
        /// <para>Seen in the visible window 2026-11-10 with a type 32 hard disk: after Diskette 1
        /// the installer shows "Welcome to OS/2!" with "1. Easy Installation" highlighted (no
        /// partition-table restart, unlike the run without a hard disk). Neither Enter nor Down
        /// typed into the window does anything; the CPU stays in OS/2's idle loop. This test
        /// presses Enter there and fails while the Welcome screen stays. The run log
        /// (retrocore-os-os2warp3hd.txt in the temp folder) lists every keyboard-controller and
        /// interrupt-controller port access, to show where the key goes.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install; needs the OS/2 Warp 3 CD and its two boot floppies in the PC/AT media folder")]
        public void Os2Warp3_Cd_OnAmi486Board_EnterOnTheWelcomeScreenStartsTheInstall()
        {
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", null);
            InsertCd(machine, "os2-warp3-blue-8200-en.iso");
            UserFaultWatcher faults = new UserFaultWatcher(machine);
            machine.Cpu80x86.Debugger = faults;

            Step disk1 = new Step("Insert the OS/2 Diskette 1", "os2-warp3-cd-boot-disk1.img", "\r", 2);
            Step welcome = new Step("Welcome to OS/2!", null, "\r", 3);
            string screen = Watch(machine, "os2-warp3-cd-boot-disk0.img", "os2warp3hd", 900, 120, disk1, welcome);

            TestContext.Progress.WriteLine("level-3 faults: " + faults.UserFaults + ", level-3 page faults: "
                + faults.UserPageFaults + "\n" + faults.Log);
            Assert.That(faults.UserFaults, Is.EqualTo(0),
                "a program took an invalid-opcode or general-protection fault:\n" + faults.Log);
            Assert.That(welcome.Done, Is.True, "the installer never showed its Welcome screen; last screen:\n" + screen);
            Assert.That(screen, Does.Not.Contain("Welcome to OS/2!"),
                "Enter on the Welcome screen did nothing; last screen:\n" + screen);
        }

        /// <summary>
        /// OS/2 Warp 3 booting from its hard disk on the AMI 486 board: the text font must be the
        /// same after OS/2's graphics boot screen as it was before it.
        /// </summary>
        /// <remarks>
        /// <para>Seen 11 November 2026 in the visible window: after the first boot from the
        /// installed disk, text screens drew some characters (o, 2, 6) as random dots while
        /// the rest were right. The glyph pixels on screen were random bits, so the font in VGA
        /// plane 2 was changed. OS/2 draws its boot screen in the 640x480 16-colour mode, whose
        /// drawing writes the same memory the font lives in, so the font has to be put back when
        /// text mode returns.</para>
        /// <para>The test keeps the font as the BIOS loaded it, logs every VGA register write
        /// with the code address, and at each return from graphics to text compares the 16
        /// scan lines of all 256 glyphs. The log goes to retrocore-os-os2font.txt in the temp
        /// folder. Needs unittest-os2-warp3-unfinished-2026-11-10.img, the disk the damage was seen on
        /// (OS/2 installed, boots to its graphics start-up screen), in the PC/AT HardDisks media
        /// folder; it runs from a copy.</para>
        /// <para>Found the same day, and the reason this test is red (BUGS.md): OS/2's display
        /// driver rebuilds the font from the VGA BIOS's 8x16 font plus its 9x16 alternate-font
        /// table (INT 10h AX=1130h BH=07), and applies the table's first entry before it tests
        /// for the 00 end mark (DBFF:55AF-55C0). The LGPL VGA BIOS answers C000:3597, where the
        /// table is empty, so the driver copies the BIOS bytes after it into characters 00 02 6F
        /// 32 D8 B0 07 C6. The emulation does what the code says; the VGA BIOS image is the
        /// cause. The log lists every read of C3590-C361F after start-up, with the code that
        /// read it.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot; needs unittest-os2-warp3-unfinished-2026-11-10.img, the disk the font damage was seen on, in the PC/AT HardDisks folder")]
        public void Os2Warp3_HardDisk_OnAmi486Board_TheTextFontSurvivesTheBootScreen()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-os2-warp3-unfinished-2026-11-10.img");
            PcAtMachineBase machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os-os2font-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder report = new StringBuilder();
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of " + image + " as C:");
                machine.Reset();

                // The last 4000 VGA register writes, folded when a line repeats, with the code
                // address and the instruction count.
                const int RingSize = 4000;
                string[] ring = new string[RingSize];
                long ringCount = 0;
                string lastLine = string.Empty;
                int repeats = 0;
                long total = 0;
                byte seqIndex = 0;
                byte gfxIndex = 0;
                // The sequencer and graphics registers as last written, for the glyph log.
                byte[] seqRegs = new byte[8];
                byte[] gfxRegs = new byte[16];
                StringBuilder fontWriter = new StringBuilder();
                int fontWriterCount = 0;
                // Every change to the 'o' glyph (6F) seen between chunks: when, its 16 rows, and
                // the write set-up at that moment.
                StringBuilder glyphLog = new StringBuilder();
                byte[] lastO = new byte[16];
                machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                {
                    if (!isWrite || port < 0x3C0 || port > 0x3DF)
                    {
                        return;
                    }
                    string what = string.Empty;
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    if (port == 0x3C4) seqIndex = value;
                    else if (port == 0x3C5)
                    {
                        what = " seq[" + seqIndex.ToString("X2") + "]";
                        seqRegs[seqIndex & 7] = value;
                        // Plane 2 alone selected for writing by code outside the VGA BIOS: the
                        // guest is about to write the font. Keep the code and registers once.
                        if (seqIndex == 2 && value == 4 && st.CS != 0xC000 && fontWriterCount < 6)
                        {
                            fontWriterCount++;
                            fontWriter.Append("font write set up at instr ").Append(total).Append(" by ")
                                .Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                                .Append(" CS base ").Append(st.CsBase.ToString("X8"))
                                .Append(" CR0 ").Append(st.CR0.ToString("X8"))
                                .Append(" EFLAGS ").Append(st.EFLAGS.ToString("X8"))
                                .Append("\n  DS ").Append(st.DS.ToString("X4")).Append(" base ").Append(st.DsBase.ToString("X8"))
                                .Append(" ES ").Append(st.ES.ToString("X4")).Append(" base ").Append(st.EsBase.ToString("X8"))
                                .Append(" ESI ").Append(st.ESI.ToString("X8")).Append(" EDI ").Append(st.EDI.ToString("X8"))
                                .Append(" ECX ").Append(st.ECX.ToString("X8"))
                                .Append("\n  code from EIP-0x40:");
                            for (uint b = 0; b < 0xA0; b++)
                            {
                                if (b % 16 == 0) fontWriter.Append("\n   ").Append((st.EIP - 0x40 + b).ToString("X4")).Append(':');
                                fontWriter.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + st.EIP - 0x40 + b).ToString("X2"));
                            }
                            fontWriter.Append('\n');
                        }
                    }
                    else if (port == 0x3CE) gfxIndex = value;
                    else if (port == 0x3CF)
                    {
                        what = " gfx[" + gfxIndex.ToString("X2") + "]";
                        gfxRegs[gfxIndex & 15] = value;
                    }
                    string line = "OUT " + port.ToString("X3") + " <= " + value.ToString("X2") + what
                        + " @" + st.CS.ToString("X4") + ":" + st.EIP.ToString("X8");
                    if (line == lastLine)
                    {
                        repeats++;
                        return;
                    }
                    if (repeats > 0)
                    {
                        ring[ringCount % RingSize] = "    (the line above " + repeats + " more times)";
                        ringCount++;
                        repeats = 0;
                    }
                    ring[ringCount % RingSize] = line + " instr " + total;
                    ringCount++;
                    lastLine = line;
                };

                // Who reads the VGA BIOS's 9x16 alternate-font table. INT 10h AX=1130h BH=07
                // answers C000:3597 in this BIOS, and the damaged glyphs hold the bytes that follow
                // that address, 17 bytes apart: a character code and 16 rows each.
                StringBuilder tableReads = new StringBuilder();
                int tableReadCount = 0;
                machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType) =>
                {
                    if (isWrite || total < 2_000_000 || address < 0xC3590 || address > 0xC361F || tableReadCount >= 60)
                    {
                        return;
                    }
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    // The board BIOS (F000) shadows the VGA BIOS and the VGA BIOS (C000) runs its
                    // own code from there; only other readers are of interest.
                    if (st.CS == 0xF000 || st.CS == 0xC000)
                    {
                        return;
                    }
                    tableReadCount++;
                    tableReads.Append("read ").Append(address.ToString("X5")).Append(" = ").Append(value.ToString("X2"))
                        .Append(" by ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                        .Append(" instr ").Append(total).Append('\n');
                    if (tableReadCount == 1)
                    {
                        tableReads.Append("  CS base ").Append(st.CsBase.ToString("X8")).Append(" CR0 ").Append(st.CR0.ToString("X8"))
                            .Append(" DS ").Append(st.DS.ToString("X4")).Append(" ES ").Append(st.ES.ToString("X4"))
                            .Append(" ESI ").Append(st.ESI.ToString("X8")).Append(" EDI ").Append(st.EDI.ToString("X8"))
                            .Append(" ECX ").Append(st.ECX.ToString("X8")).Append("\n  code from EIP-0x60:");
                        for (uint b = 0; b < 0xC0; b++)
                        {
                            if (b % 16 == 0) tableReads.Append("\n   ").Append((st.EIP - 0x60 + b).ToString("X4")).Append(':');
                            tableReads.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + st.EIP - 0x60 + b).ToString("X2"));
                        }
                        tableReads.Append('\n');
                    }
                };

                // The font as the BIOS loaded it: plane 2, 256 glyphs of 32 bytes, 16 rows used.
                byte[] biosFont = new byte[256 * 32];
                bool haveFont = false;
                bool wasGraphics = false;
                int graphicsSpells = 0;
                int damagedGlyphs = 0;
                for (int chunk = 0; chunk < 3000 && damagedGlyphs == 0; chunk++)
                {
                    total += machine.Run(1_000_000);
                    bool graphics = machine.Video.IsGraphicsMode;
                    bool oChanged = false;
                    for (int row = 0; row < 16; row++)
                    {
                        byte b = machine.Video.PeekPlaneByte(2, (uint)(0x6F * 32 + row));
                        if (b != lastO[row])
                        {
                            oChanged = true;
                            lastO[row] = b;
                        }
                    }
                    if (oChanged && glyphLog.Length < 200_000)
                    {
                        glyphLog.Append("glyph 6F at instr ").Append(total).Append(graphics ? " (graphics)" : " (text)").Append(':');
                        for (int row = 0; row < 16; row++)
                        {
                            glyphLog.Append(' ').Append(lastO[row].ToString("X2"));
                        }
                        glyphLog.Append("  seq2 ").Append(seqRegs[2].ToString("X2")).Append(" seq4 ").Append(seqRegs[4].ToString("X2"))
                            .Append(" gfx4 ").Append(gfxRegs[4].ToString("X2")).Append(" gfx5 ").Append(gfxRegs[5].ToString("X2"))
                            .Append(" gfx6 ").Append(gfxRegs[6].ToString("X2")).Append('\n');
                    }
                    if (!haveFont && !graphics && machine.Video.PeekPlaneByte(2, 0x41 * 32 + 8) != 0)
                    {
                        for (int i = 0; i < biosFont.Length; i++)
                        {
                            biosFont[i] = machine.Video.PeekPlaneByte(2, (uint)i);
                        }
                        haveFont = true;
                        report.Append("BIOS font kept at instr ").Append(total).Append('\n');
                    }
                    if (graphics && !wasGraphics)
                    {
                        graphicsSpells++;
                        report.Append("graphics mode from about instr ").Append(total).Append('\n');
                    }
                    if (!graphics && wasGraphics && haveFont)
                    {
                        report.Append("text mode again at about instr ").Append(total).Append(": ");
                        StringBuilder changed = new StringBuilder();
                        for (int g = 0; g < 256; g++)
                        {
                            for (int row = 0; row < 16; row++)
                            {
                                uint at = (uint)(g * 32 + row);
                                if (machine.Video.PeekPlaneByte(2, at) != biosFont[at])
                                {
                                    damagedGlyphs++;
                                    changed.Append(' ').Append(g.ToString("X2"));
                                    // What the glyph holds now, so its bytes can be found again
                                    // in memory or in the VGA BIOS.
                                    glyphLog.Append("glyph ").Append(g.ToString("X2")).Append(" now:");
                                    for (int r = 0; r < 16; r++)
                                    {
                                        glyphLog.Append(' ').Append(machine.Video.PeekPlaneByte(2, (uint)(g * 32 + r)).ToString("X2"));
                                    }
                                    glyphLog.Append('\n');
                                    break;
                                }
                            }
                        }
                        report.Append(damagedGlyphs).Append(" glyphs changed:").Append(changed).Append('\n');
                    }
                    wasGraphics = graphics;
                }

                report.Append('\n').Append(fontWriter).Append('\n').Append(tableReads).Append('\n').Append(glyphLog);
                string summary = report.ToString();
                report.Append("\nlast VGA register writes:\n");
                long first = ringCount > RingSize ? ringCount - RingSize : 0;
                for (long i = first; i < ringCount; i++)
                {
                    report.Append(ring[i % RingSize]).Append('\n');
                }
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-os-os2font.txt"), report.ToString());
                TestContext.Progress.WriteLine(summary);

                Assert.That(haveFont, Is.True, "the BIOS never set up a text font");
                Assert.That(graphicsSpells, Is.GreaterThan(0), "OS/2 never switched to graphics, so nothing was tested");
                Assert.That(damagedGlyphs, Is.EqualTo(0),
                    "the font is not what the BIOS loaded after OS/2's graphics screen; see retrocore-os-os2font.txt in the temp folder");
            }
            finally
            {
                // The machine holds the file open while it is mounted; let go of it first.
                machine.UnmountHardDisk(0);
                File.Delete(copy);
            }
        }

        // Fit the CD-ROM drive and put the named image from the PC/AT CD media folder in it.
        private static void InsertCd(PcAtMachineBase machine, string iso)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "CD", iso);
            Assert.That(File.Exists(image), Is.True, "The CD image must be at " + image);
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            Assert.That(machine.MountFile("cdrom", 0, image, true), Is.True, "put " + iso + " in the CD-ROM drive");
        }

        // The ELKS boot, login and shell answer, on any PC/AT model; tag names the screen log,
        // docs the folder of the documentation pictures (null for none).
        private static void ElksBootsToLoginAndRootGetsAShell(PcAtMachineBase machine, string tag, string? docs)
        {
            Step login = new Step("login:", null, "root\r", 2).Picture(docs, "01-login");
            Step shell = new Step("login: root", null, "echo RC-SHELL-OK\r", 5);
            string screen = Watch(machine, "elks-0.9.2-fd1440-minix.img", tag, 150, 0, login, shell);
            if (docs != null)
            {
                GuestDesktopDriver.DocsPicture(machine, docs, "02-root-shell");
            }

            Assert.That(login.Done, Is.True, "ELKS never showed login:");
            Assert.That(shell.Done, Is.True, "the login name was not echoed after login:");
            Assert.That(screen.Contains("\nRC-SHELL-OK "), Is.True, "the shell did not answer echo RC-SHELL-OK; last screen:\n" + screen);
        }

        /// <summary>
        /// Slackware 3.3 (Linux 2.0.30) on the 386: the <c>bare.i</c> boot floppy, the
        /// <c>color.gz</c> root floppy swapped in when the kernel asks for it, then root logs in
        /// and the shell runs a command.
        /// </summary>
        /// <remarks>
        /// <para>The images are the files <c>bootdsks.144/bare.i</c> and <c>rootdsks/color.gz</c>
        /// of mirrors.edge.kernel.org/slackware/slackware-3.3/, each padded with zeros to
        /// 1 474 560 bytes and kept as <c>slackware-3.3-boot-bare.img</c> and
        /// <c>slackware-3.3-root-color.img</c>. The kernel unpacks the root floppy into a RAM
        /// disk, so the machine gets 15 232 KB of extended memory (as for QNX).</para>
        /// <para>The shell is proven by its answer, as in the ELKS test.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot; needs the Slackware 3.3 floppies in the PC/AT Disks folder")]
        public void Slackware33_On386_BootsToLoginAndRootGetsAShell()
        {
            SlackwareBootsToLoginAndRootGetsAShell(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), "slackware", "slackware-3.3");
        }

        /// <summary>
        /// Slackware 3.3 on the 486 with its default BIOS (the Bochs BIOS): the same boot floppy,
        /// root floppy, login and shell answer as
        /// <see cref="Slackware33_On386_BootsToLoginAndRootGetsAShell"/>.
        /// </summary>
        [Test]
        [Explicit("OS boot; needs the Slackware 3.3 floppies in the PC/AT Disks folder")]
        public void Slackware33_On486_BootsToLoginAndRootGetsAShell()
        {
            SlackwareBootsToLoginAndRootGetsAShell(PcAtTestBios.WithExtendedRam(PcAtTestBios.New486(PcAtTestBios.Bochs), 15232), "slackware486", null);
        }

        /// <summary>
        /// Slackware 3.3 on the 486 board (CS4031 chipset, AMI BIOS, 16 MB of SIMMs), with drive A
        /// set to 1.44 MB in the BIOS setup: the same boot floppy, root floppy, login and shell
        /// answer as <see cref="Slackware33_On386_BootsToLoginAndRootGetsAShell"/>.
        /// </summary>
        [Test]
        [Explicit("BIOS setup and an OS boot; needs the Slackware 3.3 floppies in the PC/AT Disks folder")]
        public void Slackware33_OnAmi486Board_BootsToLoginAndRootGetsAShell()
        {
            SlackwareBootsToLoginAndRootGetsAShell(AmiCs4031Setup.PreparedBoard("1.44", null), "slackwareami486", null);
        }

        // The Slackware floppy boot to a root shell, on any PC/AT model; tag names the screen log,
        // docs the folder of the documentation pictures (null for none).
        private static void SlackwareBootsToLoginAndRootGetsAShell(PcAtMachineBase machine, string tag, string? docs)
        {
            Step boot = new Step("boot:", null, "\r", 2).Picture(docs, "01-boot-prompt");
            Step root = new Step("VFS: Insert root floppy", "slackware-3.3-root-color.img", "\r", 2).Picture(docs, "02-insert-root-floppy");
            Step login = new Step("login:", null, "root\r", 5).Picture(docs, "03-login");
            Step shell = new Step("login: root", null, "echo RC-SHELL-OK\r", 10);
            // The shell's answer is read the moment it is on the screen: Linux blanks an idle
            // console after a while (seen 2026-11-06: the answer was there at about 220 million
            // instructions and the screen was blank at the end of a 3600-million run).
            Step answer = new Step("\nRC-SHELL-OK ", null, string.Empty, 0).Picture(docs, "04-root-shell");
            string screen = Watch(machine, "slackware-3.3-boot-bare.img", tag, 150, 0, boot, root, login, shell, answer);

            Assert.That(boot.Done, Is.True, "LILO never showed boot:");
            Assert.That(root.Done, Is.True, "the kernel never asked for the root floppy");
            Assert.That(login.Done, Is.True, "Slackware never showed login:");
            Assert.That(shell.Done, Is.True, "the login name was not echoed after login:");
            Assert.That(answer.Done, Is.True, "the shell did not answer echo RC-SHELL-OK; last screen:\n" + screen);
        }

        /// <summary>
        /// A live 386 session for an installer that asks one question after another: the machine
        /// boots ONCE and keeps running while the answers are given one at a time from a file.
        /// </summary>
        /// <remarks>
        /// <para>Folder: retrocore-live in the temp folder. Every 2 million instructions the
        /// text screen is written to screen.txt. Each new line added to keys.txt is done once,
        /// in order: plain text is typed one character at a time (\r = Enter, \e = Esc,
        /// \t = Tab, \b = Backspace); "!mount NAME" puts NAME from the PC/AT Disks folder in A:;
        /// "!eject" takes the floppy out; "!wait TEXT" holds the lines after it until TEXT is on the screen; "!key NAME" presses a key with no character (a
        /// <see cref="HostKey"/> name, such as Down); "!reset" restarts the machine; "!stop" ends
        /// the session. Everything done is written to transcript.txt with the screen it answered,
        /// so a fixed test can be written from it once the whole install works.</para>
        /// <para>The hard disk is hda.img in the same folder, made once at 68 MB (the size of the
        /// drive type the BIOS picks, 1024 x 8 x 17) and kept between sessions; the first floppy
        /// is the Slackware 3.3 bare boot disk. The session ends after 6 hours of running at most.</para>
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live")]
        public void Live_PcAt386_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live");
            Directory.CreateDirectory(dir);
            string screenFile = Path.Combine(dir, "screen.txt");
            string keysFile = Path.Combine(dir, "keys.txt");
            string transcriptFile = Path.Combine(dir, "transcript.txt");
            string hdd = Path.Combine(dir, "hda.img");
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            if (!File.Exists(hdd))
            {
                using (FileStream fs = new FileStream(hdd, FileMode.CreateNew))
                {
                    fs.SetLength(68L * 1024 * 1024);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount " + hdd + " as C:");
            string first = Path.Combine(disks, "slackware-3.3-boot-bare.img");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(first), "slackware-3.3-boot-bare.img"), Is.True, "mount the boot floppy in A:");
            RunLiveSession(machine, dir, disks);
        }

        /// <summary>
        /// A live session on the 486 board (CS4031 chipset, AMI BIOS, 16 MB of SIMMs) for an
        /// installer, driven the same way as <see cref="Live_PcAt386_Session"/>.
        /// </summary>
        /// <remarks>
        /// Folder: retrocore-live-ami486 in the temp folder. The hard disk is hda.img there, made
        /// once at 68 MB (1024 x 8 x 17, drive type 36 of this BIOS) and kept between sessions.
        /// Before the session the BIOS setup sets Floppy Drive A: to 1.44 MB, Hard Disk C: to
        /// that type and the boot order to A: first (an installer restarts from its floppy after
        /// writing a partition table). The first floppy is MS-DOS 6.22 disk 1.
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live-ami486")]
        public void Live_Ami486Board_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-ami486");
            Directory.CreateDirectory(dir);
            string keysFile = Path.Combine(dir, "keys.txt");
            string hdd = Path.Combine(dir, "hda.img");
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            if (!File.Exists(hdd))
            {
                using (FileStream fs = new FileStream(hdd, FileMode.CreateNew))
                {
                    fs.SetLength(1024L * 8 * 17 * 512);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", hdd, true);
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount " + hdd + " as C:");
            const string first = "msdos-6.22-disk1.img";
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, first)), first), Is.True, "mount the first floppy in A:");
            RunLiveSession(machine, dir, disks);
        }

        /// <summary>
        /// A live session on the 486 board (CS4031 chipset, AMI BIOS) for a Unix installer that
        /// starts from a floppy and reads the CD, driven the same way as
        /// <see cref="Live_PcAt386_Session"/>, with the test gateway on the NE2000.
        /// </summary>
        /// <remarks>
        /// Folder: retrocore-live-unix in the temp folder. The hard disk is hda.img there, made
        /// once at 127.5 MB (1024 x 15 x 17, drive type 32 of this BIOS) and kept between
        /// sessions. The BIOS setup sets Floppy Drive A: to 1.44 MB, Hard Disk C: to that type and
        /// the boot order to A: first. The first floppy is the FreeBSD 2.2.8 boot floppy, the CD
        /// is the FreeBSD 2.2.8 mini CD. The NE2000 (300h, IRQ 9) has the test gateway 10.0.2.2
        /// on its network.
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live-unix")]
        public void Live_Ami486Board_UnixCd_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-unix");
            Directory.CreateDirectory(dir);
            string keysFile = Path.Combine(dir, "keys.txt");
            string hdd = Path.Combine(dir, "hda.img");
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            if (!File.Exists(hdd))
            {
                using (FileStream fs = new FileStream(hdd, FileMode.CreateNew))
                {
                    fs.SetLength(1024L * 15 * 17 * 512);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", hdd, true);
            InsertCd(machine, "freebsd-2.2.8-mini.iso");
            RetroCore.Machines.RiscV.Tests.GatewayResponder gateway = new RetroCore.Machines.RiscV.Tests.GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount " + hdd + " as C:");
            const string first = "freebsd-2.2.8-boot.img";
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, first)), first), Is.True, "mount the first floppy in A:");
            try
            {
                RunLiveSession(machine, dir, disks);
            }
            finally
            {
                machine.Ethernet.Stop();
                File.WriteAllText(Path.Combine(dir, "gateway.txt"), "echo replies " + gateway.EchoReplies + "\n");
            }
        }

        /// <summary>
        /// A live session on the 486 board (CS4031 chipset, AMI BIOS) for the NetBSD 1.3.3
        /// installer, driven the same way as <see cref="Live_PcAt386_Session"/>.
        /// </summary>
        /// <remarks>
        /// Folder: retrocore-live-netbsd in the temp folder. C: is hda.img there, made once at
        /// 127.5 MB (type 32) and kept between sessions. D: (the slave on the first IDE channel) is
        /// a temporary copy of the MS-DOS 6.22 test disk with the NetBSD sets kern, base, etc,
        /// comp, man, misc and text added to its root folder: NetBSD 1.3.3 has no CD image, and
        /// its installer reads the sets from an "unmounted file system", here the MS-DOS one. The
        /// NE2000 keeps its standard 300h, IRQ 2 (9 on the AT). NetBSD's GENERIC kernel looks for
        /// ne0 at 280h, IRQ 9 and ne1 at 300h, IRQ 10 (its INSTALL file); the card's jumpers offer
        /// neither 280h nor IRQ 10, so the GENERIC kernel does not find this card.
        /// The first floppy is the NetBSD boot floppy.
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live-netbsd")]
        public void Live_Ami486Board_NetBsd133_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-netbsd");
            Directory.CreateDirectory(dir);
            string keysFile = Path.Combine(dir, "keys.txt");
            string hdd = Path.Combine(dir, "hda.img");
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disks = Path.Combine(media, "Disks");
            if (!File.Exists(hdd))
            {
                using (FileStream fs = new FileStream(hdd, FileMode.CreateNew))
                {
                    fs.SetLength(FreeBsd228DiskBytes);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            string sets = Path.Combine(dir, "sets.img");
            NetBsd133SetsDisk(media, sets);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", hdd, true);
            RetroCore.Machines.RiscV.Tests.GatewayResponder gateway = new RetroCore.Machines.RiscV.Tests.GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount " + hdd + " as C:");
            Assert.That(machine.MountHardDiskFile(1, sets), Is.True, "mount the sets disk as D:");
            const string first = "netbsd-1.3.3-boot.img";
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, first)), first), Is.True, "mount the first floppy in A:");
            try
            {
                RunLiveSession(machine, dir, disks);
            }
            finally
            {
                machine.Ethernet.Stop();
                machine.UnmountHardDisk(1);
                try { File.Delete(sets); } catch (IOException) { }
                File.WriteAllText(Path.Combine(dir, "gateway.txt"), "echo replies " + gateway.EchoReplies + "\n");
            }
        }

        /// <summary>
        /// A live session on the 486 board (CS4031 chipset, AMI BIOS) for the COHERENT 4.0.1
        /// installer, driven the same way as <see cref="Live_PcAt386_Session"/>.
        /// </summary>
        /// <remarks>
        /// Folder: retrocore-live-coherent in the temp folder. C: is hda.img there, made once at
        /// 68 MB (1024 x 8 x 17, type 36 of this BIOS) and kept between sessions; the BIOS setup
        /// sets the boot order to A: first. The first floppy is COHERENT disk 1 (the boot disk);
        /// <c>!mount coherent-4.0.1-disk2.img</c> and so on change disks.
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live-coherent")]
        public void Live_Ami486Board_Coherent401_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-coherent");
            Directory.CreateDirectory(dir);
            string keysFile = Path.Combine(dir, "keys.txt");
            string hdd = Path.Combine(dir, "hda.img");
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            if (!File.Exists(hdd))
            {
                using (FileStream fs = new FileStream(hdd, FileMode.CreateNew))
                {
                    fs.SetLength(1024L * 8 * 17 * 512);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", hdd, true);
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount " + hdd + " as C:");
            const string first = "coherent-4.0.1-disk1.img";
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, first)), first), Is.True, "mount the first floppy in A:");
            RunLiveSession(machine, dir, disks);
        }

        /// <summary>
        /// A live session on the 486 board (CS4031 chipset, AMI BIOS) for the NetWare 3.12
        /// install, driven the same way as <see cref="Live_Ami486Board_Coherent401_Session"/>.
        /// </summary>
        /// <remarks>
        /// Folder: retrocore-live-netware in the temp folder. C: is hda.img there, made once as
        /// a copy of the MS-DOS 6.22 test disk (HardDisks/unittest-msdos-6.22-ami486.img, never
        /// written itself); D: is hdb.img, a blank 68 MB disk (1024 x 8 x 17) for the NetWare
        /// partition, since the DOS partition fills all of C:. Both are kept between sessions.
        /// The NE2000 talks to the test gateway. Boot order A: first; the first floppy is the
        /// NetWare install disk, but the session starts with it out (<c>!eject</c>, <c>!reset</c>)
        /// so DOS starts from C:, then <c>!mount netware-3.12-install.img</c> and
        /// <c>A:INSTALL</c>.
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live-netware")]
        public void Live_Ami486Board_NetWare312_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-netware");
            Directory.CreateDirectory(dir);
            string keysFile = Path.Combine(dir, "keys.txt");
            string hda = Path.Combine(dir, "hda.img");
            string hdb = Path.Combine(dir, "hdb.img");
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disks = Path.Combine(media, "Disks");
            if (!File.Exists(hda))
            {
                string dos = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-ami486.img");
                Assert.That(File.Exists(dos), Is.True, "The MS-DOS 6.22 test disk must be at " + dos);
                File.Copy(dos, hda);
            }
            if (!File.Exists(hdb))
            {
                using (FileStream fs = new FileStream(hdb, FileMode.CreateNew))
                {
                    fs.SetLength(Coherent401DiskBytes);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", hda, true);
            RetroCore.Machines.RiscV.Tests.GatewayResponder gateway = new RetroCore.Machines.RiscV.Tests.GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            Assert.That(machine.MountHardDiskFile(0, hda), Is.True, "mount " + hda + " as C:");
            Assert.That(machine.MountHardDiskFile(1, hdb), Is.True, "mount " + hdb + " as D:");
            const string first = "netware-3.12-install.img";
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, first)), first), Is.True, "mount the install disk in A:");
            try
            {
                RunLiveSession(machine, dir, disks);
            }
            finally
            {
                machine.Ethernet.Stop();
                machine.UnmountHardDisk(1);
                File.WriteAllText(Path.Combine(dir, "gateway.txt"), "echo replies " + gateway.EchoReplies + "\n");
            }
        }

        /// <summary>
        /// A live SCO UNIX System V/386 Release 3.2.0 install session on the 486 CS4031 board,
        /// driven by hand through the files in the session folder, to learn the installer's
        /// questions before the install test is written.
        /// </summary>
        /// <remarks>
        /// Folder: retrocore-live-scounix in the temp folder. C: is hda.img there, a blank 68 MB
        /// disk (1024 x 8 x 17, drive type 36), kept between sessions. Drive A: is 1.2 MB, the
        /// size of the kit's 5.25-inch floppies; the session starts with N1 (the boot disk) in A:
        /// and boot order A: first. The NE2000 talks to the test gateway.
        /// </remarks>
        [Test]
        [Explicit("live session driven by hand through files in %TEMP%\\retrocore-live-scounix")]
        public void Live_Ami486Board_ScoUnix320_Session()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-scounix");
            Directory.CreateDirectory(dir);
            string keysFile = Path.Combine(dir, "keys.txt");
            string hda = Path.Combine(dir, "hda.img");
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disks = Path.Combine(media, "Disks");
            if (!File.Exists(hda))
            {
                using (FileStream fs = new FileStream(hda, FileMode.CreateNew))
                {
                    fs.SetLength(Coherent401DiskBytes);
                }
            }
            if (!File.Exists(keysFile))
            {
                File.WriteAllText(keysFile, string.Empty);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.2", hda, true);
            RetroCore.Machines.RiscV.Tests.GatewayResponder gateway = new RetroCore.Machines.RiscV.Tests.GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            Assert.That(machine.MountHardDiskFile(0, hda), Is.True, "mount " + hda + " as C:");
            const string first = "sco-unix-3.2.0-n1.img";
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, first)), first), Is.True, "mount N1 in A:");
            // Every write to the printer adapter's control port (37Ah) is logged with the CPU's
            // instruction and clock counts, to measure the INIT pulses SCO sends.
            StringBuilder printerWrites = new StringBuilder();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (!isWrite || port != 0x37A)
                {
                    return;
                }
                ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                printerWrites.Append("OUT 037A <= ").Append(value.ToString("X2"))
                    .Append(" @").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                    .Append(" instr ").Append(machine.Cpu80x86.TotalInstructionsExecuted)
                    .Append(" cycles ").Append(machine.Cpu80x86.TotalCycles).Append('\n');
                try { File.WriteAllText(Path.Combine(dir, "printer-writes.txt"), printerWrites.ToString()); } catch (IOException) { }
            };
            // Every access to the floppy controller (3F0h-3F7h) in order, with the instruction
            // count; a run of the same read giving the same value is one line with a repeat count.
            StreamWriter floppyLog = new StreamWriter(Path.Combine(dir, "floppy-ports.txt"));
            ushort lastPort = 0;
            byte lastValue = 0;
            bool lastWrite = true;
            long repeats = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port < 0x3F0 || port > 0x3F7)
                {
                    return;
                }
                if (!isWrite && !lastWrite && port == lastPort && value == lastValue)
                {
                    repeats++;
                    return;
                }
                if (repeats > 0)
                {
                    floppyLog.Write("  (x" + (repeats + 1) + ")");
                }
                floppyLog.Write('\n');
                floppyLog.Write((isWrite ? "OUT " : "IN  ") + port.ToString("X3") + (isWrite ? " <= " : " => ") + value.ToString("X2")
                    + " instr " + machine.Cpu80x86.TotalInstructionsExecuted);
                lastPort = port;
                lastValue = value;
                lastWrite = isWrite;
                repeats = 0;
            };
            try
            {
                RunLiveSession(machine, dir, disks);
            }
            finally
            {
                machine.Ethernet.Stop();
                floppyLog.Dispose();
                File.WriteAllText(Path.Combine(dir, "gateway.txt"), "echo replies " + gateway.EchoReplies + "\n");
            }
        }

        /// <summary>
        /// The SCO UNIX 3.2.0 disk the install test keeps, by file name in the PC/AT HardDisks
        /// media folder (68 MB, AMI BIOS drive type 36).
        /// </summary>
        internal const string ScoUnix320Disk = "unittest-sco-unix-3.2.0.img";

        /// <summary>
        /// Installs SCO UNIX System V/386 Release 3.2.0 on the 486 board with the AMI BIOS onto a
        /// blank 68 MB hard disk from its 5.25-inch 1.2 MB floppies (N1 to N5 and B1 to B8), then
        /// starts it from the hard disk, logs in as root and runs uname.
        /// </summary>
        /// <remarks>
        /// <para>Every answer below was found in live sessions
        /// (<see cref="Live_Ami486Board_ScoUnix320_Session"/>, 2026-11-23); the screen texts waited
        /// for are copied from them. The serial number and activation key are the ones that came
        /// with the disk set.</para>
        /// <para>The install runs in three parts, each on a machine just switched on, with the same
        /// hard disk: the hard disk set-up from N1 and N2, which ends with "Safe to Power Off"; the
        /// base and installation disks from N1, which ends the same way; and the first start from
        /// the hard disk. The machine is switched off where the installer says it is safe, rather
        /// than restarted by SCO itself, because SCO's kernel sends the printer an INIT pulse of
        /// 2.3 us each time it starts and the printer model stops on a pulse that short after a
        /// restart without power-off (BUGS.md, parallel printer row, item 6); just after power-on
        /// the adapter already holds INIT low, so the pulse is not seen.</para>
        /// <para>The texts waited for at the end of parts 1 and 2 are the message itself,
        /// "**   Safe to Power Off   **", not the line before it that names it with wider spacing:
        /// a first run that stopped on that line switched the machine off before SCO had written
        /// its last blocks, and the first start ran fsck (2026-11-23).</para>
        /// <para>SCO asks for N4 at no point of this install. The base system has no TCP/IP, so
        /// there is no network test.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install, about 25 billion instructions; needs the SCO UNIX 3.2.0 floppies (sco-unix-3.2.0-n1 to -n5 and -b1 to -b8) in the PC/AT Disks folder")]
        public void ScoUnix320_OnAmi486Board_InstallsFromFloppies_AndStartsFromTheHardDisk()
        {
            const string docs = "sco-unix-3.2.0/install";
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(Path.GetTempPath(), "retrocore-scounix-" + System.Guid.NewGuid().ToString("N") + ".img");
            using (FileStream fs = new FileStream(disk, FileMode.CreateNew))
            {
                fs.SetLength(Coherent401DiskBytes);
            }
            try
            {
                // Part 1: the hard disk set-up.
                PcAt486Cs4031Machine first = AmiCs4031Setup.PreparedBoard("1.2", disk, true);
                Assert.That(first.MountHardDiskFile(0, disk), Is.True, "mount the blank disk as C:");
                Step[] part1 =
                {
                    new Step("Boot", null, "\r", 2).Picture(docs, "01-boot"),
                    new Step("Insert N2 (Filesystem) floppy and press <Return>", "sco-unix-3.2.0-n2.img", "\r", 2),
                    new Step("1. American", null, "1\r", 2).Picture(docs, "02-keyboard"),
                    new Step("2. Automatic Installation (use system defaults)", null, "2\r", 2).Picture(docs, "03-disk-set-up"),
                    new Step("Are you sure you wish to do this (y or n):", null, "y\r", 2),
                    new Step("Press <Return> to reboot the system and continue the installation.", null, "\r", 2).Picture(docs, "04-disk-ready"),
                    new Step("**   Safe to Power Off   **", null, string.Empty, 2),
                };
                string screen = Watch(first, "sco-unix-3.2.0-n1.img", "scounix-part1", 3000, 0, null, part1);
                first.UnmountHardDisk(0);
                AssertAllReached(part1, screen);

                // Part 2: the base and installation disks.
                PcAt486Cs4031Machine second = AmiCs4031Setup.PreparedBoard("1.2", disk, true);
                Assert.That(second.MountHardDiskFile(0, disk), Is.True, "mount the disk as C:");
                System.Collections.Generic.List<Step> list = new System.Collections.Generic.List<Step>
                {
                    new Step("Boot", null, "\r", 2),
                    new Step("floppy door is closed and press <Return>:", null, "\r", 2),
                };
                for (int b = 1; b <= 8; b++)
                {
                    Step volume = new Step("(Base Utilities) volume B" + b, "sco-unix-3.2.0-b" + b + ".img", "\r", 2);
                    list.Add(b == 1 ? volume.Picture(docs, "05-base-disks") : volume);
                }
                for (int n = 1; n <= 3; n++)
                {
                    list.Add(new Step("(Installation) volume N" + n, "sco-unix-3.2.0-n" + n + ".img", "\r", 2));
                }
                list.AddRange(new Step[]
                {
                    new Step("Enter your serial number or enter q to quit:", null, "SOT552746\r", 2).Picture(docs, "06-serial-number"),
                    new Step("Enter your activation key or enter q to quit:", null, "cpstnkko\r", 2),
                    new Step("Are you in North America? (y/n)", null, "n\r", 2),
                    new Step("Enter 1-9 characters or enter q to quit:", null, "GMT\r", 2),
                    new Step("numbers for locations east of GMT) or enter q to quit:", null, "0\r", 2),
                    new Step("apply at your location? (y/n)", null, "n\r", 2),
                    new Step("(Installation) volume N5", "sco-unix-3.2.0-n5.img", "\r", 2),
                    new Step("2. Install additional software now", null, "1\r", 2).Picture(docs, "07-disk-usage"),
                    new Step("2. Use System Administration Shell now", null, "1\r", 2),
                    new Step("Enter choice (default is 1):", null, "1\r", 2),
                    new Step("New password:", null, "retro1x9\r", 2),
                    new Step("Re-enter new password:", null, "retro1x9\r", 2),
                    new Step("Press <Return> to reboot the newly installed system.", null, "\r", 2),
                    new Step("**   Safe to Power Off   **", null, string.Empty, 2).Picture(docs, "08-installed"),
                });
                Step[] part2 = list.ToArray();
                screen = Watch(second, "sco-unix-3.2.0-n1.img", "scounix-part2", 8000, 0, null, part2);
                AssertAllReached(part2, screen);
                // The BIOS settings this board saved in its setup (drive A: 1.2 MB, C: type 36,
                // A: before C:), written to a temp folder for the setups that start this disk.
                // Saved before the disk is taken out, which clears the drive type in the CMOS.
                string nvram = Path.Combine(Path.GetTempPath(), "retrocore-scounix-nvram");
                Directory.CreateDirectory(nvram);
                second.NvramDirectoryOverride = nvram;
                second.Stop();
                TestContext.Progress.WriteLine("BIOS settings saved in " + nvram);
                second.UnmountHardDisk(0);
                string kept = Path.Combine(media, "HardDisks", ScoUnix320Disk);
                File.Copy(disk, kept, true);
                TestContext.Progress.WriteLine("installed disk kept as " + kept);

                // Part 3: the first start from the hard disk.
                StartsAndLogsIn(kept, "scounix-part3", docs);
            }
            finally
            {
                try { File.Delete(disk); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Starts the SCO UNIX 3.2.0 disk the install test keeps, logs in as root and runs uname.
        /// </summary>
        [Test]
        [Explicit("starts SCO UNIX 3.2.0 from the installed disk (some minutes); needs the disk the install test keeps")]
        public void ScoUnix320_InstalledDisk_StartsAndLogsIn()
        {
            string kept = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", ScoUnix320Disk);
            Assert.That(File.Exists(kept), Is.True, "The SCO UNIX 3.2.0 disk must be at " + kept);
            StartsAndLogsIn(kept, "scounix-start", "sco-unix-3.2.0/install");
        }

        // Switched on with the SCO UNIX 3.2.0 disk as C: (a copy) and nothing in A:: nobody
        // answers the Boot prompt, so SCO starts by itself and goes straight to multi-user
        // ("Autoboot"); root logs in and uname names the system.
        private static void StartsAndLogsIn(string disk, string tag, string? docs)
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.2", disk, false);
            Step[] steps =
            {
                new Step("scosysv!login:", null, "root\r", 2).Picture(docs, "09-login"),
                new Step("Password:", null, "retro1x9\r", 2),
                new Step("The Santa Cruz Operation, Inc.", null, "uname -a\r", 3),
                new Step("unix scosysv 3.2 2 i386", null, string.Empty, 2).Picture(docs, "10-shell"),
            };
            string screen = Watch(machine, null, tag, 2000, 0, disk, (string?)null, steps);
            AssertAllReached(steps, screen);
        }

        // Fails with the first step not reached and the last screen.
        private static void AssertAllReached(Step[] steps, string screen)
        {
            int reached = 0;
            while (reached < steps.Length && steps[reached].Done)
            {
                reached++;
            }
            Assert.That(reached, Is.EqualTo(steps.Length),
                (reached < steps.Length ? "stopped waiting for \"" + steps[reached].When.Replace("\n", "\\n").Trim() + "\"" : string.Empty)
                + "; last screen:\n" + screen);
        }

        /// <summary>
        /// The NetWare 3.12 server disks the install test keeps, by file name in the PC/AT
        /// HardDisks media folder: C: (the MS-DOS 6.22 disk with the server's start-up files in
        /// C:\SERVER.312, AMI BIOS type 36) and D: (the NetWare partition with volume SYS, type 36).
        /// </summary>
        internal const string NetWare312Disk = "unittest-netware-3.12.img";

        /// <summary>The D: disk of <see cref="NetWare312Disk"/>.</summary>
        internal const string NetWare312SysDisk = "unittest-netware-3.12-sys.img";

        /// <summary>
        /// NetWare 3.12 (10 user) on the 486 board (CS4031 chipset, AMI BIOS), installed from
        /// MS-DOS 6.22 on C: (a temporary copy of the MS-DOS test disk) with volume SYS on a blank
        /// 68 MB D:; the NE2000 is bound to IPX and to IP, PING gets answers from the test
        /// gateway, VOLUMES and CONFIG are read, and after a restart the server starts by itself
        /// from the hard disk with SYS mounted.
        /// </summary>
        /// <remarks>
        /// <para>Every answer below was found in one live session
        /// (<see cref="Live_Ami486Board_NetWare312_Session"/>, 2026-11-22) that went through the
        /// whole install, pinged the gateway 88 times with every reply back, and started the
        /// server again from the hard disk; the screen texts waited for are copied from it.</para>
        /// <para>The DOS partition fills all of C:, so NetWare's own partition and volume SYS go
        /// on the second disk (device 1 in INSTALL.NLM). The disk driver is ISADISK (port 1F0,
        /// interrupt E). The NE2000 is at 300h on interrupt 2 (its jumper; IRQ 9 on the AT), with
        /// frame Ethernet 802.2 for IPX (network 1) and Ethernet II for IP (10.0.2.15). The menus
        /// are driven with the arrow keys: each Down below moves one entry from the entry the menu
        /// starts on, as the live session showed.</para>
        /// <para>The internal IPX number is the random one the installer offers.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install, about 16 billion instructions; needs the NetWare 3.12 floppies (netware-3.12-install.img, -system1 to -system8, -unicode) in the PC/AT Disks folder and unittest-msdos-6.22-ami486.img in HardDisks")]
        public void NetWare312_OnAmi486Board_InstallsFromMsDos_PingsTheGateway_AndStartsFromTheHardDisk()
        {
            const string docs = "netware-3.12/install";
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string dos = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-ami486.img");
            Assert.That(File.Exists(dos), Is.True, "The MS-DOS 6.22 test disk must be at " + dos);
            string sys = Path.Combine(Path.GetTempPath(), "retrocore-netware-sys-" + System.Guid.NewGuid().ToString("N") + ".img");
            using (FileStream fs = new FileStream(sys, FileMode.CreateNew))
            {
                fs.SetLength(Coherent401DiskBytes);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", dos, true);
            RetroCore.Machines.RiscV.Tests.GatewayResponder gateway = new RetroCore.Machines.RiscV.Tests.GatewayResponder();
            machine.Ethernet.SetBackend(gateway);
            machine.Ethernet.Start();
            bool keep = false;
            try
            {
                Assert.That(machine.MountHardDiskFile(1, sys), Is.True, "mount the blank SYS disk as D:");
                const char esc = (char)27;

                // DOS starts from C:; the install disk goes in A:.
                Step drive = new Step("C:\\>", "netware-3.12-install.img", "A:\r", 5);
                Step install = new Step("A:\\>", null, "INSTALL\r", 1);
                Step note = new Step("Press any key to continue", null, "\r", 1).Picture(docs, "01-frame-type-note");
                Step fresh = new Step("Install new NetWare v3.12", null, "\r", 2).Picture(docs, "02-install-menu");
                Step retain = new Step("Retain current disk partitions", null, "\r", 1);
                Step name = new Step("Enter Server Name:", null, "RETRO\r", 1);
                Step ipx = new Step("Internal network number:", null, "\r", 1);
                Step copy = new Step("Change current destination path", null, "\r", 1);
                Step system1 = new Step("labeled \"NetWare 3.12 SYSTEM_1\"", "netware-3.12-system1.img", "\r", 2);
                Step system2 = new Step("labeled \"NetWare 3.12 SYSTEM_2\"", "netware-3.12-system2.img", "\r", 2);
                Step unicode = new Step("labeled \"NetWare 3.12 UNICODE (tm)\"", "netware-3.12-unicode.img", "\r", 2);
                Step locale = new Step("Accept locale settings  <F10>", null, HostKey.F10, 2).Picture(docs, "03-locale");
                Step names = new Step("DOS Filename Format (recommended)", null, "\r", 1);
                Step setCommands = new Step("special startup set commands?", null, "\r", 1);
                // Yes: AUTOEXEC.BAT starts the server, so the disk starts it by itself.
                Step autoexecYes = new Step("Do you want AUTOEXEC.BAT to load SERVER.EXE?", null, HostKey.Down, 2);
                Step autoexec = new Step("Do you want AUTOEXEC.BAT to load SERVER.EXE?", null, "\r", 2);
                Step autoexecPath = new Step("Enter the path to your AUTOEXEC.BAT file", null, "\r", 1);

                // The server console.
                Step isadisk = new Step("RETRO:", null, "LOAD ISADISK\r", 5).Picture(docs, "04-server-console");
                Step port = new Step("I/O port: 1F0", null, "\r", 1);
                Step irq = new Step("Interrupt number: E", null, "\r", 1);
                Step loadInstall = new Step("RETRO:", null, "LOAD INSTALL\r", 3).Times(2);

                // INSTALL.NLM: a NetWare partition on device 1 (D:).
                Step diskOptions = new Step("Use the arrow keys to highlight an option, then press <ENTER>.", null, "\r", 2).Picture(docs, "05-install-nlm");
                Step partitionTables = new Step("Available Disk Options", null, "\r", 2);
                Step device1 = new Step("Available Disk Drives", null, HostKey.Down, 2).Picture(docs, "06-disk-drives");
                Step device1Go = new Step("Device #  1 ISA Type 036", null, "\r", 2);
                Step noTable = new Step("No partition table exists on this drive", null, esc.ToString(), 2);
                Step newTable = new Step("Create a New Partition Table?", null, HostKey.Down, 2);
                Step newTableYes = new Step("Create a New Partition Table?", null, "\r", 2);
                Step createPartition = new Step("Create NetWare Partition", null, HostKey.Down, 2);
                Step createPartitionGo = new Step("Create NetWare Partition", null, "\r", 2);
                Step partitionInfo = new Step("Redirection Area", null, esc.ToString(), 2).Picture(docs, "07-netware-partition");
                Step createYes = new Step("Create Partition?", null, HostKey.Down, 2);
                Step createGo = new Step("Create Partition?", null, "\r", 2);
                Step partitionMade = new Step("NetWare Partition                     0     1022", null, new string(esc, 3), 3);

                // Volume SYS, mounted.
                Step volumeOptions = new Step("Volume Options", null, HostKey.Down, 3);
                Step volumeOptionsGo = new Step("Volume Options", null, "\r", 2);
                Step insertVolume = new Step("Press <INSERT> to create a new volume.", null, HostKey.Insert, 2);
                Step newVolume = new Step("New Volume Information", null, esc.ToString(), 2).Picture(docs, "08-volume-sys");
                Step createVolume = new Step("Create Volume?", null, HostKey.Down, 2);
                Step createVolumeGo = new Step("Create Volume?", null, "\r", 2);
                // The list with SYS comes back once the volume is made.
                Step openSys = new Step("Press <DELETE> to remove the highlighted volume.", null, "\r", 10);
                // Down twice to the Status field: only Name, Segments and Status take the cursor
                // (Block Size and Size are skipped), and a third Down goes round to Name again.
                Step[] toStatus = new Step[2];
                for (int d = 0; d < 2; d++)
                {
                    toStatus[d] = new Step("Status: Not Mounted", null, HostKey.Down, 2);
                }
                Step status = new Step("Status: Not Mounted", null, "\r", 2);
                Step mount = new Step("Volume Status", null, "\r", 2);
                Step mounted = new Step("Status: Mounted", null, new string(esc, 2), 2);

                // System and public files from every floppy.
                Step systemOptions = new Step("Installation Options", null, HostKey.Down, 3);
                Step systemOptionsGo = new Step("Installation Options", null, "\r", 2);
                Step copyFiles = new Step("Available System Options", null, "\r", 2).Picture(docs, "09-system-options");
                Step fileInstall = new Step("Insert disk \"NetWare 3.12 INSTALL Diskette\"", "netware-3.12-install.img", "\r", 2);
                Step fileUnicode = new Step("Insert disk \"NetWare 3.12 Unicode (TM) (UNICODE)\"", "netware-3.12-unicode.img", "\r", 2);
                Step[] fileSystem = new Step[8];
                for (int d = 0; d < 8; d++)
                {
                    fileSystem[d] = new Step("Insert disk \"NetWare 3.12 SYSTEM_" + (d + 1) + "\"", "netware-3.12-system" + (d + 1) + ".img", "\r", 2);
                }
                Step uploaded = new Step("File Upload Complete", null, esc.ToString(), 2).Picture(docs, "10-files-copied");
                Step startupDown = new Step("Create STARTUP.NCF File", null, HostKey.Down, 3);
                Step startupDown2 = new Step("Create STARTUP.NCF File", null, HostKey.Down, 2);
                Step startup = new Step("Create STARTUP.NCF File", null, "\r", 2);
                Step startupPath = new Step("Path For STARTUP.NCF File", null, "\r", 2);
                Step startupFile = new Step("load ISADISK port=1F0 int=E", null, esc.ToString(), 2);
                Step startupSave = new Step("Save STARTUP.NCF File?", null, HostKey.Down, 2);
                Step startupSaveGo = new Step("Save STARTUP.NCF File?", null, "\r", 2);
                Step leave = new Step("Return To Main Menu", null, new string(esc, 2), 3);
                Step exitInstall = new Step("Exit Install", null, HostKey.Down, 2);
                Step exitInstallGo = new Step("Exit Install", null, "\r", 2);

                // The network card: IPX on 802.2, IP on Ethernet II, then PING the gateway.
                Step ne2000 = new Step("Bindery open requested by the SERVER", null, "LOAD NE2000\r", 3);
                Step nePort = new Step("I/O port: 300", null, "\r", 1);
                Step neIrq = new Step("Interrupt number: 3", null, "\b2\r", 1);
                Step bindIpx = new Step("Interrupt number: 2", null, "BIND IPX TO NE2000 NET=1\r", 5);
                Step neII = new Step("IPX LAN protocol bound to Novell NE2000", null, "LOAD NE2000 PORT=300 INT=2 FRAME=ETHERNET_II NAME=NEII\r", 2);
                Step tcpip = new Step("Previously loaded module was used re-entrantly", null, "LOAD TCPIP\r", 2);
                Step bindIp = new Step("NetWare IPX STREAMS Driver", null, "BIND IP TO NEII ADDR=10.0.2.15 MASK=255.255.255.0\r", 5);
                Step ping = new Step("IP: Bound to board 2", null, "LOAD PING\r", 3);
                Step target = new Step("Host name:", null, "10.0.2.2\r", 2);
                // Enter only takes the host name; the form stays open, and Escape starts pinging.
                Step startPing = new Step("IP packet size to send in bytes", null, esc.ToString(), 2);
                Step replies = new Step(" 100% ", null, esc.ToString(), 20).Picture(docs, "11-ping");
                Step exitPing = new Step("Exit Ping?", null, HostKey.Down, 2);
                Step exitPingGo = new Step("Exit Ping?", null, "\r", 2);
                Step volumes = new Step("NetWare NLM Utility User Interface", null, "VOLUMES\r", 3);
                Step config = new Step("Mounted Volumes", null, "CONFIG\r", 2).Picture(docs, "12-volumes");

                // AUTOEXEC.NCF with what is loaded now, and the two IP lines added at its end.
                Step install2 = new Step("LAN protocol: IP  address 10.0.2.15", null, "LOAD INSTALL\r", 2).Picture(docs, "13-config");
                Step system2Down = new Step("Use the arrow keys to highlight an option, then press <ENTER>.", null, HostKey.Down, 3);
                Step system2Down2 = new Step("Use the arrow keys to highlight an option, then press <ENTER>.", null, HostKey.Down, 2);
                Step system2Go = new Step("Use the arrow keys to highlight an option, then press <ENTER>.", null, "\r", 2);
                Step autoexecDown = new Step("Available System Options", null, HostKey.Down, 2);
                Step autoexecGo = new Step("Available System Options", null, "\r", 2);
                Step[] toEnd = new Step[6];
                for (int d = 0; d < 6; d++)
                {
                    toEnd[d] = new Step("File Server AUTOEXEC.NCF File", null, HostKey.Down, 1);
                }
                Step addIp = new Step("File Server AUTOEXEC.NCF File", null, "load TCPIP\rbind IP to NEII addr=10.0.2.15 mask=255.255.255.0\r", 2);
                Step autoexecDone = new Step("bind IP to NEII addr=10.0.2.15 mask=255.255.255.0", null, esc.ToString(), 2).Picture(docs, "14-autoexec-ncf");
                Step autoexecSave = new Step("Save AUTOEXEC.NCF File?", null, HostKey.Down, 2);
                Step autoexecSaveGo = new Step("Save AUTOEXEC.NCF File?", null, "\r", 2);
                Step leave2 = new Step("Return To Main Menu", null, new string(esc, 2), 3);
                Step exit2 = new Step("Exit Install", null, HostKey.Down, 2);
                Step exit2Go = new Step("Exit Install", null, "\r", 2);
                Step down = new Step("RETRO:", null, "DOWN\r", 10);
                Step exitServer = new Step("Type EXIT to return to DOS.", null, "EXIT\r", 2);

                // Restart with no floppy: AUTOEXEC.BAT starts the server from C:, which mounts
                // SYS and binds both protocols by itself.
                Step restart = Step.EjectAndReset("Insert disk with batch file", 2);
                Step started = new Step("IP: Bound to board 2", null, "VOLUMES\r", 10).Picture(docs, "15-started-from-the-hard-disk");
                Step sysMounted = new Step("SYS                         DOS", null, "DOWN\r", 2);
                Step shutDown = new Step("Server RETRO has been shut down.", null, string.Empty, 0);

                System.Collections.Generic.List<Step> list = new System.Collections.Generic.List<Step>
                {
                    drive, install, note, fresh, retain, name, ipx, copy, system1, system2, unicode, locale, names,
                    setCommands, autoexecYes, autoexec, autoexecPath, isadisk, port, irq, loadInstall,
                    diskOptions, partitionTables, device1, device1Go, noTable, newTable, newTableYes, createPartition,
                    createPartitionGo, partitionInfo, createYes, createGo, partitionMade,
                    volumeOptions, volumeOptionsGo, insertVolume, newVolume, createVolume, createVolumeGo, openSys,
                };
                list.AddRange(toStatus);
                list.AddRange(new Step[] { status, mount, mounted, systemOptions, systemOptionsGo, copyFiles, fileInstall, fileUnicode });
                list.AddRange(fileSystem);
                list.AddRange(new Step[]
                {
                    uploaded, startupDown, startupDown2, startup, startupPath, startupFile, startupSave, startupSaveGo,
                    leave, exitInstall, exitInstallGo, ne2000, nePort, neIrq, bindIpx, neII, tcpip, bindIp, ping,
                    target, startPing, replies, exitPing, exitPingGo, volumes, config, install2, system2Down, system2Down2,
                    system2Go, autoexecDown, autoexecGo,
                });
                list.AddRange(toEnd);
                list.AddRange(new Step[]
                {
                    addIp, autoexecDone, autoexecSave, autoexecSaveGo, leave2, exit2, exit2Go, down, exitServer,
                    restart, started, sysMounted, shutDown,
                });
                Step[] steps = list.ToArray();
                // The live session took about 15 billion instructions, much of it waiting on the
                // person; 6000 chunks of 4 million is 24 billion.
                string screen = Watch(machine, null, "netware312", 6000, 0, dos, NetWare312Disk, steps);

                int reached = 0;
                while (reached < steps.Length && steps[reached].Done)
                {
                    reached++;
                }
                Assert.That(reached, Is.EqualTo(steps.Length),
                    (reached < steps.Length ? "stopped waiting for \"" + steps[reached].When.Replace("\n", "\\n").Trim() + "\"" : string.Empty)
                    + "; last screen:\n" + screen);
                Assert.That(gateway.EchoReplies, Is.GreaterThan(0), "the gateway answered no ping");
                keep = true;
            }
            finally
            {
                machine.Ethernet.Stop();
                machine.UnmountHardDisk(1);
                if (keep)
                {
                    string kept = Path.Combine(media, "HardDisks", NetWare312SysDisk);
                    File.Move(sys, kept, true);
                    TestContext.Progress.WriteLine("SYS disk kept as " + kept);
                }
                else
                {
                    try { File.Delete(sys); } catch (IOException) { }
                }
            }
        }

        /// <summary>
        /// Starts copies of the installed NetWare 3.12 disks with year 93 in the clock chip
        /// (register 09h, BCD) and reads the date the server prints. NetWare's SERVER.EXE reads
        /// seconds, minutes, hours, day, month and year (00h, 02h, 04h, 07h, 08h, 09h) straight from
        /// the chip and never the century byte (32h) or the day of the week (06h), which it works
        /// out itself. With year 26 the server prints "Saturday January 1, 1926"; this run shows
        /// whether the same path gives the right date for a year inside the 1900s.
        /// </summary>
        [Test]
        [Explicit("starts NetWare 3.12 from the installed disks (some minutes); needs the disks the install test keeps")]
        public void NetWare312_InstalledDisks_PrintsTheClockChipsDate_ForAYearInThe1900s()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string c = Path.Combine(media, "HardDisks", NetWare312Disk);
            string dSource = Path.Combine(media, "HardDisks", NetWare312SysDisk);
            Assert.That(File.Exists(c), Is.True, "The NetWare C: disk must be at " + c);
            Assert.That(File.Exists(dSource), Is.True, "The NetWare D: disk must be at " + dSource);
            string d = Path.Combine(Path.GetTempPath(), "retrocore-netware-date-sys-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.Copy(dSource, d);
            File.SetAttributes(d, FileAttributes.Normal);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", c, false);
            try
            {
                Assert.That(machine.MountHardDiskFile(1, d), Is.True, "mount a copy of " + dSource + " as D:");
                // Friday 1 January 1993: the chip's day of the week (06h, 1 = Sunday) set too,
                // though NetWare does not read it.
                machine.Rtc.WriteRegisterDirect(0x09, 0x93);
                machine.Rtc.WriteRegisterDirect(0x08, 0x01);
                machine.Rtc.WriteRegisterDirect(0x07, 0x01);
                machine.Rtc.WriteRegisterDirect(0x06, 0x06);
                Step banner = new Step("Novell NetWare v3.12", null, string.Empty, 0);
                Step prompt = new Step("RETRO:", null, string.Empty, 2);
                string screen = Watch(machine, null, "netware312date", 3000, 0, c, (string?)null, banner, prompt);
                Assert.That(prompt.Done, Is.True, "the server reached its console; last screen:\n" + screen);
                TestContext.Out.WriteLine(screen);
                Assert.That(screen, Does.Contain("Friday  January 1, 1993"), "the date the server prints; last screen:\n" + screen);
            }
            finally
            {
                machine.UnmountHardDisk(1);
                try { File.Delete(d); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Starts the COHERENT 4.0.1 disk left by the first part of the install (a copy of it,
        /// %TEMP%\retrocore-live-coherent\diag.img) and writes what the CPU is doing after the
        /// kernel banner: where it runs, whether it is halted, the interrupt flag, and every
        /// instruction of a short stretch, to diag.txt beside it.
        /// </summary>
        /// <remarks>
        /// Seen 2026-11-22: after the first start from the hard disk the screen stops after
        /// "Serial Number ..." and never changes, through Enter, a floppy and a reset.
        /// </remarks>
        [Test]
        [Explicit("diagnosis of the COHERENT 4.0.1 start from the hard disk; needs diag.img in %TEMP%\\retrocore-live-coherent")]
        public void Diag_Ami486Board_Coherent401_HardDiskStart()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-live-coherent");
            string hdd = Path.Combine(dir, "diag.img");
            Assert.That(File.Exists(hdd), Is.True, hdd);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", hdd, false);
            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "mount " + hdd + " as C:");
            // Every IN and OUT on the keyboard controller's ports, 60h-64h, from power-on,
            // written in order to diag-ports.txt beside the disk.
            RetroCore.Abstractions.Diagnostics.IBusTraceSource? ports = null;
            System.Collections.Generic.IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Id == "memory" && buses[i].Trace != null) ports = buses[i].Trace;
            }
            Assert.That(ports, Is.Not.Null, "the machine's memory bus has a trace");
            ports!.Recorder.Resize(RetroCore.Abstractions.Diagnostics.BusTraceRecorder.MaxCapacity);
            Assert.That(ports.TrySetFilter("addr:60-64 kind:io", out string filterError), Is.True, filterError);
            ports.SetTracing(true);
            StringBuilder report = new StringBuilder();
            long total = 0;
            long bannerAt = -1;
            while (total < 4_000_000_000L)
            {
                total += machine.Run(2_000_000);
                if (bannerAt < 0 && ReadTextPage(machine).Contains("Serial Number", System.StringComparison.Ordinal))
                {
                    bannerAt = total;
                }
                if (bannerAt >= 0 && total - bannerAt > 400_000_000L)
                {
                    break;
                }
            }
            report.Append("banner after ").Append(bannerAt).Append(" instructions, stopped at ").Append(total).Append('\n');
            report.Append(ReadTextPage(machine)).Append('\n');
            RetroCore.CPU.Intelx86.Cpu8086 cpu = machine.Cpu80x86;
            // Samples: one instruction every 50,000, 400 of them.
            for (int i = 0; i < 400; i++)
            {
                machine.Run(50_000);
                report.Append("sample cs=").Append(cpu.Registers.CS.ToString("X4"))
                    .Append(" eip=").Append(cpu.Registers.EIP.ToString("X8"))
                    .Append(" eflags=").Append(cpu.Registers.EFLAGS.ToString("X8"))
                    .Append(" halted=").Append(cpu.Registers.State.Halted)
                    .Append('\n');
            }
            // Then every instruction of a stretch of 6,000.
            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            cpu.OnTraceLine += line => lines.Add(line);
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            machine.Run(6_000);
            cpu.TracingEnabled = false;
            for (int i = 0; i < lines.Count; i++)
            {
                report.Append(lines[i]).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "diag.txt"), report.ToString());
            ports.SetTracing(false);
            RetroCore.Abstractions.Diagnostics.BusTraceRecorder recorder = ports.Recorder;
            StringBuilder portLog = new StringBuilder();
            portLog.Append(recorder.Count).Append(" records (capacity ").Append(recorder.Capacity).Append(")\n");
            string last = string.Empty;
            int repeat = 0;
            for (int i = 0; i < recorder.Count; i++)
            {
                RetroCore.Abstractions.Diagnostics.BusTraceRecord record = recorder.Get(i);
                string line = ports.DescribeRecord(in record);
                // The time stamp differs on every record; a run of the same access and value
                // (a status poll) is written once with its count.
                string key = record.Kind + " " + record.Address.ToString("X") + " " + record.Value.ToString("X2");
                if (key == last)
                {
                    repeat++;
                    continue;
                }
                if (repeat > 0) portLog.Append("  (same, ").Append(repeat).Append(" more)\n");
                repeat = 0;
                last = key;
                portLog.Append(line).Append('\n');
            }
            if (repeat > 0) portLog.Append("  (same, ").Append(repeat).Append(" more)\n");
            File.WriteAllText(Path.Combine(dir, "diag-ports.txt"), portLog.ToString());
            Assert.That(bannerAt, Is.GreaterThan(0), "the kernel banner never came");
        }

        // The NetBSD 1.3.3 sets disk: a copy of the MS-DOS 6.22 test disk at target, with the
        // sets of the release (Downloads/archive.netbsd.org/NetBSD-1.3.3-i386 in the PC/AT machine
        // folder, only read) added
        // to the root folder of its DOS partition.
        internal static void NetBsd133SetsDisk(string media, string target)
        {
            string dos = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-ami486.img");
            // Downloads sits beside the Media folder, in the PC/AT machine folder.
            string from = Path.Combine(Path.GetDirectoryName(media)!, "Downloads", "archive.netbsd.org", "NetBSD-1.3.3-i386");
            Assert.That(File.Exists(dos), Is.True, "The MS-DOS 6.22 test disk must be at " + dos);
            string[] names = { "kern.tgz", "base.tgz", "etc.tgz", "comp.tgz", "man.tgz", "misc.tgz", "text.tgz" };
            System.Collections.Generic.List<RetroCore.Media.DiskFiles.DiskImageFileToAdd> files = new System.Collections.Generic.List<RetroCore.Media.DiskFiles.DiskImageFileToAdd>();
            for (int i = 0; i < names.Length; i++)
            {
                string file = Path.Combine(from, names[i]);
                Assert.That(File.Exists(file), Is.True, "The NetBSD set must be at " + file);
                files.Add(new RetroCore.Media.DiskFiles.DiskImageFileToAdd(names[i].ToUpperInvariant(), File.ReadAllBytes(file)));
            }
            if (File.Exists(target))
            {
                File.Delete(target);
            }
            RetroCore.Media.DiskFiles.DiskImageFiles.CopyWithFiles(dos, target, 0, files);
            File.SetAttributes(target, FileAttributes.Normal);
            OsTestReport.Current?.Media("hard disk D: (a temp copy with the NetBSD sets added)", dos);
        }

        // The live session loop of Live_PcAt386_Session on a machine with its disks mounted: dir
        // holds screen.txt, keys.txt and transcript.txt (and screen.png in a graphics mode),
        // disks is the folder !mount reads from.
        private static void RunLiveSession(PcAtMachineBase machine, string dir, string disks)
        {
            string screenFile = Path.Combine(dir, "screen.txt");
            string keysFile = Path.Combine(dir, "keys.txt");
            string transcriptFile = Path.Combine(dir, "transcript.txt");
            string frameFile = Path.Combine(dir, "screen.png");
            string frameInfoFile = Path.Combine(dir, "screen-frame.txt");
            int frameTick = 0;
            ulong lastFrameSum = 0;
            machine.Reset();
            StringBuilder transcript = new StringBuilder();
            int done = 0;
            string lastScreen = string.Empty;
            long total = 0;
            bool stop = false;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                while (!stop && clock.Elapsed.TotalHours < 6)
                {
                    total += machine.Run(2_000_000);
                    // machine.Run does not poll the network card's host side (the network tests
                    // poll after each slice in their RunUntil); without this a frame from the
                    // test gateway never reaches the card (seen 2026-11-21: FreeBSD's ping got
                    // no reply in this session, and ed0 counted no packet in).
                    machine.Ethernet.Poll();
                    string screen = ReadTextPage(machine);
                    if (screen != lastScreen)
                    {
                        lastScreen = screen;
                        try { File.WriteAllText(screenFile, "after " + total + " instructions\n" + screen); } catch (IOException) { }
                    }
                    // In a graphics mode the text page says nothing: every 10 million
                    // instructions the frame is written to screen.png when it has changed, and
                    // screen-frame.txt says when and at what size.
                    if (machine.Video.IsGraphicsMode && ++frameTick >= 5)
                    {
                        frameTick = 0;
                        uint[]? frame = machine.Video.GetDisplayBuffer();
                        int width = machine.Video.Capabilities.Width;
                        int height = machine.Video.Capabilities.Height;
                        if (frame != null && width > 0 && height > 0 && frame.Length >= width * height)
                        {
                            ulong sum = 14695981039346656037UL;
                            for (int p = 0; p < width * height; p++)
                            {
                                sum = (sum ^ frame[p]) * 1099511628211UL;
                            }
                            if (sum != lastFrameSum)
                            {
                                lastFrameSum = sum;
                                try
                                {
                                    RetroCore.Machines.Sun4m.Tests.FrameProof.WritePng(frameFile, frame, width, height);
                                    File.WriteAllText(frameInfoFile, "after " + total + " instructions, " + width + " x " + height + "\n");
                                }
                                catch (IOException)
                                {
                                }
                            }
                        }
                    }
                    string[] lines;
                    try { lines = File.ReadAllLines(keysFile); } catch (IOException) { continue; }
                    while (done < lines.Length && !stop)
                    {
                        // "!wait TEXT" holds the lines after it until TEXT is on the screen, so
                        // answers known from an earlier session can be written ahead.
                        if (lines[done].StartsWith("!wait ", System.StringComparison.Ordinal)
                            && !screen.Contains(lines[done].Substring(6), System.StringComparison.Ordinal))
                        {
                            break;
                        }
                        string line = lines[done++];
                        transcript.Append("==== screen\n").Append(screen).Append("==== did: ").Append(line).Append('\n');
                        if (line.StartsWith("!wait ", System.StringComparison.Ordinal))
                        {
                            // Its text is on the screen; nothing to type.
                        }
                        else if (line.StartsWith("!mount ", System.StringComparison.Ordinal))
                        {
                            string name = line.Substring(7).Trim();
                            bool ok = machine.MountFloppy(0, File.ReadAllBytes(Path.Combine(disks, name)), name);
                            transcript.Append(ok ? "     mounted\n" : "     MOUNT FAILED\n");
                        }
                        else if (line == "!eject")
                        {
                            machine.EjectFloppyDisk(0);
                        }
                        else if (line == "!reset")
                        {
                            machine.Reset();
                        }
                        else if (line == "!stop")
                        {
                            stop = true;
                        }
                        else if (line.StartsWith("!key ", System.StringComparison.Ordinal))
                        {
                            HostKey key = System.Enum.Parse<HostKey>(line.Substring(5).Trim());
                            ((IInputMachine)machine).KeyDown(key);
                            total += machine.Run(200_000);
                            ((IInputMachine)machine).KeyUp(key);
                            total += machine.Run(200_000);
                        }
                        else
                        {
                            // One character at a time with 200 000 instructions between two of
                            // them: the keyboard holds only 16 bytes (IBM 7531/7532 Technical
                            // Reference, page 4-3).
                            for (int k = 0; k < line.Length; k++)
                            {
                                char c = line[k];
                                if (c == '\\' && k + 1 < line.Length)
                                {
                                    char n = line[++k];
                                    c = n == 'r' ? '\r' : n == 'e' ? (char)27 : n == 't' ? '\t' : n == 'b' ? '\b' : n;
                                }
                                ((IInputMachine)machine).TextInput(c);
                                total += machine.Run(200_000);
                            }
                        }
                        try { File.WriteAllText(transcriptFile, transcript.ToString()); } catch (IOException) { }
                    }
                }
            }
            finally
            {
                machine.UnmountHardDisk(0);
                try { File.WriteAllText(transcriptFile, transcript.ToString()); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Slackware 3.3 on the 386, installed on a blank 68 MB IDE disk from the floppies
        /// (boot, color root, then the A series disks a1-a9, each a DOS floppy holding one
        /// disk folder of the release, as a 1997 floppy install used), then started from the
        /// hard disk with LILO, to a root shell whose root file system is the hard disk.
        /// </summary>
        /// <remarks>
        /// <para>Every answer below was found in one live session (<see cref="Live_PcAt386_Session"/>,
        /// 2026-11-06) that went through the whole install, booted the hard disk and showed
        /// <c>/dev/hda1 on / type ext2 (rw)</c>; the screen texts waited for are copied from
        /// its transcript.</para>
        /// <para>The disk sets are the default (A only). The prompting mode is NONE (install
        /// every package of the set, no questions): it is the sixth entry of the list, so Down
        /// is pressed five times. LILO goes into the master boot record with no delay.</para>
        /// <para>The A series images are made from the folders slakware/a1 ... a9 of
        /// mirrors.edge.kernel.org/slackware/slackware-3.3/; how, and the checksums, are in
        /// slackware-3.3-a-series-SOURCE.txt next to them in the Disks folder.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install, about 15 billion instructions; needs the Slackware 3.3 boot, root and a1-a9 floppies in the PC/AT Disks folder")]
        public void Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt()
        {
            // The disk is exactly the size of the drive type the BIOS picks for it, 1024
            // cylinders x 8 heads x 17 sectors = 68 MB: the machine never grows the image file,
            // and a write past its end fails (seen 2026-11-06 with 64 MB: mke2fs got "sector ID
            // not found" at sector 131517).
            Step boot = new Step("boot:", null, "\r", 2);
            Step root = new Step("VFS: Insert root floppy", "slackware-3.3-root-color.img", "\r", 2);
            Step login = new Step("slackware login:", null, "root\r", 5);
            // ESC [ 9 ; 0 ] turns the console blanker off. Linux blanks a console that has had
            // no key for 10 minutes, and a disk set can take long enough to install for that
            // to happen (seen 2026-11-06 in the live session); a blank screen hides the next
            // prompt. ESC [ 9 ; 1 ] tried in the same session blanked the screen after one
            // minute, so the console reads the escape.
            Step shell = new Step("To start the main installation, type 'setup'.", null, "echo -e \"\\033[9;0]\"; fdisk /dev/hda\r", 2);
            Step newPart = new Step("Command (m for help):", null, "n\r", 2).Picture("slackware-3.3/install", "01-fdisk");
            Step primary = new Step("p   primary partition (1-4)", null, "p\r", 2);
            Step number = new Step("Partition number (1-4):", null, "1\r", 2);
            Step first = new Step("First cylinder (1-1024):", null, "1\r", 2);
            Step lastCyl = new Step("Last cylinder or +size", null, "1024\r", 2);
            Step write = new Step("-1024): 1024", null, "w\r", 2);
            Step setup = new Step("Syncing disks.", null, "setup\r", 4);
            Step target = new Step("Welcome to Slackware Linux Setup.", null, "t\r", 2).Picture("slackware-3.3/install", "02-setup-menu");
            Step rootPart = new Step("Select Linux installation partition:", null, "\r", 2);
            Step format = new Step("FORMAT PARTITION /dev/hda1", null, "\r", 2).Picture("slackware-3.3/install", "03-format-partition");
            Step inodes = new Step("SELECT INODE DENSITY FOR /dev/hda1", null, "\r", 2);
            Step toSource = new Step("go on to the SOURCE section", null, "\r", 2);
            Step floppies = new Step("2  Install from floppy disks", null, "2\r", 2).Picture("slackware-3.3/install", "04-source-floppies");
            Step drive = new Step("Which drive do you want to install from?", null, "\r", 2);
            Step toSets = new Step("go on to the DISK SETS section", null, "\r", 2);
            Step sets = new Step("SERIES SELECTION", null, "\r", 2).Picture("slackware-3.3/install", "05-series-selection");
            Step toInstall = new Step("to go on to the INSTALL section?", null, "\r", 2);
            Step mode1 = new Step("SELECT PROMPTING MODE", null, HostKey.Down, 2).Picture("slackware-3.3/install", "06-prompting-mode");
            Step mode2 = new Step("SELECT PROMPTING MODE", null, HostKey.Down, 0);
            Step mode3 = new Step("SELECT PROMPTING MODE", null, HostKey.Down, 0);
            Step mode4 = new Step("SELECT PROMPTING MODE", null, HostKey.Down, 0);
            Step mode5 = new Step("SELECT PROMPTING MODE", null, HostKey.Down, 0);
            Step modeNone = new Step("SELECT PROMPTING MODE", null, "\r", 1);
            Step sure = new Step("Are you sure you want to install without", null, "\r", 2);
            Step a1 = new Step("Please insert disk a1 ", "slackware-3.3-a1.img", "\r", 2).Picture("slackware-3.3/install", "07-insert-disk-a1");
            Step a2 = new Step("Please insert disk a2 ", "slackware-3.3-a2.img", "\r", 2);
            Step a3 = new Step("Please insert disk a3 ", "slackware-3.3-a3.img", "\r", 2);
            Step a4 = new Step("Please insert disk a4 ", "slackware-3.3-a4.img", "\r", 2);
            Step a5 = new Step("Please insert disk a5 ", "slackware-3.3-a5.img", "\r", 2);
            Step a6 = new Step("Please insert disk a6 ", "slackware-3.3-a6.img", "\r", 2);
            Step a7 = new Step("Please insert disk a7 ", "slackware-3.3-a7.img", "\r", 2);
            Step a8 = new Step("Please insert disk a8 ", "slackware-3.3-a8.img", "\r", 2);
            Step a9 = new Step("Please insert disk a9 ", "slackware-3.3-a9.img", "\r", 2);
            Step kernel = new Step("INSTALL LINUX KERNEL", null, "\r", 2);
            Step bootDisk = new Step("INSERT INSTALLATION BOOTDISK", "slackware-3.3-boot-bare.img", "\r", 2);
            Step configure = new Step("CONFIGURE YOUR SYSTEM?", null, "\r", 2);
            Step noBootDisk = new Step("MAKE BOOTDISK", null, "c\r", 2);
            Step noModem = new Step("Would you like to set up your modem?", null, "\t\r", 2);
            Step noMouse = new Step("Would you like to set up your mouse?", null, "\t\r", 2);
            Step noCdrom = new Step("Do you have a CD-ROM?", null, "\t\r", 2);
            Step noFont = new Step("some custom screen fonts?", null, "\t\r", 2);
            Step liloBegin = new Step("LILO INSTALLATION", null, "\r", 2).Picture("slackware-3.3/install", "08-lilo");
            Step append = new Step("OPTIONAL append= LINE", null, "\r", 2);
            Step mbr = new Step("SELECT LILO TARGET LOCATION", null, "\r", 2);
            Step delay = new Step("CHOOSE LILO DELAY", null, "\r", 2);
            Step liloLinux = new Step("LILO INSTALLATION", null, "l\r", 2);
            Step partition = new Step("SELECT LINUX PARTITION", null, "/dev/hda1\r", 2);
            Step name = new Step("SELECT PARTITION NAME", null, "Linux\r", 2);
            Step liloInstall = new Step("LILO INSTALLATION", null, "i\r", 2);
            Step timezone = new Step("TIMEZONE CONFIGURATION", null, "\r", 2);
            Step complete = new Step("SETUP COMPLETE", null, "\r", 2).Picture("slackware-3.3/install", "09-setup-complete");
            Step exit = new Step("Welcome to Slackware Linux Setup.", null, "e\r", 2);
            // Back at the shell: a line holding only the prompt "#". The answer line starts
            // with RC-UNMOUNTED, which the typed command line does not.
            Step unmount = new Step("\n#" + new string(' ', 79) + "\n", null, "umount /mnt; sync; echo RC-UNMOUNTED\r", 2);
            // Take the floppy out and press the reset button (the last setup screen says to
            // reboot with ctrl-alt-delete); the BIOS then starts LILO from the hard disk.
            Step restart = Step.EjectAndReset("\nRC-UNMOUNTED ", 1);
            Step hdLogin = new Step("darkstar login:", null, "root\r", 5).Picture("slackware-3.3/install", "10-login-from-hard-disk");
            Step hdShell = new Step("darkstar:~#", null, "echo RC-SHELL-OK; mount\r", 5);
            Step answer = new Step("\nRC-SHELL-OK ", null, string.Empty, 0);
            Step onHardDisk = new Step("/dev/hda1 on / type ext2 (rw)", null, string.Empty, 0).Picture("slackware-3.3/install", "11-root-on-hard-disk");
            Step[] steps =
            {
                boot, root, login, shell, newPart, primary, number, first, lastCyl, write, setup,
                target, rootPart, format, inodes, toSource, floppies, drive, toSets, sets, toInstall,
                mode1, mode2, mode3, mode4, mode5, modeNone, sure, a1, a2, a3, a4, a5, a6, a7, a8, a9,
                kernel, bootDisk, configure, noBootDisk, noModem, noMouse, noCdrom, noFont,
                liloBegin, append, mbr, delay, liloLinux, partition, name, liloInstall, timezone, complete,
                exit, unmount, restart, hdLogin, hdShell, answer, onHardDisk,
            };
            // The live install took about 10.4 billion instructions from power on to the
            // shell on the hard disk; 4000 chunks of 4 million is 16 billion. The run ends
            // once the last step (a step that only looks) is seen.
            // The installed disk is kept in the HardDisks media folder, to be started by hand.
            string screen = Watch(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232),
                "slackware-3.3-boot-bare.img", "slackware-install", 4000, 1024L * 8 * 17 * 512, null, "unittest-slackware-3.3-installed.img", steps);

            int reached = 0;
            while (reached < steps.Length && steps[reached].Done)
            {
                reached++;
            }
            Assert.That(reached, Is.EqualTo(steps.Length),
                (reached < steps.Length ? "stopped waiting for \"" + steps[reached].When.Replace("\n", "\\n").Trim() + "\"" : string.Empty)
                + "; last screen:\n" + screen);
        }

        /// <summary>
        /// The FreeBSD 2.2.8 installed disk the install test keeps, by file name in the PC/AT
        /// HardDisks media folder.
        /// </summary>
        internal const string FreeBsd228Disk = "unittest-freebsd-2.2.8.img";

        /// <summary>
        /// The FreeBSD 2.2.8 disk: AMI BIOS type 32 of the CS4031 board, 1024 cylinders x 15 heads
        /// x 17 sectors of 512 bytes (127.5 MB).
        /// </summary>
        internal const long FreeBsd228DiskBytes = 1024L * 15 * 17 * 512;

        /// <summary>
        /// FreeBSD 2.2.8 on the 486 board (CS4031 chipset, AMI BIOS), installed from its boot
        /// floppy and the mini CD onto a blank 127.5 MB IDE disk, then started from the hard disk
        /// to <c>login:</c>; root logs in (no password) and <c>uname -a</c> names 2.2.8-RELEASE.
        /// </summary>
        /// <remarks>
        /// <para>Every answer below was found in one live session
        /// (<see cref="Live_Ami486Board_UnixCd_Session"/>, 2026-11-21) that went through the whole
        /// install and logged in on the hard disk; the screen texts waited for are copied from
        /// it.</para>
        /// <para>Kernel configuration (boot with <c>-c</c>, CLI mode): the card is at 300h, IRQ 9,
        /// and the GENERIC kernel's ed0 is at 280h, IRQ 10, so ed0 is moved. The tape (wt0) and
        /// Mitsumi CD (mcd0) drivers are at 300h too, and so are the other network drivers ie0,
        /// ep0, fe0, le0, ze0 and zp0; they are turned off so none of them probes the NE2000 first
        /// (the list was read with <c>ls</c> in that session). The install writes these changes
        /// into the kernel on the hard disk ("recording kernel -c changes" at its first start),
        /// and that start found <c>ed0 at 0x300-0x31f irq 9</c>.</para>
        /// <para>Express install. FDISK: the whole disk as one FreeBSD slice (A, then Yes for a
        /// real partition entry), the slice made bootable (S), a standard master boot record (no
        /// boot manager). The 127.5 MB disk is too small for the automatic labels (sysinstall
        /// says "Less than 80MB free for /usr"), so the labels are made by hand: a 96 MB root and
        /// the rest (31 MB) as swap. The Minimal set, from the CD. The CD drive is the master on
        /// the second IDE channel (170h, IRQ 15); FreeBSD finds it as wcd0.</para>
        /// <para>The installed disk is kept as <see cref="FreeBsd228Disk"/> for the other tests;
        /// the setup's own copy is <c>freebsd-2.2.8.img</c> (see the docs page).</para>
        /// </remarks>
        [Test]
        [Explicit("OS install, about 22 billion instructions; needs freebsd-2.2.8-boot.img in the PC/AT Disks folder and freebsd-2.2.8-mini.iso in the CD folder")]
        public void FreeBsd228_OnAmi486Board_InstallsFromTheCd_StartsFromTheHardDisk_AndLogsIn()
        {
            const string docs = "freebsd-2.2.8/install";
            // A blank disk of the same size, only so the BIOS setup run can set its type.
            string blank = Path.Combine(Path.GetTempPath(), "retrocore-freebsd-type-" + System.Guid.NewGuid().ToString("N") + ".img");
            PcAt486Cs4031Machine machine;
            try
            {
                using (FileStream fs = new FileStream(blank, FileMode.CreateNew))
                {
                    fs.SetLength(FreeBsd228DiskBytes);
                }
                machine = AmiCs4031Setup.PreparedBoard("1.44", blank, true);
            }
            finally
            {
                try { File.Delete(blank); } catch (IOException) { }
            }
            InsertCd(machine, "freebsd-2.2.8-mini.iso");

            Step boot = new Step("boot:", null, "-c\r", 2).Picture(docs, "01-boot-prompt");
            Step menu1 = new Step("Kernel Configuration Menu", null, HostKey.Down, 2).Picture(docs, "02-kernel-configuration-menu");
            Step menu2 = new Step("Kernel Configuration Menu", null, HostKey.Down, 0);
            Step cli = new Step("Kernel Configuration Menu", null, "\r", 1);
            // Each command waits for the one before it to be echoed after the config> prompt.
            Step c1 = new Step("Type \"help\" for help", null, "disable wt0\r", 2);
            Step c2 = new Step("config> disable wt0", null, "disable mcd0\r", 1);
            Step c3 = new Step("config> disable mcd0", null, "disable ie0\r", 1);
            Step c4 = new Step("config> disable ie0", null, "disable ep0\r", 1);
            Step c5 = new Step("config> disable ep0", null, "disable fe0\r", 1);
            Step c6 = new Step("config> disable fe0", null, "disable le0\r", 1);
            Step c7 = new Step("config> disable le0", null, "disable ze0\r", 1);
            Step c8 = new Step("config> disable ze0", null, "disable zp0\r", 1);
            Step c9 = new Step("config> disable zp0", null, "port ed0 0x300\r", 1);
            Step c10 = new Step("config> port ed0 0x300", null, "irq ed0 9\r", 1);
            Step quit = new Step("config> irq ed0 9", null, "quit\r", 1).Picture(docs, "03-kernel-configuration-ed0");
            Step express = new Step("sysinstall Main Menu", null, "6", 2).Picture(docs, "04-sysinstall-main-menu");
            Step expressGo = new Step("sysinstall Main Menu", null, "\r", 1);
            Step wholeDisk = new Step("FDISK Partition Editor", null, "a", 2).Picture(docs, "05-fdisk");
            Step realEntry = new Step("so as to remain cooperative", null, "\r", 1);
            Step toSlice = new Step("freebsd      165", null, HostKey.Down, 1);
            Step bootable = new Step("freebsd      165", null, "s", 0);
            Step fdiskDone = new Step("freebsd      165    CA", null, "q", 1).Picture(docs, "06-fdisk-slice");
            Step mbr1 = new Step("Install Boot Manager for drive wd0?", null, HostKey.Down, 2).Picture(docs, "07-boot-manager");
            Step mbr2 = new Step("Install Boot Manager for drive wd0?", null, " ", 0);
            Step mbr3 = new Step("(*) Standard", null, "\r", 1);
            Step rootCreate = new Step("FreeBSD Disklabel Editor", null, "c", 2);
            Step rootSize = new Step("Please specify the partition size", null, "\b\b\b\b\b\b\b\b96M\r", 1);
            Step rootType = new Step("Please choose a partition type", null, "\r", 1);
            Step rootMount = new Step("Please specify a mount point", null, "/\r", 1);
            Step swapCreate = new Step("wd0s1a  /", null, "c", 1);
            Step swapSize = new Step("Please specify the partition size", null, "\r", 1);
            Step swapType1 = new Step("Please choose a partition type", null, HostKey.Down, 1);
            Step swapType2 = new Step("Please choose a partition type", null, "\r", 0);
            Step labelDone = new Step("wd0s1b  swap", null, "q", 1).Picture(docs, "08-disklabel");
            Step minimal1 = new Step("Choose Distributions", null, "6", 2);
            Step minimal2 = new Step("Choose Distributions", null, " ", 0);
            Step minimal3 = new Step("[X] 6 Minimal", null, "\r", 1).Picture(docs, "09-distributions-minimal");
            Step media = new Step("Choose Installation Media", null, "\r", 2).Picture(docs, "10-media-cdrom");
            Step lastChance = new Step("Last Chance!", null, "\r", 1);
            Step noUsr = new Step("No /usr filesystem found", null, "\r", 1);
            Step noVar = new Step("No /var filesystem found", null, "\r", 1);
            Step noConfig = new Step("Visit the general configuration menu", null, "n", 1).Picture(docs, "11-install-done");
            // Tab moves to Exit Install, Enter chooses it.
            Step exit = new Step("sysinstall Main Menu", null, "\t\r", 2);
            // Take the floppy out before the answer that restarts, as the dialog says; the
            // board then starts from the hard disk.
            Step reboot = new Step("Are you sure you wish to exit?", Step.EjectFloppy, "\r", 1);
            Step login = new Step("login:", null, "root\r", 5).Picture(docs, "12-login-from-hard-disk");
            Step shell = new Step("myname#", null, "uname -a\r", 2);
            Step answer = new Step("2.2.8-RELEASE FreeBSD 2.2.8-RELEASE", null, "halt\r", 1).Picture(docs, "13-uname");
            // A clean stop, so the kept disk's file system is marked clean.
            Step halted = new Step("has halted", null, string.Empty, 0);
            Step[] steps =
            {
                boot, menu1, menu2, cli, c1, c2, c3, c4, c5, c6, c7, c8, c9, c10, quit,
                express, expressGo, wholeDisk, realEntry, toSlice, bootable, fdiskDone, mbr1, mbr2, mbr3,
                rootCreate, rootSize, rootType, rootMount, swapCreate, swapSize, swapType1, swapType2, labelDone,
                minimal1, minimal2, minimal3, media, lastChance, noUsr, noVar, noConfig, exit, reboot,
                login, shell, answer, halted,
            };
            // The live session took about 21 billion instructions from power on to the shell on
            // the hard disk, with time spent waiting on the person; 8000 chunks of 4 million is
            // 32 billion. The run ends once the last step (one that only looks) is seen.
            string screen = Watch(machine, "freebsd-2.2.8-boot.img", "freebsd228", 8000, FreeBsd228DiskBytes, null, FreeBsd228Disk, steps);

            int reached = 0;
            while (reached < steps.Length && steps[reached].Done)
            {
                reached++;
            }
            Assert.That(reached, Is.EqualTo(steps.Length),
                (reached < steps.Length ? "stopped waiting for \"" + steps[reached].When.Replace("\n", "\\n").Trim() + "\"" : string.Empty)
                + "; last screen:\n" + screen);
        }

        /// <summary>
        /// The NetBSD 1.3.3 installed disk the install test keeps, by file name in the PC/AT
        /// HardDisks media folder (AMI BIOS type 32, 127.5 MB, as the FreeBSD disk).
        /// </summary>
        internal const string NetBsd133Disk = "unittest-netbsd-1.3.3.img";

        /// <summary>
        /// NetBSD 1.3.3 on the 486 board (CS4031 chipset, AMI BIOS), installed with sysinst from
        /// its boot floppy onto a blank 127.5 MB IDE disk, the sets read from a second disk, then
        /// started from the hard disk to <c>login:</c>; root logs in (no password) and
        /// <c>uname -a</c> names NetBSD 1.3.3.
        /// </summary>
        /// <remarks>
        /// <para>Every answer below was found in one live session
        /// (<see cref="Live_Ami486Board_NetBsd133_Session"/>, 2026-11-21) that went through the
        /// whole install and logged in on the hard disk; the screen texts waited for are copied
        /// from it.</para>
        /// <para>NetBSD 1.3.3 has no CD image. The sets are on D:, the slave on the first IDE
        /// channel: a temporary copy of the MS-DOS 6.22 test disk with the release's sets added to
        /// its root folder (<see cref="NetBsd133SetsDisk"/>). sysinst reads them as an "unmounted
        /// fs", device <c>wd1e</c> (the DOS partition of the second disk), file system
        /// <c>msdos</c>, folder <c>/</c>.</para>
        /// <para>The whole disk for NetBSD; the disk is smaller than the 144 MB its standard
        /// layout wants, so the layout is custom: a 96 MB root and 31 MB of swap. Only the sets
        /// that are always installed (kern, base, etc): every optional set is turned off. The
        /// first login asks for the terminal type; Enter takes the offered pc3.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install, about 15 billion instructions; needs netbsd-1.3.3-boot.img in the PC/AT Disks folder, the NetBSD 1.3.3 sets in Downloads/archive.netbsd.org/NetBSD-1.3.3-i386 and unittest-msdos-6.22-ami486.img in HardDisks")]
        public void NetBsd133_OnAmi486Board_InstallsFromASetsDisk_StartsFromTheHardDisk_AndLogsIn()
        {
            const string docs = "netbsd-1.3.3/install";
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string blank = Path.Combine(Path.GetTempPath(), "retrocore-netbsd-type-" + System.Guid.NewGuid().ToString("N") + ".img");
            string sets = Path.Combine(Path.GetTempPath(), "retrocore-netbsd-sets-" + System.Guid.NewGuid().ToString("N") + ".img");
            PcAt486Cs4031Machine machine;
            try
            {
                using (FileStream fs = new FileStream(blank, FileMode.CreateNew))
                {
                    fs.SetLength(FreeBsd228DiskBytes);
                }
                machine = AmiCs4031Setup.PreparedBoard("1.44", blank, true);
            }
            finally
            {
                try { File.Delete(blank); } catch (IOException) { }
            }
            try
            {
                NetBsd133SetsDisk(media, sets);
                Assert.That(machine.MountHardDiskFile(1, sets), Is.True, "mount the sets disk as D:");

                Step install = new Step("Install NetBSD to hard disk", null, "a\r", 2).Picture(docs, "01-sysinst-menu");
                Step sure = new Step("You have chosen to install NetBSD", null, "b\r", 1);
                Step disk = new Step("On which disk do you want to install NetBSD?", null, "\r", 1).Picture(docs, "02-disks");
                Step geometry = new Step("Reenter BIOS geometry", null, "b\r", 1);
                Step ide = new Step("What kind of disk is wd0?", null, "\r", 1);
                Step lastCylinder = new Step("exclude the last cylinder?", null, "\r", 1);
                Step entire = new Step("Use the entire disk", null, "b\r", 1);
                Step custom = new Step("Choose your installation", null, "c\r", 1).Picture(docs, "03-custom-layout");
                Step megabytes = new Step("Choose your size specifier", null, "\r", 1);
                Step rootSize = new Step("Root partition size?", null, "96\r", 1);
                Step swapSize = new Step("Swap partition size?", null, "31\r", 1);
                Step e = new Step("The next partition is /dev/wd0e", null, "\r", 1);
                Step f = new Step("The next partition is /dev/wd0f", null, "\r", 1);
                Step g = new Step("The next partition is /dev/wd0g", null, "\r", 1);
                Step h = new Step("The next partition is /dev/wd0h", null, "\r", 1);
                Step partitionsOk = new Step("Partitions ok?", null, "b\r", 1).Picture(docs, "04-partitions");
                Step name = new Step("Please enter a name for your NetBSD disk", null, "\r", 1);
                Step lastChance = new Step("This is your last chance to quit", null, "b\r", 1);
                Step proceed = new Step("Press <return> to proceed.", null, "\r", 1).Picture(docs, "05-file-systems-made");
                Step customSets = new Step("Select your distribution", null, "b\r", 1);
                // Every optional set off: each toggle waits for the one before it to show No.
                Step tA = new Step("Selection toggles inclusion", null, "a\r", 1);
                Step tB = new Step("Compiler     : No", null, "b\r", 1);
                Step tC = new Step("Games        : No", null, "c\r", 1);
                Step tD = new Step("Manuals      : No", null, "d\r", 1);
                Step tE = new Step("Miscellaneous: No", null, "e\r", 1);
                Step tF = new Step("Text tools   : No", null, "f\r", 1);
                Step tG = new Step("X11 clients  : No", null, "g\r", 1);
                Step tH = new Step("X11 fonts    : No", null, "h\r", 1);
                Step tI = new Step("X11 servers  : No", null, "i\r", 1);
                Step tJ = new Step("X11 contrib  : No", null, "j\r", 1);
                Step setsDone = new Step("X programming: No", null, "x\r", 1).Picture(docs, "06-sets");
                Step medium = new Step("Select medium", null, "e\r", 1).Picture(docs, "07-medium");
                Step device = new Step("Enter the unmounted local device", null, "a\r", 1);
                Step deviceName = new Step("device [sd0]:", null, "wd1e\r", 1);
                Step fsType = new Step("device:     wd1e", null, "b\r", 1);
                Step fsName = new Step("filesystem [ffs]:", null, "msdos\r", 1);
                Step folder = new Step("filesystem: msdos", null, "c\r", 1);
                // The menu already holds the word "directory:", so the prompt is given time to
                // replace it before the answer is typed.
                Step folderName = new Step("directory:", null, "/\r", 25);
                Step go = new Step("directory:  /", null, "d\r", 1).Picture(docs, "08-unmounted-fs");
                Step names = new Step("do you want to see the file names", null, "\r", 1);
                Step unpacked = new Step("unpacked sucessfully", null, "\r", 1).Picture(docs, "09-sets-unpacked");
                Step complete = new Step("installation of NetBSD-1.3.3 is now complete", null, "\r", 1);
                // Take the floppy out, then Reboot the computer; the board starts from C:.
                Step reboot = new Step("Reboot the computer", Step.EjectFloppy, "d\r", 2);
                Step login = new Step("login:", null, "root\r", 5).Picture(docs, "10-login-from-hard-disk");
                Step terminal = new Step("Terminal type? [pc3]", null, "\r", 2);
                Step shell = new Step("Don't login as root", null, "uname -a\r", 2);
                // uname's line has two spaces after NetBSD (no host name is set); the banner's
                // "NetBSD 1.3.3 (GENERIC)" line has one, so this is the answer, not the banner.
                Step answer = new Step("NetBSD  1.3.3 NetBSD 1.3.3", null, "halt\r", 1).Picture(docs, "11-uname");
                Step halted = new Step("has halted", null, string.Empty, 0);
                Step[] steps =
                {
                    install, sure, disk, geometry, ide, lastCylinder, entire, custom, megabytes, rootSize, swapSize,
                    e, f, g, h, partitionsOk, name, lastChance, proceed, customSets,
                    tA, tB, tC, tD, tE, tF, tG, tH, tI, tJ, setsDone,
                    medium, device, deviceName, fsType, fsName, folder, folderName, go, names, unpacked, complete, reboot,
                    login, terminal, shell, answer, halted,
                };
                // The live session took about 28 billion instructions to the shell on the hard
                // disk, much of it waiting on the person; 8000 chunks of 4 million is 32 billion.
                string screen = Watch(machine, "netbsd-1.3.3-boot.img", "netbsd133", 8000, FreeBsd228DiskBytes, null, NetBsd133Disk, steps);

                int reached = 0;
                while (reached < steps.Length && steps[reached].Done)
                {
                    reached++;
                }
                Assert.That(reached, Is.EqualTo(steps.Length),
                    (reached < steps.Length ? "stopped waiting for \"" + steps[reached].When.Replace("\n", "\\n").Trim() + "\"" : string.Empty)
                    + "; last screen:\n" + screen);
            }
            finally
            {
                machine.UnmountHardDisk(1);
                try { File.Delete(sets); } catch (IOException) { }
            }
        }

        /// <summary>
        /// The COHERENT 4.0.1 installed disk the install test keeps, by file name in the PC/AT
        /// HardDisks media folder (AMI BIOS type 36: 1024 cylinders, 8 heads, 17 sectors, 68 MB).
        /// </summary>
        internal const string Coherent401Disk = "unittest-coherent-4.0.1.img";

        /// <summary>The size of the COHERENT 4.0.1 disk: 1024 x 8 x 17 sectors of 512 bytes.</summary>
        private const long Coherent401DiskBytes = 1024L * 8 * 17 * 512;

        /// <summary>
        /// COHERENT 4.0.1 on the 486 board (CS4031 chipset, AMI BIOS), installed from its five
        /// floppies onto a blank 68 MB IDE disk, started from the hard disk to the login prompt;
        /// root logs in (no password) and <c>uname -a</c> names COHERENT 4.0.1.
        /// </summary>
        /// <remarks>
        /// <para>Every answer below was found in one live session
        /// (<see cref="Live_Ami486Board_Coherent401_Session"/>, 2026-11-22) that went through the
        /// whole install and logged in on the hard disk; the screen texts waited for are copied
        /// from it.</para>
        /// <para>Disk 1 (the boot disk) partitions the disk, makes the file system and restarts;
        /// the board then starts COHERENT from the hard disk, which asks for disks 2 to 5. The
        /// installer's script (<c>/etc/brc.install</c> on the installed disk) runs fsck on the
        /// running root file system after the tour question and restarts if fsck repaired
        /// anything; in the live session it fixed the free-block count and the free list, and
        /// the check after the restart was clean. The test answers yes to both and then waits
        /// for the clean check's "1289 files".</para>
        /// <para>The serial number is the one on the card in the kit. Partition 0 is the whole
        /// disk after cylinder 0 (base 1, 1022 cylinders), made active.</para>
        /// </remarks>
        [Test]
        [Explicit("OS install, about 61 billion instructions; needs coherent-4.0.1-disk1.img to disk5.img in the PC/AT Disks folder")]
        public void Coherent401_OnAmi486Board_InstallsFromFiveFloppies_StartsFromTheHardDisk_AndLogsIn()
        {
            const string docs = "coherent-4.0.1/install";
            string blank = Path.Combine(Path.GetTempPath(), "retrocore-coherent-type-" + System.Guid.NewGuid().ToString("N") + ".img");
            PcAt486Cs4031Machine machine;
            try
            {
                using (FileStream fs = new FileStream(blank, FileMode.CreateNew))
                {
                    fs.SetLength(Coherent401DiskBytes);
                }
                machine = AmiCs4031Setup.PreparedBoard("1.44", blank, true);
            }
            finally
            {
                try { File.Delete(blank); } catch (IOException) { }
            }

            // Disk 1: the boot disk.
            Step begin = new Step("please type \"begin\"", null, "begin\r", 1).Picture(docs, "01-boot");
            Step hit1 = new Step("Hit <Enter> to continue", null, "\r", 1);
            Step welcome = new Step("Welcome to the COHERENT operating system", null, "\r", 1).Picture(docs, "02-welcome");
            Step consoles = new Step("support for virtual consoles? [y or n]", null, "y\r", 1);
            // The keyboard table menu: Enter takes the U.S. 101-key table offered.
            Step keyboard = new Step("U.S. 101-key AT keyboard table", null, "\r", 1);
            Step mono = new Step("monochrome (i.e., MDA) video adapter [y or n]?", null, "n\r", 1);
            Step color = new Step("color (i.e., CGA/EGA/VGA) video adapter [y or n]?", null, "y\r", 1);
            Step cards = new Step("color video adapter card [1-4]?", null, "2\r", 1);
            Step cardsOk = new Step("color video adapter card [1-4]? 2", null, "\r", 1);
            Step serial = new Step("Type in the serial number from the card:", null, "136722287\r", 1);
            Step dst = new Step("daylight savings time conversion [y or n]?", null, "n\r", 1);
            Step correct = new Step("Is this correct [y or n]?", null, "y\r", 1);
            Step zone = new Step("Timezone code:", null, "1\r", 1);
            Step gmt = new Step("GMT", null, "y\r", 1);
            Step controller = new Step("Enter your choice:", null, "1\r", 1);
            Step polling = new Step("Use ALTERNATE polling [y or n]?", null, "n\r", 1);
            Step geometry = new Step("at0: ncyl=1024", null, "\r", 1);
            Step interrupt = new Step("type <Ctrl-C> now to interrupt", null, "\r", 1);
            Step masterBoot = new Step("Do you want to use the COHERENT master boot [y or n]?", null, "y\r", 1);
            Step nowHit = new Step("Now hit <Enter>.", null, "\r", 1);
            Step hit2 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            Step values = new Step("Do you think the above values are correct [y or n]?", null, "y\r", 1);
            Step zeroing = new Step("instead of zeroing the partition table [y or n]?", null, "n\r", 1);
            Step zeroingOk = new Step("zeroing the partition table [y or n]? n", null, "\r", 1);
            // fdisk: action 2 (change a partition), partition 0, in cylinders, COHERENT, base 1,
            // 1022 cylinders; then action 1 (make active) partition 0; then 0 (done) and write.
            Step change = new Step("Action [0]?", null, "2\r", 1).Picture(docs, "03-fdisk");
            Step which = new Step("Which partition [0]?", null, "0\r", 1);
            Step bases = new Step("specify bases in cylinders [y or n]?", null, "y\r", 1);
            Step sizes = new Step("partition sizes in cylinders [y or n]?", null, "y\r", 1);
            Step coherent = new Step("Do you want this to be a COHERENT partition [y or n]?", null, "y\r", 1);
            Step baseCyl = new Step("Base cylinder [0]?", null, "1\r", 1);
            Step size = new Step("Partition size in cylinders [1023]?", null, "1022\r", 1);
            Step activeAction = new Step("Action [0]?", null, "1\r", 1);
            Step makeActive = new Step("Do you want to make a partition active [y or n]?", null, "y\r", 1);
            Step activeOne = new Step("Active partition [0]?", null, "0\r", 1);
            Step done = new Step("Action [0]?", null, "0\r", 1);
            Step write = new Step("Are you sure you want to write the updated partition table [y or n]?", null, "y\r", 1);
            Step hit3 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            Step mkfs = new Step("Do you want to create a new COHERENT filesystem on partition 0 [y or n]?", null, "y\r", 1);
            Step hit4 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            Step site = new Step("Please enter the site name for this system:", null, "retro\r", 1);
            Step domain = new Step("Please enter the domain name for this system:", null, "\r", 1);
            Step hit5 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            // Take the boot disk out, then Enter: the board starts from C:.
            Step reboot = new Step("Hit <Enter> and your system will reboot automatically", Step.EjectFloppy, "\r", 2).Picture(docs, "04-reboot");

            // From the hard disk: disks 2 to 5.
            Step disk2 = new Step("Insert a disk from the installation kit", "coherent-4.0.1-disk2.img", "\r", 2).Picture(docs, "05-insert-disk");
            Step disk3 = new Step("Insert a disk from the installation kit", "coherent-4.0.1-disk3.img", "\r", 2).Times(2);
            Step disk4 = new Step("Insert a disk from the installation kit", "coherent-4.0.1-disk4.img", "\r", 2).Times(3);
            Step disk5 = new Step("Insert a disk from the installation kit", "coherent-4.0.1-disk5.img", "\r", 2).Times(4);
            Step passwords = new Step("Do you want to assign passwords to users [y or n]?", null, "n\r", 1).Picture(docs, "06-users");
            Step another = new Step("Do you want to create another login [y or n]?", null, "n\r", 1);
            Step hit6 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            Step modem = new Step("Does your computer system have a modem [y or n]?", null, "n\r", 1);
            Step printer = new Step("Does your computer system have a printer [y or n]?", null, "n\r", 1);
            Step hit7 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            // Manual pages and dictionary: 2 leaves each compressed.
            Step man = new Step("Uncompress the manual pages.", null, "2\r", 1).Picture(docs, "07-manual-pages");
            Step hit8 = new Step("Hit <Enter> to continue...", null, "\r", 1);
            Step dict = new Step("Uncompress the dictionary.", null, "2\r", 1);
            // One answer only: in the live session a stray Enter answered the tour question,
            // which then came again. Take the last floppy out first.
            Step tour = new Step("Would you like an introductory tour of COHERENT [y or n]?", Step.EjectFloppy, "n\r", 2).Picture(docs, "08-tour");
            Step fixCount = new Step("Free Block count wrong in superblock.  (FIX) [yes/no]:", null, "yes\r", 1).OnlyIfItComes();
            Step salvage = new Step("Bad Free List (SALVAGE) [yes/no]:", null, "yes\r", 1).OnlyIfItComes();
            Step login = new Step("Coherent 386 login:", null, "root\r", 5).Picture(docs, "09-login-from-hard-disk");
            Step answer = new Step("retro retro 4.0.1 COHERENT i386", null, "sync; sync\r", 2).Picture(docs, "10-uname");
            // Typed after login: the root prompt is "root:" ("#" is not used).
            Step shell = new Step("root:", null, "uname -a\r", 2);
            Step synced = new Step("sync; sync", null, string.Empty, 5);

            Step[] steps =
            {
                begin, hit1, welcome, consoles, keyboard, mono, color, cards, cardsOk, serial, dst, correct, zone, gmt,
                controller, polling, geometry, interrupt, masterBoot, nowHit, hit2, values, zeroing, zeroingOk,
                change, which, bases, sizes, coherent, baseCyl, size, activeAction, makeActive, activeOne, done, write,
                hit3, mkfs, hit4, site, domain, hit5, reboot,
                disk2, disk3, disk4, disk5, passwords, another, hit6, modem, printer, hit7, man, hit8, dict, tour,
                fixCount, salvage, login, shell, answer, synced,
            };
            // The live session took about 61 billion instructions to the login prompt, much of it
            // waiting on the person; 18000 chunks of 4 million is 72 billion.
            string screen = Watch(machine, "coherent-4.0.1-disk1.img", "coherent401", 18000, Coherent401DiskBytes, null, Coherent401Disk, steps);

            int reached = 0;
            while (reached < steps.Length && steps[reached].Done)
            {
                reached++;
            }
            Assert.That(reached, Is.EqualTo(steps.Length),
                (reached < steps.Length ? "stopped waiting for \"" + steps[reached].When.Replace("\n", "\\n").Trim() + "\"" : string.Empty)
                + "; last screen:\n" + screen);
        }

        /// <summary>
        /// Slackware 3.3 on the 386: every instruction from the kernel's entry at 0x100000 to
        /// the CPU shutdown, with the registers, written to retrocore-os-slackware-start.txt in
        /// the temp folder.
        /// </summary>
        /// <remarks>
        /// Seen 2026-11-06 in retrocore-cli: after "Uncompressing Linux..." the CPU shuts down
        /// (triple fault) at CS:EIP 0010:0010014F with paging on (CR0 80000017), every time.
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS boot; needs the Slackware 3.3 floppies in the PC/AT Disks folder")]
        public void Diagnose_Slackware33_KernelStart_On386()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            string image = Path.Combine(disks, "slackware-3.3-boot-bare.img");
            Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), "slackware-3.3-boot-bare.img"), Is.True, "mount the boot floppy in A:");
            machine.Reset();
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            bool typed = false;
            bool entered = false;
            long total = 0;
            // Up to the kernel's entry: 0010:00100000 in protected mode (the decompressor jumps
            // there). Chunks of 1000 instructions once LILO has been answered, so the entry is
            // not run past by much; the check is on EIP in the first 4 KB above 1 MB.
            for (int c = 0; c < 400_000 && !entered; c++)
            {
                total += machine.Run(typed ? 1000 : 4_000_000);
                if (!typed && ReadTextPage(machine).Contains("boot:"))
                {
                    ((IInputMachine)machine).TextInput('\r');
                    typed = true;
                }
                entered = typed && st.Pmode && st.CS == 0x10 && st.EIP >= 0x100000 && st.EIP < 0x101000;
            }
            Assert.That(entered, Is.True, "the kernel entry at 0x100000 was never reached; screen:\n" + ReadTextPage(machine));
            StringBuilder log = new StringBuilder();
            log.Append("reached ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append(" after ").Append(total).Append(" instructions\n");
            for (int i = 0; i < 200_000; i++)
            {
                ushort cs = st.CS;
                uint eip = st.EIP;
                log.Append(cs.ToString("X4")).Append(':').Append(eip.ToString("X8")).Append(" base ").Append(st.CsBase.ToString("X8"))
                   .Append(" CR0=").Append(st.CR0.ToString("X8")).Append(" CR3=").Append(st.CR3.ToString("X8"))
                   .Append(" EAX=").Append(st.EAX.ToString("X8")).Append(" EBX=").Append(st.EBX.ToString("X8"))
                   .Append(" ECX=").Append(st.ECX.ToString("X8")).Append(" ESP=").Append(st.ESP.ToString("X8"))
                   .Append(" DS=").Append(st.DS.ToString("X4")).Append(" GDTR=").Append(st.GdtrBase.ToString("X8")).Append('/').Append(st.GdtrLimit.ToString("X4"))
                   .Append(" IDTR=").Append(st.IdtrBase.ToString("X8")).Append('/').Append(st.IdtrLimit.ToString("X4")).Append(" :");
                for (uint b = 0; b < 8; b++)
                {
                    log.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + eip + b).ToString("X2"));
                }
                log.Append('\n');
                // At the LGDT (0x100141): the page tables and the memory its operand is read from,
                // both as physical bytes and through the page tables.
                if (cs == 0x10 && eip == 0x100141)
                {
                    uint cr3 = st.CR3 & 0xFFFFF000u;
                    log.Append("     PDE[0]=").Append(Phys32(machine, cr3).ToString("X8")).Append(" PDE[768]=").Append(Phys32(machine, cr3 + 768 * 4).ToString("X8")).Append('\n');
                    uint pt = Phys32(machine, cr3) & 0xFFFFF000u;
                    for (uint pg = 0xFC; pg < 0x10A; pg++)
                    {
                        log.Append("     PTE[").Append(pg.ToString("X3")).Append("] at ").Append((pt + pg * 4).ToString("X8")).Append(" = ").Append(Phys32(machine, pt + pg * 4).ToString("X8")).Append('\n');
                    }
                    log.Append("     physical 0x106862:");
                    for (uint b = 0; b < 6; b++) log.Append(' ').Append(machine.Bus.ReadMemory(0x106862 + b).ToString("X2"));
                    log.Append("\n     linear   0x106862:");
                    for (uint b = 0; b < 6; b++) log.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, 0x106862 + b).ToString("X2"));
                    log.Append('\n');
                }
                total += machine.Run(1);
                if (!st.Pmode || st.CS == 0xF000)
                {
                    log.Append("**** left protected mode / reset: now ").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8")).Append('\n');
                    break;
                }
                // The kernel is past its start-up once it runs well away from it; stop there.
                if (i > 20_000 && log.Length > 8_000_000)
                {
                    break;
                }
            }
            string file = Path.Combine(Path.GetTempPath(), "retrocore-os-slackware-start.txt");
            File.WriteAllText(file, log.ToString());
            TestContext.Progress.WriteLine("log: " + file);
        }

        /// <summary>
        /// Slackware 3.3 on the 386: every access to the floppy controller ports (3F0h-3F7h)
        /// and, after the root floppy is put in, the DMA controller ports (00h-0Fh, 81h), with
        /// the instruction that made it, the interrupt flag and the master interrupt
        /// controller's request and mask bits. The log starts at "Ramdisk driver initialized"
        /// and starts again when the kernel asks for the root floppy (the color root disk is
        /// mounted and Enter typed). Written to retrocore-os-slackware-fdc.txt in the temp folder.
        /// </summary>
        /// <remarks>
        /// Seen 2026-11-06 after the POP fix: the kernel prints "Floppy drive(s): fd0 is 1.44M"
        /// and then spends 300 million instructions in the floppy driver's wait-for-ready and
        /// read-result routines (kernel 0x17C100-0x17C300) without printing anything more.
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS boot; needs the Slackware 3.3 floppies in the PC/AT Disks folder")]
        public void Diagnose_Slackware33_FloppyProbe_On386()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            string image = Path.Combine(disks, "slackware-3.3-boot-bare.img");
            Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), "slackware-3.3-boot-bare.img"), Is.True, "mount the boot floppy in A:");
            machine.Reset();
            bool typed = false;
            bool ramdisk = false;
            long total = 0;
            for (int c = 0; c < 4000 && !ramdisk; c++)
            {
                total += machine.Run(typed ? 100_000 : 4_000_000);
                string page = ReadTextPage(machine);
                if (!typed && page.Contains("boot:"))
                {
                    ((IInputMachine)machine).TextInput('\r');
                    typed = true;
                }
                ramdisk = page.Contains("Ramdisk driver initialized");
            }
            Assert.That(ramdisk, Is.True, "\"Ramdisk driver initialized\" never shown; screen:\n" + ReadTextPage(machine));
            System.Reflection.FieldInfo picIrr = typeof(RetroCore.Chips.Intel.PIC.I8259).GetField("_irr", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            System.Reflection.FieldInfo picImr = typeof(RetroCore.Chips.Intel.PIC.I8259).GetField("_imr", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            StringBuilder log = new StringBuilder();
            int lines = 0;
            long[] perPort = new long[8];
            long stamp = total;
            bool swapped = false;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                bool dma = swapped && (port <= 0x0F || port == 0x81);
                if ((port < 0x3F0 || port > 0x3F7) && !dma)
                {
                    return;
                }
                if (!dma)
                {
                    perPort[port - 0x3F0]++;
                }
                if (lines >= 6000)
                {
                    return;
                }
                lines++;
                ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                log.Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X3")).Append(isWrite ? " <= " : " => ").Append(value.ToString("X2"))
                   .Append(" @").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                   .Append(" IF=").Append(st.IF)
                   .Append(" IRR=").Append(((byte)picIrr.GetValue(machine.MasterPic)!).ToString("X2"))
                   .Append(" IMR=").Append(((byte)picImr.GetValue(machine.MasterPic)!).ToString("X2"))
                   .Append(" near ").Append(stamp).Append('\n');
            };
            // On from the RAM disk line, in steps of 100 000 instructions. At the root floppy
            // prompt: the color root disk goes in A:, Enter is typed and the log starts again;
            // then 60 million more instructions or until the log is full.
            long swapAt = -1;
            string rootImage = Path.Combine(disks, "slackware-3.3-root-color.img");
            Assert.That(File.Exists(rootImage), Is.True, "The floppy image must be at " + rootImage);
            for (int i = 0; i < 6000 && lines < 6000; i++)
            {
                total += machine.Run(100_000);
                stamp = total;
                if (swapAt < 0 && ReadTextPage(machine).Contains("VFS: Insert root floppy"))
                {
                    swapAt = total;
                    Assert.That(machine.MountFloppy(0, File.ReadAllBytes(rootImage), "slackware-3.3-root-color.img"), Is.True, "mount the root floppy in A:");
                    log.Clear();
                    lines = 0;
                    swapped = true;
                    log.Append("---- root floppy put in A: and Enter typed near ").Append(total).Append('\n');
                    ((IInputMachine)machine).TextInput('\r');
                }
                if (swapAt >= 0 && total - swapAt > 60_000_000)
                {
                    break;
                }
            }
            log.Append("---- accesses per port 3F0..3F7:");
            for (int k = 0; k < perPort.Length; k++)
            {
                log.Append(' ').Append(perPort[k]);
            }
            log.Append('\n').Append("---- screen\n").Append(ReadTextPage(machine));
            string file = Path.Combine(Path.GetTempPath(), "retrocore-os-slackware-fdc.txt");
            File.WriteAllText(file, log.ToString());
            TestContext.Progress.WriteLine("log: " + file);
        }

        /// <summary>
        /// Slackware 3.3 on the 386: the kernel's first screens after "Now booting the kernel",
        /// read every 20 000 instructions, up to the first one that shows a call trace. Written
        /// to retrocore-os-slackware-oops.txt in the temp folder.
        /// </summary>
        /// <remarks>
        /// Seen 2026-11-06 after the LGDT fix: the kernel starts, and within 4 million
        /// instructions the screen fills with call-trace lines; the start of the message has
        /// scrolled away by the next 4-million-instruction look.
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS boot; needs the Slackware 3.3 floppies in the PC/AT Disks folder")]
        public void Diagnose_Slackware33_FirstOops_On386()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            string image = Path.Combine(disks, "slackware-3.3-boot-bare.img");
            Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), "slackware-3.3-boot-bare.img"), Is.True, "mount the boot floppy in A:");
            machine.Reset();
            bool typed = false;
            bool booting = false;
            long total = 0;
            for (int c = 0; c < 4000 && !booting; c++)
            {
                total += machine.Run(typed ? 100_000 : 4_000_000);
                string page = ReadTextPage(machine);
                if (!typed && page.Contains("boot:"))
                {
                    ((IInputMachine)machine).TextInput('\r');
                    typed = true;
                }
                booting = page.Contains("Now booting the kernel");
            }
            Assert.That(booting, Is.True, "\"Now booting the kernel\" never shown; screen:\n" + ReadTextPage(machine));
            StringBuilder log = new StringBuilder();
            // Up to the "Console: colour" line in steps of 20 000 instructions, then one
            // instruction at a time into a ring of the last 4000, until the screen says
            // "general protection". The ring is the code that led to the fault.
            bool pci = false;
            for (int i = 0; i < 2000 && !pci; i++)
            {
                total += machine.Run(20_000);
                pci = ReadTextPage(machine).Contains("Console: colour");
            }
            Assert.That(pci, Is.True, "the console line never shown; screen:\n" + ReadTextPage(machine));
            ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
            string[] ring = new string[4000];
            int ringNext = 0;
            bool gp = false;
            uint watched = Phys32(machine, 0x1DA9D4u);
            for (int i = 0; i < 3_000_000 && !gp; i++)
            {
                StringBuilder line = new StringBuilder(220);
                line.Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                    .Append(" EAX=").Append(st.EAX.ToString("X8")).Append(" EBX=").Append(st.EBX.ToString("X8"))
                    .Append(" ECX=").Append(st.ECX.ToString("X8")).Append(" EDX=").Append(st.EDX.ToString("X8"))
                    .Append(" ESI=").Append(st.ESI.ToString("X8")).Append(" EDI=").Append(st.EDI.ToString("X8"))
                    .Append(" EBP=").Append(st.EBP.ToString("X8")).Append(" ESP=").Append(st.ESP.ToString("X8"))
                    .Append(" SS=").Append(st.SS.ToString("X4")).Append(" DS=").Append(st.DS.ToString("X4"))
                    .Append(" FL=").Append(machine.Cpu80x86.Registers.EFLAGS.ToString("X8")).Append(" :");
                for (uint b = 0; b < 8; b++)
                {
                    line.Append(' ').Append(PcAtXenixDiagnosticTests.ReadLinear(machine, st.CsBase + st.EIP + b).ToString("X2"));
                }
                ring[ringNext % ring.Length] = line.ToString();
                ringNext++;
                uint flagsBefore = machine.Cpu80x86.Registers.EFLAGS;
                total += machine.Run(1);
                // The first oops (2026-11-06): pci_init's frame pointer came back from printk as
                // 0x7016, read from the stack slot at 0x1DA9D4 where printk had saved it. Every
                // change of that slot is logged with the instruction that made it, and every
                // instruction that sets NT in EFLAGS (the flags at printk's end had NT set).
                uint slot = Phys32(machine, 0x1DA9D4u);
                if (slot != watched)
                {
                    log.Append("**** slot 1DA9D4 ").Append(watched.ToString("X8")).Append(" -> ").Append(slot.ToString("X8"))
                       .Append(" by ").Append(line.ToString()).Append('\n');
                    watched = slot;
                }
                uint flagsAfter = machine.Cpu80x86.Registers.EFLAGS;
                if ((flagsAfter & 0x4000u) != 0 && (flagsBefore & 0x4000u) == 0)
                {
                    log.Append("**** NT set by ").Append(line.ToString()).Append(" now FL=").Append(flagsAfter.ToString("X8")).Append('\n');
                }
                if ((i % 2000) == 0)
                {
                    gp = ReadTextPage(machine).Contains("general protection");
                }
            }
            int first = ringNext > ring.Length ? ringNext - ring.Length : 0;
            for (int i = first; i < ringNext; i++)
            {
                log.Append(ring[i % ring.Length]).Append('\n');
            }
            log.Append("---- screen\n").Append(ReadTextPage(machine));
            string file = Path.Combine(Path.GetTempPath(), "retrocore-os-slackware-oops.txt");
            File.WriteAllText(file, log.ToString());
            TestContext.Progress.WriteLine("log: " + file);
        }

        /// <summary>QNX 4.0 demo disk (1.44 MB), on the 386.</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_On386()
        {
            Watch(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), "qnx-4.0-demo.img", "qnx4", 900, 0,
                new Step("Press the spacebar to continue", null, " "),
                new Step("Please select a keyboard", null, HostKey.F1),
                // The warning screen ignores a space typed in the first chunk it is shown in;
                // this one is typed after the prompt has been up for 5 chunks (20 million
                // instructions), to tell a lost early key from one that is never read.
                new Step("Press the spacebar to continue", null, " ", 5),
                // With the serial ports' interrupts working (2026-11-05) the COM warning is gone;
                // the screens are now "Unable to detect a mouse" (the step above answers it) and
                // "Unable to Detect a Modem" - none is connected to either port.
                new Step("Press the spacebar to continue without a modem", null, " ", 5),
                // Photon then shows the demo's Legal Notice with its "I Accept" button
                // (frame seen 2026-11-05); Enter selects the current object.
                new Step(Step.GraphicsScreen, null, HostKey.Enter, 25),
                // Then "Photon Display Configuration" with 640x480 4-bit 16 colour (vga4)
                // selected; its "Done" button is F2 (frame seen 2026-11-05).
                new Step(Step.GraphicsScreen, null, HostKey.F2, 25));
        }

        /// <summary>QNX 4.0 demo disk with a Microsoft serial mouse on COM1, on the 386.</summary>
        [Test]
        [Explicit("diagnostic OS boot; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_SerialMouse_On386()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            machine.ConfigureFromArgs(new[] { "--tty0=mouse" });
            Watch(machine, "qnx-4.0-demo.img", "qnx4-mouse", 450, 0,
                new Step("Press the spacebar to continue", null, " "),
                new Step("Please select a keyboard", null, HostKey.F1),
                new Step("Press the spacebar to continue without a modem", null, " ", 5),
                new Step(Step.GraphicsScreen, null, HostKey.Enter, 25),
                new Step(Step.GraphicsScreen, null, HostKey.F2, 25));
        }

        /// <summary>
        /// QNX 4.0 demo on the 386 with a Microsoft serial mouse on COM1: QNX finds the mouse,
        /// Photon's pointer follows the host mouse, and a click on the start page's
        /// "Generate dynamic HTML" link opens another page.
        /// </summary>
        /// <remarks>
        /// <para>Without the mouse the demo stops at "Unable to detect a mouse" before the modem
        /// screen; with it that screen never comes (run seen 2026-11-06), so the steps go from the
        /// keyboard screen straight to the modem screen.</para>
        /// <para>The pointer is found on the screen by its shape: Photon's arrow is a black
        /// outline filled white, tip at the top left (<see cref="PointerShape"/>, read from a
        /// frame on 2026-11-06). Every move is measured on the screen, not assumed: a move of 6
        /// right and 6 down must move the arrow's tip by exactly that. Over a link Photon draws a
        /// hand and the status line shows the link's address, which proves the hover. The click
        /// is the left button down, a moment, and up; the page is proven to change by comparing
        /// the browser's page area before and after.</para>
        /// <para>Frames kept as documentation pictures: docs/images/qnx-4.0-demo/08-mouse-on-a-link.png
        /// and 09-mouse-after-the-click.png.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot of about 1.7 billion instructions; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Qnx4Demo_SerialMouse_MovesThePointerAndClicksALink()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            machine.ConfigureFromArgs(new[] { "--tty0=mouse" });
            Step modem = new Step("Press the spacebar to continue without a modem", null, " ", 5);
            Step accept = new Step(Step.GraphicsScreen, null, HostKey.Enter, 25);
            Step done = new Step(Step.GraphicsScreen, null, HostKey.F2, 25);
            Watch(machine, "qnx-4.0-demo.img", "qnx4-mouse-click", 450, 0,
                new Step("Press the spacebar to continue", null, " "),
                new Step("Please select a keyboard", null, HostKey.F1),
                modem,
                accept,
                done);
            Assert.That(modem.Done && accept.Done && done.Done, Is.True, "the demo did not get through its set-up screens to Photon");
            Assert.That(machine.Video.IsGraphicsMode, Is.True, "Photon is not on the screen");

            int width = machine.Video.Capabilities.Width;
            int height = machine.Video.Capabilities.Height;
            uint[] start = CopyFrame(machine);
            Assert.That(FindPointer(start, width, height, out int x0, out int y0), Is.True, "Photon's arrow is not on the screen");
            TestContext.Out.WriteLine("[mouse] pointer at " + x0 + "," + y0);

            // One move right and down: the arrow must go right and down.
            machine.MovePointer(6, 6, button1: false, button2: false);
            machine.Run(8_000_000);
            Assert.That(FindPointer(CopyFrame(machine), width, height, out int x1, out int y1), Is.True, "the arrow is gone after a move");
            TestContext.Out.WriteLine("[mouse] after moving right 6, down 6: " + x1 + "," + y1);
            Assert.That(x1, Is.EqualTo(x0 + 6), "the arrow did not move 6 right");
            Assert.That(y1, Is.EqualTo(y0 + 6), "the arrow did not move 6 down");

            // Four more to the right puts the tip on the "Generate dynamic HTML" link (text from
            // x 247 to 388, line 236 to 247). Photon then draws a hand instead of the arrow and the
            // browser's status line changes from "Document: Done" to the link's address (frame
            // seen 2026-11-06: "Link: http://127.1/webserver.html"), so the hover is proven by
            // the status line changing and the arrow being gone.
            uint[] off = CopyFrame(machine);
            machine.MovePointer(4, 0, button1: false, button2: false);
            machine.Run(8_000_000);
            uint[] before = CopyFrame(machine);
            int status = 0;
            for (int py = 422; py < 438; py++)
            {
                for (int px = 4; px < 440; px++)
                {
                    if ((off[py * width + px] & 0x00FF_FFFFu) != (before[py * width + px] & 0x00FF_FFFFu))
                    {
                        status++;
                    }
                }
            }
            bool arrowStill = FindPointer(before, width, height, out _, out _);
            TestContext.Out.WriteLine("[mouse] on the link: " + status + " status-line pixels changed; arrow " + (arrowStill ? "still shown" : "gone (the hand)"));
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "qnx4-photon-mouse-before", 0.25);
            GuestDesktopDriver.DocsPicture(machine, "qnx-4.0-demo", "08-mouse-on-a-link");
            Assert.That(status, Is.GreaterThan(50), "the status line did not change: Photon did not see the pointer on the link");
            Assert.That(arrowStill, Is.False, "the arrow is still drawn over the link");

            // Click: left button down, a moment, up; then give the browser time to draw the page.
            machine.MovePointer(0, 0, button1: true, button2: false);
            machine.Run(4_000_000);
            machine.MovePointer(0, 0, button1: false, button2: false);
            for (int c = 0; c < 60; c++)
            {
                machine.Run(4_000_000);
            }
            uint[] after = CopyFrame(machine);

            // The browser's page area: below the address bar, above the status line.
            int changed = 0;
            int area = 0;
            for (int py = 135; py < 415; py++)
            {
                for (int px = 0; px < 620; px++)
                {
                    area++;
                    if ((before[py * width + px] & 0x00FF_FFFFu) != (after[py * width + px] & 0x00FF_FFFFu))
                    {
                        changed++;
                    }
                }
            }
            TestContext.Out.WriteLine("[mouse] page area changed by the click: " + changed + " of " + area + " pixels");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "qnx4-photon-mouse-after", 0.25);
            GuestDesktopDriver.DocsPicture(machine, "qnx-4.0-demo", "09-mouse-after-the-click");
            Assert.That(changed, Is.GreaterThan(area / 10), "the click did not change the page: under 10 % of the page area differs");
        }

        // Photon's arrow pointer, tip at the top left: '#' black, '.' white, ' ' whatever is
        // under it (read from a QNX 4.0 demo frame, 2026-11-06).
        private static readonly string[] PointerShape =
        {
            "##",
            "#.#",
            "#..#",
            "#...#",
            "#....#",
            "#.....#",
            "#......#",
            "#.......#",
            "#........#",
            "#.....####",
            "#..#..#",
            "#.#.#..#",
            "##  #..#",
            "     #..#",
            "     #..#",
            "      ##",
        };

        // The frame as it is now, copied (the card may reuse its buffer).
        private static uint[] CopyFrame(PcAtMachineBase machine)
        {
            uint[]? frame = machine.Video.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null, "the card returned no frame");
            int count = machine.Video.Capabilities.Width * machine.Video.Capabilities.Height;
            uint[] copy = new uint[count];
            System.Array.Copy(frame!, copy, count);
            return copy;
        }

        // Where the arrow's tip is: the one place the whole shape matches.
        private static bool FindPointer(uint[] frame, int width, int height, out int tipX, out int tipY)
        {
            tipX = -1;
            tipY = -1;
            int found = 0;
            for (int y = 0; y + PointerShape.Length <= height; y++)
            {
                for (int x = 0; x + 10 <= width; x++)
                {
                    if (PointerAt(frame, width, x, y))
                    {
                        tipX = x;
                        tipY = y;
                        found++;
                    }
                }
            }
            return found == 1;
        }

        // Whether the arrow's whole shape is on the frame with its tip at x, y.
        private static bool PointerAt(uint[] frame, int width, int x, int y)
        {
            for (int r = 0; r < PointerShape.Length; r++)
            {
                string row = PointerShape[r];
                for (int c = 0; c < row.Length; c++)
                {
                    char want = row[c];
                    if (want == ' ')
                    {
                        continue;
                    }
                    uint p = frame[(y + r) * width + x + c] & 0x00FF_FFFFu;
                    if (p != (want == '#' ? 0x0000_0000u : 0x00FF_FFFFu))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// QNX 4.0 demo disk (1.44 MB) on the 386 runs through its set-up screens into the
        /// Photon desktop and shows the demo's web browser with its start page.
        /// </summary>
        /// <remarks>
        /// <para>Before the serial ports were the AT adapter's NS16450 with interrupt levels 4
        /// and 3 gated by OUT 2 (commit bc5099867), QNX stopped at its COM port warning and
        /// never started Photon; this test fails on that code at the first graphics step.</para>
        /// <para>The page is told from the Legal Notice and the display set-up screens by its
        /// yellow: Photon loads its own 16-colour palette (measured: whites, four greys, a
        /// teal and six bright colours, yellow 0xFFFF14 among them), and yellow is drawn only
        /// by the start page's banner and picture - 0 pixels on the two set-up screens, 2.8 %
        /// of the screen on the finished page (frames measured 2026-11-05). The frame is kept
        /// as the documentation picture docs/images/qnx-4.0-demo/05-demo-browser.png.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot of about 1.7 billion instructions; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Qnx4Demo_On386_ShowsTheDemoBrowser()
        {
            Qnx4DemoShowsTheDemoBrowser(PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232), "qnx4-browser", "qnx4-demo-browser", "05-demo-browser", true);
        }

        /// <summary>
        /// QNX 4.0 demo on the 486 with its default BIOS (the Bochs BIOS): the same set-up
        /// screens and browser page as <see cref="Qnx4Demo_On386_ShowsTheDemoBrowser"/>. The frame
        /// is kept as the documentation picture docs/images/qnx-4.0-demo/06-demo-browser-486.png.
        /// </summary>
        [Test]
        [Explicit("OS boot of about 1.7 billion instructions; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Qnx4Demo_On486_ShowsTheDemoBrowser()
        {
            Qnx4DemoShowsTheDemoBrowser(PcAtTestBios.WithExtendedRam(PcAtTestBios.New486(PcAtTestBios.Bochs), 15232), "qnx4-browser486", "qnx4-demo-browser-486", "06-demo-browser-486", false);
        }

        /// <summary>
        /// QNX 4.0 demo on the 486 board (CS4031 chipset, AMI BIOS, 16 MB of SIMMs), with drive A
        /// set to 1.44 MB in the BIOS setup: the same set-up screens and browser page as
        /// <see cref="Qnx4Demo_On386_ShowsTheDemoBrowser"/>. The frame is kept as
        /// docs/images/qnx-4.0-demo/07-demo-browser-ami486.png (a documentation picture).
        /// </summary>
        [Test]
        [Explicit("BIOS setup and an OS boot of about 1.7 billion instructions; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Qnx4Demo_OnAmi486Board_ShowsTheDemoBrowser()
        {
            Qnx4DemoShowsTheDemoBrowser(AmiCs4031Setup.PreparedBoard("1.44", null), "qnx4-browserami486", "qnx4-demo-browser-ami486", "07-demo-browser-ami486", false);
        }

        // The QNX 4.0 demo up to its browser page, on any PC/AT model. tag names the screen log,
        // frameName the saved frame, picture the documentation picture of the browser page;
        // setupPictures also takes pictures of the set-up screens on the way.
        private static void Qnx4DemoShowsTheDemoBrowser(PcAtMachineBase machine, string tag, string frameName, string picture, bool setupPictures)
        {
            string? docs = setupPictures ? "qnx-4.0-demo" : null;
            Step accept = new Step(Step.GraphicsScreen, null, HostKey.Enter, 25).Picture(docs, "03-legal-notice");
            Step done = new Step(Step.GraphicsScreen, null, HostKey.F2, 25).Picture(docs, "04-display-setup");
            Watch(machine, "qnx-4.0-demo.img", tag, 450, 0,
                new Step("Press the spacebar to continue", null, " ").Picture(docs, "01-welcome"),
                new Step("Please select a keyboard", null, HostKey.F1).Picture(docs, "02-keyboard"),
                // Shown only when no mouse answers: the 386 and Bochs 486 have none by default,
                // the CS4031 board has a serial mouse on COM1 (commit 171d0fecc) and QNX goes
                // straight to the modem screen. The keys follow what QNX shows.
                new Step("Unable to detect a mouse", null, " ", 5).OnlyIfItComes(),
                new Step("Press the spacebar to continue without a modem", null, " ", 5),
                accept,
                done);

            Assert.That(accept.Done, Is.True, "Photon's Legal Notice was never shown (no graphics mode after the modem screen)");
            Assert.That(done.Done, Is.True, "the Photon display set-up screen was never answered");
            Assert.That(machine.Video.IsGraphicsMode, Is.True, "the card left graphics mode after Photon started");
            Assert.That(machine.Video.Capabilities.Width, Is.EqualTo(640), "Photon's vga4 mode is 640 pixels wide");
            Assert.That(machine.Video.Capabilities.Height, Is.EqualTo(480), "Photon's vga4 mode is 480 lines high");

            uint[]? frame = machine.Video.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null, "the card returned no frame");
            int pixels = 640 * 480;
            int yellow = 0;
            for (int i = 0; i < pixels; i++)
            {
                if ((frame![i] & 0x00FF_FFFFu) == 0x00FF_FF14u)
                {
                    yellow++;
                }
            }
            TestContext.Out.WriteLine("[qnx] yellow start-page pixels: " + yellow + " of " + pixels);
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, frameName, 0.25);
            GuestDesktopDriver.DocsPicture(machine, "qnx-4.0-demo", picture);
            Assert.That(yellow, Is.GreaterThanOrEqualTo(pixels / 100),
                "under 1 % of the screen is the start page's yellow: the browser page is not shown");
        }

        /// <summary>
        /// QNX 4.0 demo on the 386: boots to the demo's browser, as
        /// <see cref="Qnx4Demo_On386_ShowsTheDemoBrowser"/> does, then saves the machine's RAM
        /// to retrocore-qnx4-ram.bin in the temp folder.
        /// </summary>
        /// <remarks>
        /// The demo floppy's file system is compressed on the disk ("Demodisk Loader v1.5"), so
        /// what programs it holds, a shell among them, can only be read once QNX has unpacked it
        /// into memory. The file is conventional memory (0 to 9FFFFh) followed by extended
        /// memory from 100000h, read with the debugger flag so no device sees the reads.
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS boot of about 1.5 billion instructions; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_SavesItsMemoryAtTheBrowser()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            Step accept = new Step(Step.GraphicsScreen, null, HostKey.Enter, 25);
            Step done = new Step(Step.GraphicsScreen, null, HostKey.F2, 25);
            Watch(machine, "qnx-4.0-demo.img", "qnx4-ram", 450, 0,
                new Step("Press the spacebar to continue", null, " "),
                new Step("Please select a keyboard", null, HostKey.F1),
                new Step("Press the spacebar to continue", null, " ", 5),
                new Step("Press the spacebar to continue without a modem", null, " ", 5),
                accept,
                done);
            Assert.That(done.Done, Is.True, "the Photon display set-up screen was never answered");

            const uint Conventional = 0xA0000;
            const uint ExtendedStart = 0x100000;
            uint extendedEnd = ExtendedStart + 15232u * 1024u;
            byte[] ram = new byte[Conventional + (extendedEnd - ExtendedStart)];
            for (uint a = 0; a < Conventional; a++)
            {
                ram[a] = machine.Bus.ReadMemory(a, ReadFlags.Debugger);
            }
            for (uint a = ExtendedStart; a < extendedEnd; a++)
            {
                ram[Conventional + (a - ExtendedStart)] = machine.Bus.ReadMemory(a, ReadFlags.Debugger);
            }
            string file = Path.Combine(Path.GetTempPath(), "retrocore-qnx4-ram.bin");
            File.WriteAllBytes(file, ram);
            TestContext.Progress.WriteLine("ram: " + file + " (" + ram.Length + " bytes; extended memory starts at file offset 0xA0000)");
        }

        /// <summary>
        /// QNX 4.0 demo on the 386: what Photon writes to the VGA's palette (DAC), attribute
        /// controller, sequencer and graphics controller while it draws, so the start page's
        /// colours can be checked against the VGA rules.
        /// </summary>
        /// <remarks>
        /// Writes retrocore-os-qnx4-vga.txt to the temp folder: every DAC entry written (last
        /// value and how often), every attribute register written, a count of each sequencer
        /// and graphics register value, and the first 4000 register writes after the display
        /// set-up screen is answered, in order.
        /// </remarks>
        [Test]
        [Explicit("diagnostic OS boot of about 1.7 billion instructions; needs the QNX 4.0 demo image in the PC/AT Disks folder")]
        public void Diagnose_Qnx4Demo_PhotonVgaWrites()
        {
            PcAtMachineBase machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            Step done = new Step(Step.GraphicsScreen, null, HostKey.F2, 25);
            int[] dac = new int[256];
            int[] dacWrites = new int[256];
            int dacIndex = 0;
            int dacPhase = 0;
            int dacPart = 0;
            int[] attr = new int[32];
            int[] attrWrites = new int[32];
            bool attrData = false;
            int attrIndex = 0;
            int seqIndex = 0;
            int gfxIndex = 0;
            int[] seqCounts = new int[8 * 256];
            int[] gfxCounts = new int[16 * 256];
            StringBuilder order = new StringBuilder();
            int orderCount = 0;
            // DAC read-backs: each read index written to 3C7h and the values read from 3C9h.
            StringBuilder dacReads = new StringBuilder();
            int dacReadCount = 0;
            // Where the code that switches the planes for drawing runs (first 12 distinct CS:EIP).
            StringBuilder planeCode = new StringBuilder();
            uint[] planeEip = new uint[12];
            int planeEips = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (!isWrite)
                {
                    if (port == 0x3C9 && dacReadCount < 2000)
                    {
                        dacReads.Append(value.ToString("X2")).Append(' ');
                        dacReadCount++;
                        if ((dacReadCount % 48) == 0) dacReads.Append('\n');
                    }
                    // Reading Input Status 1 puts the attribute flip-flop back to "index".
                    if (port == 0x3DA || port == 0x3BA) attrData = false;
                    return;
                }
                if (port < 0x3C0 || port > 0x3CF) return;
                bool record = done.Done && orderCount < 4000;
                switch (port)
                {
                    case 0x3C0:
                        if (!attrData)
                        {
                            attrIndex = value & 0x1F;
                        }
                        else
                        {
                            attr[attrIndex] = value;
                            attrWrites[attrIndex]++;
                            if (record) { order.Append("A").Append(attrIndex.ToString("X2")).Append('=').Append(value.ToString("X2")).Append(' '); orderCount++; }
                        }
                        attrData = !attrData;
                        break;
                    case 0x3C7:
                        if (dacReadCount < 2000) { dacReads.Append("\n[read from ").Append(value.ToString("X2")).Append("] "); }
                        break;
                    case 0x3C8:
                        dacIndex = value; dacPhase = 0; dacPart = 0;
                        break;
                    case 0x3C9:
                        dacPart = (dacPart << 6) | (value & 0x3F);
                        if (++dacPhase == 3)
                        {
                            dac[dacIndex] = dacPart;
                            dacWrites[dacIndex]++;
                            if (record) { order.Append("D").Append(dacIndex.ToString("X2")).Append('=').Append(dacPart.ToString("X5")).Append(' '); orderCount++; }
                            dacIndex = (dacIndex + 1) & 0xFF; dacPhase = 0; dacPart = 0;
                        }
                        break;
                    case 0x3C4:
                        seqIndex = value & 0x07;
                        break;
                    case 0x3C5:
                        seqCounts[seqIndex * 256 + value]++;
                        if (record) { order.Append("S").Append(seqIndex).Append('=').Append(value.ToString("X2")).Append(' '); orderCount++; }
                        break;
                    case 0x3CE:
                        gfxIndex = value & 0x0F;
                        break;
                    case 0x3CF:
                        gfxCounts[gfxIndex * 256 + value]++;
                        if (gfxIndex == 4 && planeEips < planeEip.Length)
                        {
                            uint eip = machine.Cpu80x86.Registers.State.EIP;
                            ushort cs = machine.Cpu80x86.Registers.State.CS;
                            bool seen = false;
                            for (int k = 0; k < planeEips; k++) if (planeEip[k] == eip) seen = true;
                            if (!seen && machine.Cpu80x86.Registers.State.Pmode)
                            {
                                // Save the code segment (selectors are per process: read it now,
                                // not at the end) and the bytes around ESI and EDI, so the routine
                                // can be disassembled and its source data read.
                                ref RetroCore.CPU.Intelx86.CpuState8086 ps = ref machine.Cpu80x86.Registers.State;
                                uint codeLen = ps.CsLimit >= 0x1FFFF ? 0x20000 : ps.CsLimit + 1;
                                byte[] codeDump = new byte[codeLen];
                                for (uint cb = 0; cb < codeLen; cb++) codeDump[cb] = PcAtXenixDiagnosticTests.ReadLinear(machine, ps.CsBase + cb);
                                string tagName = cs.ToString("X4") + "-" + eip.ToString("X8");
                                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "retrocore-os-qnx4-code-" + tagName + ".bin"), codeDump);
                                byte[] dataDump = new byte[0x800];
                                for (uint db = 0; db < 0x400; db++)
                                {
                                    dataDump[db] = PcAtXenixDiagnosticTests.ReadLinear(machine, ps.DsBase + ps.ESI - 0x200 + db);
                                    dataDump[0x400 + db] = PcAtXenixDiagnosticTests.ReadLinear(machine, ps.EsBase + ps.EDI - 0x200 + db);
                                }
                                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "retrocore-os-qnx4-data-" + tagName + ".bin"), dataDump);
                                planeCode.Append("  EAX=").Append(ps.EAX.ToString("X8")).Append(" EBX=").Append(ps.EBX.ToString("X8"))
                                    .Append(" ECX=").Append(ps.ECX.ToString("X8")).Append(" EDX=").Append(ps.EDX.ToString("X8"))
                                    .Append(" EBP=").Append(ps.EBP.ToString("X8")).Append(" CS base ").Append(ps.CsBase.ToString("X8"))
                                    .Append(" limit ").Append(ps.CsLimit.ToString("X8")).Append(" DS base ").Append(ps.DsBase.ToString("X8"))
                                    .Append(" ES base ").Append(ps.EsBase.ToString("X8")).Append(" (data file: 400h bytes from DS:ESI-200h, then 400h from ES:EDI-200h)\n");
                            }
                            if (!seen)
                            {
                                planeEip[planeEips++] = eip;
                                planeCode.Append(cs.ToString("X4")).Append(':').Append(eip.ToString("X8")).Append(" ESP=")
                                    .Append(machine.Cpu80x86.Registers.State.ESP.ToString("X8")).Append(" ESI=")
                                    .Append(machine.Cpu80x86.Registers.State.ESI.ToString("X8")).Append(" EDI=")
                                    .Append(machine.Cpu80x86.Registers.State.EDI.ToString("X8")).Append('\n');
                            }
                        }
                        if (record) { order.Append("G").Append(gfxIndex).Append('=').Append(value.ToString("X2")).Append(' '); orderCount++; }
                        break;
                }
                if (record && (orderCount % 16) == 0) order.Append('\n');
            };
            Watch(machine, "qnx-4.0-demo.img", "qnx4-vga", 450, 0,
                new Step("Press the spacebar to continue", null, " "),
                new Step("Please select a keyboard", null, HostKey.F1),
                new Step("Press the spacebar to continue", null, " ", 5),
                new Step("Press the spacebar to continue without a modem", null, " ", 5),
                new Step(Step.GraphicsScreen, null, HostKey.Enter, 25),
                done);

            StringBuilder report = new StringBuilder();
            report.Append("==== DAC entries written (index: R G B in 6 bits, times written)\n");
            for (int i = 0; i < 256; i++)
            {
                if (dacWrites[i] != 0)
                {
                    report.Append(i.ToString("X2")).Append(": ").Append((dac[i] >> 12) & 0x3F).Append(' ').Append((dac[i] >> 6) & 0x3F)
                        .Append(' ').Append(dac[i] & 0x3F).Append("  x").Append(dacWrites[i]).Append('\n');
                }
            }
            report.Append("==== attribute registers written (index: last value, times written)\n");
            for (int i = 0; i < 32; i++)
            {
                if (attrWrites[i] != 0)
                {
                    report.Append(i.ToString("X2")).Append(": ").Append(attr[i].ToString("X2")).Append("  x").Append(attrWrites[i]).Append('\n');
                }
            }
            report.Append("==== sequencer register values written (register=value: count)\n");
            for (int i = 0; i < seqCounts.Length; i++)
            {
                if (seqCounts[i] != 0) report.Append('S').Append(i / 256).Append('=').Append((i % 256).ToString("X2")).Append(": ").Append(seqCounts[i]).Append('\n');
            }
            report.Append("==== graphics controller register values written (register=value: count)\n");
            for (int i = 0; i < gfxCounts.Length; i++)
            {
                if (gfxCounts[i] != 0) report.Append('G').Append(i / 256).Append('=').Append((i % 256).ToString("X2")).Append(": ").Append(gfxCounts[i]).Append('\n');
            }
            report.Append("==== first register writes after the display set-up was answered, in order\n").Append(order).Append('\n');
            report.Append("==== DAC reads (index written to 3C7h, then the bytes read from 3C9h)\n").Append(dacReads).Append('\n');
            report.Append("==== where the plane-select (read map, G4) writes come from\n").Append(planeCode);
            string file = Path.Combine(Path.GetTempPath(), "retrocore-os-qnx4-vga.txt");
            File.WriteAllText(file, report.ToString());
            TestContext.Progress.WriteLine("vga log: " + file);
        }

        // Mount the floppy in A:, reset, run in chunks of 4 million instructions and keep every
        // new text screen in a log file. Each step runs once, the first time its text is on the
        // screen: it puts its floppy in A: (when it names one), then types its keys, as a person
        // at the machine would. Returns the last screen. hardDiskMb is the size of a blank hard
        // disk in whole MB (0 = none).
        private static string Watch(PcAtMachineBase machine, string floppy, string tag, int chunks, int hardDiskMb, params Step[] steps)
            => Watch(machine, floppy, tag, chunks, (long)hardDiskMb * 1024 * 1024, steps);

        // The same with the blank hard disk's size in bytes, for a disk of exactly one drive type
        // (a type's size is seldom a whole number of MB; a file smaller than its type leaves the
        // end of the drive unwritable).
        private static string Watch(PcAtMachineBase machine, string floppy, string tag, int chunks, long hardDiskBytes, params Step[] steps)
            => Watch(machine, floppy, tag, chunks, hardDiskBytes, null, steps);

        // The same, where floppy may be null (nothing in A:) and hardDiskCopyOf, when not null,
        // names a hard disk image that is started from a temporary copy (deleted at the end)
        // instead of a blank disk; hardDiskBytes is then not used.
        private static string Watch(PcAtMachineBase machine, string? floppy, string tag, int chunks, long hardDiskBytes, string? hardDiskCopyOf, params Step[] steps)
            => Watch(machine, floppy, tag, chunks, hardDiskBytes, hardDiskCopyOf, null, steps);

        // The same, where keepHardDiskAs, when not null, is a file name in the PC/AT HardDisks
        // media folder: when every step was reached (the install worked), the hard disk is
        // moved there instead of deleted, replacing an older one of that name, so the installed
        // system can be started by hand. A run that did not reach every step keeps nothing.
        private static string Watch(PcAtMachineBase machine, string? floppy, string tag, int chunks, long hardDiskBytes, string? hardDiskCopyOf, string? keepHardDiskAs, params Step[] steps)
        {
            string disks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks");
            PcFamilyReport.Describe(machine);
            if (floppy != null)
            {
                string image = Path.Combine(disks, floppy);
                Assert.That(File.Exists(image), Is.True, "The floppy image must be at " + image);
                Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), floppy), Is.True, "mount " + floppy + " in A:");
                OsTestReport.Current?.Media("floppy in A:", image);
            }

            // A blank hard disk of the given size for an installer, in a temp file deleted at
            // the end (0 = no hard disk).
            string hardDisk = string.Empty;
            if (hardDiskCopyOf != null)
            {
                // A copy, so the kept image is never written to.
                Assert.That(File.Exists(hardDiskCopyOf), Is.True, "The hard disk image must be at " + hardDiskCopyOf);
                hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + "-" + System.Guid.NewGuid().ToString("N") + ".img");
                File.Copy(hardDiskCopyOf, hardDisk);
                File.SetAttributes(hardDisk, FileAttributes.Normal);
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount a copy of " + hardDiskCopyOf + " as C:");
                OsTestReport.Current?.Media("hard disk C: (the run used a temp copy)", hardDiskCopyOf);
            }
            else if (hardDiskBytes > 0)
            {
                hardDisk = Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + "-" + System.Guid.NewGuid().ToString("N") + ".img");
                using (FileStream fs = new FileStream(hardDisk, FileMode.CreateNew))
                {
                    fs.SetLength(hardDiskBytes);
                }
                Assert.That(machine.MountHardDiskFile(0, hardDisk), Is.True, "mount a blank hard disk of " + hardDiskBytes + " bytes as C:");
                // A file smaller than its drive type leaves the end of the drive unwritable; say so
                // in the output, where a later disk error can be traced back to it.
                string? hardDiskNote = machine.MountNote("hdd", 0);
                if (hardDiskNote != null) TestContext.Out.WriteLine("hard disk: " + hardDiskNote);
            }
            machine.Reset();
            // The film of the whole run when the GifFilm run setting asks for one: film.gif in the
            // report's picture folder (or the temp folder without a report), whole after every
            // frame, so a run that stops on a step still shows the screens between the steps.
            RetroCore.Machines.Base.Recording.ScreenGifRecorder? film = null;
            int filmFps = GuestDesktopDriver.GifFilmFramesPerSecond;
            if (filmFps > 0)
            {
                string filmFolder = OsTestReport.Current != null ? OsTestReport.Current.EnsureScreenshotFolder() : Path.GetTempPath();
                string filmPath = Path.Combine(filmFolder, OsTestReport.Current != null ? "film.gif" : "retrocore-os-" + tag + "-film.gif");
                film = new RetroCore.Machines.Base.Recording.ScreenGifRecorder(machine, machine.Video, filmPath, filmFps);
                Assert.That(film.Start(), Is.True, "the machine has a device scheduler for the film");
                OsTestReport.Current?.Film(filmPath, "film of the whole run, " + filmFps + " frames per second of machine time");
                TestContext.Progress.WriteLine("filming at " + filmFps + " frames per second to " + filmPath);
            }
            StringBuilder log = new StringBuilder();
            string last = string.Empty;
            string screen = string.Empty;
            long total = 0;
            int next = 0;
            // How many chunks in a row the next step's text has been on the screen.
            int shownFor = 0;
            // Graphics frames kept so far, and a hash of the last one kept.
            int framesSaved = 0;
            ulong lastFrameSum = 0;
            // The slide show of the steps, steps.gif in the report's picture folder: one frame
            // a second for each step's screen; a change of screen size starts steps-02.gif.
            RetroCore.Abstractions.Imaging.GifAnimationWriter? stepsGif = null;
            int stepsGifWidth = 0;
            int stepsGifHeight = 0;
            int stepsGifPart = 0;

            // The machine's own reset messages (triple fault, 8042 reset, port 92h) go into the
            // log too, so a boot that starts over shows why.
            void Capture(Logger.CoreLogMessage m)
            {
                if (m.LogMessage.Contains("reset", System.StringComparison.OrdinalIgnoreCase))
                {
                    log.Append("**** ").Append(m.LogMessage.TrimEnd()).Append('\n');
                }
            }
            // The last floppy controller (0x3F0-0x3F7) and DMA channel 2 (0x04, 0x05, 0x0A-0x0C,
            // 0x81) port accesses, with the instruction count, for the report's tail.
            string[] io = new string[800];
            int ioNext = 0;
            // The last keyboard-controller (0x60, 0x64) and interrupt-controller (0x20, 0x21,
            // 0xA0, 0xA1) port accesses, so the report shows what became of a typed key.
            string[] kio = new string[1500];
            int kioNext = 0;
            // When a step types, the ring keeps the 300 accesses before it and stops 1200
            // after it, so the timer's end-of-interrupt writes cannot push the key out.
            int kioFreezeAt = int.MaxValue;
            // The code segments that touched those ports: selector, base and limit, dumped to
            // retrocore-os-<tag>-seg-<selector>.bin at the end so their callers can be read.
            ushort[] kioSel = new ushort[8];
            uint[] kioBase = new uint[8];
            uint[] kioLimit = new uint[8];
            int kioSegs = 0;
            StringBuilder maskWrites = new StringBuilder();
            // Code bytes captured AT the access (a selector like 0005 is an LDT one, so a dump
            // made later can read another process's memory): for each distinct caller - CS,
            // EIP and the first two stack dwords - 24 bytes before and 8 after EIP and each
            // stack dword, read through the CS base at that moment.
            string[] kioCode = new string[24];
            ulong[] kioCodeKey = new ulong[24];
            int kioCodeCount = 0;
            // Every floppy READ / WRITE DATA command, decoded: the nine command bytes (opcode,
            // drive/head, C, H, R, N, EOT, GPL, DTL), the DMA channel-2 address it will fill
            // (page 0x81 + the address bytes written to port 0x04), and the seven result bytes
            // (ST0, ST1, ST2, C, H, R, N).
            StringBuilder fdcCmds = new StringBuilder();
            byte[] cmd = new byte[9];
            int cmdLen = 0;
            int cmdWant = 0;
            int resultLeft = 0;
            byte dmaLo = 0, dmaHi = 0, dmaPage = 0;
            bool dmaFlip = false;
            // Every hard-disk controller access (0x1F0-0x1F7, 0x3F6), in order, kept in full
            // up to 4000 lines: the command block, the status reads and the data-port runs.
            // A run of data-port accesses is folded into one line with its length.
            StringBuilder ideLog = new StringBuilder();
            int ideLines = 0;
            int ideDataRun = 0;
            // The same lines, the LAST 3000 of them, in a ring: a long install fills the first
            // 4000 long before its end (a restart after Xenix's disk set-up was lost that way).
            const int IdeTailSize = 3000;
            string[] ideTail = new string[IdeTailSize];
            long ideTailCount = 0;
            // Every keyboard data-port access (0x60 both ways) and every write to the
            // controller's command port (0x64), in order, up to 2000 lines, outside the ring:
            // what the keyboard sent and when, for a whole boot. A line equal to the one
            // before it (same port, value and address) is counted, not written again, so a
            // BIOS polling loop does not use up the 2000 lines before the system starts.
            StringBuilder kbdLog = new StringBuilder();
            int kbdLines = 0;
            string kbdLast = string.Empty;
            int kbdRepeats = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if ((port == 0x60 || (port == 0x64 && isWrite)) && kbdLines < 2000)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 ys = ref machine.Cpu80x86.Registers.State;
                    string line = (isWrite ? "OUT " : "IN  ") + port.ToString("X3") + (isWrite ? " <= " : " => ")
                        + value.ToString("X2") + " @" + ys.CS.ToString("X4") + ":" + ys.EIP.ToString("X8");
                    if (line == kbdLast)
                    {
                        kbdRepeats++;
                    }
                    else
                    {
                        if (kbdRepeats > 0)
                        {
                            kbdLog.Append("    (the line above ").Append(kbdRepeats).Append(" more times)\n");
                            kbdRepeats = 0;
                        }
                        kbdLog.Append(line).Append(" instr ").Append(total).Append('\n');
                        kbdLast = line;
                        kbdLines++;
                    }
                }
                if ((port >= 0x1F0 && port <= 0x1F7) || port == 0x3F6)
                {
                    if (port == 0x1F0)
                    {
                        ideDataRun++;
                    }
                    else
                    {
                        if (ideDataRun != 0)
                        {
                            string run = "    (" + ideDataRun + " data-port accesses)\n";
                            if (ideLines < 4000) ideLog.Append(run);
                            ideTail[ideTailCount % IdeTailSize] = run;
                            ideTailCount++;
                            ideDataRun = 0;
                        }
                        ref RetroCore.CPU.Intelx86.CpuState8086 hs = ref machine.Cpu80x86.Registers.State;
                        string line = (isWrite ? "OUT " : "IN  ") + port.ToString("X3") + (isWrite ? " <= " : " => ")
                            + value.ToString("X2") + " @" + hs.CS.ToString("X4") + ":" + hs.EIP.ToString("X8")
                            + " chunk " + (total / 4_000_000) + "\n";
                        if (ideLines < 4000)
                        {
                            ideLog.Append(line);
                            ideLines++;
                        }
                        ideTail[ideTailCount % IdeTailSize] = line;
                        ideTailCount++;
                    }
                }
                if (isWrite && port == 0x0C) dmaFlip = false;
                if (isWrite && port == 0x04) { if (!dmaFlip) dmaLo = value; else dmaHi = value; dmaFlip = !dmaFlip; }
                if (isWrite && port == 0x81) dmaPage = value;
                if (port == 0x3F5)
                {
                    if (isWrite)
                    {
                        if (cmdWant == 0)
                        {
                            int op = value & 0x1F;
                            cmdWant = (op == 0x06 || op == 0x05) ? 9 : 0;
                            cmdLen = 0;
                        }
                        if (cmdWant > 0)
                        {
                            cmd[cmdLen++] = value;
                            if (cmdLen == cmdWant)
                            {
                                cmdWant = 0;
                                fdcCmds.Append((cmd[0] & 0x1F) == 0x06 ? "READ " : "WRITE").Append(" C=").Append(cmd[2])
                                    .Append(" H=").Append(cmd[3]).Append(" R=").Append(cmd[4]).Append(" N=").Append(cmd[5])
                                    .Append(" EOT=").Append(cmd[6]).Append(" dma=").Append(((uint)dmaPage << 16 | (uint)dmaHi << 8 | dmaLo).ToString("X6"))
                                    .Append(" chunk ").Append(total / 4_000_000).Append(" result:");
                                resultLeft = 7;
                            }
                        }
                    }
                    else if (resultLeft > 0)
                    {
                        fdcCmds.Append(' ').Append(value.ToString("X2"));
                        resultLeft--;
                        if (resultLeft == 0) fdcCmds.Append('\n');
                    }
                }
                // Every write to a mask register (ports 21h / A1h) is kept in full, outside the
                // ring and its freeze: which code masks or unmasks a line, and when.
                if (isWrite && (port == 0x21 || port == 0xA1))
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 ms = ref machine.Cpu80x86.Registers.State;
                    maskWrites.Append("OUT ").Append(port.ToString("X3")).Append(" <= ").Append(value.ToString("X2")).Append(" @").Append(ms.CS.ToString("X4")).Append(':')
                        .Append(ms.EIP.ToString("X8")).Append(" chunk ").Append(total / 4_000_000).Append('\n');
                }
                if ((port == 0x60 || port == 0x64 || port == 0x20 || port == 0x21 || port == 0xA0 || port == 0xA1) && kioNext < kioFreezeAt)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 ks = ref machine.Cpu80x86.Registers.State;
                    // The top six stack dwords: the return addresses of the routine doing the access.
                    StringBuilder stack = new StringBuilder(80);
                    for (uint sw = 0; sw < 6; sw++)
                    {
                        uint a = ks.SsBase + ks.ESP + sw * 4;
                        uint d = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, a) | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 1) << 8)
                            | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 2) << 16) | (PcAtXenixDiagnosticTests.ReadLinear(machine, a + 3) << 24));
                        stack.Append(' ').Append(d.ToString("X8"));
                    }
                    uint ret1 = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 4) | (PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 5) << 8)
                        | (PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 6) << 16) | (PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 7) << 24));
                    ulong codeKey = ((ulong)ks.CS << 48) ^ ((ulong)ks.EIP << 24) ^ ret1;
                    bool codeKnown = false;
                    for (int ck = 0; ck < kioCodeCount; ck++)
                    {
                        codeKnown |= kioCodeKey[ck] == codeKey;
                    }
                    if (!codeKnown && ks.Pmode && kioCodeCount < kioCode.Length)
                    {
                        StringBuilder code = new StringBuilder(400);
                        code.Append(ks.CS.ToString("X4")).Append(':').Append(ks.EIP.ToString("X8")).Append(" base ").Append(ks.CsBase.ToString("X8")).Append(" stack").Append(stack.ToString()).Append('\n');
                        uint[] at = new uint[3];
                        at[0] = ks.EIP;
                        at[1] = (uint)(PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP) | (PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 1) << 8)
                            | (PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 2) << 16) | (PcAtXenixDiagnosticTests.ReadLinear(machine, ks.SsBase + ks.ESP + 3) << 24));
                        at[2] = ret1;
                        for (int ai = 0; ai < 3; ai++)
                        {
                            if (at[ai] > ks.CsLimit)
                            {
                                continue;
                            }
                            uint from = at[ai] >= 24 ? at[ai] - 24 : 0;
                            code.Append("    ").Append(from.ToString("X8")).Append(':');
                            for (uint cb = from; cb < at[ai] + 8; cb++)
                            {
                                code.Append(cb == at[ai] ? " |" : " ").Append(PcAtXenixDiagnosticTests.ReadLinear(machine, ks.CsBase + cb).ToString("X2"));
                            }
                            code.Append('\n');
                        }
                        kioCode[kioCodeCount] = code.ToString();
                        kioCodeKey[kioCodeCount] = codeKey;
                        kioCodeCount++;
                    }
                    kio[kioNext % kio.Length] = (isWrite ? "OUT " : "IN  ") + port.ToString("X3") + (isWrite ? " <= " : " => ")
                        + value.ToString("X2") + " @" + ks.CS.ToString("X4") + ':'
                        + ks.EIP.ToString("X8") + " chunk " + (total / 4_000_000) + " stack" + stack.ToString();
                    kioNext++;
                    bool known = false;
                    for (int sg = 0; sg < kioSegs; sg++)
                    {
                        known |= kioSel[sg] == ks.CS;
                    }
                    if (!known && kioSegs < kioSel.Length)
                    {
                        kioSel[kioSegs] = ks.CS;
                        kioBase[kioSegs] = ks.CsBase;
                        kioLimit[kioSegs] = ks.CsLimit;
                        kioSegs++;
                    }
                }
                bool fdc = port >= 0x3F0 && port <= 0x3F7;
                bool dma = port == 0x04 || port == 0x05 || (port >= 0x0A && port <= 0x0C) || port == 0x81;
                if (!fdc && !dma)
                {
                    return;
                }
                io[ioNext % io.Length] = (isWrite ? "OUT " : "IN  ") + port.ToString("X3") + (isWrite ? " <= " : " => ")
                    + value.ToString("X2") + " @" + machine.Cpu80x86.Registers.State.CS.ToString("X4") + ':'
                    + machine.Cpu80x86.Registers.State.EIP.ToString("X4") + " chunk " + (total / 4_000_000);
                ioNext++;
            };
            // After the last step: how often each port is touched, and the first 3000 accesses
            // to any port but the interrupt controller's command port 20h (the timer's
            // end-of-interrupt writes would fill it), so the report shows what the system does
            // once the last key is in.
            int[] afterCount = new int[65536];
            StringBuilder afterLog = new StringBuilder();
            int afterLines = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (next < steps.Length)
                {
                    return;
                }
                afterCount[port]++;
                if (port != 0x20 && afterLines < 3000)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    afterLog.Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X3")).Append(isWrite ? " <= " : " => ")
                        .Append(value.ToString("X2")).Append(" @").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X8"))
                        .Append(" base ").Append(st.CsBase.ToString("X8")).Append(" chunk ").Append(total / 4_000_000).Append('\n');
                    afterLines++;
                }
            };
            Logger.LogDestination savedDst = Logger.GetDestination();
            Logger.LogLevel savedLvl = Logger.GetLogLevel();
            Logger.OnLogDebugMessage += Capture;
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Machine);
            try
            {
                RunSteps();
            }
            finally
            {
                Logger.OnLogDebugMessage -= Capture;
                Logger.SetDestination(savedDst);
                Logger.SetLogLevel(savedLvl);
                if (hardDisk.Length != 0)
                {
                    machine.UnmountHardDisk(0);
                    bool allReached = steps.Length != 0 && steps[steps.Length - 1].Done;
                    if (keepHardDiskAs != null && allReached)
                    {
                        string keptFolder = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
                        Directory.CreateDirectory(keptFolder);
                        string kept = Path.Combine(keptFolder, keepHardDiskAs);
                        File.Move(hardDisk, kept, true);
                        TestContext.Progress.WriteLine("installed hard disk kept as " + kept);
                    }
                    else
                    {
                        try { File.Delete(hardDisk); } catch (IOException) { }
                    }
                }
            }
            string report = "=== " + (floppy ?? Path.GetFileName(hardDiskCopyOf)) + " on the " + machine.GetType().Name + " ===\ninstructions=" + total
                + " state=" + machine.RunState + "\n" + log;
            StringBuilder ports = new StringBuilder();
            ports.Append("==== floppy and DMA port accesses, last ").Append(io.Length).Append(" of ").Append(ioNext).Append(":\n");
            int first = ioNext > io.Length ? ioNext - io.Length : 0;
            for (int i = first; i < ioNext; i++)
            {
                ports.Append("  #").Append(i).Append(' ').Append(io[i % io.Length]).Append('\n');
            }
            report += ports.ToString();
            StringBuilder kports = new StringBuilder();
            kports.Append("==== keyboard and interrupt-controller port accesses, last ").Append(kio.Length).Append(" of ").Append(kioNext).Append(":\n");
            int kfirst = kioNext > kio.Length ? kioNext - kio.Length : 0;
            for (int i = kfirst; i < kioNext; i++)
            {
                kports.Append("  #").Append(i).Append(' ').Append(kio[i % kio.Length]).Append('\n');
            }
            report += kports.ToString();
            report += "==== every interrupt-mask write (ports 21h, A1h):\n" + maskWrites.ToString();
            // The interrupt controllers at the end: IRR, ISR (private, read by reflection - a
            // read through the ports would need an OCW3 write and change what the guest reads
            // next), IMR, and the CPU interrupt flag.
            System.Reflection.FieldInfo picIrr = typeof(RetroCore.Chips.Intel.PIC.I8259).GetField("_irr", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            System.Reflection.FieldInfo picIsr = typeof(RetroCore.Chips.Intel.PIC.I8259).GetField("_isr", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            System.Reflection.FieldInfo picImr = typeof(RetroCore.Chips.Intel.PIC.I8259).GetField("_imr", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            report += "==== at the end: master IRR=" + ((byte)picIrr.GetValue(machine.MasterPic)!).ToString("X2") + " ISR=" + ((byte)picIsr.GetValue(machine.MasterPic)!).ToString("X2")
                + " IMR=" + ((byte)picImr.GetValue(machine.MasterPic)!).ToString("X2") + ", slave IRR=" + ((byte)picIrr.GetValue(machine.SlavePic)!).ToString("X2")
                + " ISR=" + ((byte)picIsr.GetValue(machine.SlavePic)!).ToString("X2") + " IMR=" + ((byte)picImr.GetValue(machine.SlavePic)!).ToString("X2")
                + ", CPU IF=" + machine.Cpu80x86.Registers.State.IF + " EFLAGS=" + machine.Cpu80x86.Registers.State.EFLAGS.ToString("X8") + "\n";
            report += "==== code at each distinct keyboard / interrupt-controller access, captured at the access (| marks the address):\n";
            for (int ck = 0; ck < kioCodeCount; ck++)
            {
                report += kioCode[ck];
            }
            for (int sg = 0; sg < kioSegs; sg++)
            {
                uint len = kioLimit[sg] >= 0x3FFFF ? 0x40000u : kioLimit[sg] + 1;
                byte[] seg = new byte[len];
                for (uint b = 0; b < len; b++)
                {
                    seg[b] = PcAtXenixDiagnosticTests.ReadLinear(machine, kioBase[sg] + b);
                }
                string segFile = Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + "-seg-" + kioSel[sg].ToString("X4") + ".bin");
                try { File.WriteAllBytes(segFile, seg); } catch (IOException) { }
                report += "segment " + kioSel[sg].ToString("X4") + " base " + kioBase[sg].ToString("X8") + " limit " + kioLimit[sg].ToString("X8") + " dumped to " + segFile + "\n";
            }
            StringBuilder after = new StringBuilder();
            after.Append("==== after the last step, accesses per port:\n");
            for (int p = 0; p < afterCount.Length; p++)
            {
                if (afterCount[p] != 0)
                {
                    after.Append("  ").Append(p.ToString("X3")).Append(": ").Append(afterCount[p]).Append('\n');
                }
            }
            after.Append("==== after the last step, the first ").Append(afterLines).Append(" accesses to ports other than 20h:\n").Append(afterLog);
            report += after.ToString();
            report += "==== floppy READ / WRITE commands, all:\n" + fdcCmds.ToString();
            if (ideDataRun != 0)
            {
                ideLog.Append("    (").Append(ideDataRun).Append(" data-port accesses)\n");
            }
            report += "==== hard-disk controller accesses, all (data-port runs folded):\n" + ideLog.ToString();
            StringBuilder ideTailText = new StringBuilder();
            long ideTailFrom = ideTailCount > IdeTailSize ? ideTailCount - IdeTailSize : 0;
            for (long i = ideTailFrom; i < ideTailCount; i++)
            {
                ideTailText.Append(ideTail[i % IdeTailSize]);
            }
            if (ideDataRun != 0)
            {
                ideTailText.Append("    (").Append(ideDataRun).Append(" data-port accesses)\n");
            }
            report += "==== hard-disk controller accesses, the last " + (ideTailCount - ideTailFrom) + " of " + ideTailCount
                + " (data-port runs folded):\n" + ideTailText.ToString();
            report += "==== keyboard data port (60h) and command-port writes (64h), all:\n" + kbdLog.ToString();
            // The last frame as the card shows it (text or graphics), raw: width and height as
            // two little-endian ints, then one ARGB uint per pixel - a graphics screen reads as
            // blank in the text page above.
            uint[]? frame = machine.Video.GetDisplayBuffer();
            if (frame != null)
            {
                int fw = machine.Video.Capabilities.Width;
                int fh = machine.Video.Capabilities.Height;
                byte[] raw = new byte[8 + fw * fh * 4];
                System.BitConverter.TryWriteBytes(new System.Span<byte>(raw, 0, 4), fw);
                System.BitConverter.TryWriteBytes(new System.Span<byte>(raw, 4, 4), fh);
                System.Buffer.BlockCopy(frame, 0, raw, 8, fw * fh * 4);
                string frameFile = Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + "-frame.bin");
                try { File.WriteAllBytes(frameFile, raw); } catch (IOException) { }
                report += "last frame " + fw + "x" + fh + " (graphics mode " + machine.Video.IsGraphicsMode + ") dumped to " + frameFile + "\n";
            }
            string file = Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + ".txt");
            try { File.WriteAllText(file, report); } catch (IOException) { }
            TestContext.Progress.WriteLine("log: " + file);
            TestContext.Progress.WriteLine("last screen:\n" + screen);
            OsTestReport? endReport = OsTestReport.Current;
            if (endReport != null)
            {
                endReport.Option("Instructions run", total.ToString(System.Globalization.CultureInfo.InvariantCulture));
                string? lastPicture = endReport.SaveScreen(machine.Video, "last-screen");
                if (lastPicture != null)
                {
                    endReport.Picture(lastPicture, "the screen at the end of the run");
                }
                endReport.ScreenText("last screen", screen);
                if (File.Exists(file))
                {
                    endReport.Log(file, "the run's screen log and port traces (floppy, keyboard, hard disk)");
                }
            }
            film?.Stop();
            return screen;

            // A graphics screen has no text page to read: a step whose text is
            // Step.GraphicsScreen is shown while the card is in a graphics mode.
            bool Shows(Step step)
            {
                if (step.When == Step.GraphicsScreen)
                {
                    return machine.Video.IsGraphicsMode;
                }
                // A step that wants its text on the screen several times (an installer that
                // prints the same prompt once per floppy, the earlier ones still showing).
                int found = 0;
                int at = screen.IndexOf(step.When, System.StringComparison.Ordinal);
                while (at >= 0 && found < step.Count)
                {
                    found++;
                    at = screen.IndexOf(step.When, at + step.When.Length, System.StringComparison.Ordinal);
                }
                return found >= step.Count;
            }

            void RunSteps()
            {
                for (int c = 0; c < chunks; c++)
                {
                    total += machine.Run(4_000_000);
                    // machine.Run does not poll the network card's host side, so a frame from a
                    // test gateway reaches the card only here (seen 2026-11-23: NetWare's PING sent
                    // 616 pings and got none back without it).
                    machine.Ethernet.Poll();
                    screen = ReadTextPage(machine);
                    bool due = false;
                    // A screen the guest shows only on some machines (Step.OnlyIfItComes): when
                    // the screen of the step after it is up instead, the guest has gone past it,
                    // so the step is passed over and nothing is typed for it.
                    if (next + 1 < steps.Length && steps[next].OnlyIfShown && !Shows(steps[next]) && Shows(steps[next + 1]))
                    {
                        log.Append("---- step \"").Append(steps[next].When).Append("\" passed over: the next step's screen came instead\n");
                        next++;
                        shownFor = 0;
                    }
                    bool shown = next < steps.Length && Shows(steps[next]);
                    if (machine.Video.IsGraphicsMode && framesSaved < 40)
                    {
                        // Every new graphics frame is kept, so the screens a GUI shows can be looked at.
                        uint[]? gf = machine.Video.GetDisplayBuffer();
                        if (gf != null)
                        {
                            int gw = machine.Video.Capabilities.Width;
                            int gh = machine.Video.Capabilities.Height;
                            ulong sum = 1469598103934665603UL;
                            for (int px = 0; px < gw * gh; px += 7)
                            {
                                sum = (sum ^ gf[px]) * 1099511628211UL;
                            }
                            if (sum != lastFrameSum)
                            {
                                lastFrameSum = sum;
                                byte[] raw = new byte[8 + gw * gh * 4];
                                System.BitConverter.TryWriteBytes(new System.Span<byte>(raw, 0, 4), gw);
                                System.BitConverter.TryWriteBytes(new System.Span<byte>(raw, 4, 4), gh);
                                System.Buffer.BlockCopy(gf, 0, raw, 8, gw * gh * 4);
                                string ff = Path.Combine(Path.GetTempPath(), "retrocore-os-" + tag + "-frame-" + framesSaved.ToString("D2") + ".bin");
                                try { File.WriteAllBytes(ff, raw); } catch (IOException) { }
                                log.Append("---- graphics frame ").Append(framesSaved).Append(" after ").Append(total).Append(" instructions: ").Append(ff).Append('\n');
                                framesSaved++;
                            }
                        }
                    }
                    if (shown)
                    {
                        shownFor++;
                        due = shownFor > steps[next].WaitChunks;
                    }
                    else
                    {
                        shownFor = 0;
                    }
                    if (due)
                    {
                        shownFor = 0;
                        Step step = steps[next++];
                        step.Done = true;
                        // One step of the test report: the screen the step waited for, and what
                        // the step then sends.
                        OsTestReport? stepReport = OsTestReport.Current;
                        if (stepReport != null)
                        {
                            string sent = step.Keys.Replace("\r", "<Enter>")
                                + (step.Key != HostKey.None ? (step.Modifier != HostKey.None ? step.Modifier + "+" : string.Empty) + step.Key : string.Empty)
                                + (step.Floppy != null ? " (floppy: " + step.Floppy + ")" : string.Empty)
                                + (step.Reset ? " (reset)" : string.Empty);
                            stepReport.Step(sent, "\"" + step.When + "\" on the screen after " + total + " instructions",
                                stepReport.SaveScreen(machine.Video, "step-" + next));
                            uint[]? gifFrame = machine.Video.GetDisplayBuffer();
                            int gifWidth = machine.Video.Capabilities.Width;
                            int gifHeight = machine.Video.Capabilities.Height;
                            if (gifFrame != null && gifWidth > 0 && gifHeight > 0 && gifFrame.Length >= gifWidth * gifHeight)
                            {
                                if (stepsGif == null || gifWidth != stepsGifWidth || gifHeight != stepsGifHeight)
                                {
                                    stepsGifPart++;
                                    string gifPath = Path.Combine(stepReport.EnsureScreenshotFolder(),
                                        stepsGifPart == 1 ? "steps.gif" : "steps-" + stepsGifPart.ToString("D2") + ".gif");
                                    stepsGif = new RetroCore.Abstractions.Imaging.GifAnimationWriter(gifPath, gifWidth, gifHeight);
                                    stepsGifWidth = gifWidth;
                                    stepsGifHeight = gifHeight;
                                    if (stepsGifPart == 1)
                                    {
                                        stepReport.Film(gifPath, "slide show of the steps, a second a frame");
                                    }
                                }
                                stepsGif.AddFrame(gifFrame, gifWidth, gifHeight, 100);
                            }
                        }
                        kioFreezeAt = kioNext + 1200;
                        if (step.PictureFolder != null)
                        {
                            GuestDesktopDriver.DocsPicture(machine, step.PictureFolder, step.PictureName);
                        }
                        if (step.Floppy == Step.EjectFloppy)
                        {
                            machine.EjectFloppyDisk(0);
                        }
                        else if (step.Floppy != null)
                        {
                            string swap = Path.Combine(disks, step.Floppy);
                            Assert.That(File.Exists(swap), Is.True, "The floppy image must be at " + swap);
                            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(swap), step.Floppy), Is.True, "mount " + step.Floppy + " in A:");
                        }
                        // The reset button: the machine starts again from the BIOS, with the
                        // disks it has now.
                        if (step.Reset)
                        {
                            machine.Reset();
                        }
                        // One character at a time with 200 000 instructions between two of them,
                        // as a person types: the keyboard holds only 16 bytes (IBM 7531/7532
                        // Technical Reference, page 4-3), so a whole command typed at once
                        // overruns it and the rest is lost (seen 2026-11-06: ELKS got "echo RC"
                        // of "echo RC-SHELL-OK").
                        for (int k = 0; k < step.Keys.Length; k++)
                        {
                            ((IInputMachine)machine).TextInput(step.Keys[k]);
                            if (k + 1 < step.Keys.Length)
                            {
                                total += machine.Run(200_000);
                            }
                        }
                        // A key with no character (a function key): press it, let the
                        // machine run a short while as a finger on the key would, release it.
                        if (step.Key != HostKey.None)
                        {
                            // A chord (such as Ctrl+Esc): the modifier goes down first and up last.
                            if (step.Modifier != HostKey.None)
                            {
                                ((IInputMachine)machine).KeyDown(step.Modifier);
                                total += machine.Run(200_000);
                            }
                            ((IInputMachine)machine).KeyDown(step.Key);
                            total += machine.Run(200_000);
                            ((IInputMachine)machine).KeyUp(step.Key);
                            if (step.Modifier != HostKey.None)
                            {
                                total += machine.Run(200_000);
                                ((IInputMachine)machine).KeyUp(step.Modifier);
                            }
                        }
                        log.Append("---- saw \"").Append(step.When).Append("\": ")
                           .Append(step.Floppy == Step.EjectFloppy ? "took the floppy out of A:, " : step.Floppy != null ? "put " + step.Floppy + " in A:, " : string.Empty)
                           .Append("typed ").Append(step.Keys.Replace("\r", "<CR>"))
                           .Append(step.Key != HostKey.None ? "pressed " + (step.Modifier != HostKey.None ? step.Modifier + "+" : string.Empty) + step.Key : string.Empty)
                           .Append(step.Reset ? "pressed reset" : string.Empty).Append('\n');
                        // A last step that only looks (no floppy, no key, no reset) ends the run:
                        // what it waited for is on the screen, and running on only lets a console
                        // blank. A last step that types something still runs to the end, so the
                        // log shows what the typing did.
                        if (next == steps.Length && step.Floppy == null && step.Keys.Length == 0 && step.Key == HostKey.None && !step.Reset)
                        {
                            break;
                        }
                    }
                    if (screen != last)
                    {
                        log.Append("---- after ").Append(total).Append(" instructions, CS:EIP=")
                           .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                           .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8")).Append('\n')
                           .Append(screen);
                        last = screen;
                    }
                    if ((c % 10) == 0)
                    {
                        log.Append("     @").Append(total).Append(" CS:EIP=")
                           .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                           .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8"))
                           .Append(" CR0=").Append(machine.Cpu80x86.Registers.State.CR0.ToString("X8"))
                           .Append('\n');
                    }
                    if (machine.RunState == MachineRunState.Halted)
                    {
                        break;
                    }
                }
            }
        }

        // A little-endian dword of physical memory.
        private static uint Phys32(PcAtMachineBase machine, uint physical)
        {
            return (uint)(machine.Bus.ReadMemory(physical) | (machine.Bus.ReadMemory(physical + 1) << 8)
                | (machine.Bus.ReadMemory(physical + 2) << 16) | (machine.Bus.ReadMemory(physical + 3) << 24));
        }

        // The 80x25 text page at 0xB8000 as plain text.
        private static string ReadTextPage(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder(25 * 81);
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    // As the card displays it: from the CRTC start address, so a console that
                    // scrolls by moving the start address is read where its text is.
                    byte ch = machine.Video.PeekTextCharacter(row, col);
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // One thing a person does at the machine: when the text is on the screen, put a floppy
        // in A: (null for none) and type the keys.
        private sealed class Step
        {
            public Step(string when, string? floppy, string keys)
                : this(when, floppy, keys, 0)
            {
            }

            // A step whose keys are typed only once its text has been on the screen for
            // waitChunks chunks after the one it first appeared in.
            public Step(string when, string? floppy, string keys, int waitChunks)
            {
                When = when;
                Floppy = floppy;
                Keys = keys;
                Key = HostKey.None;
                WaitChunks = waitChunks;
            }

            // A step that presses one key with no character, such as F1.
            public Step(string when, string? floppy, HostKey key)
                : this(when, floppy, key, 0)
            {
            }

            // A key step typed only once its text has been on the screen for waitChunks
            // chunks after the one it first appeared in.
            public Step(string when, string? floppy, HostKey key, int waitChunks)
                : this(when, floppy, HostKey.None, key, waitChunks)
            {
            }

            // A chord: modifier held while key is pressed, typed once the text has been on
            // the screen for waitChunks chunks.
            public Step(string when, string? floppy, HostKey modifier, HostKey key, int waitChunks)
            {
                When = when;
                Floppy = floppy;
                Keys = string.Empty;
                Modifier = modifier;
                Key = key;
                WaitChunks = waitChunks;
            }

            // A step that takes the floppy out of A: and presses the reset button once its text
            // has been on the screen for waitChunks chunks, so the machine starts from the
            // hard disk.
            public static Step EjectAndReset(string when, int waitChunks)
            {
                Step step = new Step(when, EjectFloppy, string.Empty, waitChunks);
                step.Reset = true;
                return step;
            }

            // The text of a step that is due while the card shows a graphics mode.
            public const string GraphicsScreen = "<graphics>";
            // The floppy of a step that takes the floppy OUT of A: (so the next start reads
            // the hard disk), instead of putting one in.
            public const string EjectFloppy = "<eject>";

            public string When { get; }

            public string? Floppy { get; }

            public string Keys { get; }

            public HostKey Key { get; }

            public HostKey Modifier { get; }

            public int WaitChunks { get; }

            // True for a step that presses the reset button after its floppy change.
            public bool Reset { get; private set; }

            // Set once the step has been typed, so a test can tell a run that answered every
            // screen from one that stopped part of the way.
            public bool Done { get; set; }

            // The documentation picture taken the moment the step is due, before its floppy
            // and keys: the folder under docs/images (null for none) and the file name.
            public string? PictureFolder { get; private set; }

            public string PictureName { get; private set; } = string.Empty;

            // True for a step whose screen the guest shows only on some machines; see
            // OnlyIfItComes.
            public bool OnlyIfShown { get; private set; }

            // How many times the step's text must be on the screen at once (1 unless Times
            // says otherwise).
            public int Count { get; private set; } = 1;

            // The step is due only once its text is on the screen count times: COHERENT 4.0.1
            // prints "Insert a disk from the installation kit ..." once for each floppy, and
            // the earlier lines stay on the screen.
            public Step Times(int count)
            {
                Count = count;
                return this;
            }

            // Marks the step as one whose screen may never come (QNX shows its "Unable to
            // detect a mouse" warning only when no mouse answers): when the next step's screen
            // is up instead, this step is passed over and nothing is typed for it.
            public Step OnlyIfItComes()
            {
                OnlyIfShown = true;
                return this;
            }

            // Takes a documentation picture of the screen this step answers (see
            // GuestDesktopDriver.DocsPicture; written only when the docs switch is on). A null
            // folder takes none, so a helper shared by several boards can pass its folder on.
            public Step Picture(string? folder, string name)
            {
                PictureFolder = folder;
                PictureName = name;
                return this;
            }
        }
    }
}
