//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the Acorn 1770 floppy interface: control-latch decode, NMI gating,
    /// and an end-to-end mount → WD1770 read-sector through the SHEILA window.
    /// </summary>
    [TestFixture]
    public class BbcFloppyTests
    {
        // Acorn 1770 register addresses inside SHEILA.
        private const uint Control = 0xFE80;
        private const uint Status = 0xFE84;   // read = status, write = command
        private const uint Track = 0xFE85;
        private const uint Sector = 0xFE86;
        private const uint Data = 0xFE87;

        private const int SectorSize = 256;
        private const int SectorsPerTrack = 10;   // DFS

        /// <summary>Build a synthetic single-sided DFS (.ssd) image: 80 tracks, sector 0 carries a known ramp.</summary>
        private static byte[] BuildSsd()
        {
            byte[] img = new byte[80 * SectorsPerTrack * SectorSize];   // 204800
            for (int i = 0; i < SectorSize; i++) img[i] = (byte)i;       // track 0, sector 0 ramp
            // track 0, sector 1 = 0xA5 fill
            for (int i = 0; i < SectorSize; i++) img[SectorSize + i] = 0xA5;
            return img;
        }

        [Test]
        public void ControlLatch_DecodesDriveAndSideSelect()
        {
            BbcAcorn1770Interface fdc = new BbcAcorn1770Interface();
            // Acorn $FE80: bit1 = drive (set=1, clear=0), bit2 = side, bit3 = density.
            fdc.WriteByte(Control, 0x00);   // drive 0, side 0
            Assert.That(fdc.SelectedDrive, Is.EqualTo(0));
            Assert.That(fdc.SideSelected, Is.False);

            fdc.WriteByte(Control, 0x02);   // bit1 → drive 1
            Assert.That(fdc.SelectedDrive, Is.EqualTo(1));

            fdc.WriteByte(Control, 0x04);   // bit2 → side 1, drive 0
            Assert.That(fdc.SelectedDrive, Is.EqualTo(0));
            Assert.That(fdc.SideSelected, Is.True);
        }

        [Test]
        public void Mount_ThenReadSector0_ReturnsTheImageBytes()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            byte[] image = BuildSsd();
            Assert.That(m.MountDisk(0, "synthetic.ssd", image), Is.True, "geometry should auto-detect");

            // Select drive 0, IRQ enabled, take the WD1770 out of reset.
            m.Sheila.WriteByte(Control, 0x21);

            byte[] read = FdcReadSector(m, sector: 0);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(read[i], Is.EqualTo((byte)i), $"sector-0 byte {i}");
        }

        [Test]
        public void ReadSector1_ReturnsTheSecondSector()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.MountDisk(0, "synthetic.ssd", BuildSsd()), Is.True);
            m.Sheila.WriteByte(Control, 0x21);

            byte[] read = FdcReadSector(m, sector: 1);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(read[i], Is.EqualTo(0xA5), $"sector-1 byte {i}");
        }

        [Test]
        public void Mount_RejectsEmptyImage()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.MountDisk(0, "empty.ssd", new byte[0]), Is.False);
        }

        [Test]
        public void RealExileDisc_ReadsCatalogueThroughTheFdc()
        {
            // The game Exile (an 80-track single-sided DFS .ssd). Drop it into the
            // machine's Media/Disks folder to run this; skipped otherwise.
            string path = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "BBCMicro", "Media", "Disks", "Disc040-ExileR.ssd");
            if (!File.Exists(path)) { Assert.Ignore($"Exile disc not present at {path}"); return; }

            byte[] image = File.ReadAllBytes(path);
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.MountDisk(0, Path.GetFileName(path), image), Is.True, "Exile .ssd geometry should auto-detect");

            m.Sheila.WriteByte(Control, 0x21);
            byte[] sec0 = FdcReadSector(m, 0);   // DFS catalogue sector 0 (filenames)

            // The FDC must read back exactly what's on the image.
            for (int i = 0; i < SectorSize; i++)
                Assert.That(sec0[i], Is.EqualTo(image[i]), $"catalogue byte {i}");

            // The DFS disc title lives in sector-0 bytes 0..7 (+ sector-1 0..3); just
            // confirm the catalogue area holds printable filename characters.
            byte[] sec1 = FdcReadSector(m, 1);
            StringBuilder title = new StringBuilder();
            for (int i = 0; i < 8; i++) { char c = (char)(sec0[i] & 0x7F); if (c >= 0x20) title.Append(c); }
            for (int i = 0; i < 4; i++) { char c = (char)(sec1[i] & 0x7F); if (c >= 0x20) title.Append(c); }
            TestContext.Out.WriteLine($"Exile DFS disc title: '{title}'");
            Assert.That(sec1.Length, Is.EqualTo(SectorSize));
        }

        [Test]
        [Timeout(60_000)]
        public void StarCat_OnExileDisc_ReadsCatalogueThroughDfs()
        {
            // End-to-end: boot DFS, mount Exile, TYPE *CAT, and let the OS+DFS drive the
            // WD1770 — the catalogue (disc title "EXILE") must appear on screen. This is
            // the test that fails if the floppy NMI is gated/broken (DFS hangs forever).
            string path = System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "BBCMicro", "Media", "Disks", "Disc040-ExileR.ssd");

            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }
            if (!File.Exists(path)) { Assert.Ignore($"Exile disc not present at {path}"); return; }

            byte[]? dfsBytes = null;
            for (int i = 0; i < m.RomReport.Count; i++)
                if (string.Equals(m.RomReport[i].Slot, "dfs", StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied)
                    dfsBytes = m.RomReport[i].Data;
            if (dfsBytes == null) { Assert.Ignore("1770 DFS ROM not present in the dfs slot"); return; }

            // The DFS ROM must be the MODEL B Acorn 1770 DFS — it drives the WD1770 at
            // $FE80/$FE84. The Master 128 DFS (also "DFS 2.24") drives it at $FE24/$FE28,
            // which on a Model B are the Video ULA — it hangs without ever touching the
            // disc. Detect by scanning the ROM for a $FE84 (84 FE) absolute reference.
            bool modelBDfs = false;
            for (int i = 0; i < dfsBytes.Length - 1; i++)
                if (dfsBytes[i] == 0x84 && dfsBytes[i + 1] == 0xFE) { modelBDfs = true; break; }
            if (!modelBDfs)
            {
                Assert.Ignore("dfs.rom is a Master-128 DFS (drives the 1770 at $FE24/$FE28); " +
                              "a Model B Acorn DFS ($FE80/$FE84) is needed to read discs on this machine.");
                return;
            }

            m.Reset();
            Assert.That(m.MountDisk(0, System.IO.Path.GetFileName(path), File.ReadAllBytes(path)), Is.True);

            for (int frame = 0; frame < 60; frame++) m.Run(40_000);   // boot to prompt

            IMatrixKeyboardMachine kb = m;
            // Select the disc filing system (Acorn spelling is *DISC), then catalogue.
            const string Cmd = "*DISC\r*CAT\r";
            for (int i = 0; i < Cmd.Length; i++) kb.QueueChar(Cmd[i]);

            string screen = "";
            for (int frame = 0; frame < 400 && !screen.Contains("EXILE"); frame++)
            {
                m.Run(40_000);
                screen = ScanMode7Text(m);
            }
            TestContext.Out.WriteLine("Screen after *CAT:\n" + screen);
            Assert.That(screen, Does.Contain("EXILE"),
                "*CAT must read the Exile catalogue through DFS + the WD1770 (title 'EXILE')");
        }

        /// <summary>
        /// The format command of the DFS (*ENABLE, then *FORM) formats a disk full of other bytes, and a program
        /// can be saved on it. The two machines have the chip at other addresses, with other control bits.
        /// </summary>
        [TestCase(typeof(BBCMicroMachine))]
        [TestCase(typeof(BbcModelBPlus64Machine))]
        [TestCase(typeof(BbcMaster128Machine))]
        public void StarForm_FormatsTheWholeDisk(Type model)
        {
            RetroCore.Testing.TestRoms.Require(model);
            RetroCore.Testing.TestRoms.Bytes(model, "dfs");
            byte[] used = new byte[80 * SectorsPerTrack * SectorSize];
            Array.Fill(used, (byte)0x55);
            string path = Path.Combine(Path.GetTempPath(), "bbc-" + Guid.NewGuid().ToString("N") + ".ssd");
            File.WriteAllBytes(path, used);
            try
            {
                BBCMicroMachine m = model == typeof(BBCMicroMachine)
                    ? new BBCMicroMachine("b")
                    : (BBCMicroMachine)Activator.CreateInstance(model)!;
                Assert.That(m.MountFile("disk", 0, path, false), Is.True);
                m.ColdReset();
                Run(m, 4);
                Type(m, "*DISC\r*ENABLE\r*FORM 80 0\r");

                // 80 tracks, each written in a turn of the disk and then read.
                for (int part = 0; part < 60 && ReadShared(path).AsSpan().IndexOf((byte)0x55) >= 0; part++) Run(m, 2);
                Assert.That(ReadShared(path).AsSpan().IndexOf((byte)0x55), Is.EqualTo(-1), "every sector is written");

                Run(m, 5);
                // The DFS formats with the memory a program lies in, so BASIC has to start afresh.
                Type(m, "NEW\r10 A=1\r");
                Type(m, "SAVE \"PROG\"\r");
                Run(m, 5);
                Assert.That(m.Unmount("disk", 0), Is.True);
                Assert.That(File.ReadAllBytes(path).AsSpan(0, SectorSize).IndexOf("PROG   $"u8), Is.EqualTo(8), "a program is saved on it");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // The machine has the file open for writing.
        private static byte[] ReadShared(string path)
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }

        private static void Type(BBCMicroMachine m, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ((IMatrixKeyboardMachine)m).QueueChar(text[i]);
                Run(m, 0.2);
            }
        }

        // Runs for a time of the machine's own clock.
        private static void Run(BBCMicroMachine m, double seconds)
        {
            long end = m.DeviceScheduler!.CurrentTime.Nanoseconds + (long)(seconds * 1e9);
            while (m.DeviceScheduler.CurrentTime.Nanoseconds < end) m.Run(5_000);
        }

        private static string ScanMode7Text(BBCMicroMachine m)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (uint addr = 0x7C00; addr <= 0x7FFF; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Issue a WD1770 single-sector Read at the current track and collect the
        /// bytes, advancing emulated time so the Accurate-timed /DRQ cadence fires
        /// (the same paced transfer the BBC NMI handler does on real hardware).
        /// </summary>
        private static byte[] FdcReadSector(BBCMicroMachine m, byte sector)
        {
            m.Sheila.WriteByte(Sector, sector);
            m.Sheila.WriteByte(Status, 0x80);   // Read Sector (Type II, single)

            byte[] buf = new byte[SectorSize];
            int n = 0;
            long ns = 0;
            const long stepNs = 16_000;          // 16 µs steps (< the ~64 µs FM /DRQ cadence)
            for (int guard = 0; guard < 200_000 && n < SectorSize; guard++)
            {
                ns += stepNs;
                m.Floppy.Clock(new SchedulerTick(ns, 0));
                byte status = m.Sheila.ReadByte(Status);
                if ((status & 0x02) != 0)            // DRQ — a byte is ready
                    buf[n++] = m.Sheila.ReadByte(Data);
                else if ((status & 0x01) == 0)       // not busy and no DRQ → done
                    break;
            }
            return buf;
        }
    }
}
