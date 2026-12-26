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
    /// Double-sided disc (.dsd) read AND write through the WD1770: the Acorn $FE80
    /// control-latch bit 2 (side select) is forwarded into the FDC, so each side is a
    /// separate surface. Tests cover the raw FDC register path and, when a Model B
    /// DFS ROM is present, the DFS command path (`*DRIVE 2` = side 2).
    /// </summary>
    [TestFixture]
    public class BbcDoubleSidedDiscTests
    {
        // Acorn 1770 register addresses inside SHEILA.
        private const uint Control = 0xFE80;
        private const uint Status = 0xFE84;   // read = status, write = command
        private const uint Sector = 0xFE86;
        private const uint Data = 0xFE87;

        // Control-latch values: drive 0, density on; bit 2 = side select.
        private const byte Drive0Side0 = 0x00;
        private const byte Drive0Side1 = 0x04;

        private const int SectorSize = 256;
        private const int SectorsPerTrack = 10;   // DFS
        private const int Tracks = 80;

        // WD17xx Type II commands.
        private const byte CmdReadSector = 0x80;
        private const byte CmdWriteSector = 0xA0;

        // Monotonic emulated clock fed to the FDC across ALL commands in a test — the
        // WD1770 schedules its Accurate-mode /DRQ on a forward-only clock (exactly like
        // the machine's _emulatedNanoseconds), so resetting it per command would send
        // time backwards and the second command's /DRQ would never come due.
        private long _ns;

        [SetUp]
        public void ResetClock() => _ns = 0;

        /// <summary>
        /// Build a synthetic double-sided DFS (.dsd) image. The layout is track-
        /// interleaved: [t0s0][t0s1][t1s0][t1s1]... — i.e. byte offset for
        /// (track, side, sector) = ((track*2 + side) * sectorsPerTrack + sector) * 256.
        /// Side 0 track 0 sector 0 holds a ramp; side 1 track 0 sector 0 a 0x5A fill,
        /// so reading the two sides returns visibly different data.
        /// </summary>
        private static byte[] BuildDsd()
        {
            byte[] img = new byte[Tracks * 2 * SectorsPerTrack * SectorSize];   // 409600

            int side0Sec0 = SectorOffset(track: 0, side: 0, sector: 0);
            for (int i = 0; i < SectorSize; i++) img[side0Sec0 + i] = (byte)i;        // ramp

            int side1Sec0 = SectorOffset(track: 0, side: 1, sector: 0);
            for (int i = 0; i < SectorSize; i++) img[side1Sec0 + i] = 0x5A;           // fill

            return img;
        }

        /// <summary>Byte offset of a (track, side, sector) in the track-interleaved .dsd layout.</summary>
        private static int SectorOffset(int track, int side, int sector)
            => ((track * 2 + side) * SectorsPerTrack + sector) * SectorSize;

        [Test]
        public void DoubleSidedDsd_ReadsBothSides()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.MountDisk(0, "synthetic.dsd", BuildDsd()), Is.True, "double-sided geometry should auto-detect");

            // Side 0, sector 0 → the ramp.
            m.Sheila.WriteByte(Control, Drive0Side0);
            byte[] side0 = FdcReadSector(m, sector: 0);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(side0[i], Is.EqualTo((byte)i), $"side 0 byte {i}");

            // Side 1, sector 0 → the 0x5A fill (proves bit 2 reaches the FDC).
            m.Sheila.WriteByte(Control, Drive0Side1);
            byte[] side1 = FdcReadSector(m, sector: 0);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(side1[i], Is.EqualTo(0x5A), $"side 1 byte {i}");
        }

        [Test]
        public void DoubleSidedDsd_WriteThenReadBack_PersistsPerSide()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.MountDisk(0, "synthetic.dsd", BuildDsd()), Is.True);

            // Write a distinctive pattern to side 1, sector 3.
            byte[] pattern = new byte[SectorSize];
            for (int i = 0; i < SectorSize; i++) pattern[i] = (byte)(0xC0 ^ i);

            m.Sheila.WriteByte(Control, Drive0Side1);
            FdcWriteSector(m, sector: 3, data: pattern);

            // Read it back from side 1 — the write must persist to the mounted image.
            byte[] back = FdcReadSector(m, sector: 3);
            Assert.That(back, Is.EqualTo(pattern), "side 1 sector 3 should read back exactly what was written");

            // Side 0, sector 3 must be UNTOUCHED (the two sides are separate surfaces).
            m.Sheila.WriteByte(Control, Drive0Side0);
            byte[] side0Sec3 = FdcReadSector(m, sector: 3);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(side0Sec3[i], Is.EqualTo(0x00), $"side 0 sector 3 byte {i} must be unchanged");
        }

        [Test]
        public void DoubleSidedDsd_WriteSide0_DoesNotLeakToSide1()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.MountDisk(0, "synthetic.dsd", BuildDsd()), Is.True);

            byte[] pattern = new byte[SectorSize];
            for (int i = 0; i < SectorSize; i++) pattern[i] = 0x3C;

            // Write side 0 sector 5, then confirm side 1 sector 5 is still zero.
            m.Sheila.WriteByte(Control, Drive0Side0);
            FdcWriteSector(m, sector: 5, data: pattern);
            byte[] s0 = FdcReadSector(m, sector: 5);
            Assert.That(s0, Is.EqualTo(pattern));

            m.Sheila.WriteByte(Control, Drive0Side1);
            byte[] s1 = FdcReadSector(m, sector: 5);
            for (int i = 0; i < SectorSize; i++)
                Assert.That(s1[i], Is.EqualTo(0x00), $"side 1 sector 5 byte {i} must not see the side-0 write");
        }

        [Test]
        [Timeout(90_000)]
        public void DfsCommands_DriveTwoReadsSideTwoCatalogue()
        {
            // End-to-end through the BBC's own commands: a double-sided disc with a
            // DISTINCT DFS title on each side. *DRIVE 0 / *CAT must show side-0's title;
            // *DRIVE 2 / *CAT must show side-1's (DFS drive 2 = side 2 of physical drive
            // 0). This only reads the right side because $FE80 bit 2 now drives the FDC.
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }

            byte[]? dfsBytes = null;
            for (int i = 0; i < m.RomReport.Count; i++)
                if (string.Equals(m.RomReport[i].Slot, "dfs", StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied)
                    dfsBytes = m.RomReport[i].Data;
            if (dfsBytes == null) { Assert.Ignore("1770 DFS ROM not present in the dfs slot"); return; }

            // Must be the MODEL B Acorn 1770 DFS ($FE80/$FE84) — see BbcFloppyTests.
            bool modelBDfs = false;
            for (int i = 0; i < dfsBytes.Length - 1; i++)
                if (dfsBytes[i] == 0x84 && dfsBytes[i + 1] == 0xFE) { modelBDfs = true; break; }
            if (!modelBDfs) { Assert.Ignore("dfs.rom is a Master-128 DFS; a Model B Acorn DFS is needed"); return; }

            m.Reset();
            Assert.That(m.MountDisk(0, "twosided.dsd", BuildDsdWithTitles("TOPSIDE", "BAKSIDE")), Is.True);

            for (int frame = 0; frame < 60; frame++) m.Run(40_000);   // boot to prompt

            IMatrixKeyboardMachine kb = m;
            string Type(string cmd)
            {
                for (int i = 0; i < cmd.Length; i++) kb.QueueChar(cmd[i]);
                string screen = "";
                for (int frame = 0; frame < 300; frame++) { m.Run(40_000); screen = ScanMode7Text(m); }
                return screen;
            }

            string side0 = Type("*DISC\r*DRIVE 0\r*CAT\r");
            TestContext.Out.WriteLine("After *DRIVE 0 *CAT:\n" + side0);
            Assert.That(side0, Does.Contain("TOPSIDE"), "*DRIVE 0 *CAT must show side 0's title");

            string side1 = Type("*DRIVE 2\r*CAT\r");
            TestContext.Out.WriteLine("After *DRIVE 2 *CAT:\n" + side1);
            Assert.That(side1, Does.Contain("BAKSIDE"),
                "*DRIVE 2 *CAT must read side 1 — only possible if $FE80 bit 2 reaches the FDC");
        }

        /// <summary>
        /// Build a double-sided .dsd whose two sides each carry a minimal but valid,
        /// empty DFS catalogue with a distinct 12-char title. DFS title = sector-0
        /// bytes 0..7 + sector-1 bytes 0..3; sector-1 byte 5 = files*8 (0 = empty),
        /// bytes 6-7 = total sectors per side (800 = 0x320 for 80 tracks x 10).
        /// </summary>
        private static byte[] BuildDsdWithTitles(string side0Title, string side1Title)
        {
            byte[] img = new byte[Tracks * 2 * SectorsPerTrack * SectorSize];
            WriteCatalogue(img, SectorOffset(0, 0, 0), side0Title);
            WriteCatalogue(img, SectorOffset(0, 1, 0), side1Title);
            return img;
        }

        /// <summary>Write a minimal empty DFS catalogue (title + sector count, zero files) at the given side's sector-0 offset.</summary>
        private static void WriteCatalogue(byte[] img, int sector0Offset, string title)
        {
            string t = (title.Length > 12 ? title.Substring(0, 12) : title).PadRight(12, ' ');
            // Sector 0: first 8 title chars.
            for (int i = 0; i < 8; i++) img[sector0Offset + i] = (byte)t[i];
            int sector1 = sector0Offset + SectorSize;
            // Sector 1: last 4 title chars, then cycle=0, files*8=0, sector count = 800.
            for (int i = 0; i < 4; i++) img[sector1 + i] = (byte)t[8 + i];
            img[sector1 + 4] = 0x00;                 // disc cycle (BCD)
            img[sector1 + 5] = 0x00;                 // (number of files) * 8 = 0 → empty
            const int SectorsPerSide = Tracks * SectorsPerTrack;   // 800 = 0x320
            img[sector1 + 6] = (byte)((SectorsPerSide >> 8) & 0x03);
            img[sector1 + 7] = (byte)(SectorsPerSide & 0xFF);
        }

        private static string ScanMode7Text(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder();
            for (uint addr = 0x7C00; addr <= 0x7FFF; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }

        // ── Register-level FDC helpers (mirror BbcFloppyTests, with a write path) ────

        private const long StepNs = 16_000;   // 16 µs steps (< the FM /DRQ cadence)

        /// <summary>Advance the FDC by one 16 µs step on the monotonic test clock.</summary>
        private void Tick(BBCMicroMachine m)
        {
            _ns += StepNs;
            m.Floppy.Clock(new SchedulerTick(_ns, 0));
        }

        /// <summary>Issue a WD1770 single-sector Read at the current track and collect the bytes.</summary>
        private byte[] FdcReadSector(BBCMicroMachine m, byte sector)
        {
            m.Sheila.WriteByte(Sector, sector);
            m.Sheila.WriteByte(Status, CmdReadSector);

            byte[] buf = new byte[SectorSize];
            int n = 0;
            for (int guard = 0; guard < 200_000 && n < SectorSize; guard++)
            {
                Tick(m);
                byte status = m.Sheila.ReadByte(Status);
                if ((status & 0x02) != 0)                  // DRQ — a byte is ready
                    buf[n++] = m.Sheila.ReadByte(Data);
                else if (n > 0 && (status & 0x01) == 0)    // started, then not-busy → done
                    break;
            }
            DrainBusy(m);
            return buf;
        }

        /// <summary>Issue a WD1770 single-sector Write at the current track and feed the bytes as the NMI handler would.</summary>
        private void FdcWriteSector(BBCMicroMachine m, byte sector, byte[] data)
        {
            m.Sheila.WriteByte(Sector, sector);
            m.Sheila.WriteByte(Status, CmdWriteSector);

            int n = 0;
            for (int guard = 0; guard < 200_000 && n < SectorSize; guard++)
            {
                Tick(m);
                byte status = m.Sheila.ReadByte(Status);
                if ((status & 0x02) != 0)                  // DRQ — the FDC wants the next byte
                    m.Sheila.WriteByte(Data, data[n++]);
                else if (n > 0 && (status & 0x01) == 0)    // started, then not-busy → done
                    break;
            }
            DrainBusy(m);
        }

        /// <summary>Tick until the FDC clears BUSY so the next command starts from a clean state.</summary>
        private void DrainBusy(BBCMicroMachine m)
        {
            for (int g = 0; g < 2000; g++)
            {
                if ((m.Sheila.ReadByte(Status) & 0x01) == 0) break;
                Tick(m);
            }
        }
    }
}
