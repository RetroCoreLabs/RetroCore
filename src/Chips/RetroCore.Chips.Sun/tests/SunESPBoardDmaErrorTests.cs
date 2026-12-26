//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// What the ESP board's DMA gate array does when a DMA memory access fails.
    /// </summary>
    /// <remarks>
    /// The behaviour is the same in both DMA revisions this board stands for:
    ///  - NCR89C100 SBus I/O Chipset Data Manual, DMA2 core, "Memory Errors" and the
    ///    D_CSR bit notes: D_ERR_PEND is set as soon as the error is detected, interrupts
    ///    when D_INT_EN is set, DMA stops while it is set, D_INVALIDATE or D_RESET clears it,
    ///    and failed read data is not written to the SCSI.
    ///  - SPARCstation 1 S4 Chip Set, S4-DMA 5.3: ERR_PEND is bit 1, DMA stops until it is
    ///    cleared, FLUSH (bit 5) and RESET (bit 7) clear it.
    /// The DMA request comes from a real ESP command against a disk at SCSI ID 0: Select
    /// without ATN with the DMA bit (0xC1) and a transfer count of 6. Once the disk is
    /// selected it asks for the command bytes, and the ESP fetches them from memory by DMA.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class SunESPBoardDmaErrorTests
    {
        private const uint BoardBase = 0x78800000;
        private const uint DmaBase = 0x78400000;

        private SunESPBoard _board = null!;
        private bool _irq;
        private int _dmaReads;
        private bool _readSucceeds;

        [SetUp]
        public void SetUp()
        {
            _board = new SunESPBoard(BoardBase, 0x40, "esp", DmaBase);
            _board.OnInterrupt += asserted => _irq = asserted;
            _irq = false;
            _dmaReads = 0;
            _readSucceeds = false;
            _board.DmaRead = (uint pa, out byte value) =>
            {
                _dmaReads++;
                value = 0x12;
                return _readSucceeds;
            };
            _board.DmaWrite = (uint pa, byte value) => true;
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);
        }

        [Test]
        public void FailedDmaRead_SetsErrPendStopsAndInterrupts()
        {
            StartTransferWithDma();

            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(_dmaReads, Is.EqualTo(1), "DMA stops after the access that failed");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.ErrorPending, Is.Not.EqualTo(0u), "ERR_PEND is set");
            Assert.That(_irq, Is.True, "ERR_PEND interrupts when INT_EN is set");
            Assert.That(_board.ReadEspRegister(0), Is.EqualTo(6), "Failed read data is not written to the SCSI chip: its transfer counter has not moved");
        }

        [Test]
        public void SuccessfulDmaRead_MovesBytesAndLeavesErrPendClear()
        {
            _readSucceeds = true;
            StartTransferWithDma();

            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(_dmaReads, Is.GreaterThanOrEqualTo(1), "The command asks memory for the command bytes");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.ErrorPending, Is.EqualTo(0u));
            Assert.That(_board.ReadEspRegister(0), Is.LessThan(6), "Bytes that were read reach the SCSI chip and count its transfer counter down");
        }

        [Test]
        public void Flush_ClearsErrPend()
        {
            StartTransferWithDma();
            Assert.That(_board.ReadDmaRegister((uint)SunESPDmaRegister.CSR) & (uint)SunESPDmaCSRFlags.ErrorPending,
                Is.Not.EqualTo(0u), "ERR_PEND is set before it is cleared");

            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR,
                (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.Flush));

            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.ErrorPending, Is.EqualTo(0u), "FLUSH / D_INVALIDATE clears ERR_PEND");
        }

        [Test]
        public void Reset_ClearsErrPend()
        {
            StartTransferWithDma();
            Assert.That(_board.ReadDmaRegister((uint)SunESPDmaRegister.CSR) & (uint)SunESPDmaCSRFlags.ErrorPending,
                Is.Not.EqualTo(0u), "ERR_PEND is set before it is cleared");

            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR,
                (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.Reset));

            uint csr = _board.ReadDmaRegister((uint)SunESPDmaRegister.CSR);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.ErrorPending, Is.EqualTo(0u), "RESET / D_RESET clears ERR_PEND");
        }

        private void StartTransferWithDma()
        {
            _board.WriteDmaRegister((uint)SunESPDmaRegister.Address, 0xFF001000u);
            _board.WriteDmaRegister((uint)SunESPDmaRegister.ByteCount, 6u);
            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR,
                (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.EnableDMA));

            _board.WriteEspRegister(0, 6);      // transfer count low
            _board.WriteEspRegister(1, 0);      // transfer count middle
            _board.WriteEspRegister(4, 0);      // destination ID 0
            _board.WriteEspRegister(3, 0xC1);   // DMA | Select without ATN

            for (int i = 0; i < 2000; i++)
            {
                _board.Tick();
            }
        }
    }
}
