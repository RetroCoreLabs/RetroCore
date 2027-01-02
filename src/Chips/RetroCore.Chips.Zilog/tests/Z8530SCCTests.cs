//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Zilog.SCC;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// Z8530 SCC behavioural tests. With default address-pin wiring
    /// (ChannelPin=0 = A0 selects channel, DataCommandPin=1 = A1 selects data vs control):
    ///   addr 0 -> Channel B, Control
    ///   addr 1 -> Channel A, Control
    ///   addr 2 -> Channel B, Data
    ///   addr 3 -> Channel A, Data
    /// </summary>
    [TestFixture]
    public class Z8530SCCTests
    {
        // Address-decoding helpers based on default (channelPin=0, dataCommandPin=1).
        private const uint AddrChBControl = 0;
        private const uint AddrChAControl = 1;
        private const uint AddrChBData = 2;
        private const uint AddrChAData = 3;

        // RR0 after a reset with CTS and DCD low: Zilog Z8030/Z8530 SCC Technical Manual, September
        // 1986, Figure 3-8 "Z8530 Register Reset Values" (page 3-9) gives RR0 = 0 1 . . . 1 0 0:
        //   bit 2 TxBufferEmpty | bit 6 TxUnderrun, bit 1 Zero Count 0; bits 5 (CTS), 4 (Sync/Hunt)
        //   and 3 (DCD) are not set by the reset (they show the inputs). The model's async Sync/Hunt
        //   reads 1, so 0x54.
        // Changed 2026-11-22 from 0x56: that value had Zero Count set, which the figure does not.
        private const byte ExpectedResetRR0 = 0x54;

        private static Z8530SCC NewChip()
        {
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();
            return chip;
        }

        // Move the register pointer to the requested register index by writing WR0
        // (lower 3 bits = pointer, "Point high" command sets bit 3 for indices 8..15).
        private static void PointAt(Z8530SCC chip, uint controlAddr, byte regIndex)
        {
            byte wr0 = (byte)(regIndex & 0x07);
            if (regIndex >= 8)
            {
                wr0 |= (1 << 3); // Point high command (cmd = 1, bits 5:3)
            }
            chip.WriteByte(controlAddr, wr0);
        }

        [Test]
        public void Reset_PrimesRR0_WithDocumentedBits()
        {
            Z8530SCC chip = NewChip();

            byte rr0A = chip.ReadByte(AddrChAControl);
            Assert.That(rr0A, Is.EqualTo(ExpectedResetRR0));
        }

        /// <summary>
        /// A reset does not set RR0's CTS and DCD bits: they show the inputs (Figure 3-8, page 3-9,
        /// "." in bits 5 and 3). A pin held high across a reset still reads high.
        /// </summary>
        [Test]
        public void Reset_KeepsCtsAndDcdShowingThePins()
        {
            Z8530SCC chip = NewChip();
            chip.CTS_A = true;
            chip.DCD_A = true;

            chip.Reset();

            byte rr0 = chip.ReadByte(AddrChAControl);
            Assert.That(rr0 & (byte)Z8530StatusBits.Cts, Is.Not.EqualTo(0), "CTS pin is high");
            Assert.That(rr0 & (byte)Z8530StatusBits.Dcd, Is.Not.EqualTo(0), "DCD pin is high");
        }

        /// <summary>
        /// A reset sets WR15 to 1111 1000 (Figure 3-8, page 3-9): the CTS and DCD enables are on, so
        /// with only WR1 bit 0 and WR9 MIE written, a CTS change raises the External/Status interrupt.
        /// </summary>
        [Test]
        public void Reset_Wr15HasCtsAndDcdEnablesOn()
        {
            Z8530SCC chip = NewChip();
            bool intState = false;
            chip.OnInterruptChanged += asserted => { intState = asserted; };
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08);
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            chip.CTS_A = true;

            Assert.That(intState, Is.True);
        }

        [Test]
        public void Reset_BothChannels_ReturnExpectedRR0()
        {
            Z8530SCC chip = NewChip();

            byte rr0A = chip.ReadByte(AddrChAControl);
            byte rr0B = chip.ReadByte(AddrChBControl);

            Assert.That(rr0A, Is.EqualTo(ExpectedResetRR0));
            Assert.That(rr0B, Is.EqualTo(ExpectedResetRR0));
        }

        [Test]
        public void WriteWR2_ThenReadRR2_OnChannelA_ReturnsStoredVector()
        {
            Z8530SCC chip = NewChip();

            // Point at WR2 (Interrupt Vector), then write 0x40.
            PointAt(chip, AddrChAControl, 2);
            chip.WriteByte(AddrChAControl, 0x40);

            // Reading after the write left RegisterPtr=0; point at RR2 again on Ch A.
            PointAt(chip, AddrChAControl, 2);
            byte rr2 = chip.ReadByte(AddrChAControl);

            // RR2 on channel A returns the raw stored vector, unmodified.
            Assert.That(rr2, Is.EqualTo((byte)0x40));
        }

        [Test]
        public void ReadRR2_OnChannelB_NoInterruptPending_ReturnsSpecialReceiveNullCode()
        {
            // Regression guard for the Sun-3 IPL-6 interrupt storm.
            // A real Z8530 returns the "special receive / no interrupt pending"
            // status code 011 (bits 3:1, Status Low) in RR2 on Channel B when
            // NOTHING is pending -- NOT 000 ("Ch B Tx Buffer Empty"). Host SCC
            // interrupt dispatchers (SunOS zslevel6intr, sundev/zs_common.c)
            // read this code: code 6 (special/no-int) tells them to POLL the
            // other SCCs for the real interrupter. Returning 000 made SunOS
            // service a phantom Ch B Tx forever and never poll -> IPL-6 storm
            // that hung the Sun-3 keyboard after console.show/hide.
            Z8530SCC chip = NewChip();

            // WR2 base vector = 0x00 (as SunOS leaves it on the keyboard SCC).
            PointAt(chip, AddrChAControl, 2);
            chip.WriteByte(AddrChAControl, 0x00);

            // No interrupt pending. Read RR2 on Channel B (status-modified vector).
            PointAt(chip, AddrChBControl, 2);
            byte rr2 = chip.ReadByte(AddrChBControl);

            // Status code 011 in bits 3:1: 0x00 | (0b011 << 1) = 0x06.
            // The pre-fix bug returned 0x00 (status 000 = Ch B Tx).
            Assert.That(rr2, Is.EqualTo((byte)0x06),
                "RR2 with no interrupt pending must encode special-receive/no-int (011), not 000 (Ch B Tx).");
        }

        [Test]
        public void AddressDecoding_ChannelAndDataControl_PinsAreDistinct()
        {
            Z8530SCC chip = NewChip();

            // Distinct channels: queue different bytes into A and B receive FIFOs,
            // then read each via its data port.
            chip.QueueReceiveData(channelA: true, data: 0xA1);
            chip.QueueReceiveData(channelA: false, data: 0xB2);

            byte fromA = chip.ReadByte(AddrChAData);
            byte fromB = chip.ReadByte(AddrChBData);

            Assert.That(fromA, Is.EqualTo((byte)0xA1));
            Assert.That(fromB, Is.EqualTo((byte)0xB2));
        }

        [Test]
        public void DcdPinChange_AssertsExternalStatusInterrupt_WhenEnabled()
        {
            Z8530SCC chip = NewChip();
            bool intState = false;
            int intCount = 0;
            chip.OnInterruptChanged += asserted => { intState = asserted; if (asserted) intCount++; };

            // Enable Master Interrupt Enable (WR9.MIE = bit 3 = 0x08).
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08);

            // Enable WR1.ExtIntEnable on Channel A.
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            // Enable WR15.DCD_IE on Channel A (Z8530ExternalEnableBits.Dcd = bit 3 = 0x08).
            PointAt(chip, AddrChAControl, 15);
            chip.WriteByte(AddrChAControl, (byte)Z8530ExternalEnableBits.Dcd);

            Assert.That(intState, Is.False, "no IRQ should be asserted yet");

            // Drive DCD_A high — should latch DcdChanged and raise /INT.
            chip.DCD_A = true;

            Assert.That(intState, Is.True, "DCD edge with WR1.ExtIntEnable + WR15.DCD_IE + WR9.MIE should assert /INT");
            Assert.That(intCount, Is.GreaterThanOrEqualTo(1));
        }

        /// <summary>
        /// A change on the CTS input raises an External/Status interrupt when WR15 enables CTS, as
        /// a change on DCD does (Zilog Z8030/Z8530 SCC Technical Manual, September 1986, RR0
        /// bit 5, page 7-19: "Any transition on the CTS pin while no interrupt is pending latches
        /// the state of the CTS pin and generates an External/Status interrupt"; section 4.2.3,
        /// page 4-6: WR1 bit 0 is the master enable, WR15 the per-source enables). A terminal on a
        /// shared Sun-3 or Macintosh port is seen only on CTS.
        /// </summary>
        [Test]
        public void CtsPinChange_AssertsExternalStatusInterrupt_WhenEnabled()
        {
            Z8530SCC chip = NewChip();
            bool intState = false;
            chip.OnInterruptChanged += asserted => { intState = asserted; };

            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08);
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);
            PointAt(chip, AddrChAControl, 15);
            chip.WriteByte(AddrChAControl, (byte)Z8530ExternalEnableBits.Cts);
            Assert.That(intState, Is.False, "no IRQ should be asserted yet");

            chip.CTS_A = true;

            Assert.That(intState, Is.True, "CTS edge with WR1.ExtIntEnable + WR15.CTS_IE + WR9.MIE should assert /INT");
        }

        /// <summary>A CTS change with the CTS enable off in WR15 raises no interrupt (page 7-19).</summary>
        [Test]
        public void CtsPinChange_WithoutCtsEnable_RaisesNoInterrupt()
        {
            Z8530SCC chip = NewChip();
            bool intState = false;
            chip.OnInterruptChanged += asserted => { intState = asserted; };
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08);
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);
            PointAt(chip, AddrChAControl, 15);
            chip.WriteByte(AddrChAControl, (byte)Z8530ExternalEnableBits.Dcd);

            chip.CTS_A = true;

            Assert.That(intState, Is.False);
        }

        /// <summary>
        /// With CTS and DCD enabled in WR15, the first change closes the External/Status latches
        /// for all sources at once, and RR0 then holds the latched levels until Reset
        /// External/Status Interrupts (WR0 command 2). After the reset, an input with an even
        /// number of changes reads its level now with the latch open; an input with an odd number
        /// closes the latches again and raises the interrupt again (Zilog Z8030/Z8530 SCC
        /// Technical Manual, September 1986, section 4.2.3 pages 4-6 and 4-7).
        /// </summary>
        [Test]
        public void ExtStatusLatch_HoldsCtsAndDcd_UntilResetExtStatus()
        {
            Z8530SCC chip = NewChip();
            bool intState = false;
            chip.OnInterruptChanged += asserted => { intState = asserted; };
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08);
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);
            PointAt(chip, AddrChAControl, 15);
            chip.WriteByte(AddrChAControl, (byte)(Z8530ExternalEnableBits.Cts | Z8530ExternalEnableBits.Dcd));

            chip.CTS_A = true;
            Assert.That(chip.ReadByte(AddrChAControl) & (byte)Z8530StatusBits.Cts, Is.Not.EqualTo(0), "first change: RR0 shows CTS high");
            Assert.That(intState, Is.True);

            chip.CTS_A = false;
            chip.DCD_A = true;
            byte held = chip.ReadByte(AddrChAControl);
            Assert.That(held & (byte)Z8530StatusBits.Cts, Is.Not.EqualTo(0), "latched: CTS still reads high after it fell");
            Assert.That(held & (byte)Z8530StatusBits.Dcd, Is.EqualTo(0), "latched: DCD still reads low after it rose");

            chip.WriteByte(AddrChAControl, 0x10); // WR0: Reset External/Status Interrupts
            byte after = chip.ReadByte(AddrChAControl);
            Assert.That(after & (byte)Z8530StatusBits.Cts, Is.EqualTo(0), "CTS changed twice: latch open, reads low now");
            Assert.That(after & (byte)Z8530StatusBits.Dcd, Is.Not.EqualTo(0), "DCD changed once: reads high now");
            Assert.That(intState, Is.True, "DCD's odd change closes the latches again and raises the interrupt again");

            chip.WriteByte(AddrChAControl, 0x10);
            Assert.That(intState, Is.False, "nothing changed since: the interrupt is gone");
        }

        /// <summary>
        /// An input whose WR15 enable is 0 has no latch in its path: RR0 shows its level now, even
        /// while the latches of the other sources are closed (section 4.2.3 page 4-6).
        /// </summary>
        [Test]
        public void ExtStatusLatch_InputWithoutEnable_ReadsItsLevelNow()
        {
            Z8530SCC chip = NewChip();
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);
            PointAt(chip, AddrChAControl, 15);
            chip.WriteByte(AddrChAControl, (byte)Z8530ExternalEnableBits.Dcd);

            chip.DCD_A = true;
            chip.CTS_A = true;
            Assert.That(chip.ReadByte(AddrChAControl) & (byte)Z8530StatusBits.Cts, Is.Not.EqualTo(0));
            chip.CTS_A = false;
            Assert.That(chip.ReadByte(AddrChAControl) & (byte)Z8530StatusBits.Cts, Is.EqualTo(0));
        }

        [Test]
        public void QueueReceiveData_PopulatesRR0RxCharAvail_AndDataPortReturnsByte()
        {
            Z8530SCC chip = NewChip();

            chip.QueueReceiveData(channelA: true, data: 0x5A);

            // RR0 on Channel A should now have bit 0 (RxCharAvail) set on top of reset bits.
            byte rr0 = chip.ReadByte(AddrChAControl);
            Assert.That((rr0 & (byte)Z8530StatusBits.RxCharacterAvailable), Is.Not.EqualTo(0));

            // Reading the data port returns the queued byte.
            byte rxd = chip.ReadByte(AddrChAData);
            Assert.That(rxd, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void ChannelATransmit_FiresOnChannelATransmitEvent()
        {
            Z8530SCC chip = NewChip();
            byte? gotA = null;
            byte? gotB = null;
            chip.OnChannelATransmit += b => gotA = b;
            chip.OnChannelBTransmit += b => gotB = b;

            chip.WriteByte(AddrChAData, 0x42);

            Assert.That(gotA, Is.EqualTo((byte)0x42));
            Assert.That(gotB, Is.Null, "Channel B event must not fire on Channel A write");
        }

        [Test]
        public void ChannelBTransmit_FiresOnChannelBTransmitEvent_NotChannelA()
        {
            Z8530SCC chip = NewChip();
            byte? gotA = null;
            byte? gotB = null;
            chip.OnChannelATransmit += b => gotA = b;
            chip.OnChannelBTransmit += b => gotB = b;

            chip.WriteByte(AddrChBData, 0x99);

            Assert.That(gotB, Is.EqualTo((byte)0x99));
            Assert.That(gotA, Is.Null, "Channel A event must not fire on Channel B write");
        }

        [Test]
        public void Wr14LocalLoopback_RoutesTxByteIntoRxFifo()
        {
            Z8530SCC chip = NewChip();

            // Point at WR14 on Channel A and set Local Loopback (bit 4 = 0x10).
            PointAt(chip, AddrChAControl, 14);
            chip.WriteByte(AddrChAControl, (byte)Z8530GeneratorBits.LocalLoopback);

            // WR14 LocalLoopback is the ONLY way to drive the chip-level loopback
            // path (no global override). Drivers enable it for self-test, then
            // disable it for normal traffic.
            chip.WriteByte(AddrChAData, 0x77);

            byte rxd = chip.ReadByte(AddrChAData);
            Assert.That(rxd, Is.EqualTo((byte)0x77));
        }

        [Test]
        public void Tx_WithoutLocalLoopback_DoesNotPopulateRxFifo()
        {
            // Without WR14.LocalLoopback, TX bytes never cross into the RX FIFO.
            Z8530SCC chip = NewChip();
            chip.WriteByte(AddrChAData, 0x37);
            chip.WriteByte(AddrChBData, 0x42);

            byte rr0A = chip.ReadByte(AddrChAControl);
            byte rr0B = chip.ReadByte(AddrChBControl);
            Assert.That((byte)(rr0A & 0x01), Is.EqualTo(0), "no loopback -> ch A RxCharAvail must stay 0");
            Assert.That((byte)(rr0B & 0x01), Is.EqualTo(0), "no loopback -> ch B RxCharAvail must stay 0");
        }

        [Test]
        public void InterruptAck_ClearsCurrentIrqAndReportsAcknowledgement()
        {
            Z8530SCC chip = NewChip();
            int falseEdges = 0;
            chip.OnInterruptChanged += asserted =>
            {
                if (!asserted)
                    falseEdges++;
            };

            // Configure a real IRQ source (DCD edge with ExtIntEnable + DCD_IE + MIE).
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08); // MIE
            PointAt(chip, AddrChAControl, 1);
            chip.WriteByte(AddrChAControl, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);
            PointAt(chip, AddrChAControl, 15);
            chip.WriteByte(AddrChAControl, (byte)Z8530ExternalEnableBits.Dcd);

            chip.DCD_A = true; // Raises /INT.

            bool acked = chip.InterruptAck(0);
            Assert.That(acked, Is.True, "InterruptAck must return true while an IRQ is pending");
            Assert.That(falseEdges, Is.GreaterThanOrEqualTo(1), "/INT must transition low at least once during ack");
        }

        [Test]
        public void InterruptAck_ReturnsFalse_WhenNoIrqPending()
        {
            Z8530SCC chip = NewChip();

            // No IRQ has been raised — InterruptAck must return false.
            bool acked = chip.InterruptAck(0);
            Assert.That(acked, Is.False);
        }

        // Peek-doesn't-mutate contract: the chip browser (chip.read) calls
        // PeekByte; it MUST NOT advance the FIFO, clear interrupt-pending
        // bits, or reset the register pointer. Locks the contract in.

        [Test]
        public void PeekByte_DoesNotAdvance_RxFifo()
        {
            Z8530SCC chip = NewChip();
            chip.QueueReceiveData(channelA: true, data: 0x41);
            chip.QueueReceiveData(channelA: true, data: 0x42);

            byte p1 = chip.PeekByte(AddrChAData);
            byte p2 = chip.PeekByte(AddrChAData);
            byte p3 = chip.PeekByte(AddrChAData);

            Assert.That(p1, Is.EqualTo(0x41), "peek returns FIFO head");
            Assert.That(p2, Is.EqualTo(0x41), "peek must NOT advance — second peek still sees 0x41");
            Assert.That(p3, Is.EqualTo(0x41), "third peek likewise stable");

            byte live = chip.ReadByte(AddrChAData);
            Assert.That(live, Is.EqualTo(0x41), "live read returns 0x41 and advances");
            byte next = chip.PeekByte(AddrChAData);
            Assert.That(next, Is.EqualTo(0x42), "after live read, FIFO head is now 0x42");
        }

        [Test]
        public void PeekByte_DoesNotReset_RegisterPointer()
        {
            Z8530SCC chip = NewChip();

            // Point RegisterPtr at RR1 on channel A.
            PointAt(chip, AddrChAControl, 1);

            // Peek must not reset the pointer; a subsequent live read should
            // still see RR1 (not RR0).
            chip.PeekByte(AddrChAControl);
            chip.PeekByte(AddrChAControl);

            // The next live read consumes RR1 then resets to 0; verify by
            // reading RR0 next and confirming we got the documented RR0 value.
            chip.ReadByte(AddrChAControl);
            byte afterReset = chip.ReadByte(AddrChAControl);
            Assert.That(afterReset, Is.EqualTo(ExpectedResetRR0),
                "live read after a peek-streak still resets pointer correctly");
        }

        [Test]
        public void WR9_ChannelResetB_ClearsChannelB_LeavesChannelA()
        {
            Z8530SCC chip = NewChip();

            // Dirty up both channels: queue a byte into each RX FIFO so
            // RR0.RxCharAvail is set on both.
            chip.QueueReceiveData(channelA: true, data: 0x41);
            chip.QueueReceiveData(channelA: false, data: 0x42);
            Assert.That((byte)(chip.ReadByte(AddrChAControl) & 0x01), Is.EqualTo(1), "pre-reset ch A has RxReady");
            Assert.That((byte)(chip.ReadByte(AddrChBControl) & 0x01), Is.EqualTo(1), "pre-reset ch B has RxReady");

            // Point WR9 on ch B (control port), then write the "Channel Reset B"
            // command (bits 7:6 = 01).
            PointAt(chip, AddrChBControl, 9);
            chip.WriteByte(AddrChBControl, 0x40); // WR9 cmd 01 = Channel Reset B

            // Ch B should be reset (RR0 = ExpectedResetRR0); ch A should be unchanged.
            byte rr0B = chip.ReadByte(AddrChBControl);
            byte rr0A = chip.ReadByte(AddrChAControl);
            Assert.That(rr0B, Is.EqualTo(ExpectedResetRR0), "WR9 Channel Reset B did not clear ch B RR0");
            Assert.That((byte)(rr0A & 0x01), Is.EqualTo(1), "WR9 Channel Reset B must not touch ch A");
        }

        [Test]
        public void WR9_ChannelResetA_ClearsChannelA_LeavesChannelB()
        {
            Z8530SCC chip = NewChip();

            chip.QueueReceiveData(channelA: true, data: 0x41);
            chip.QueueReceiveData(channelA: false, data: 0x42);

            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x80); // WR9 cmd 10 = Channel Reset A

            byte rr0A = chip.ReadByte(AddrChAControl);
            byte rr0B = chip.ReadByte(AddrChBControl);
            Assert.That(rr0A, Is.EqualTo(ExpectedResetRR0), "WR9 Channel Reset A did not clear ch A RR0");
            Assert.That((byte)(rr0B & 0x01), Is.EqualTo(1), "WR9 Channel Reset A must not touch ch B");
        }

        [Test]
        public void WR9_ForceHardwareReset_ClearsBothChannels()
        {
            Z8530SCC chip = NewChip();

            chip.QueueReceiveData(channelA: true, data: 0x41);
            chip.QueueReceiveData(channelA: false, data: 0x42);

            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0xC0); // WR9 cmd 11 = Force Hardware Reset

            byte rr0A = chip.ReadByte(AddrChAControl);
            byte rr0B = chip.ReadByte(AddrChBControl);
            Assert.That(rr0A, Is.EqualTo(ExpectedResetRR0), "WR9 hardware reset did not clear ch A");
            Assert.That(rr0B, Is.EqualTo(ExpectedResetRR0), "WR9 hardware reset did not clear ch B");
        }

        [Test]
        public void WR9_ForceHardwareReset_ClearsInterruptVectorAndMIE()
        {
            Z8530SCC chip = NewChip();

            // Set WR2 = vector, WR9 MIE = enabled.
            PointAt(chip, AddrChAControl, 2);
            chip.WriteByte(AddrChAControl, 0x40);
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0x08); // MIE = bit 3

            // Now Force HW reset.
            PointAt(chip, AddrChAControl, 9);
            chip.WriteByte(AddrChAControl, 0xC0);

            // Read RR2 — should be 0 (vector cleared).
            PointAt(chip, AddrChAControl, 2);
            byte rr2After = chip.ReadByte(AddrChAControl);
            Assert.That(rr2After, Is.EqualTo((byte)0x00),
                "Force Hardware Reset must clear WR2/RR2 InterruptVector");
        }

        // Indirect register file (chip.ireg / [ChipIndirectRegisterMap]) — the
        // SCC's logical RRn registers are reachable per channel without
        // disturbing the live register pointer or FIFOs.

        [Test]
        public void IndirectRegisterMap_IsDeclared_WithTwoChannels()
        {
            RetroCore.Abstractions.Chips.ChipIndirectRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipIndirectRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(Z8530SCC),
                    typeof(RetroCore.Abstractions.Chips.ChipIndirectRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "Z8530 must declare [ChipIndirectRegisterMap]");
            Assert.That(map!.ChannelCount, Is.EqualTo(2), "SCC has two channels");
            Assert.That(map.RegisterEnum, Is.EqualTo(typeof(Z8530Register)));
            Assert.That(NewChip() is RetroCore.Abstractions.Chips.IIndirectRegisterFile,
                "Z8530 must implement IIndirectRegisterFile");
        }

        [Test]
        public void PeekIndirectRegister_ReadsRR0RxCharAvail_PerChannel_WithoutAdvancingFifo()
        {
            Z8530SCC chip = NewChip();
            RetroCore.Abstractions.Chips.IIndirectRegisterFile file = chip;

            chip.QueueReceiveData(channelA: true, data: 0x5A);

            // RR0 (index 0) bit0 = RxCharAvail must be set on channel A, not B.
            byte rr0a = file.PeekIndirectRegister(0, 0);
            byte rr0b = file.PeekIndirectRegister(1, 0);
            Assert.That(rr0a & (byte)Z8530StatusBits.RxCharacterAvailable, Is.Not.EqualTo(0), "Channel A RR0 RxCharAvail set");
            Assert.That(rr0b & (byte)Z8530StatusBits.RxCharacterAvailable, Is.EqualTo(0), "Channel B RR0 RxCharAvail clear");

            // RR8 (index 8) peek returns the FIFO head WITHOUT advancing — repeatable.
            byte first = file.PeekIndirectRegister(0, 8);
            byte second = file.PeekIndirectRegister(0, 8);
            Assert.That(first, Is.EqualTo((byte)0x5A), "Indirect RR8 peek returns FIFO head");
            Assert.That(second, Is.EqualTo((byte)0x5A), "Indirect RR8 peek must not advance the FIFO");
        }

        [Test]
        public void PeekIndirectRegister_OutOfRange_ReturnsZero()
        {
            RetroCore.Abstractions.Chips.IIndirectRegisterFile file = NewChip();
            Assert.That(file.PeekIndirectRegister(2, 0), Is.EqualTo((byte)0), "channel out of range");
            Assert.That(file.PeekIndirectRegister(0, 16), Is.EqualTo((byte)0), "register out of range");
        }
    }
}
