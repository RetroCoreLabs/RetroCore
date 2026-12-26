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
    /// Tests for the Master 128's 1770 disc interface — the control register at
    /// <c>$FE24</c> and the WD1770 registers at <c>$FE28-$FE2B</c> (the Master layout,
    /// distinct from the Model B Acorn board at <c>$FE80/$FE84</c>): control decode, a
    /// direct mount → read-sector through SHEILA, and an end-to-end <c>*CAT</c> through
    /// the Master's integral DFS.
    /// </summary>
    [TestFixture]
    public class BbcMasterFloppyTests
    {
        // Master 1770 register addresses inside SHEILA.
        private const uint Control = 0xFE24;
        private const uint Status = 0xFE28;   // read = status, write = command (WD1770 reg 0)
        private const uint Track = 0xFE29;    // reg 1
        private const uint Sector = 0xFE2A;   // reg 2
        private const uint Data = 0xFE2B;     // reg 3

        private const int SectorSize = 256;
        private const int SectorsPerTrack = 10;   // DFS

        /// <summary>Build a synthetic single-sided DFS (.ssd) image: 80 tracks, sector 0 carries a known ramp, sector 1 = 0xA5.</summary>
        private static byte[] BuildSsd()
        {
            byte[] img = new byte[80 * SectorsPerTrack * SectorSize];
            for (int i = 0; i < SectorSize; i++) img[i] = (byte)i;
            for (int i = 0; i < SectorSize; i++) img[SectorSize + i] = 0xA5;
            return img;
        }

        [Test]
        public void MasterControl_DecodesDriveSideAndReadsBack()
        {
            BbcAcorn1770Interface fdc = new BbcAcorn1770Interface();
            // Master $FE24: bit0 = drive 0, bit1 = drive 1, bit4 = side, bit5 = density.
            fdc.WriteMasterControl(0x01);   // drive 0
            Assert.That(fdc.SelectedDrive, Is.EqualTo(0));
            Assert.That(fdc.SideSelected, Is.False);

            fdc.WriteMasterControl(0x02);   // drive 1
            Assert.That(fdc.SelectedDrive, Is.EqualTo(1));

            fdc.WriteMasterControl(0x11);   // drive 0 + side select
            Assert.That(fdc.SelectedDrive, Is.EqualTo(0));
            Assert.That(fdc.SideSelected, Is.True);

            // Unlike the Model B write-only latch, the Master control register reads back.
            Assert.That(fdc.ReadMasterControl(), Is.EqualTo(0x11));
        }

        [Test]
        public void Sheila_RoutesFe24AndFe28_OnlyOnTheMaster()
        {
            // On the Master the FDC control register reads back at $FE24; on a Model B
            // that address is the Video ULA range (write-only → $FE), proving the routing
            // is variant-specific.
            BbcMaster128Machine master = new BbcMaster128Machine();
            master.Sheila.WriteByte(Control, 0x11);
            Assert.That(master.Sheila.ReadByte(Control), Is.EqualTo(0x11), "Master $FE24 = readable FDC control");

            BBCMicroMachine modelB = new BBCMicroMachine("b");
            Assert.That(modelB.Sheila.ReadByte(Control), Is.EqualTo(0xFE), "Model B $FE24 = Video ULA (write-only)");
        }

        [Test]
        public void Mount_ThenReadSector0_ThroughFe28()
        {
            BbcMaster128Machine m = new BbcMaster128Machine();
            Assert.That(m.MountDisk(0, "synthetic.ssd", BuildSsd()), Is.True, "geometry should auto-detect");

            m.Sheila.WriteByte(Control, 0x01);   // select drive 0
            byte[] read = FdcReadSector(m, sector: 0);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(read[i], Is.EqualTo((byte)i), $"sector-0 byte {i}");
        }

        [Test]
        public void ReadSector1_ThroughFe28_ReturnsTheSecondSector()
        {
            BbcMaster128Machine m = new BbcMaster128Machine();
            Assert.That(m.MountDisk(0, "synthetic.ssd", BuildSsd()), Is.True);
            m.Sheila.WriteByte(Control, 0x01);

            byte[] read = FdcReadSector(m, sector: 1);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(read[i], Is.EqualTo(0xA5), $"sector-1 byte {i}");
        }

        [Test]
        [Timeout(120_000)]
        public void StarCat_OnExileDisc_ReadsCatalogueThroughMasterDfs()
        {
            // End-to-end: boot the Master, mount an Exile DFS .ssd, TYPE *CAT and let the
            // Master's integral DFS drive the WD1770 at $FE24/$FE28 — the disc title
            // "EXILE" must appear. Fails if the Master FDC routing is wrong (DFS hangs).
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "BBCMicro", "Media", "Disks", "Disc040-ExileR.ssd");

            BbcMaster128Machine m = new BbcMaster128Machine();
            if (m.HasMissingRequiredRoms) { Assert.Ignore("Master ROMs absent"); return; }
            if (!File.Exists(path)) { Assert.Ignore($"Exile disc not present at {path}"); return; }

            m.Reset();
            Assert.That(m.MountDisk(0, Path.GetFileName(path), File.ReadAllBytes(path)), Is.True);

            for (int frame = 0; frame < 500; frame++) m.Run(40_000);   // boot to prompt

            IMatrixKeyboardMachine kb = m;
            const string Cmd = "*DISC\r*CAT\r";
            for (int i = 0; i < Cmd.Length; i++) kb.QueueChar(Cmd[i]);

            string screen = "";
            for (int frame = 0; frame < 600 && !screen.Contains("EXILE"); frame++)
            {
                m.Run(40_000);
                screen = ScanMode7Text(m);
            }
            TestContext.Out.WriteLine("Master screen after *CAT:\n" + screen);
            Assert.That(screen, Does.Contain("EXILE"),
                "*CAT must read the Exile catalogue through the Master DFS + the WD1770 at $FE24/$FE28");
        }

        private static string ScanMode7Text(BbcMaster128Machine m)
        {
            BbcMasterMemory mem = m.MasterMemory!;
            StringBuilder sb = new StringBuilder();
            for (uint addr = 0x7C00; addr <= 0x7FFF; addr++)
            {
                byte code = (byte)(mem.ReadDisplayByte(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }

        /// <summary>Issue a WD1770 single-sector Read at the current track via the Master $FE28 registers and collect the bytes.</summary>
        private static byte[] FdcReadSector(BbcMaster128Machine m, byte sector)
        {
            m.Sheila.WriteByte(Sector, sector);
            m.Sheila.WriteByte(Status, 0x80);   // Read Sector (Type II, single)

            byte[] buf = new byte[SectorSize];
            int n = 0;
            long ns = 0;
            const long stepNs = 16_000;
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
