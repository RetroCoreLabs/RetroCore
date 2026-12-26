//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The XT starts a floppy whose boot sector has no 55h AAh mark at its end.
    /// </summary>
    /// <remarks>
    /// IBM PC XT Technical Reference (April 1983), Fixed Disk BIOS listing, BOOT_STRAP: the
    /// diskette is read to BOOT_LOCN and, when the read works, started at once ("IPL WAS
    /// SUCCESSFUL", JMP BOOT_LOCN). Only the fixed disk's sector is tested for 0AA55H ("TEST
    /// FOR GENERIC BOOT BLOCK"). The system BIOS's own INT 19h of 05/09/86 (F000:E6F2) does
    /// not test it either. CP/M-86 1.10's boot sectors end in E5h 00h / E5h 01h, so a check on
    /// the floppy left them in ROM BASIC (found 2026-11-21).
    /// </remarks>
    [TestFixture]
    public class XtFloppyBootSignatureTests
    {
        /// <summary>
        /// A boot sector with no 55h AAh mark runs: its code writes a word the test reads back.
        /// </summary>
        [Test]
        public void Floppy_without_the_55AA_mark_still_boots()
        {
            byte[] disk = new byte[368640];
            int i = 0;
            disk[i++] = 0x31; disk[i++] = 0xC0;                                      // xor ax, ax
            disk[i++] = 0x8E; disk[i++] = 0xD8;                                      // mov ds, ax
            disk[i++] = 0xC7; disk[i++] = 0x06; disk[i++] = 0x00; disk[i++] = 0x05;  // mov word [0x0500],
            disk[i++] = 0x34; disk[i++] = 0x12;                                      //   0x1234
            disk[i++] = 0xEB; disk[i++] = 0xFE;                                      // jmp $
            disk[510] = 0xE5;                                                        // as on the CP/M-86 disks:
            disk[511] = 0x01;                                                        // no 55h AAh mark

            PcXtMachine machine = new PcXtMachine();
            Assert.That(machine.MountFloppy(0, disk, "no-mark.img"), Is.True);
            machine.Reset();
            bool ran = false;
            for (int c = 0; c < 40 && !ran; c++)
            {
                machine.Run(1_000_000);
                ran = machine.Bus.ReadMemory(0x500) == 0x34 && machine.Bus.ReadMemory(0x501) == 0x12;
            }
            Assert.That(ran, Is.True, "the boot sector must run although it has no 55h AAh mark; CS:IP "
                + machine.Intel8086.Registers.State.CS.ToString("X4") + ":" + machine.Intel8086.Registers.State.IP.ToString("X4"));
        }
    }
}
