//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Diagnostic: boot EmuTOS on the Mega ST with the user's real floppy mounted and
    /// capture every FDC command EmuTOS issues (command + track + sector + resulting
    /// status). Reveals whether/where a disk access errors — the "drive A: not
    /// responding" path the desktop hits — through the DMA the OS actually uses, not
    /// a direct chip drain.
    /// </summary>
    [TestFixture, Explicit("Diagnostic — boots EmuTOS with the real floppy and traces FDC commands; run on demand.")]
    public class AtariStFloppyAccessDiagnostic
    {
        private const int BootChunk = 20_000_000;
        private const int BootChunks = 8;

        private static byte[] LoadEmuTosOrIgnore()
        {
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            foreach (string name in new[] { "emutos.img", "etos256uk.img", "etos256us.img" })
            {
                string c = Path.Combine(romFolder, name);
                if (File.Exists(c)) { byte[] b = File.ReadAllBytes(c); if (b.Length == 256 * 1024) return b; }
            }
            Assert.Ignore($"No 256 KB EmuTOS image in {romFolder}.");
            return Array.Empty<byte>();
        }

        private static string DiskPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks",
            "tos206uk-english-disk-10-01-1991-requires_tos_1_04_or_later.st");

        [Test]
        public void TraceFloppyCommands_DuringBoot()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = DiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();

            // Mount the real disk on drive A: through the machine's storage path.
            bool mounted = machine.MountFile("floppy0", 0, disk, readOnly: true);
            Assert.That(mounted, Is.True, "the real disk must mount on floppy0 unit 0");

            // Track the PSG-driven head side (port A bit 0: bit0=1 → side 0).
            int side = 0;
            machine.PSG.OnPortAWrite += portA => side = (portA & 0x01) == 0 ? 1 : 0;

            // Capture the FDC commands + statuses. For Read/Write Sector (Type II,
            // cmd 0x80/0xA0/0x90/0xB0) an error is bit4=RNF / bit3=CRC / bit2=LOST.
            // For Restore/Seek (Type I) bit2 is TRACK00 (NOT an error) so only
            // bit4=SEEK_ERROR / bit3=CRC count.
            int total = 0;
            System.Text.StringBuilder log = new System.Text.StringBuilder();
            machine.FDC.OnCommandTrace += (cmd, track, sector, status) =>
            {
                total++;
                bool typeII = (cmd & 0x80) != 0 && (cmd & 0x40) == 0 ? false : (cmd & 0xC0) == 0x80;
                bool isReadWrite = (cmd & 0xC0) == 0x80;   // 0x80/0x90/0xA0/0xB0
                bool err = isReadWrite
                    ? ((status & 0x10) != 0 || (status & 0x08) != 0 || (status & 0x04) != 0)
                    : ((status & 0x10) != 0 || (status & 0x08) != 0);
                if (total <= 120 || err)
                {
                    log.AppendLine($"#{total,4} cmd={cmd:X2} trk={track} sec={sector} side={side} status={status:X2}{(err ? "  <-- ERROR" : "")}");
                }
            };

            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            TestContext.Out.WriteLine($"TOTAL FDC commands during boot: {total}");
            TestContext.Out.WriteLine(log.ToString());
        }
    }
}
