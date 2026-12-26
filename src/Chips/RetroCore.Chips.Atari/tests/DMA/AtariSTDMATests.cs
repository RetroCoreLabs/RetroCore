//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.DMA;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.DMA
{
    /// <summary>
    /// Tests for the Atari ST DMA controller — IMemoryDevice bounds, DMA
    /// address byte assembly, mode register, sector-count register access
    /// path, and FIFO interaction with a stub WD17XX FDC.
    /// </summary>
    [TestFixture]
    public class AtariSTDMATests
    {
        private const uint StartAddr = 0xFF8604;
        private const uint Length = 10;

        private WD17XXFDC _fdc = null!;
        private AtariSTDMA _dma = null!;

        [SetUp]
        public void SetUp()
        {
            _fdc = new WD17XXFDC(name: "DMATestFDC", chip: ChipType.WD1772);
            _dma = new AtariSTDMA(_fdc, StartAddr, Length, "TestDMA");
            _dma.Reset();
        }

        // ── IMemoryDevice bounds ────────────────────────────────────────────

        [Test]
        public void IMemoryDevice_Bounds_AreCorrect()
        {
            Assert.That(_dma.StartAddress, Is.EqualTo(StartAddr));
            Assert.That(_dma.EndAddress, Is.EqualTo(StartAddr + Length - 1));
            Assert.That(_dma.Size, Is.EqualTo(Length));
            Assert.That(_dma.IsMappedAddress(StartAddr), Is.True);
            Assert.That(_dma.IsMappedAddress(StartAddr + Length - 1), Is.True);
            Assert.That(_dma.IsMappedAddress(StartAddr + Length), Is.False);
        }

        // ── DMA address byte assembly ───────────────────────────────────────

        [Test]
        public void DmaAddress_HighMidLowBytes_AssembleAndReadBack()
        {
            _dma.WriteByte(0xFF8609, 0x12);   // high
            _dma.WriteByte(0xFF860B, 0x34);   // mid
            _dma.WriteByte(0xFF860D, 0x57);   // low (low bit forced to 0 → 0x56)

            Assert.That(_dma.GetAddressHigh(), Is.EqualTo((byte)0x12));
            Assert.That(_dma.GetAddressMid(), Is.EqualTo((byte)0x34));
            Assert.That(_dma.GetAddressLow(), Is.EqualTo((byte)0x56));
            Assert.That(_dma.DmaAddress, Is.EqualTo(0x123456u));

            // Round-trip through ReadByte too.
            Assert.That(_dma.ReadByte(0xFF8609), Is.EqualTo((byte)0x12));
            Assert.That(_dma.ReadByte(0xFF860B), Is.EqualTo((byte)0x34));
            Assert.That(_dma.ReadByte(0xFF860D), Is.EqualTo((byte)0x56));
        }

        // ── Mode register byte-pair packing ─────────────────────────────────

        [Test]
        public void ModeRegister_HighLowBytes_PackedOnLowByteWrite()
        {
            // Sector-count access mode — write high THEN low, chip commits the
            // 16-bit word on the low-byte write. The sector-count register is gated
            // by DMA_SCREG = 0x10 (mode bit 4), per EmuTOS bios/dma.h (the
            // authoritative ST DMA register map). NOTE: an earlier version of this
            // test used bit 3 (0x08); that bit is actually DMA_CS_ACSI (the
            // floppy/ACSI gate), so it was corrected here when ACSI support landed.
            _dma.WriteByte(0xFF8606, 0x01);   // high byte of mode
            _dma.WriteByte(0xFF8607, 0x10);   // low byte → mode = 0x0110 → DMA_SCREG set
            // Now writing to the data port should latch the sector count.
            _dma.WriteByte(0xFF8604, 0x00);
            _dma.WriteByte(0xFF8605, 0x05);
            Assert.That(_dma.SectorCount, Is.EqualTo((ushort)5));
        }

        // ── Status register ────────────────────────────────────────────────

        [Test]
        public void Status_FreshReset_NoErrorAndSectorZero()
        {
            ushort status = _dma.ReadStatus();
            Assert.That(status & 0x01, Is.Not.EqualTo(0), "Bit 0: 1 = no error.");
            Assert.That(status & 0x02, Is.Not.EqualTo(0), "Bit 1: 1 = sector count is zero.");
        }

        // ── RAM accessor delegates ─────────────────────────────────────────

        [Test]
        public void HandleDrq_WithNoActiveFdcTransfer_DoesNotTransfer()
        {
            // The DMA drains based on the FDC's /DRQ status: with no Read Sector in
            // progress the stub FDC asserts no /DRQ, so HandleDRQ must be a no-op and
            // never advance the DMA address. (The old contract — one byte per call
            // regardless of /DRQ — transferred only one byte per sector on a real
            // read, which broke every ST floppy data read; the full-transfer drain is
            // covered by AtariSTDmaFloppyReadTests.)
            byte[] ram = new byte[32];
            _dma.SetMemoryAccessors(addr => ram[addr], (addr, v) => ram[addr] = v);

            _dma.WriteByte(0xFF8609, 0);
            _dma.WriteByte(0xFF860B, 0);
            _dma.WriteByte(0xFF860D, 0);
            _dma.WriteModeRegister(0);   // read direction, FDC gate

            for (int i = 0; i < 16; i++) _dma.HandleDRQ();

            Assert.That(_dma.DmaAddress, Is.EqualTo(0u),
                "with no FDC /DRQ asserted the DMA must not transfer or advance");
        }
    }
}
