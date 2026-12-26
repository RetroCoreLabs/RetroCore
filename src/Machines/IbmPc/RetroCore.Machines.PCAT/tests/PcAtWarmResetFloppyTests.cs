//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The restart after an OS has used the floppy: the disk is taken out and the keyboard
    /// controller resets the CPU (command FEh), as SCO Xenix 286 does at its shutdown. The
    /// Award 286 POST then runs again and must find drive A: as the CMOS describes it.
    /// </summary>
    [TestFixture]
    public class PcAtWarmResetFloppyTests
    {
        /// <summary>
        /// Start from a 360K disk, take it out, reset through the 8042: no "DISKETTE DRIVES OR
        /// TYPES MISMATCH" on the second POST.
        /// </summary>
        /// <remarks>
        /// Measured 2026-11-08 by logging every I/O access of this POST and of a cold start with
        /// drive A: empty. Every RAM byte the POST reads before writing was the same in both, the
        /// floppy controller conversation was the same, and the POST codes were the same. The
        /// one difference was CMOS byte 10h: 40h (a 1.44M drive) on the cold start, 10h (a 360K
        /// drive) after the 360K disk was mounted. Mounting re-typed the drive in CMOS, but the
        /// drive mechanism stayed an 80-track drive; while the disk was in, the drive took the
        /// disk's 40 tracks, so the POST agreed, and once the disk was out the POST stepped the
        /// head past track 40 and found an 80-track drive where the CMOS says 40.
        /// </remarks>
        [Test]
        public void Award286_warm_reset_after_a_360K_disk_came_out_finds_no_mismatch()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            // A 360K disk whose boot sector is "JMP $": the machine waits there, harmlessly.
            byte[] disk = new byte[368640];
            disk[0] = 0xEB;
            disk[1] = 0xFE;
            disk[510] = 0x55;
            disk[511] = 0xAA;
            Assert.That(machine.MountFloppy(0, disk, "jmp-self-360k.img"), Is.True);
            machine.Reset();
            bool booted = false;
            for (int c = 0; c < 120 && !booted; c++)
            {
                machine.Run(1_000_000);
                booted = machine.Bus.ReadMemory(0x7C00) == 0xEB && machine.Cpu80x86.LinearPC == 0x7C00;
            }
            Assert.That(booted, Is.True, "the first POST must start the boot sector. Screen:\n" + Screen(machine));

            machine.EjectFloppyDisk(0);
            machine.Bus.WriteIO(0x64, 0xFE);
            string screen = string.Empty;
            bool mismatch = false;
            bool bootFailure = false;
            for (int c = 0; c < 120 && !mismatch && !bootFailure; c++)
            {
                machine.Run(1_000_000);
                screen = Screen(machine);
                mismatch = screen.Contains("DISKETTE DRIVES");
                bootFailure = screen.Contains("DISK BOOT FAILURE");
            }
            Assert.That(mismatch, Is.False, "the POST after the reset says the drives do not match. Screen:\n" + screen);
            Assert.That(bootFailure, Is.True, "with no disk anywhere the second POST must end at DISK BOOT FAILURE. Screen:\n" + screen);
        }

        private static string Screen(PcAt286Machine m)
        {
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < 25; r++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = m.Bus.ReadMemory(0xB8000u + (uint)((r * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append((char)10);
            }
            return sb.ToString();
        }
    }
}
