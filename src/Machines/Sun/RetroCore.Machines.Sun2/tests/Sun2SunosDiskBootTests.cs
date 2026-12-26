//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Cpu;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// The Sun-2/120 boots SunOS 2.0 from a SCSI disk image: the PROM loads the kernel, the
    /// kernel finds the disk, mounts root, starts its first user process, and its console lines
    /// reach the screen.
    /// </summary>
    /// <remarks>
    /// <para>The image is not in the repository (150 MB, and not ours to ship). The test looks for
    /// it in the SUN2_SUNOS_DISK environment variable, then at
    /// Documents/RetroCore/Machines/Sun2/Media/HardDisks/sun2-s2.0-disk.img, and is skipped when
    /// neither exists. It is mounted read-only.</para>
    /// <para>Three faults each stopped this boot at a different point, and each assertion below
    /// pins one:</para>
    /// <list type="number">
    ///   <item><description>The SCSI board never released bus RESET after the kernel's
    ///   <c>MOVE.W #RST</c> / <c>CLR.W</c> on the ICR, so its SELECT went out with no target ID:
    ///   "sd0: not online", then "panic: rootmount cannot mount root" and a reboot into the PROM
    ///   ("No default boot devices").</description></item>
    ///   <item><description>"Clear output" on the AM9513 did not drop the timer-1 interrupt, so the
    ///   CPU's interrupt level stayed at 7 and the SCSI interrupt (level 2) was never seen: the
    ///   kernel sat in its idle loop after "using 100 buffers".</description></item>
    ///   <item><description>bwtwo copy mode was not modelled, so the kernel's console lines, which
    ///   the PROM draws into main memory at 0x3E0000 once the kernel turns copy mode on, never
    ///   reached the frame buffer.</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class Sun2SunosDiskBootTests
    {
        /// <summary>Instruction budget: the first system call came at about 860 million in the measured boot.</summary>
        private const long Budget = 1_500_000_000L;

        /// <summary>First frame-buffer row below the PROM's "Size:" line (1152 x 900, 144 bytes a row).</summary>
        private const uint KernelTextFirstRow = 300;

        /// <summary>Find the SunOS 2.0 disk image, or return null.</summary>
        private static string? FindImage()
        {
            string? fromEnv = Environment.GetEnvironmentVariable("SUN2_SUNOS_DISK");
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv)) return fromEnv;

            string fromDocs = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun2", "Media", "HardDisks", "sun2-s2.0-disk.img");
            return File.Exists(fromDocs) ? fromDocs : null;
        }

        /// <summary>Read a big-endian long at a supervisor-data virtual address; false when unmapped.</summary>
        private static bool TryReadLong(Sun2Machine machine, uint va, out uint value)
        {
            value = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 5, out uint pa, out int space, out _)) return false;
                value = (value << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return true;
        }

        /// <summary>
        /// Read a long of the PROM's vector table (at 0xEF0000) as the CPU fetches it, through the
        /// boot translator in supervisor-program space. Returns 0 until the value points into the PROM.
        /// </summary>
        private static uint ReadPromVector(Sun2Machine machine, uint offset)
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Cpu68010.State.Translator!.TestAddress(0xEF0000 + offset + i, AccessKind.Read, 6, out uint pa, out int space, out _)) return 0;
                value = (value << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return (value & 0xFF0000) == 0xEF0000 ? value & 0xFFFFFF : 0;
        }

        [Test]
        public void Sun2_120_BootsSunos20FromScsiDisk_ToItsFirstSystemCall()
        {
            string? image = FindImage();
            if (image == null)
            {
                Assert.Ignore("SunOS 2.0 disk image not present (set SUN2_SUNOS_DISK, or put sun2-s2.0-disk.img "
                    + "under Documents/RetroCore/Machines/Sun2/Media/HardDisks).");
                return;
            }

            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Assert.That(machine.MountFile("scsi", 0, image, readOnly: true), Is.True, "mount the disk at target 0");

            // The console text: the kernel prints through the PROM's putchar entry, whose address
            // is the third long of the PROM's vector table at 0xEF0000 (v_putchar), with the
            // character as the first argument on the stack.
            uint putchar = 0;
            StringBuilder console = new StringBuilder();
            bool systemCall = false;
            machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vector, fault) =>
            {
                // TRAP #0 from user mode (the S bit, bit 13, clear in the status register the
                // exception stacked): a user process making a system call.
                if (vector == 32 && TryReadLong(machine, machine.Cpu68010.State.SSP, out uint frame)
                    && ((frame >> 16) & 0x2000) == 0)
                {
                    systemCall = true;
                }
            };

            long executed = 0;
            while (executed < Budget && !systemCall)
            {
                uint pc = machine.Cpu68010.State.PC & 0xFFFFFF;
                if (putchar == 0 && !machine.SystemEnable.BootState)
                {
                    putchar = ReadPromVector(machine, 0x18);
                }

                if (pc == putchar && putchar != 0
                    && TryReadLong(machine, machine.Cpu68010.State.SSP + 4, out uint ch))
                {
                    console.Append((char)(ch & 0x7F));
                }

                machine.Run(1);
                executed++;
            }

            string text = console.ToString();
            TestContext.Out.WriteLine(text);

            int kernelTextBytes = 0;
            for (uint offset = KernelTextFirstRow * 144; offset < 900 * 144; offset++)
            {
                if (machine.BwTwo.ReadVramDirect(offset) != 0) kernelTextBytes++;
            }

            Assert.Multiple(() =>
            {
                Assert.That(text, Does.Contain("Sun UNIX 4.2 Release 2.0"), "the kernel starts and prints its banner");
                Assert.That(text, Does.Contain("sd0: <"), "the kernel reads the disk label through its own SCSI driver");
                Assert.That(text, Does.Not.Contain("not online"), "SELECT must carry the target ID");
                Assert.That(text, Does.Not.Contain("panic"), "the kernel must not panic");
                Assert.That(systemCall, Is.True,
                    "root mounted and the first user process made a system call within " + Budget + " instructions");
                Assert.That(kernelTextBytes, Is.GreaterThan(2000),
                    "the kernel's console lines must reach the frame buffer (bwtwo copy mode)");
            });
        }

        /// <summary>
        /// Instruction budget for SunOS 4.0.3 to reach its login prompt; measured at about 215
        /// million on 2026-10-23.
        /// </summary>
        private const long Sunos4Budget = 600_000_000L;

        /// <summary>
        /// The legacy machine starts the kernel ("SunOS Release") after about 48.5 million
        /// instructions; this port took 913 million while the SCSI board ran at 1/250 of its rate.
        /// </summary>
        private const long Sunos4KernelStartBudget = 60_000_000L;

        /// <summary>Find the SunOS 4.0.3 disk image (Walter Belgers' Micropolis 1355 image), or return null.</summary>
        private static string? FindSunos4Image()
        {
            string? fromEnv = Environment.GetEnvironmentVariable("SUN2_SUNOS4_DISK");
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv)) return fromEnv;

            string disks = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun2", "Media", "HardDisks");
            string collection = Path.Combine(disks, "sun2-sunos-collection", "micropolis1355-sun2-sunos4.0.3.img");
            if (File.Exists(collection)) return collection;
            string single = Path.Combine(disks, "micropolis1355-sun2-sunos4.0.3.img");
            return File.Exists(single) ? single : null;
        }

        /// <summary>Read a big-endian long at a user-data virtual address; false when unmapped.</summary>
        private static bool TryReadUserLong(Sun2Machine machine, uint va, out uint value)
        {
            value = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 1, out uint pa, out int space, out _)) return false;
                value = (value << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return true;
        }

        /// <summary>Append up to <paramref name="length"/> printable bytes of a user buffer to <paramref name="text"/>.</summary>
        private static void AppendUserText(Sun2Machine machine, uint va, uint length, StringBuilder text)
        {
            if (length > 256) length = 256;
            for (uint i = 0; i < length; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 1, out uint pa, out int space, out _)) return;
                // getty writes with even parity in bit 7 ("unknown login: " arrives as
                // F5 EE EB ...), so the parity bit is dropped before the character is kept.
                byte b = (byte)(machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) & 0x7F);
                if (b == '\n' || (b >= 32 && b < 127)) text.Append((char)b);
            }
        }

        /// <summary>
        /// SunOS 4.0.3 boots from the SCSI disk to its login prompt: the kernel starts, fsck checks
        /// the file systems, /etc/rc starts the daemons and getty writes "login:".
        /// </summary>
        /// <remarks>
        /// <para>The image is not in the repository. The test looks for it in SUN2_SUNOS4_DISK,
        /// then under Documents/RetroCore/Machines/Sun2/Media/HardDisks (sun2-sunos-collection first),
        /// and is skipped when it is missing. It boots a temporary copy, mounted read-write:
        /// SunOS writes to its root file system (fsck repairs, /tmp, the utmp file), and a
        /// read-only mount that drops those writes ends in "panic: ialloc: dup alloc".</para>
        /// <para>Three faults each stopped this boot, and this test pins all three:</para>
        /// <list type="number">
        ///   <item><description>The system-enable register stored EN.INT1-3 but never turned them
        ///   into interrupts, so the kernel's level-1 software interrupt never ran: nothing after
        ///   "dump on sd0b".</description></item>
        ///   <item><description>The SCSI board took one step per 250 CPU instructions instead of
        ///   one per instruction as on the legacy machine, so every disk transfer took about 250
        ///   times as many instructions.</description></item>
        ///   <item><description>The 68010 core translated only the first word of a long access, so
        ///   a long that straddled an MMU page put its second word in the wrong physical page;
        ///   splx() then loaded a status register from the wrong word and the kernel dropped into
        ///   user mode.</description></item>
        /// </list>
        /// <para>User programs write to the console through the console driver, not through the
        /// PROM putchar entry, so the test reads the buffers of user write() system calls.</para>
        /// </remarks>
        [Test]
        public void Sun2_120_BootsSunos403FromScsiDisk_ToLoginPrompt()
        {
            string? image = FindSunos4Image();
            if (image == null)
            {
                Assert.Ignore("SunOS 4.0.3 disk image not present (set SUN2_SUNOS4_DISK, or put "
                    + "micropolis1355-sun2-sunos4.0.3.img under Documents/RetroCore/Machines/Sun2/Media/HardDisks).");
                return;
            }

            string copy = Path.Combine(Path.GetTempPath(), "sun2-sunos403-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            try
            {
                machine.Reset();
                Assert.That(machine.MountFile("scsi", 0, copy, readOnly: false), Is.True, "mount the disk at target 0");

                uint putchar = 0;
                StringBuilder console = new StringBuilder();
                StringBuilder userOutput = new StringBuilder();
                long executed = 0;
                long kernelStart = -1;
                machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vector, fault) =>
                {
                    // TRAP #0 from user mode. SunOS/68k: the library pushes the call number and
                    // calls TRAP #0 from a stub, so the user stack holds the number, the stub's
                    // return address, then the arguments. Call 4 is write(fd, buffer, count).
                    if (vector != 32) return;
                    if (!TryReadLong(machine, machine.Cpu68010.State.SSP, out uint frame) || ((frame >> 16) & 0x2000) != 0) return;
                    uint usp = machine.Cpu68010.State.USP;
                    if (TryReadUserLong(machine, usp, out uint number) && number == 4
                        && TryReadUserLong(machine, usp + 12, out uint buffer)
                        && TryReadUserLong(machine, usp + 16, out uint count))
                    {
                        AppendUserText(machine, buffer, count, userOutput);
                    }
                };

                while (executed < Sunos4Budget)
                {
                    uint pc = machine.Cpu68010.State.PC & 0xFFFFFF;
                    if (putchar == 0 && !machine.SystemEnable.BootState)
                    {
                        putchar = ReadPromVector(machine, 0x18);
                    }

                    if (pc == putchar && putchar != 0
                        && TryReadLong(machine, machine.Cpu68010.State.SSP + 4, out uint ch))
                    {
                        console.Append((char)(ch & 0x7F));
                        if (kernelStart < 0 && console.ToString().Contains("SunOS Release")) kernelStart = executed;
                    }

                    machine.Run(1);
                    executed++;

                    // Check for the prompt now and then rather than on every instruction.
                    if ((executed & 0xFFFFF) == 0 && userOutput.ToString().Contains("login:")) break;
                }

                string kernelText = console.ToString();
                string userText = userOutput.ToString();
                TestContext.Out.WriteLine(kernelText);
                TestContext.Out.WriteLine(userText);
                TestContext.Out.WriteLine($"kernel started at {kernelStart}, stopped at {executed} instructions");

                Assert.Multiple(() =>
                {
                    Assert.That(kernelText, Does.Contain("SunOS Release 4.0.3"), "the kernel starts and prints its banner");
                    Assert.That(kernelStart, Is.GreaterThan(0).And.LessThan(Sunos4KernelStartBudget),
                        "the PROM loads vmunix at the legacy machine's disk speed");
                    Assert.That(kernelText, Does.Contain("dump on sd0b"), "root, swap and dump are configured");
                    Assert.That(kernelText + userText, Does.Not.Contain("panic"), "the kernel must not panic");
                    Assert.That(kernelText, Does.Not.Contain("no TOD clock"), "the kernel accepts the MM58167B as its time-of-day clock");
                    Assert.That(userText, Does.Contain("checking filesystems"), "/etc/rc.boot runs and fsck starts");
                    Assert.That(userText, Does.Contain("login:"), "getty prints the login prompt within " + Sunos4Budget + " instructions");
                });
            }
            finally
            {
                // The storage layer keeps the image file open until it is unmounted.
                machine.Unmount("scsi", 0);
                File.Delete(copy);
            }
        }
    }
}
