//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Atari.DMA;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.DMA
{
    /// <summary>
    /// End-to-end Atari ST floppy READ through the WD1772 + custom DMA, wired the
    /// way <c>AtariSTMachine</c> wires them (FDC /DRQ → DMA.HandleDRQ, FDC /INTRQ →
    /// DMA.HandleINTRQ). Proves a Read Sector transfers a FULL 512-byte sector to
    /// RAM (not one byte), and that a multi-sector run delivers exactly the
    /// programmed number of sectors — the path GEMDOS uses to read the FAT and root
    /// directory, whose failure shows up as "drive A: not responding".
    /// </summary>
    [TestFixture]
    public class AtariSTDmaFloppyReadTests
    {
        private const int Bps = 512;

        private WD17XXFDC _fdc = null!;
        private AtariSTDMA _dma = null!;
        private byte[] _disk = null!;
        private byte[] _ram = null!;

        [SetUp]
        public void SetUp()
        {
            // LSN-tagged single-sided 80x9 disk: each sector byte1 = LSN low byte,
            // byte3 = sector (1-based), last byte = 0xAA.
            _disk = new byte[80 * 9 * Bps];
            for (int lsn = 0; lsn < 80 * 9; lsn++)
            {
                int off = lsn * Bps;
                _disk[off + 0] = (byte)(lsn >> 8);
                _disk[off + 1] = (byte)lsn;
                _disk[off + 3] = (byte)((lsn % 9) + 1);
                _disk[off + Bps - 1] = 0xAA;
            }

            _fdc = new WD17XXFDC(name: "WD1772", chip: ChipType.WD1772);
            _fdc.SetReady(true);
            _fdc.Reset();

            // Mount the in-memory disk on the FDC (production InsertMountedFloppy path).
            BlockReadDelegate read = (cid, unit, pos, count) =>
            {
                byte[] buf = new byte[count];
                int avail = (int)Math.Min(count, Math.Max(0, _disk.Length - pos));
                if (avail > 0) Array.Copy(_disk, (int)pos, buf, 0, avail);
                return buf;
            };
            BlockWriteDelegate write = (cid, unit, pos, bytes) => { };
            IsMountedDelegate isMounted = (cid, unit) => unit == 0;
            DeviceInfoDelegate info = (cid, unit) => unit == 0
                ? new DeviceInfo { FilePath = "disk.st", Size = _disk.Length, IsReadOnly = true }
                : null;
            _fdc.WireStorageCallbacks("floppy0", read, write, isMounted, info);
            Assert.That(_fdc.InsertMountedFloppy(true), Is.True);

            _dma = new AtariSTDMA(_fdc, 0xFF8604, 10, "DMA");
            _dma.Reset();
            _ram = new byte[16 * 1024];
            _dma.SetMemoryAccessors(a => _ram[a & 0x3FFF], (a, v) => _ram[a & 0x3FFF] = v);

            // Wire the FDC lines into the DMA exactly like AtariSTMachine.WireFdcDma.
            _fdc.OnIrqtRequest += (it, value) =>
            {
                if (it == InterruptType.DataRequest && value) _dma.HandleDRQ();
                else if (it == InterruptType.Interrupt && value) _dma.HandleINTRQ();
            };
            _fdc.SetDrivePresent(true);
            _fdc.SetSide(0);
        }

        /// <summary>Program the DMA for a read of <paramref name="count"/> sectors to <paramref name="ramAddr"/>.</summary>
        private void ProgramDmaRead(uint ramAddr, int count)
        {
            _dma.WriteByte(0xFF8609, (byte)(ramAddr >> 16));
            _dma.WriteByte(0xFF860B, (byte)(ramAddr >> 8));
            _dma.WriteByte(0xFF860D, (byte)ramAddr);
            // Sector-count register (DMA_SCREG = 0x10), write the count.
            _dma.WriteByte(0xFF8606, 0x00);
            _dma.WriteByte(0xFF8607, 0x10);
            _dma.WriteByte(0xFF8604, (byte)(count >> 8));
            _dma.WriteByte(0xFF8605, (byte)count);
            // Read direction (bit 6 = 0), FDC gate (bits 3/4 = 0).
            _dma.WriteByte(0xFF8606, 0x00);
            _dma.WriteByte(0xFF8607, 0x00);
        }

        [Test]
        public void SingleSectorRead_DeliversFull512Bytes()
        {
            ProgramDmaRead(0, count: 1);
            _fdc.Write(0, 0x08);     // Restore → track 0
            _fdc.Write(2, 1);        // sector 1
            _fdc.Write(0, 0x80);     // Read Sector

            // The whole sector must be in RAM — not just one byte.
            Assert.That(_ram[1], Is.EqualTo(0), "byte 1 of LSN 0");
            Assert.That(_ram[3], Is.EqualTo(1), "sector tag");
            Assert.That(_ram[Bps - 1], Is.EqualTo(0xAA), "last byte of the sector reached RAM");
            Assert.That(_dma.SectorCount, Is.EqualTo((ushort)0), "DMA sector count must reach 0");
        }

        [Test]
        public void MultiSectorRead_DeliversExactlyRequestedSectors()
        {
            // Read 3 sectors (1..3 of track 0 = LSN 0,1,2) via the multiple command.
            ProgramDmaRead(0, count: 3);
            _fdc.Write(0, 0x08);     // Restore
            _fdc.Write(2, 1);        // start sector 1
            _fdc.Write(0, 0x90);     // Read Sector, MULTIPLE

            Assert.That(_ram[0 * Bps + 1], Is.EqualTo(0), "sector 1 = LSN 0");
            Assert.That(_ram[1 * Bps + 1], Is.EqualTo(1), "sector 2 = LSN 1");
            Assert.That(_ram[2 * Bps + 1], Is.EqualTo(2), "sector 3 = LSN 2");
            Assert.That(_ram[2 * Bps + 3], Is.EqualTo(3), "third sector's sector tag");
            Assert.That(_dma.SectorCount, Is.EqualTo((ushort)0), "all 3 sectors counted off");

            // The surplus must NOT have been written: sector 4 (LSN 3) area stays zero.
            Assert.That(_ram[3 * Bps + 1], Is.EqualTo(0), "DMA must not over-transfer past the requested count");
        }
    }
}
