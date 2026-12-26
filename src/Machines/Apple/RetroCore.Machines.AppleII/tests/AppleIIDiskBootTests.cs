//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// End-to-end Disk II boot regression: drive the slot-6 Disk II controller
    /// with the REAL 341-0027 boot ROM and a REAL Apple DOS 3.3 master floppy,
    /// and assert the machine boots all the way to the "DOS VERSION 3.3" greeting
    /// and the Applesoft <c>]</c> prompt.
    ///
    /// <para>This is the test that locks in the whole disk path — boot ROM →
    /// boot0 → boot1 → RWTS → DOS → greeting — plus the 6502 indexed-read bus
    /// timing it depends on (a phantom read at the un-fixed-up address used to
    /// spuriously toggle the <c>$C08x</c> Language-Card switches and bank the
    /// Monitor ROM out from under DOS — see
    /// <c>MOS6502Instructionset.Pipeline.fetch()</c>).</para>
    ///
    /// <para>The ROM + disk dumps are copyrighted and live in the user's machine
    /// data folder (not in the repo / CI), so the test gracefully
    /// <see cref="Assert.Ignore(string)"/>s when they are absent.</para>
    /// </summary>
    [TestFixture]
    public class AppleIIDiskBootTests
    {
        private static readonly string DiskPath =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AppleII\Media\Disks\Apple_DOS_v3.3_1980_Apple.do";

        [Test]
        public void RealDisk_BootsDos33_ToGreetingBanner()
        {
            if (!File.Exists(DiskPath)) Assert.Ignore($"DOS 3.3 disk image not present at {DiskPath}");

            AppleIIPlusMachine machine = new AppleIIPlusMachine();

            // The system (Monitor / Applesoft) ROM is required for the boot to work;
            // skip cleanly when it could not be resolved from the ROMs folder.
            bool systemRomLoaded = false;
            foreach (var r in machine.RomReport)
                if (string.Equals(r.Slot, "system", StringComparison.OrdinalIgnoreCase) && r.IsSatisfied)
                    systemRomLoaded = true;
            if (!systemRomLoaded) Assert.Ignore("Apple II system ROM not resolved — cannot boot DOS.");

            bool mounted = machine.LoadDisk(File.ReadAllBytes(DiskPath), prodosOrder: false);
            Assert.That(mounted, Is.True, "Disk II boot ROM (341-0027) must be present to mount the floppy.");

            // Run in batches, checking the text screen after each, and stop as soon
            // as the greeting banner appears. A healthy cold boot reaches it well
            // inside the cap; the cap only bounds a regression that never boots.
            const int Cap = 60_000_000;
            const int Batch = 1_000_000;
            string screen = string.Empty;
            for (int done = 0; done < Cap; done += Batch)
            {
                for (int i = 0; i < Batch; i++) machine.MOS6502.ExecuteOne();
                screen = ReadTextPage1(machine);
                // Stop once the greeting has rendered AND DOS has handed control to
                // Applesoft (the ] prompt) — the fully-booted idle state. The prompt
                // prints a moment after the banner, so wait for both.
                if (screen.Contains("DOS VERSION 3.3") && screen.Contains("]")) break;
            }

            // The DOS 3.3 System Master greeting (printed by the HELLO program) and
            // the Applesoft prompt must both be on screen.
            Assert.That(screen, Does.Contain("DOS VERSION 3.3"),
                "DOS 3.3 greeting banner never rendered — the disk boot did not complete.\n" + screen);
            Assert.That(screen, Does.Contain("APPLE II"),
                "Apple II greeting header missing.\n" + screen);
            Assert.That(screen, Does.Contain("]"),
                "Applesoft ] prompt missing — DOS did not hand control to BASIC.\n" + screen);
        }

        // Render text page 1 ($0400..$07FF) to a 24-line string using the Apple II
        // interleaved row layout, masking the high bit and folding control codes.
        private static string ReadTextPage1(AppleIIMachine machine)
        {
            StringBuilder all = new StringBuilder(24 * 41);
            for (int row = 0; row < 24; row++)
            {
                int rowOffset = ((row & 0x07) << 7) + ((row >> 3) * 40);
                for (int col = 0; col < 40; col++)
                {
                    byte b = machine.Bus.ReadMemory((uint)(0x0400 + rowOffset + col));
                    byte a = (byte)(b & 0x7F);
                    if (a < 0x20) a = (byte)(a + 0x40);   // text RAM stores screen codes
                    all.Append((char)a);
                }
                all.Append('\n');
            }
            return all.ToString();
        }
    }
}
