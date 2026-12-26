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

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Diagnostic: boot EmuTOS and read the GEMDOS drive-detection system variables
    /// (<c>_nflops</c> $4A6, <c>_drvbits</c> $4C2) under several media configurations,
    /// so the desktop drive-icon behaviour (A:/B: floppy, C: hard disk) can be reasoned
    /// from what EmuTOS actually decided — not from guesswork.
    /// </summary>
    [TestFixture, Explicit("Diagnostic — boots EmuTOS and dumps _nflops / _drvbits; run on demand.")]
    public class AtariStDriveDetectionDiagnostic
    {
        private const int BootChunk = 20_000_000;
        private const int BootChunks = 8;

        private static byte[] LoadEmuTosOrIgnore()
        {
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            foreach (string name in new[] { "emutos.img", "etos256uk.img", "etos256us.img", "emutos-us.img" })
            {
                string c = Path.Combine(romFolder, name);
                if (File.Exists(c)) { byte[] b = File.ReadAllBytes(c); if (b.Length == 256 * 1024) return b; }
            }
            Assert.Ignore($"No 256 KB EmuTOS image in {romFolder}.");
            return Array.Empty<byte>();
        }

        private static string FloppyPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks",
            "ST_UK-_ca026249-002 rev d_1987.ST");

        private static ushort Read16(AtariSTMachine m, uint a)
        {
            uint b0 = m.Cpu68000.ReadByteForDebugger(a);
            uint b1 = m.Cpu68000.ReadByteForDebugger(a + 1);
            return (ushort)((b0 << 8) | b1);
        }

        private static uint Read32(AtariSTMachine m, uint a)
        {
            uint b0 = m.Cpu68000.ReadByteForDebugger(a);
            uint b1 = m.Cpu68000.ReadByteForDebugger(a + 1);
            uint b2 = m.Cpu68000.ReadByteForDebugger(a + 2);
            uint b3 = m.Cpu68000.ReadByteForDebugger(a + 3);
            return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
        }

        private static string DriveList(uint drvbits)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 16; i++)
                if ((drvbits & (1u << i)) != 0) sb.Append((char)('A' + i));
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }

        [Test]
        public void Dump_NflopsAndDrvbits_NoMedia()
        {
            Probe("plain ST — no media", mountFloppy: false, mega: false);
        }

        [Test]
        public void Dump_NflopsAndDrvbits_WithFloppyA()
        {
            Probe("plain ST — floppy on A:", mountFloppy: true, mega: false);
        }

        [Test]
        public void Dump_NflopsAndDrvbits_MegaST_NoMedia()
        {
            Probe("Mega ST — no media", mountFloppy: false, mega: true);
        }

        [Test]
        public void Dump_NflopsAndDrvbits_MegaST_WithFloppyA()
        {
            Probe("Mega ST — floppy on A:", mountFloppy: true, mega: true);
        }

        [Test]
        public void BothFloppyDrives_AreAlwaysPresent_PlainST()
        {
            AssertDrivesAandB(mega: false);
        }

        [Test]
        public void BothFloppyDrives_AreAlwaysPresent_MegaST()
        {
            AssertDrivesAandB(mega: true);
        }

        /// <summary>
        /// Regression guard: with NO media inserted, EmuTOS must detect BOTH floppy
        /// drives (A: and B:) — _nflops = 2 and _drvbits bits 0 and 1 set — so both
        /// desktop icons appear and a disk can be inserted into either after boot
        /// without rebooting.
        /// </summary>
        /// <param name="mega"><see langword="true"/> to test the Mega ST, otherwise the plain ST.</param>
        private void AssertDrivesAandB(bool mega)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            AtariSTMachine machine = mega
                ? new AtariMegaSTMachine("MEGA2", null)
                : new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();

            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            ushort nflops = Read16(machine, 0x4A6);
            uint drvbits = Read32(machine, 0x4C2);

            Assert.That(nflops, Is.EqualTo((ushort)2), "_nflops must be 2 (both A: and B: detected)");
            Assert.That(drvbits & 0x1, Is.EqualTo(1u), "drive A: (drvbits bit 0) must be present");
            Assert.That(drvbits & 0x2, Is.EqualTo(2u), "drive B: (drvbits bit 1) must be present");
        }

        [Test]
        public void ParameterlessCtor_AutoMountsHardDisk_ShowsDriveC()
        {
            // The host-facing parameterless ctor auto-mounts the default ACSI image
            // (in-memory, no file lock — safe under parallel construction), so drive C:
            // must appear without any explicit mount. Needs the sdcard-acsi.img on disk.
            string hdd = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "HardDisks", "sdcard-acsi.img");
            if (!File.Exists(hdd)) Assert.Ignore($"Default ACSI image not present at {hdd}");
            byte[] emutos = LoadEmuTosOrIgnore();

            // Parameterless ctor = the one hosts use; it resolves the ROM AND auto-mounts.
            AtariSTMachine machine = new AtariSTMachine();
            if (emutos.Length > 0) machine.LoadTosRom(emutos);
            machine.Reset();

            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            uint drvbits = Read32(machine, 0x4C2);
            TestContext.Out.WriteLine($"_drvbits ($4C2) = 0x{drvbits:X8}  drives: {DriveList(drvbits)}");
            Assert.That(drvbits & 0x1, Is.EqualTo(1u), "drive A: must be present");
            Assert.That(drvbits & 0x2, Is.EqualTo(2u), "drive B: must be present");
            Assert.That(drvbits & 0x4, Is.EqualTo(4u),
                "drive C: must be auto-mounted by the parameterless ctor and present");
        }

        [Test]
        public void Dump_Drvbits_WithAcsiHardDisk()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();

            string hdd = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "HardDisks", "sdcard-acsi.img");
            bool mounted = File.Exists(hdd) && machine.MountFile("acsi0", 0, hdd, readOnly: false);
            TestContext.Out.WriteLine($"ACSI image mounted: {mounted} ({hdd})");

            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            ushort nflops = Read16(machine, 0x4A6);
            uint drvbits = Read32(machine, 0x4C2);
            TestContext.Out.WriteLine($"=== plain ST — ACSI hard disk ===");
            TestContext.Out.WriteLine($"_nflops  ($4A6) = {nflops}");
            TestContext.Out.WriteLine($"_drvbits ($4C2) = 0x{drvbits:X8}  drives: {DriveList(drvbits)}");
        }

        private void Probe(string label, bool mountFloppy, bool mega)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            AtariSTMachine machine = mega
                ? new AtariMegaSTMachine("MEGA2", null)
                : new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();

            if (mountFloppy)
            {
                string disk = FloppyPath();
                if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");
                Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True);
            }

            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            ushort nflops = Read16(machine, 0x4A6);
            uint drvbits = Read32(machine, 0x4C2);

            TestContext.Out.WriteLine($"=== {label} ===");
            TestContext.Out.WriteLine($"_nflops  ($4A6) = {nflops}");
            TestContext.Out.WriteLine($"_drvbits ($4C2) = 0x{drvbits:X8}  drives: {DriveList(drvbits)}");
        }
    }
}
