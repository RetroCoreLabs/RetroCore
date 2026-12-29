//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Memory;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The ESP board's DMA direction, device ID and NCR89C100 DMA2 D_CSR behaviour.
    /// </summary>
    /// <remarks>
    /// Sources:
    ///  - NCR89C100 SBus I/O Chipset Data Manual (801-3137-10 Part Three), DMA2 core, pages 3-26
    ///    to 3-33: the D_CSR bit table, the bit function notes, D_ADDR and D_BCNT, and the
    ///    programming notes.
    ///  - The S4-DMA CSR as summarised in src/docs/architecture/sun4c-hardware-spec.md
    ///    section 10: "31:28 DEV_ID (0b1000)" and "8 WRITE (1 = device to memory)".
    /// The DMA requests come from a real ESP command against a disk at SCSI ID 0: Select
    /// without ATN with the DMA bit (0xC1) and a transfer count of 6. Once selected, the disk
    /// asks for its six command bytes, which the ESP fetches from memory by DMA.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class SunESPBoardDma2Tests
    {
        private const uint BoardBase = 0x78800000;
        private const uint DmaBase = 0x78400000;
        private const uint Csr = (uint)SunESPDmaRegister.CSR;
        private const uint Address = (uint)SunESPDmaRegister.Address;
        private const uint ByteCount = (uint)SunESPDmaRegister.ByteCount;

        private SunESPBoard _board = null!;
        private bool _irq;
        private int _dmaReads;
        private int _dmaWrites;

        [Test]
        public void S4Dma_DeviceIdReads1000()
        {
            Build(SunESPBoard.DmaRevisionS4);
            Assert.That(_board.ReadDmaRegister(Csr) >> 28, Is.EqualTo(0x8u));
        }

        [Test]
        public void Dma2_ByteStoreToDCsr_IsRefused_SetsSlaveErr_AndAWriteOf1ClearsIt()
        {
            // Page 3-11: "a byte or half-word access to an on-chip register" gets an error
            // acknowledge; page 3-26: D_SLAVE_ERR (bit 6) is "Set on slave access size error to a
            // SCSI-related register. Reset on write of 1". The LX PROM's "DMA2 D_CSR Register
            // Test" (0x70003C38) makes a byte store of 0x80 and then reads D_CSR = A0000040.
            Build(SunESPBoard.DmaRevisionDma2);
            SystemBus.SystemBus bus = OnBus(out int[] refusals);

            bus.WritePhysical(DmaBase, 0, 0x80);

            Assert.That(refusals[0], Is.EqualTo(1));
            Assert.That(bus.ReadPhysical32(DmaBase, 0), Is.EqualTo(0xA000_0040u), "D_RESET did not reach the register; D_SLAVE_ERR is set");

            bus.WritePhysical32(DmaBase, 0, 0x40);
            Assert.That(bus.ReadPhysical32(DmaBase, 0), Is.EqualTo(0xA000_0000u));
        }

        [Test]
        public void Dma2_HalfWordReadOfDBcnt_IsRefused()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            SystemBus.SystemBus bus = OnBus(out int[] refusals);

            bus.ReadPhysical16(DmaBase + ByteCount, 0);

            Assert.That(refusals[0], Is.EqualTo(1));
            Assert.That(_board.ReadDmaRegister(Csr) & 0x40u, Is.EqualTo(0x40u));
        }

        [Test]
        public void S4Dma_ByteStoreToTheCsr_IsTaken()
        {
            // The S4-DMA has no such rule here: the board's byte path writes the register.
            Build(SunESPBoard.DmaRevisionS4);
            SystemBus.SystemBus bus = OnBus(out int[] refusals);

            bus.WritePhysical(DmaBase + 3, 0, 0x10);

            Assert.That(refusals[0], Is.EqualTo(0));
            Assert.That(_board.ReadDmaRegister(Csr) & 0x10u, Is.EqualTo(0x10u), "INT_EN written by a byte store");
        }

        [Test]
        public void Dma2_DeviceIdReads1010()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            Assert.That(_board.ReadDmaRegister(Csr) >> 28, Is.EqualTo(0xAu), "D_DEV_ID is hard-wired to 1010 (page 3-27)");
        }

        [Test]
        public void UnmodelledDmaRevision_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SunESPBoard(BoardBase, 0x40, "esp", DmaBase, dmaDeviceId: 0x9));
        }

        [TestCase(SunESPBoard.DmaRevisionS4)]
        [TestCase(SunESPBoard.DmaRevisionDma2)]
        public void WriteSet_IsDeviceToMemory_SoTheCommandBytesAreNotFetched(uint revision)
        {
            Build(revision);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(ByteCount, 6u);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.Write | SunESPDmaCSRFlags.EnableDMA));
            Select();
            Assert.That(_dmaReads, Is.EqualTo(0), "WRITE = 1 moves data to memory, so nothing is read from memory");
        }

        [TestCase(SunESPBoard.DmaRevisionS4)]
        [TestCase(SunESPBoard.DmaRevisionDma2)]
        public void WriteClear_IsMemoryToDevice_SoTheCommandBytesAreFetched(uint revision)
        {
            Build(revision);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(ByteCount, 6u);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableDMA);
            Select();
            Assert.That(_dmaReads, Is.EqualTo(6), "WRITE = 0 moves the six command bytes from memory to the SCSI chip");
            Assert.That(_dmaWrites, Is.EqualTo(0));
        }

        // "This register is only used when EN_CNT is on" (SPARCstation-1 Programmer's Model, Draft
        // 8.4, page 17). SunOS never loads it, and may find any value in it.
        [TestCase(0u)]
        [TestCase(2u)]
        public void S4Dma_WithoutEnCnt_TheByteCounterPlaysNoPart(uint leftOver)
        {
            Build(SunESPBoard.DmaRevisionS4);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(ByteCount, leftOver);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableDMA);
            Select();

            Assert.That(_dmaReads, Is.EqualTo(6));
            Assert.That(_board.ReadDmaRegister(ByteCount), Is.EqualTo(leftOver));
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.TerminalCount, Is.EqualTo(0u));
        }

        // S4-DMA 5.3 note ** and "Use of Internal Byte Counter".
        [Test]
        public void S4Dma_EnCnt_StopsAtTheCount_AndInterruptsUntilTheCsrIsRead()
        {
            Build(SunESPBoard.DmaRevisionS4);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(ByteCount, 2u);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.EnableCount
                | SunESPDmaCSRFlags.IntEnable));
            Select();

            Assert.That(_dmaReads, Is.EqualTo(2), "the counter is locked until it is written again");
            Assert.That(_irq, Is.True);
            uint pendingAndCount = (uint)(SunESPDmaCSRFlags.TerminalCount | SunESPDmaCSRFlags.IntPending);
            Assert.That(_board.PeekDmaRegister(Csr) & pendingAndCount, Is.EqualTo(pendingAndCount), "a look changes nothing");
            Assert.That(_board.ReadDmaRegister(Csr) & pendingAndCount, Is.EqualTo(pendingAndCount));
            Assert.That(_board.ReadDmaRegister(Csr) & pendingAndCount, Is.EqualTo((uint)SunESPDmaCSRFlags.TerminalCount),
                "the read took back INT_PEND, TC stays");
            Assert.That(_irq, Is.False);

            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.EnableCount
                | SunESPDmaCSRFlags.Flush));
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)(SunESPDmaCSRFlags.TerminalCount | SunESPDmaCSRFlags.Flush), Is.EqualTo(0u));
            Assert.That(_dmaReads, Is.EqualTo(2));
            _board.WriteDmaRegister(ByteCount, 4u);
            Assert.That(_dmaReads, Is.EqualTo(6), "writing the counter lets the transfer go on");
        }

        [Test]
        public void S4Dma_TerminalCountIsReadOnly()
        {
            Build(SunESPBoard.DmaRevisionS4);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.TerminalCount);
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.TerminalCount, Is.EqualTo(0u));
        }

        // Programmer's Model page 16: "RESET remains at 1, and must be set back to 0 by software".
        [Test]
        public void S4Dma_Reset_ClearsTheRestStopsDmaAndStaysSet()
        {
            Build(SunESPBoard.DmaRevisionS4);
            uint reset = (uint)SunESPDmaCSRFlags.Reset;
            uint all = (uint)(SunESPDmaCSRFlags.Write | SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.EnableCount
                | SunESPDmaCSRFlags.IntEnable);
            Assert.That(_board.ReadDmaRegister(Csr) & (all | reset), Is.EqualTo(reset), "as after power-on");
            _board.WriteDmaRegister(Csr, all);
            Assert.That(_board.ReadDmaRegister(Csr) & (all | reset), Is.EqualTo(all));

            _board.WriteDmaRegister(Csr, all | reset);

            Assert.That(_board.ReadDmaRegister(Csr) & (all | reset), Is.EqualTo(reset));
        }

        // "Rollover is only through the low-order 24 bits" (Programmer's Model page 17).
        [Test]
        public void S4Dma_TheAddressRollsOverIn24Bits()
        {
            Build(SunESPBoard.DmaRevisionS4);
            _board.WriteDmaRegister(Address, 0xFEFF_FFFEu);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableDMA);
            Select();
            Assert.That(_board.ReadDmaRegister(Address), Is.EqualTo(0xFE00_0004u));
        }

        [Test]
        public void Dma2_DmaOn_NeedsTheAddressLoadedAndEnDma()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableDMA);
            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.AddressLoaded, Is.EqualTo(0u));
            Assert.That(csr & (uint)SunESPDmaCSRFlags.DmaOn, Is.EqualTo(0u), "D_DMA_ON needs D_A_LOADED");

            _board.WriteDmaRegister(Address, 0xFF001000u);
            csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.AddressLoaded, Is.Not.EqualTo(0u), "a D_ADDR write sets D_A_LOADED");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.DmaOn, Is.Not.EqualTo(0u));

            _board.WriteDmaRegister(Csr, 0u);
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.DmaOn, Is.EqualTo(0u), "D_DMA_ON needs D_EN_DMA");
        }

        [Test]
        public void Dma2_WithoutTheAddressLoaded_DoesNotAnswerTheScsiChip()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableDMA);
            Select();
            Assert.That(_dmaReads, Is.EqualTo(0));
        }

        [Test]
        public void Dma2_WithoutEnCnt_TheByteCounterDoesNotCount()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(ByteCount, 2u);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableDMA);
            Select();
            Assert.That(_dmaReads, Is.EqualTo(6), "the SCSI chip's own count of 6 ends the transfer");
            Assert.That(_board.ReadDmaRegister(ByteCount), Is.EqualTo(2u));
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.TerminalCount, Is.EqualTo(0u));
        }

        [Test]
        public void Dma2_EnCnt_ExpiringCountSetsTcStopsDmaAndInterrupts()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(ByteCount, 2u);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableDMA));
            Select();

            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(_dmaReads, Is.EqualTo(2), "DMA stops when D_BCNT expires");
            Assert.That(_board.ReadDmaRegister(ByteCount), Is.EqualTo(0u));
            Assert.That(csr & (uint)SunESPDmaCSRFlags.TerminalCount, Is.Not.EqualTo(0u), "D_TC");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.AddressLoaded, Is.EqualTo(0u), "D_A_LOADED is reset by D_BCNT expiring");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.DmaOn, Is.EqualTo(0u));
            Assert.That(csr & (uint)SunESPDmaCSRFlags.IntPending, Is.Not.EqualTo(0u), "D_TC raises D_INT_PEND");
            Assert.That(_irq, Is.True, "and interrupts with D_INT_EN set");
        }

        [Test]
        public void Dma2_TciDis_KeepsTcFromInterrupting()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(ByteCount, 2u);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.EnableCount
                | SunESPDmaCSRFlags.TcInterruptDisable | SunESPDmaCSRFlags.EnableDMA));
            Select();

            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.TerminalCount, Is.Not.EqualTo(0u));
            Assert.That(csr & (uint)SunESPDmaCSRFlags.IntPending, Is.EqualTo(0u));
        }

        [Test]
        public void Dma2_Invalidate_ClearsTc_AndWritingTcDoesNot()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(ByteCount, 1u);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableDMA));
            Select();
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.TerminalCount, Is.Not.EqualTo(0u));

            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.TerminalCount | SunESPDmaCSRFlags.EnableCount));
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.TerminalCount, Is.Not.EqualTo(0u),
                "writing 1 to D_TC resets it only if D_EN_NEXT=1");

            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.Flush | SunESPDmaCSRFlags.EnableCount));
            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.TerminalCount, Is.EqualTo(0u), "D_INVALIDATE resets D_TC");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.Flush, Is.EqualTo(0u), "D_INVALIDATE reads as 0");
        }

        [Test]
        public void Dma2_ByteCount_Is24Bits()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(ByteCount, 0xFF123456u);
            Assert.That(_board.ReadDmaRegister(ByteCount), Is.EqualTo(0x00123456u), "bits 31:24 read as 0's");
        }

        [Test]
        public void Dma2_Reset_ClearsTheCsrAndHoldsTheScsiChipUntilWrittenZero()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(Address, 0xFF001000u);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.EnableDMA));
            _board.WriteEspRegister(0, 0x55);

            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.Reset);
            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & ~(uint)SunESPDmaCSRFlags.DeviceID, Is.EqualTo((uint)SunESPDmaCSRFlags.Reset),
                "every D_CSR bit defaults to 0 on D_RESET, and D_RESET stays set");
            Assert.Throws<InvalidOperationException>(() => _board.ReadEspRegister(0),
                "the manual does not say what a read returns while d_reset is asserted");

            // Register 8 is configuration 1, which reads back what was written.
            _board.WriteEspRegister(8, 0x05);
            _board.WriteDmaRegister(Csr, 0u);
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.Reset, Is.EqualTo(0u));
            Assert.That(_board.ReadEspRegister(8), Is.Not.EqualTo(0x05), "the write during reset transferred no data");
            _board.WriteEspRegister(8, 0x05);
            Assert.That(_board.ReadEspRegister(8), Is.EqualTo(0x05), "after D_RESET is written 0 the chip answers again");
        }

        [Test]
        public void Dma2_EnNext_IsTaken_AndClearingItDropsTheNextAddress()
        {
            // Page 3-30: D_NA_LOADED "is reset by ... D_EN_CNT = 0, D_EN_NEXT = 0". The current
            // address and count are not touched by that write. (Replaces the old test that this
            // write throws, from before the next registers were modelled; Ronny, 2026-11-02.)
            Build(SunESPBoard.DmaRevisionDma2);
            uint enNext = (uint)(SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableNext);
            _board.WriteDmaRegister(Csr, enNext);
            _board.WriteDmaRegister(ByteCount, 2);
            _board.WriteDmaRegister(Address, 0x1000);
            _board.WriteDmaRegister(ByteCount, 0x10);
            _board.WriteDmaRegister(Address, 0x2000);
            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & enNext, Is.EqualTo(enNext), "D_EN_NEXT and D_EN_CNT read back");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.NextAddressLoaded, Is.Not.EqualTo(0u));

            _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableCount);

            csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.NextAddressLoaded, Is.EqualTo(0u), "D_NA_LOADED reset");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.AddressLoaded, Is.Not.EqualTo(0u), "D_A_LOADED kept");
            Assert.That(_board.ReadDmaRegister(Address), Is.EqualTo(0x1000u));
            Assert.That(_board.ReadDmaRegister(ByteCount), Is.EqualTo(2u));
        }

        [Test]
        public void Dma2_EnNextWithoutEnCnt_Throws()
        {
            // Page 3-28: D_EN_CNT 0 with D_EN_NEXT 1 is "Illegal mode. Do not use".
            Build(SunESPBoard.DmaRevisionDma2);
            Assert.Throws<NotSupportedException>(() => _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.EnableNext));
        }

        [Test]
        public void Dma2_NextRegisters_ShortcutLoadsCurrentThenNext_AsTheLxPromChecks()
        {
            // Pages 3-30 and 3-31, and the LX PROM test at 0x70004208: with D_EN_NEXT set the
            // first D_BCNT and D_ADDR writes go to the next registers and are copied straight to
            // D_ADDR and D_BCNT (no address loaded yet); the second pair stays in the next
            // registers. D_INVALIDATE with D_EN_NEXT then clears both loaded bits.
            Build(SunESPBoard.DmaRevisionDma2);
            SystemBus.SystemBus bus = OnBus(out _);
            bus.WritePhysical32(DmaBase, 0, (uint)SunESPDmaCSRFlags.Reset);
            bus.WritePhysical32(DmaBase, 0, 0x0100_2000u);
            bus.WritePhysical32(DmaBase + ByteCount, 0, 0x00E6_9F10u);
            bus.WritePhysical32(DmaBase + Address, 0, 0xAAAA_AAAAu);

            Assert.That(bus.ReadPhysical32(DmaBase + ByteCount, 0), Is.EqualTo(0x00E6_9F10u));
            Assert.That(bus.ReadPhysical32(DmaBase + Address, 0), Is.EqualTo(0xAAAA_AAAAu));
            Assert.That(bus.ReadPhysical32(DmaBase, 0) & ~0xCu, Is.EqualTo(0xA500_2000u), "D_A_LOADED, D_EN_NEXT, D_EN_CNT");

            bus.WritePhysical32(DmaBase + ByteCount, 0, 0x89AB_CDEFu);
            bus.WritePhysical32(DmaBase + Address, 0, 0x5555_5555u);
            Assert.That(bus.ReadPhysical32(DmaBase, 0) & ~0xCu, Is.EqualTo(0xAD00_2000u), "D_NA_LOADED as well");
            Assert.That(bus.ReadPhysical32(DmaBase + Address, 0), Is.EqualTo(0xAAAA_AAAAu), "the current address is kept");

            bus.WritePhysical32(DmaBase, 0, 0x0100_2020u);
            Assert.That(bus.ReadPhysical32(DmaBase, 0) & ~0xCu, Is.EqualTo(0xA100_2000u));
        }

        [Test]
        public void Dma2_ByteCountExpiry_CopiesTheNextAddressAndCount()
        {
            // Page 3-30: when D_BCNT expires with D_EN_NEXT set and D_NEXT_ADDR written, D_ADDR
            // and D_BCNT take the next values and DMA goes on. The selection DMA moves 6 bytes.
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableNext));
            _board.WriteDmaRegister(ByteCount, 2);
            _board.WriteDmaRegister(Address, 0x1000);
            _board.WriteDmaRegister(ByteCount, 0x10);
            _board.WriteDmaRegister(Address, 0x2000);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableNext | SunESPDmaCSRFlags.EnableDMA));

            Select();

            Assert.That(_dmaReads, Is.EqualTo(6), "two bytes from the first address, four from the next");
            Assert.That(_board.ReadDmaRegister(Address), Is.EqualTo(0x2004u));
            Assert.That(_board.ReadDmaRegister(ByteCount), Is.EqualTo(0x0Cu));
            uint csr = _board.ReadDmaRegister(Csr);
            Assert.That(csr & (uint)SunESPDmaCSRFlags.TerminalCount, Is.Not.EqualTo(0u), "D_TC set when the first count expired");
            Assert.That(csr & (uint)SunESPDmaCSRFlags.NextAddressLoaded, Is.EqualTo(0u), "the next address was used");
        }

        [Test]
        public void Dma2_ByteCountExpiry_WithoutANextAddress_StopsDma()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableNext));
            _board.WriteDmaRegister(ByteCount, 2);
            _board.WriteDmaRegister(Address, 0x1000);
            _board.WriteDmaRegister(Csr, (uint)(SunESPDmaCSRFlags.EnableCount | SunESPDmaCSRFlags.EnableNext | SunESPDmaCSRFlags.EnableDMA));

            Select();

            Assert.That(_dmaReads, Is.EqualTo(2));
            Assert.That(_board.ReadDmaRegister(Csr) & (uint)SunESPDmaCSRFlags.DmaOn, Is.EqualTo(0u), "D_DMA_ON reads 0 while stopped");
        }

        [Test]
        public void Dma2_WordStore_ReachesTheRegisterAsOneWrite()
        {
            // With D_RESET held, a word store of D_EN_NEXT | D_EN_CNT must not show the register
            // the top byte over the old low bytes (0x01000080, D_EN_NEXT without D_EN_CNT).
            Build(SunESPBoard.DmaRevisionDma2);
            SystemBus.SystemBus bus = OnBus(out _);
            bus.WritePhysical32(DmaBase, 0, (uint)SunESPDmaCSRFlags.Reset);

            Assert.DoesNotThrow(() => bus.WritePhysical32(DmaBase, 0, 0x0100_2000u));
            Assert.That(bus.ReadPhysical32(DmaBase, 0), Is.EqualTo(0xA100_2000u));
        }

        [Test]
        public void Dma2_ReservedBurstSize_Throws()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            Assert.Throws<NotSupportedException>(() => _board.WriteDmaRegister(Csr, (uint)SunESPDmaCSRFlags.BurstSize));
        }

        [Test]
        public void Dma2_TwoCycleWithFaster_Throws()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            Assert.Throws<NotSupportedException>(() => _board.WriteDmaRegister(Csr,
                (uint)(SunESPDmaCSRFlags.TwoCycle | SunESPDmaCSRFlags.Faster)));
        }

        [Test]
        public void Dma2_FasterAndBurstSize_ReadBack()
        {
            Build(SunESPBoard.DmaRevisionDma2);
            uint bits = (uint)SunESPDmaCSRFlags.Faster | 0x0004_0000u;
            _board.WriteDmaRegister(Csr, bits);
            Assert.That(_board.ReadDmaRegister(Csr) & bits, Is.EqualTo(bits));
        }

        private void Build(uint revision)
        {
            _board = new SunESPBoard(BoardBase, 0x40, "esp", DmaBase, dmaDeviceId: revision);
            _board.OnInterrupt += OnInterrupt;
            _irq = false;
            _dmaReads = 0;
            _dmaWrites = 0;
            _board.DmaRead = CountRead;
            _board.DmaWrite = CountWrite;
            SCSIConfigurableHDDRegistration.Register();
            _board.CreateSCSIDevice(0, SCSIDevicePresets.Sun3Disk);
        }

        private void Select()
        {
            _board.WriteEspRegister(0, 6);      // transfer count low
            _board.WriteEspRegister(1, 0);      // transfer count middle
            _board.WriteEspRegister(4, 0);      // destination ID 0
            _board.WriteEspRegister(3, 0xC1);   // DMA | Select without ATN

            for (int i = 0; i < 2000; i++)
            {
                _board.Tick();
            }
        }

        private SystemBus.SystemBus OnBus(out int[] refusals)
        {
            SystemBus.SystemBus bus = new SystemBus.SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("SBus");
            bus.GetSpaceMapper(0).InstallDevice(_board.DmaRegisters, "DMA");
            int[] count = new int[1];
            bus.GetSpace(0)!.WrongWidthHandler = (address, space, widthBytes, isRead) => count[0]++;
            refusals = count;
            return bus;
        }

        private void OnInterrupt(bool asserted)
        {
            _irq = asserted;
        }

        private bool CountRead(uint physicalAddress, out byte value)
        {
            _dmaReads++;
            value = 0x00;
            return true;
        }

        private bool CountWrite(uint physicalAddress, byte value)
        {
            _dmaWrites++;
            return true;
        }
    }
}
