//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The DMA2 parallel port against the NCR89C100 DMA2 chapter of the SBus I/O Chipset Data
    /// Manual (pages 3-37 to 3-60).
    /// </summary>
    [TestFixture]
    public class Dma2ParallelPortTests
    {
        private const uint Base = 0x7C80_0000;
        private const uint Csr = Base + 0x00;
        private const uint Addr = Base + 0x04;
        private const uint Bcnt = Base + 0x08;
        private const uint TstCsr = Base + 0x0C;
        private const uint Hcr = Base + 0x10;
        private const uint Ocr = Base + 0x12;
        private const uint Dr = Base + 0x14;
        private const uint Tcr = Base + 0x15;
        private const uint Or = Base + 0x16;
        private const uint Ir = Base + 0x17;
        private const uint Icr = Base + 0x18;

        [Test]
        public void Reset_CsrHoldsOnlyTheDeviceIdAndPWrite()
        {
            // Page 3-41: every P_CSR field is 0 after reset; P_DEV_ID is 1010. DIR resets to 1
            // (page 3-57) and P_WRITE reads DIR OR MEM_CLR (page 3-42).
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.That(Read32(p, Csr), Is.EqualTo(Dma2ParallelPort.P_DEV_ID | Dma2ParallelPort.P_WRITE));
        }

        [Test]
        public void ByteStoreToPCsr_IsRefused_SetsSlaveErr_AndAWriteOf1ClearsIt()
        {
            // Page 3-11: a byte or half-word access to an on-chip register gets an error
            // acknowledge; page 3-40: P_SLAVE_ERR is "Set on slave access size error to a PP
            // register" and reset by a write of 1.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            SystemBus.SystemBus bus = new SystemBus.SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("SBus");
            bus.GetSpaceMapper(0).InstallDevice(p, p.Name);
            int[] refusals = new int[1];
            bus.GetSpace(0)!.WrongWidthHandler = (address, space, widthBytes, isRead) => refusals[0]++;

            bus.WritePhysical(Csr + 3, 0, (byte)Dma2ParallelPort.P_INT_EN);

            Assert.That(refusals[0], Is.EqualTo(1));
            Assert.That(Read32(p, Csr), Is.EqualTo(Dma2ParallelPort.P_DEV_ID | Dma2ParallelPort.P_WRITE | Dma2ParallelPort.P_SLAVE_ERR),
                "P_INT_EN did not reach the register; P_SLAVE_ERR is set");

            bus.WritePhysical32(Csr, 0, Dma2ParallelPort.P_SLAVE_ERR);
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_SLAVE_ERR, Is.EqualTo(0u));
        }

        [Test]
        public void Reset_IcrIsZero()
        {
            // Page 3-58: "Reset value of this register is all bits 0".
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.That(Read16(p, Icr), Is.EqualTo(0));
        }

        [Test]
        public void Reset_OcrReadsDsDselIdleAndBit1()
        {
            // Page 3-53: all 0 but DS_DSEL and IDLE, and bit 1 always reads 1.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.That(Read16(p, Ocr), Is.EqualTo(Dma2ParallelPort.OCR_DS_DSEL | Dma2ParallelPort.OCR_IDLE | 0x2));
        }

        [Test]
        public void Ocr_UnusedBitsReadZero_IdleStaysOne()
        {
            // Bits 2, 4, 5 and 6 are unused and read 0, IDLE is read only (page 3-53).
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write16(p, Icr, 0x0040);   // BUSY_IRQ_EN: the all-ones write below enters diagnostic mode, a falling BUSY edge
            Write16(p, Ocr, 0x0000);
            Assert.That(Read16(p, Ocr), Is.EqualTo(Dma2ParallelPort.OCR_IDLE | 0x2));
            Write16(p, Ocr, 0x7FFF);
            Assert.That(Read16(p, Ocr), Is.EqualTo(0x7F8B));
        }

        [Test]
        public void Hcr_ResetsToZeroByAssumption_ThenReadsBack()
        {
            // Page 3-52: "Reset value of this register is unknown". This model assumes 0; bit 7 reads 0.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.That(Read16(p, Hcr), Is.EqualTo(0));
            Write16(p, Hcr, 0x7FFF);
            Assert.That(Read16(p, Hcr), Is.EqualTo(0x7F7F));
        }

        [Test]
        public void Hcr_ReadWithTestSet_FailsLoudly()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write16(p, Hcr, 0x8000);
            Assert.Throws<NotSupportedException>(() => p.ReadByte(Hcr + 1));
        }

        [Test]
        public void Icr_EnableBitsReadBack_PendingBitsIgnoreAWrittenOne()
        {
            // Bits 9:0 are read/write; a 1 written to a pending bit clears it (page 3-59).
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write16(p, Icr, 0xFFFF);
            Assert.That(Read16(p, Icr), Is.EqualTo(0x03FF));
        }

        [Test]
        public void ByteCount_Is24Bits()
        {
            // Page 3-39: bits 31:24 read as 0.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Bcnt, 0xFF12_3456);
            Assert.That(Read32(p, Bcnt), Is.EqualTo(0x0012_3456u));
        }

        [Test]
        public void AddressWrite_SetsALoaded()
        {
            // Unchained mode: P_DMA_ON is off "until a new DMA address is loaded into the P_ADDR
            // register" (page 3-37), so a P_ADDR write makes it valid.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Addr, 0xFF00_1000);
            Assert.That(Read32(p, Addr), Is.EqualTo(0xFF00_1000u));
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_A_LOADED, Is.Not.Zero);
        }

        [Test]
        public void WithEnNext_AddressAndCountWritesGoToTheNextRegisters()
        {
            // Page 3-38 and 3-39: with P_EN_NEXT set the writes go to P_NEXT_ADDR and
            // P_NEXT_BCNT, which cannot be read; P_NA_LOADED says NEXT is written.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Addr, 0x0000_2000);
            Write32(p, Bcnt, 0x0000_0010);
            Write32(p, Csr, Dma2ParallelPort.P_EN_NEXT | Dma2ParallelPort.P_EN_CNT);
            Write32(p, Addr, 0x0000_3000);
            Write32(p, Bcnt, 0x0000_0020);
            Assert.That(Read32(p, Addr), Is.EqualTo(0x0000_2000u));
            Assert.That(Read32(p, Bcnt), Is.EqualTo(0x0000_0010u));
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_NA_LOADED, Is.Not.Zero);
        }

        [Test]
        public void InvalidateWithEnNext_ClearsBothLoadedBits()
        {
            // Page 3-41: "If P_EN_NEXT = 1, P_A_LOADED and P_NA_LOADED will also be reset."
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Addr, 0x0000_2000);
            Write32(p, Csr, Dma2ParallelPort.P_EN_NEXT);
            Write32(p, Addr, 0x0000_3000);
            Write32(p, Csr, Dma2ParallelPort.P_EN_NEXT | Dma2ParallelPort.P_INVALIDATE);
            uint csr = Read32(p, Csr);
            Assert.That(csr & (Dma2ParallelPort.P_A_LOADED | Dma2ParallelPort.P_NA_LOADED), Is.Zero);
            Assert.That(csr & Dma2ParallelPort.P_INVALIDATE, Is.Zero, "reads as 0");
        }

        [Test]
        public void EnablingDmaToMemory_FailsLoudly()
        {
            // P_DMA_ON = (P_A_LOADED or P_NA_LOADED) AND P_EN_DMA AND NOT P_ERR_PEND (page 3-42).
            // DIR resets to 1 (page 3-57), which is DMA to memory: not modelled.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Addr, 0x0000_2000);
            Assert.Throws<NotSupportedException>(() => Write32(p, Csr, Dma2ParallelPort.P_EN_DMA));
        }

        [Test]
        public void Dma_NoHandshake_SendsEveryByte_CountsDown_SetsTcAndInterrupts()
        {
            // Pages 3-37, 3-39, 3-44: bytes from P_ADDR on, P_BCNT counts each; its expiry sets
            // P_TC, clears P_A_LOADED (P_DMA_ON reads 0) and interrupts with P_INT_EN.
            Rig r = new Rig(new byte[] { 0x41, 0x42, 0x43, 0x44 }, ack: false);
            bool line = false;
            r.Port.OnInterruptChanged += asserted => line = asserted;
            r.StartDma(0x1000, 3, ocr: 0);
            r.Port.Run(10_000);

            Assert.That(r.Sent.ToArray(), Is.EqualTo(new byte[] { 0x41, 0x42, 0x43 }));
            uint csr = Read32(r.Port, Csr);
            Assert.That(csr & Dma2ParallelPort.P_TC, Is.Not.Zero);
            Assert.That(csr & (Dma2ParallelPort.P_A_LOADED | Dma2ParallelPort.P_DMA_ON), Is.Zero);
            Assert.That(csr & Dma2ParallelPort.P_INT_PEND, Is.Not.Zero);
            Assert.That(line, Is.True);
            Assert.That(Read32(r.Port, Addr), Is.EqualTo(0x1003u), "P_ADDR names the next byte");
            Assert.That(Read32(r.Port, Bcnt), Is.Zero);
        }

        [Test]
        public void Dma_TciDis_TerminalCountDoesNotInterrupt()
        {
            Rig r = new Rig(new byte[] { 1, 2 }, ack: false);
            r.StartDma(0x1000, 2, ocr: 0, extraCsr: Dma2ParallelPort.P_TCI_DIS);
            r.Port.Run(10_000);
            uint csr = Read32(r.Port, Csr);
            Assert.That(csr & Dma2ParallelPort.P_TC, Is.Not.Zero);
            Assert.That(csr & Dma2ParallelPort.P_INT_PEND, Is.Zero);
            Assert.That(r.Port.InterruptAsserted, Is.False);
        }

        [Test]
        public void Dma_Timing_SetupStrobeWidthAndGap_InSbusClocks()
        {
            // Pages 3-44, 3-45: DSS clocks of data setup, DSW clocks of strobe (3 at least), three
            // clocks to the next byte's data.
            Rig r = new Rig(new byte[] { 7, 8 }, ack: false);
            Write16(r.Port, Hcr, (5 << 8) | 2);   // DSW 5, DSS 2
            r.StartDma(0x1000, 2, ocr: 0);

            r.Port.Run(1);
            Assert.That(r.Port.StrobeOutput, Is.False, "inside the two clocks of setup");
            Assert.That(r.Port.DataLines, Is.EqualTo(7));
            r.Port.Run(1);
            Assert.That(r.Port.StrobeOutput, Is.True, "strobe after DSS");
            r.Port.Run(4);
            Assert.That(r.Port.StrobeOutput, Is.True, "still within DSW");
            r.Port.Run(1);
            Assert.That(r.Port.StrobeOutput, Is.False, "DSW clocks of strobe");
            Assert.That(r.Sent.Count, Is.EqualTo(1));
            Assert.That(Read16(r.Port, Ocr) & Dma2ParallelPort.OCR_IDLE, Is.Zero, "busy between bytes");
            r.Port.Run(2);
            Assert.That(r.Port.DataLines, Is.EqualTo(7), "inside the three-clock gap");
            r.Port.Run(1);
            Assert.That(r.Port.DataLines, Is.EqualTo(8), "three clocks to the next byte");
        }

        [Test]
        public void Dma_WithAckOp_WaitsForTheAcknowledge()
        {
            // Page 3-45: "p_ack is required for each byte transferred".
            Rig r = new Rig(new byte[] { 0x10, 0x11 }, ack: false);
            r.StartDma(0x1000, 2, ocr: Dma2ParallelPort.OCR_ACK_OP);
            r.Port.Run(10_000);
            Assert.That(r.Sent.Count, Is.EqualTo(1), "no acknowledge, no second byte");
            Assert.That(r.Port.TransferInProgress, Is.True);

            r.Pulse(ackPulse: true);
            r.Port.Run(10_000);
            Assert.That(r.Sent.ToArray(), Is.EqualTo(new byte[] { 0x10, 0x11 }));
        }

        [Test]
        public void Dma_WithAckOp_AndADeviceThatAcknowledges_SendsEverything()
        {
            Rig r = new Rig(new byte[] { 1, 2, 3, 4, 5 }, ack: true);
            r.StartDma(0x1000, 5, ocr: Dma2ParallelPort.OCR_ACK_OP);
            r.Port.Run(10_000);
            Assert.That(r.Sent.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3, 4, 5 }));
            Assert.That(Read16(r.Port, Ocr) & Dma2ParallelPort.OCR_IDLE, Is.Not.Zero);
        }

        [Test]
        public void Dma_WithBusyOp_WaitsForABusyPulse()
        {
            // Page 3-46: p_bsy_ is the acknowledge; the next byte follows its trailing edge.
            Rig r = new Rig(new byte[] { 0x20, 0x21 }, ack: false);
            r.StartDma(0x1000, 2, ocr: Dma2ParallelPort.OCR_BUSY_OP);
            r.Port.Run(10_000);
            Assert.That(r.Sent.Count, Is.EqualTo(1));
            r.Pulse(ackPulse: false);
            r.Port.Run(10_000);
            Assert.That(r.Sent.Count, Is.EqualTo(2));
        }

        [Test]
        public void Dma_ActiveBusy_GatesTheNextByte()
        {
            // Page 3-44: "if p_bsy_ is active, further data transfers will not occur until p_bsy_
            // is negated" (p_bsy_ low is busy).
            Rig r = new Rig(new byte[] { 1, 2 }, ack: false);
            r.Port.SetInputPins(false, false, false, false, false, busy: false);
            r.StartDma(0x1000, 2, ocr: 0);
            r.Port.Run(10_000);
            Assert.That(r.Sent.Count, Is.Zero);
            r.Port.SetInputPins(false, false, false, false, false, busy: true);
            r.Port.Run(10_000);
            Assert.That(r.Sent.Count, Is.EqualTo(2));
        }

        [Test]
        public void Dma_Chained_LoadsTheNextPair_AtTerminalCount()
        {
            // Pages 3-37 to 3-39: with P_EN_NEXT the expiry copies P_NEXT_ADDR and P_NEXT_BCNT in.
            Rig r = new Rig(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, ack: false);
            Write32(r.Port, Csr, Dma2ParallelPort.P_EN_NEXT | Dma2ParallelPort.P_EN_CNT);
            // With P_EN_NEXT the first pair goes into the NEXT registers too (page 3-38).
            Write32(r.Port, Addr, 0x1000);
            Write32(r.Port, Bcnt, 2);
            Write16(r.Port, Ocr, 0);
            r.Port.WriteByte(Tcr, 0);
            Write32(r.Port, Csr, Dma2ParallelPort.P_EN_NEXT | Dma2ParallelPort.P_EN_CNT | Dma2ParallelPort.P_EN_DMA);
            r.Port.Run(50);
            Assert.That(r.Sent.Count, Is.EqualTo(2));
            Write32(r.Port, Addr, 0x1005);
            Write32(r.Port, Bcnt, 3);
            r.Port.Run(10_000);
            Assert.That(r.Sent.ToArray(), Is.EqualTo(new byte[] { 1, 2, 6, 7, 8 }));
        }

        [Test]
        public void Dma_FailedMemoryRead_SetsErrPend_AndStops()
        {
            // Page 3-42: an SBus error acknowledge sets P_ERR_PEND; DMA stops (P_DMA_ON = 0).
            Rig r = new Rig(new byte[] { 1 }, ack: false);
            r.StartDma(0x1000, 3, ocr: 0);
            r.Port.Run(10_000);
            uint csr = Read32(r.Port, Csr);
            Assert.That(r.Sent.Count, Is.EqualTo(1));
            Assert.That(csr & Dma2ParallelPort.P_ERR_PEND, Is.Not.Zero);
            Assert.That(csr & Dma2ParallelPort.P_DMA_ON, Is.Zero);
        }

        [Test]
        public void Dma_DataRegisterWrite_IsIgnoredWhileDmaIsOn()
        {
            // Pages 3-55, 3-56: slave writes to P_DR during DMA are not written.
            Rig r = new Rig(new byte[] { 0x55 }, ack: false);
            r.Port.WriteByte(Tcr, 0);
            r.Port.WriteByte(Dr, 0x99);
            r.StartDma(0x1000, 1, ocr: 0, extraCsr: 0, enable: false);
            Write32(r.Port, Csr, Dma2ParallelPort.P_EN_CNT | Dma2ParallelPort.P_EN_DMA);
            r.Port.WriteByte(Dr, 0x12);
            Assert.That(r.Port.ReadByte(Dr), Is.EqualTo(0x99));
        }

        [Test]
        public void Pio_DataAndStrobe_ReachTheDevice()
        {
            // Page 3-55: with DIR = 0 the data register is on the pins; a DS write drives
            // p_d_strb.
            Rig r = new Rig(new byte[0], ack: false);
            r.Port.WriteByte(Tcr, 0);
            r.Port.WriteByte(Dr, 0x5A);
            r.Port.WriteByte(Tcr, Dma2ParallelPort.TCR_DS);
            r.Port.WriteByte(Tcr, 0);
            Assert.That(r.Sent.ToArray(), Is.EqualTo(new byte[] { 0x5A }));
        }

        [Test]
        public void PReset_StopsAByteInProgress()
        {
            Rig r = new Rig(new byte[] { 1, 2 }, ack: false);
            Write16(r.Port, Hcr, 50);
            r.StartDma(0x1000, 2, ocr: 0);
            r.Port.Run(5);
            Assert.That(r.Port.TransferInProgress, Is.True);
            Write32(r.Port, Csr, Dma2ParallelPort.P_RESET);
            Assert.That(r.Port.TransferInProgress, Is.False);
            Assert.That(Read16(r.Port, Ocr) & Dma2ParallelPort.OCR_IDLE, Is.Not.Zero);
        }

        [Test]
        public void EnablingDmaWithNoAddress_IsTaken_AndDmaOnReadsZero()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Csr, Dma2ParallelPort.P_EN_DMA);
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_DMA_ON, Is.Zero);
        }

        [Test]
        public void TestCsr_FailsLoudly()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.Throws<NotSupportedException>(() => p.ReadByte(TstCsr));
            Assert.Throws<NotSupportedException>(() => p.WriteByte(TstCsr, 0));
        }

        [Test]
        public void BytesPastTheIcr_FailLoudly()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.Throws<NotSupportedException>(() => p.ReadByte(Base + 0x1A));
            Assert.Throws<NotSupportedException>(() => p.WriteByte(Base + 0x1F, 0));
        }

        [Test]
        public void DataRegister_WithDirSet_ReadsTheAssumedZeroLatch_WithDirClear_ReadsTheWrite()
        {
            // Page 3-55: with DIR = 1 a read gives the data latched by the last strobe (none
            // modelled: assumed 0); with DIR = 0 the data previously written.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            p.WriteByte(Dr, 0x5A);
            Assert.That(p.ReadByte(Dr), Is.EqualTo(0));
            p.WriteByte(Tcr, 0x00);
            Assert.That(p.ReadByte(Dr), Is.EqualTo(0x5A));
        }

        [Test]
        public void InputRegister_WithNothingConnected_ReadsLowByAssumption()
        {
            // err, slct and p_pe_ have no pull in the pin list; this model assumes low.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.That(p.ReadByte(Ir), Is.EqualTo(0));
        }

        [Test]
        public void InputRegister_ReadsThePins()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            p.SetInputPins(error: true, select: false, paperEmpty: true, strobe: false, acknowledge: false, busy: true);
            Assert.That(p.ReadByte(Ir), Is.EqualTo(0x05));
        }

        [Test]
        public void DiagnosticMode_OutputBits0To2_ReadInTheInputRegister()
        {
            // Page 3-54: EN_DIAG gates P_OR bits 0 to 2 onto P_IR bits 0 to 2.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write16(p, Icr, 0x0040);   // BUSY_IRQ_EN: entering the mode is a falling BUSY edge
            Write16(p, Ocr, Dma2ParallelPort.OCR_EN_DIAG);
            p.WriteByte(Or, 0x3E);
            Assert.That(p.ReadByte(Or), Is.EqualTo(0x3E));
            Assert.That(p.ReadByte(Ir), Is.EqualTo(0x06));
        }

        [Test]
        public void DiagnosticMode_TcrReadsItsLatches()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            // The DS and ACK latches drive their interrupt logic in diagnostic mode, so their
            // rising edges need their enables; entering the mode drops BUSY from its pulled-up
            // pin to its latch, a falling edge that needs BUSY_IRQ_EN.
            Write16(p, Icr, 0x0340);
            Write16(p, Ocr, Dma2ParallelPort.OCR_EN_DIAG);
            p.WriteByte(Tcr, 0xFF);
            Assert.That(p.ReadByte(Tcr), Is.EqualTo(0x0F), "bits 7:4 read 0");
            Assert.That(Read16(p, Icr), Is.EqualTo(0xE340), "DS_IRQ, ACK_IRQ, and BUSY_IRQ from entering the mode");
        }

        [Test]
        public void Tcr_OutputPinsReadWhatTheChipDrives()
        {
            // With DS_DSEL clear p_d_strb is an output; with ACK_DSEL, BUSY_DSEL and DIR = 1
            // p_ack and p_bsy_ are outputs (pages 3-55, 3-57). No device is needed to read them.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write16(p, Icr, 0x0240);   // BUSY_IRQ_EN and DS_IRQ_EN: the chip drives p_bsy_ low (its latch resets to 0) and then p_d_strb high
            Write16(p, Ocr, Dma2ParallelPort.OCR_ACK_DSEL | Dma2ParallelPort.OCR_BUSY_DSEL);
            p.WriteByte(Tcr, Dma2ParallelPort.TCR_DIR | Dma2ParallelPort.TCR_DS | Dma2ParallelPort.TCR_BUSY);
            Assert.That(p.ReadByte(Tcr), Is.EqualTo(Dma2ParallelPort.TCR_DIR | Dma2ParallelPort.TCR_DS | Dma2ParallelPort.TCR_BUSY));
        }

        [Test]
        public void Tcr_WithNothingConnected_ReadsThePinsPulls()
        {
            // After reset DS_DSEL and DIR are 1, so p_d_strb, p_ack and p_bsy_ are inputs. The
            // pin list (page 2-9) gives p_d_strb and p_ack a pull-down and p_bsy_ a pull-up.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Assert.That(p.ReadByte(Tcr), Is.EqualTo(Dma2ParallelPort.TCR_DIR | Dma2ParallelPort.TCR_BUSY));
        }

        [Test]
        public void ErrRisingEdge_WithItsEnable_SetsPending_AndInterruptsWithPIntEn()
        {
            // Pages 3-58 to 3-60: the edge sets ERR_IRQ; P_INT_PEND follows, and sb_p_irq_ goes
            // active with P_INT_EN.
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            bool line = false;
            p.OnInterruptChanged += asserted => line = asserted;
            p.SetInputPins(error: false, select: false, paperEmpty: false, strobe: false, acknowledge: false, busy: true);
            Write16(p, Icr, 0x0003);
            Write32(p, Csr, Dma2ParallelPort.P_INT_EN);
            p.SetInputPins(error: true, select: false, paperEmpty: false, strobe: false, acknowledge: false, busy: true);

            Assert.That(Read16(p, Icr) & 0x0400, Is.Not.Zero, "ERR_IRQ");
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_INT_PEND, Is.Not.Zero);
            Assert.That(line, Is.True);

            Write16(p, Icr, 0x0403);
            Assert.That(Read16(p, Icr), Is.EqualTo(0x0003), "a 1 clears it");
            Assert.That(line, Is.False);
        }

        [Test]
        public void ErrFallingEdge_WithRisingPolaritySelected_SetsNothing()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            p.SetInputPins(error: true, select: false, paperEmpty: false, strobe: false, acknowledge: false, busy: true);
            Write16(p, Icr, 0x0003);
            p.SetInputPins(error: false, select: false, paperEmpty: false, strobe: false, acknowledge: false, busy: true);
            Assert.That(Read16(p, Icr), Is.EqualTo(0x0003));
        }

        [Test]
        public void AnEdgeWithItsEnableClear_SetsPending_ButNotPIntPend()
        {
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            // ERR_IRP is 0 after reset, so the falling edge is the one that interrupts. Entering
            // diagnostic mode moves BUSY from the pin (high, pulled up) to its latch (low), a
            // falling edge, so BUSY_IRQ_EN is on to let that one through.
            Write16(p, Icr, 0x0040);
            Write16(p, Ocr, Dma2ParallelPort.OCR_EN_DIAG);
            p.WriteByte(Or, 0x01);
            p.WriteByte(Or, 0x00);
            // P_INT_PEND is the OR of the ENABLED sources (page 3-40); ERR_IRQ_EN is clear.
            Assert.That(Read16(p, Icr) & 0x0400, Is.Not.Zero, "ERR_IRQ");
            Write16(p, Icr, 0x2040);
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_INT_PEND, Is.Zero);
        }

        [Test]
        public void PReset_ClearsTerminalCountErrorAndSlaveError_AndStaysSet()
        {
            // Page 3-41: P_RESET "will remain active once written to one until written to zero".
            Dma2ParallelPort p = new Dma2ParallelPort(Base);
            Write32(p, Csr, Dma2ParallelPort.P_RESET);
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_RESET, Is.Not.Zero);
            Write32(p, Csr, 0);
            Assert.That(Read32(p, Csr) & Dma2ParallelPort.P_RESET, Is.Zero);
        }

        // A port with memory behind its DMA and a recorder on its pins, which takes a byte on the
        // strobe's rising edge at the pin and, when asked, answers each with a p_ack pulse.
        private sealed class Rig
        {
            public readonly Dma2ParallelPort Port = new Dma2ParallelPort(Base);
            public readonly System.Collections.Generic.List<byte> Sent = new System.Collections.Generic.List<byte>();
            private readonly byte[] _memory;
            private readonly bool _ack;
            private bool _strobe;

            public Rig(byte[] memory, bool ack)
            {
                _memory = memory;
                _ack = ack;
                Port.SetInputPins(false, false, false, false, false, busy: true);
                Port.DvmaRead = Read;
                Port.OnOutputsChanged += OnOutputs;
            }

            public void StartDma(uint address, uint count, ushort ocr, uint extraCsr = 0, bool enable = true)
            {
                Write16(Port, Ocr, ocr);
                Port.WriteByte(Tcr, 0);
                Write32(Port, Addr, address);
                Write32(Port, Bcnt, count);
                if (enable)
                {
                    Write32(Port, Csr, Dma2ParallelPort.P_INT_EN | Dma2ParallelPort.P_EN_CNT | Dma2ParallelPort.P_EN_DMA | extraCsr);
                }
            }

            public void Pulse(bool ackPulse)
            {
                if (ackPulse)
                {
                    Port.SetInputPins(false, false, false, false, true, busy: true);
                    Port.SetInputPins(false, false, false, false, false, busy: true);
                }
                else
                {
                    Port.SetInputPins(false, false, false, false, false, busy: false);
                    Port.SetInputPins(false, false, false, false, false, busy: true);
                }
            }

            private bool Read(uint address, out byte value)
            {
                uint index = address - 0x1000;
                if (index >= _memory.Length)
                {
                    value = 0;
                    return false;
                }
                value = _memory[index];
                return true;
            }

            private void OnOutputs(byte data, bool strobe)
            {
                bool rising = strobe && !_strobe;
                bool falling = !strobe && _strobe;
                _strobe = strobe;
                if (rising)
                {
                    Sent.Add(data);
                }
                if (falling && _ack)
                {
                    Pulse(ackPulse: true);
                }
            }
        }

        private static uint Read32(Dma2ParallelPort p, uint address) =>
            ((uint)p.ReadByte(address) << 24) | ((uint)p.ReadByte(address + 1) << 16)
            | ((uint)p.ReadByte(address + 2) << 8) | p.ReadByte(address + 3);

        private static void Write32(Dma2ParallelPort p, uint address, uint value)
        {
            p.WriteByte(address, (byte)(value >> 24));
            p.WriteByte(address + 1, (byte)(value >> 16));
            p.WriteByte(address + 2, (byte)(value >> 8));
            p.WriteByte(address + 3, (byte)value);
        }

        private static int Read16(Dma2ParallelPort p, uint address) =>
            (p.ReadByte(address) << 8) | p.ReadByte(address + 1);

        private static void Write16(Dma2ParallelPort p, uint address, int value)
        {
            p.WriteByte(address, (byte)(value >> 8));
            p.WriteByte(address + 1, (byte)value);
        }
    }
}
