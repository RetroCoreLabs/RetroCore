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
    /// Z8530 SCC register-pointer, status-register, interrupt-logic, baud-rate and
    /// Mac IIci pin-ordering tests. These complement <see cref="Z8530SCCTests"/>
    /// (which covers reset state, basic decode, WR14 loopback, WR9 resets, the
    /// indirect-register file and peek contracts) by drilling into:
    ///
    ///   1. The WR0 register-pointer mechanism (lower 3 bits select RR/WR for the
    ///      NEXT access; "Point High" cmd 1 sets bit 3 for indices 8..15; every
    ///      live read/write auto-resets the pointer back to 0).
    ///   2. The CRITICAL Mac-POST local-loopback (WR14 bit 4) round-trip — the ROM
    ///      serial self-test writes a FE..00 ramp out TxD and reads it straight back
    ///      from RxD/RR8.
    ///   3. The IIci pin ordering (channelPin=1 / dataCommandPin=2) address decode.
    ///   4. RR0 status bits (Tx Buffer Empty, Rx Char Available), the WR1/WR9
    ///      interrupt enable logic, RR3 interrupt-pending bits, the RR2 vector
    ///      handshake (channel A raw, channel B status-modified) and interrupt ack.
    ///   5. Baud-rate generator WR12/WR13 time-constant readback (RR12/RR13).
    ///
    /// What the chip has to do is taken from the Zilog Z8530 product specification (PS0117) and the
    /// Zilog Z8030/Z8530 SCC Technical Manual, September 1986.
    /// </summary>
    [TestFixture]
    public class Z8530SCCRegisterAndInterruptTests
    {
        // ── Default address-pin wiring (channelPin=0 = A0, dataCommandPin=1 = A1) ──
        //   addr 0 -> Channel B, Control
        //   addr 1 -> Channel A, Control
        //   addr 2 -> Channel B, Data
        //   addr 3 -> Channel A, Data
        private const uint AddrChBControl = 0;
        private const uint AddrChAControl = 1;
        private const uint AddrChBData = 2;
        private const uint AddrChAData = 3;

        // RR0 after a reset with CTS and DCD low: Zilog Z8030/Z8530 SCC Technical Manual, September
        // 1986, Figure 3-8 (page 3-9): bit 2 TxBufferEmpty | bit 6 TxUnderrun, Zero Count 0, and the
        // model's async Sync/Hunt reads 1 = 0x54.
        // Changed 2026-11-22 from 0x56: that value had Zero Count set, which the figure does not.
        private const byte ExpectedResetRR0 = 0x54;

        // WR9 master-interrupt-control bits used throughout the interrupt tests.
        private const byte WR9_MIE = 0x08;        // bit 3 Master Interrupt Enable
        private const byte WR9_StatusHigh = 0x10; // bit 4 Status High/Low select

        // WR1 bits 4 and 3 = 10: an interrupt on all receive characters or special condition.
        private const byte WR1_RxIntOnAllChars = 0x10;

        private static Z8530SCC NewChip()
        {
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();
            return chip;
        }

        // Move the register pointer to the requested register index by writing WR0
        // (lower 3 bits = pointer, "Point High" command sets bit 3 for indices 8..15).
        private static void PointAt(Z8530SCC chip, uint controlAddr, byte regIndex)
        {
            byte wr0 = (byte)(regIndex & 0x07);
            if (regIndex >= 8)
            {
                wr0 |= (1 << 3); // Point High command (cmd = 1, bits 5:3)
            }
            chip.WriteByte(controlAddr, wr0);
        }

        // Write a value to register regIndex on the given channel's control port.
        private static void WriteReg(Z8530SCC chip, uint controlAddr, byte regIndex, byte value)
        {
            PointAt(chip, controlAddr, regIndex);
            chip.WriteByte(controlAddr, value);
        }

        // Read register regIndex on the given channel's control port (live, side-effecting).
        private static byte ReadReg(Z8530SCC chip, uint controlAddr, byte regIndex)
        {
            PointAt(chip, controlAddr, regIndex);
            return chip.ReadByte(controlAddr);
        }

        // Channel A in asynchronous mode (WR4: one stop bit), receiver on (WR3 bit 0), External/Status
        // interrupts on (WR1 bit 0), the break enable of WR15 as given, master enable (WR9 bit 3).
        private static Z8530SCC NewChipForBreak(byte wr15)
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 4, 0x44);
            WriteReg(chip, AddrChAControl, 3, 0xC1);
            WriteReg(chip, AddrChAControl, 15, wr15);
            WriteReg(chip, AddrChAControl, 1, 0x01);
            WriteReg(chip, AddrChAControl, 9, 0x08);
            chip.WriteByte(AddrChAControl, 0x10);
            return chip;
        }

        private const byte Rr0Break = 0x80;
        private const byte Rr0RxAvailable = 0x01;
        private const byte Rr3ChannelAExt = 0x08;

        // SCC Technical Manual, September 1986, pages 4-6, 5-1 and 7-18.
        [Test]
        public void ABreak_SetsRr0Bit7WhileItLasts_AndLeavesOneNullCharacter()
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x80);

            chip.SetReceiveBreak(channelA: true, active: true);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & (Rr0Break | Rr0RxAvailable), Is.EqualTo(Rr0Break));
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Not.Zero, "the start interrupts");
            chip.WriteByte(AddrChAControl, 0x10);
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Zero);

            chip.SetReceiveBreak(channelA: true, active: false);
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Not.Zero, "the end interrupts");
            Assert.That(ReadReg(chip, AddrChAControl, 0) & (Rr0Break | Rr0RxAvailable), Is.EqualTo(Rr0RxAvailable));
            Assert.That(chip.ReadByte(AddrChAData), Is.Zero);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0RxAvailable, Is.Zero, "one character only");
        }

        // Page 4-6: both changes "are guaranteed to cause the latches to close, even if another
        // External/Status interrupt is pending", so an end that comes before the start was served
        // is seen after the next Reset External/Status Interrupts.
        [Test]
        public void ABreakThatEndsBeforeItIsServed_InterruptsTwice()
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x80);

            chip.SetReceiveBreak(channelA: true, active: true);
            chip.SetReceiveBreak(channelA: true, active: false);

            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0Break, Is.EqualTo(Rr0Break), "the start is held");
            chip.WriteByte(AddrChAControl, 0x10);
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Not.Zero, "the end interrupts");
            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0Break, Is.Zero);
            chip.WriteByte(AddrChAControl, 0x10);
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Zero);
        }

        [Test]
        public void ABreakWithItsEnableOff_ShowsInRr0_ButDoesNotInterrupt()
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x00);

            chip.SetReceiveBreak(channelA: true, active: true);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0Break, Is.EqualTo(Rr0Break));
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Zero);
        }

        [TestCase((byte)3, (byte)0xC0, TestName = "ABreak_IsNotSeen_WithTheReceiverOff")]
        [TestCase((byte)4, (byte)0x00, TestName = "ABreak_IsNotSeen_InSynchronousMode")]
        public void ABreak_IsNotSeen(byte register, byte value)
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x80);
            WriteReg(chip, AddrChAControl, register, value);

            chip.SetReceiveBreak(channelA: true, active: true);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0Break, Is.Zero);
            Assert.That(ReadReg(chip, AddrChAControl, 3) & Rr3ChannelAExt, Is.Zero);
            chip.SetReceiveBreak(channelA: true, active: false);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & (Rr0Break | Rr0RxAvailable), Is.Zero);
        }

        // What SunOS 4.1.4 sets for its mouse: WR3 0xC1, WR4 0x44, WR11 0x50, WR14 0x03; the time
        // constant is 0x0E for 9600, 0x1E for 4800 and 0x7E for 1200 bits per second.
        // 0x87 at 1200, one line bit being 8 or 4 receiver bits. At 9600: 8 at 0 and 24 at 1 give start,
        // 00000001 and stop, so 0x80; then 32 at 0 are a break. At 4800: 4 at 0 and 12 at 1 give start,
        // 0001 1111 and stop, so 0xF8; then 16 at 0 are a break. A break leaves a null character.
        [TestCase((byte)0x7E, new byte[] { 0x87 }, false, TestName = "ReceiveCharacter_AtTheSameSpeed")]
        [TestCase((byte)0x0E, new byte[] { 0x80, 0x00 }, true, TestName = "ReceiveCharacter_OfAReceiverEightTimesAsFast")]
        [TestCase((byte)0x1E, new byte[] { 0xF8, 0x00 }, true, TestName = "ReceiveCharacter_OfAReceiverFourTimesAsFast")]
        public void ReceiveCharacter_ReadsTheLineAtTheReceiversSpeed(byte timeConstant, byte[] expected, bool isBreak)
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x80);
            WriteReg(chip, AddrChAControl, 11, 0x50);
            WriteReg(chip, AddrChAControl, 12, timeConstant);
            WriteReg(chip, AddrChAControl, 14, 0x03);

            chip.ReceiveCharacter(channelA: true, 0x87, 1200);

            Assert.That((ReadReg(chip, AddrChAControl, 0) & Rr0Break) != 0, Is.EqualTo(isBreak));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0RxAvailable, Is.Not.Zero, "character " + i);
                Assert.That(chip.ReadByte(AddrChAData), Is.EqualTo(expected[i]), "character " + i);
            }
            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0RxAvailable, Is.Zero, "no more");
        }

        [Test]
        public void ReceiveCharacter_WithoutABaudRateGenerator_IsTakenAsSent()
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x80);
            chip.ReceiveCharacter(channelA: true, 0x87, 1200);
            Assert.That(chip.ReadByte(AddrChAData), Is.EqualTo(0x87));
        }

        // A PROM may set the port up again while the BREAK key is still down.
        [Test]
        public void ABreakWhoseEndComesWithTheReceiverOff_DoesNotHideTheNextOne()
        {
            Z8530SCC chip = NewChipForBreak(wr15: 0x80);
            chip.SetReceiveBreak(channelA: true, active: true);
            chip.WriteByte(AddrChAControl, 0x10);
            WriteReg(chip, AddrChAControl, 3, 0xC0);
            chip.SetReceiveBreak(channelA: true, active: false);
            chip.WriteByte(AddrChAControl, 0x10);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & (Rr0Break | Rr0RxAvailable), Is.Zero);

            WriteReg(chip, AddrChAControl, 3, 0xC1);
            chip.SetReceiveBreak(channelA: true, active: true);
            Assert.That(ReadReg(chip, AddrChAControl, 0) & Rr0Break, Is.EqualTo(Rr0Break));
        }

        // ─────────────────────────────────────────────────────────────────────────
        // 1. Register-pointer mechanism
        // ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void RegisterPointer_AutoResetsToZero_AfterEveryControlWrite()
        {
            // Per Z8530 spec: WR0's low 3 bits load the register pointer for the
            // NEXT access; after that access the pointer auto-clears to 0. So a
            // WR2 write does NOT leave the pointer parked at 2 — the very next
            // bare control write lands in WR0 again.
            Z8530SCC chip = NewChip();

            // Park a known vector in WR2.
            WriteReg(chip, AddrChAControl, 2, 0x55);

            // Now write 0x40 with NO preceding pointer set. Because the pointer
            // auto-reset to 0 after the WR2 write, this must be interpreted as a
            // WR0 command (Channel Reset B = bits 7:6 = 01), NOT a second WR2 write.
            chip.WriteByte(AddrChAControl, 0x00); // bare WR0, null command -> pointer stays 0

            // Read RR2 on channel A — must still be the 0x55 we stored, proving the
            // bare 0x00 write went to WR0 and did not clobber WR2.
            byte rr2 = ReadReg(chip, AddrChAControl, 2);
            Assert.That(rr2, Is.EqualTo((byte)0x55),
                "control writes must auto-reset the register pointer to 0 after each access");
        }

        [Test]
        public void RegisterPointer_AutoResetsToZero_AfterEveryControlRead()
        {
            // Reads also auto-reset the pointer (ReadByteImpl: regs.RegisterPtr = 0).
            Z8530SCC chip = NewChip();

            // Point at RR1 and read it (consumes RR1, then pointer resets to 0).
            ReadReg(chip, AddrChAControl, 1);

            // A bare read now must return RR0 (the reset value), proving the pointer
            // returned to 0 after the RR1 read.
            byte bare = chip.ReadByte(AddrChAControl);
            Assert.That(bare, Is.EqualTo(ExpectedResetRR0),
                "control reads must auto-reset the register pointer to 0");
        }

        [Test]
        public void RegisterPointer_PointHighCommand_SelectsRegisters8Through15()
        {
            // Indices 8..15 require the "Point High" command (WR0 cmd 1, bit 3 set)
            // in addition to the low 3 bits. PointAt() encodes that. Verify a
            // high-numbered register (WR12 baud-low) is reachable only via point-high.
            Z8530SCC chip = NewChip();

            // Write WR12 = 0x12 using point-high (regIndex 12 -> low3=4, bit3 set => 0x0C).
            WriteReg(chip, AddrChAControl, 12, 0x12);

            // Read it back through RR12.
            byte rr12 = ReadReg(chip, AddrChAControl, 12);
            Assert.That(rr12, Is.EqualTo((byte)0x12),
                "Point High must let WR0 address registers 8..15 (WR12 here)");
        }

        [Test]
        public void RegisterPointer_IsPerChip_NotPerChannel()
        {
            // The register pointer lives in the shared Registers object (regs.RegisterPtr),
            // not per-channel. Pointing via channel A's control port then accessing
            // channel B's control port uses the SAME pointer value. We verify by
            // pointing at WR2 on channel A, then writing the vector through channel B
            // (WR2 is global, accessible through either channel).
            Z8530SCC chip = NewChip();

            PointAt(chip, AddrChAControl, 2);          // pointer now = 2 (set via ch A)
            chip.WriteByte(AddrChBControl, 0x3C);      // write through ch B lands in WR2

            byte rr2 = ReadReg(chip, AddrChAControl, 2);
            Assert.That(rr2, Is.EqualTo((byte)0x3C),
                "register pointer is chip-global; a WR2 write through ch B after pointing via ch A must land in the shared vector");
        }

        [Test]
        public void WriteReadback_WR1_PerChannel_Independent()
        {
            // WR1 is per-channel. Writing it on A must not change B (read back via
            // RR9-mirror is not WR1, so verify via the diagnostic accessors).
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.TxInterruptEnable);
            WriteReg(chip, AddrChBControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            Assert.That(chip.DiagChannelA_WR1, Is.EqualTo((byte)Z8530InterruptModeBits.TxInterruptEnable),
                "channel A WR1 readback");
            Assert.That(chip.DiagChannelB_WR1, Is.EqualTo((byte)Z8530InterruptModeBits.ExternalInterruptEnable),
                "channel B WR1 must be independent of channel A");
        }

        [Test]
        public void RR9_RemapsToRR13_WhenSdlcFifoDisabled()
        {
            // Read-register index 9 is overloaded. Per ReadByteImpl, when the SDLC
            // FIFO is NOT enabled (the default) the chip remaps a control read of
            // register 9 to RR13 (baud-rate time-constant high), NOT to WR3. We
            // verify that documented remap: write WR13 = 0xAB, then read register
            // index 9 and expect 0xAB (RR13), proving the SDLC-disabled remap path.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 13, 0xAB);     // WR13 (time-constant high)
            byte rr9 = ReadReg(chip, AddrChAControl, 9);   // index 9 -> remapped to RR13
            Assert.That(rr9, Is.EqualTo((byte)0xAB),
                "with SDLC FIFO disabled, control read of register 9 must remap to RR13");
        }

        [Test]
        public void WriteReadback_WR15_InterruptEnable_MasksBit0()
        {
            // WR15 (external/status interrupt enable) stores value & ZERO_MASK
            // (bit 0 always reads 0). Write 0xFF, expect 0xFE back via RR15.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 15, 0xFF);
            byte rr15 = ReadReg(chip, AddrChAControl, 15);
            Assert.That(rr15, Is.EqualTo((byte)0xFE),
                "WR15/RR15 bit 0 is always 0 (ZERO_MASK)");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // 2. CRITICAL — WR14 local loopback round-trip (Mac POST serial self-test)
        // ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void LocalLoopback_RampPattern_RoundTripsByteForByte()
        {
            // The Mac IIci ROM serial self-test enables WR14 local loopback, writes
            // a descending ramp (FE, FD, ... 00) out TxD, and reads each byte straight
            // back off RxD/RR8. If loopback ever stops routing TxD->RxD this POST step
            // fails and the machine halts. Lock the byte-for-byte round trip in.
            Z8530SCC chip = NewChip();

            // Enable WR14.LocalLoopback (bit 4) on channel A.
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback);

            // The SCC RX FIFO is 16 bytes deep; write then immediately read each byte
            // so the FIFO never overflows. Use the classic FE..00 self-test ramp.
            for (int v = 0xFE; v >= 0x00; v--)
            {
                byte tx = (byte)v;
                chip.WriteByte(AddrChAData, tx);            // transmit -> loops into RX FIFO
                byte rx = chip.ReadByte(AddrChAData);       // read it back off RxD
                Assert.That(rx, Is.EqualTo(tx),
                    "WR14 local loopback must echo every transmitted byte back to RxD");
            }
        }

        [Test]
        public void LocalLoopback_DisablingMidStream_StopsEcho()
        {
            // Enabling loopback echoes; clearing WR14 stops the echo on the next TX.
            Z8530SCC chip = NewChip();

            // Enable loopback, transmit 0x11 -> must echo back.
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback);
            chip.WriteByte(AddrChAData, 0x11);
            Assert.That(chip.ReadByte(AddrChAData), Is.EqualTo((byte)0x11),
                "loopback enabled -> echo");

            // Disable loopback (WR14 = 0), transmit 0x22 -> must NOT appear in RX FIFO.
            WriteReg(chip, AddrChAControl, 14, 0x00);
            chip.WriteByte(AddrChAData, 0x22);
            byte rr0 = chip.ReadByte(AddrChAControl);
            Assert.That((byte)(rr0 & (byte)Z8530StatusBits.RxCharacterAvailable), Is.EqualTo(0),
                "loopback disabled -> transmitted byte must not reach the RX FIFO");
        }

        [Test]
        public void LocalLoopback_IsPerChannel()
        {
            // WR14 is per-channel. Loopback on A must not echo a B transmit.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback); // A only

            chip.WriteByte(AddrChBData, 0x5C); // transmit on B (no loopback there)
            byte rr0B = chip.ReadByte(AddrChBControl);
            Assert.That((byte)(rr0B & (byte)Z8530StatusBits.RxCharacterAvailable), Is.EqualTo(0),
                "channel B has no loopback -> its TX must not enter its RX FIFO");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // 3. Mac IIci pin ordering: channelPin=1, dataCommandPin=2
        // ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void IIciPinOrdering_DecodesChannelAndDataControl_Correctly()
        {
            // MacIIciMachine.cs constructs: new Z8530SCC("SCC", channelPin: 1, dataCommandPin: 2).
            // So bit1 selects channel (1=A, 0=B), bit2 selects data/control (1=Data, 0=Control):
            //   addr 0b000 = 0 -> Ch B, Control
            //   addr 0b010 = 2 -> Ch A, Control
            //   addr 0b100 = 4 -> Ch B, Data
            //   addr 0b110 = 6 -> Ch A, Data
            const uint iiciChBControl = 0;
            const uint iiciChAControl = 2;
            const uint iiciChBData = 4;
            const uint iiciChAData = 6;

            Z8530SCC chip = new Z8530SCC("SCC", channelPin: 1, dataCommandPin: 2);
            chip.Reset();

            // Both control ports return the reset RR0.
            Assert.That(chip.ReadByte(iiciChAControl), Is.EqualTo(ExpectedResetRR0),
                "IIci decode: addr 2 -> Ch A control");
            Assert.That(chip.ReadByte(iiciChBControl), Is.EqualTo(ExpectedResetRR0),
                "IIci decode: addr 0 -> Ch B control");

            // Queue distinct bytes into A and B FIFOs; read them via their data ports.
            chip.QueueReceiveData(channelA: true, data: 0xA1);
            chip.QueueReceiveData(channelA: false, data: 0xB2);
            Assert.That(chip.ReadByte(iiciChAData), Is.EqualTo((byte)0xA1),
                "IIci decode: addr 6 -> Ch A data");
            Assert.That(chip.ReadByte(iiciChBData), Is.EqualTo((byte)0xB2),
                "IIci decode: addr 4 -> Ch B data");
        }

        [Test]
        public void IIciPinOrdering_LoopbackSelfTest_RoundTripsThroughIIciAddresses()
        {
            // The IIci POST runs the loopback self-test through the IIci-decoded
            // addresses. Verify WR14 loopback + the FE..00 ramp survives the
            // channelPin=1/dataCommandPin=2 decode end to end.
            const uint iiciChAControl = 2;
            const uint iiciChAData = 6;

            Z8530SCC chip = new Z8530SCC("SCC", channelPin: 1, dataCommandPin: 2);
            chip.Reset();

            // Enable WR14 local loopback on channel A via the IIci control address.
            PointAt(chip, iiciChAControl, 14);
            chip.WriteByte(iiciChAControl, (byte)Z8530GeneratorBits.LocalLoopback);

            for (int v = 0xFE; v >= 0x00; v--)
            {
                byte tx = (byte)v;
                chip.WriteByte(iiciChAData, tx);
                Assert.That(chip.ReadByte(iiciChAData), Is.EqualTo(tx),
                    "IIci-decoded loopback self-test must round-trip every byte");
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // 4. RR0 status bits + interrupt logic
        // ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void RR0_TxBufferEmpty_SetAfterTransmit()
        {
            // After a TX write the SCC sets RR0.TxBufferEmpty (the byte left the
            // 1-deep buffer in our model). Reset already sets it, so this mainly
            // confirms a transmit keeps it set.
            Z8530SCC chip = NewChip();

            chip.WriteByte(AddrChAData, 0x5A);
            byte rr0 = chip.ReadByte(AddrChAControl);
            Assert.That((byte)(rr0 & (byte)Z8530StatusBits.TxBufferEmpty), Is.Not.EqualTo(0),
                "RR0 TxBufferEmpty must be set after a transmit");
        }

        [Test]
        public void RR0_RxCharAvail_SetWhenFifoLoaded_ClearedWhenDrained()
        {
            Z8530SCC chip = NewChip();

            // Empty FIFO -> RxCharAvail clear.
            byte before = chip.ReadByte(AddrChAControl);
            Assert.That((byte)(before & (byte)Z8530StatusBits.RxCharacterAvailable), Is.EqualTo(0),
                "empty FIFO -> RxCharAvail clear");

            // Load one byte -> RxCharAvail set.
            chip.QueueReceiveData(channelA: true, data: 0x7E);
            byte loaded = chip.ReadByte(AddrChAControl);
            Assert.That((byte)(loaded & (byte)Z8530StatusBits.RxCharacterAvailable), Is.Not.EqualTo(0),
                "FIFO has data -> RxCharAvail set");

            // Drain it via the data port -> RxCharAvail clears again.
            chip.ReadByte(AddrChAData);
            byte drained = chip.ReadByte(AddrChAControl);
            Assert.That((byte)(drained & (byte)Z8530StatusBits.RxCharacterAvailable), Is.EqualTo(0),
                "FIFO drained -> RxCharAvail clears");
        }

        [Test]
        public void TxInterrupt_RaisesIrq_AndSetsRR3TxPending_WhenEnabled()
        {
            // WR1.TxIntEnable + WR9.MIE: a transmit must set RR3 ChannelA_Tx and
            // assert /INT.
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => asserted = a;

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.TxInterruptEnable);

            chip.WriteByte(AddrChAData, 0x10); // transmit -> Tx buffer empty -> Tx IRQ

            Assert.That(asserted, Is.True, "TX with TxIntEnable + MIE must assert /INT");

            byte rr3 = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelATransmit), Is.Not.EqualTo(0),
                "RR3 must show Channel A Tx interrupt pending");
        }

        [Test]
        public void TxInterrupt_NotRaised_WhenMieDisabled()
        {
            // RR3 may latch the pending bit, but with WR9.MIE clear the /INT line
            // must stay released (CheckIrq gates on MIE).
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            // TxIntEnable but NO MIE.
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.TxInterruptEnable);
            chip.WriteByte(AddrChAData, 0x10);

            Assert.That(asserted, Is.False, "without WR9.MIE the /INT line must not assert");
            Assert.That(chip.HasPendingInterrupt, Is.False, "CurrentIRQStatus must stay false without MIE");
        }

        [Test]
        public void ResetTxIntPending_Command5_ClearsRR3TxBit()
        {
            // WR0 command 5 (Reset Tx Interrupt Pending) clears the channel's RR3
            // Tx bit. Build a Tx IRQ then issue cmd 5 and confirm RR3 clears.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.TxInterruptEnable);
            chip.WriteByte(AddrChAData, 0x10); // raises Tx pending

            byte rr3Before = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3Before & (byte)Z8530PendingBits.ChannelATransmit), Is.Not.EqualTo(0),
                "precondition: Channel A Tx pending");

            // WR0 cmd 5 = Reset Tx Int Pending: value (5 << 3) = 0x28, low 3 bits = 0.
            chip.WriteByte(AddrChAControl, 0x28);

            byte rr3After = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3After & (byte)Z8530PendingBits.ChannelATransmit), Is.EqualTo(0),
                "WR0 cmd 5 must clear the Channel A Tx pending bit in RR3");
        }

        [Test]
        public void EnableIntOnNextRxChar_Command4_RaisesIrqOnNextByte_EvenWithRxIntDisabled()
        {
            // WR0 cmd 4 arms a one-shot: the NEXT received byte forces an RX IRQ
            // regardless of WR1's "first/all" RX-int mode (which is left disabled
            // here). The arming is consumed after it fires.
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            // Note: WR1 RX-int left DISABLED to prove the one-shot is what fires.

            // WR0 cmd 4 = Enable Int on Next Rx Char: value (4 << 3) = 0x20.
            chip.WriteByte(AddrChAControl, 0x20);

            // Queue a byte via TryQueueReceiveData (eager IRQ raise path).
            bool inserted = chip.TryQueueReceiveData(channelA: true, data: 0x41);
            Assert.That(inserted, Is.True);

            Assert.That(asserted, Is.True,
                "WR0 cmd 4 one-shot must raise an RX IRQ on the next byte even with WR1 RX-int disabled");

            byte rr3 = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelAReceive), Is.Not.EqualTo(0),
                "RR3 must show Channel A Rx pending after the armed byte arrives");
        }

        [Test]
        public void RxInterrupt_RaisesIrq_WhenWr1RxIntOnAllEnabled()
        {
            // WR1 RX-int "on all characters" + MIE: an arriving byte asserts /INT
            // via the eager TryQueueReceiveData path.
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => asserted = a;

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);

            chip.TryQueueReceiveData(channelA: true, data: 0x55);

            Assert.That(asserted, Is.True, "RX byte with WR1 RX-int + MIE must assert /INT");
            byte rr3 = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelAReceive), Is.Not.EqualTo(0));
        }

        [Test]
        public void RxInterrupt_DeAsserts_WhenFifoDrained()
        {
            // Reading the last byte out of the FIFO clears RR3 ChannelA_Rx and
            // releases /INT (ReadByteImpl data path).
            Z8530SCC chip = NewChip();
            bool finalState = false;
            chip.OnInterruptChanged += a => finalState = a;

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.TryQueueReceiveData(channelA: true, data: 0x55);
            Assert.That(finalState, Is.True, "precondition: /INT asserted by RX byte");

            // Drain the single byte -> /INT must fall.
            chip.ReadByte(AddrChAData);
            Assert.That(finalState, Is.False, "draining the RX FIFO must release /INT");
            Assert.That(chip.HasPendingInterrupt, Is.False);
        }

        [Test]
        public void RR2_ChannelB_StatusModifiedVector_EncodesPendingSource_StatusLow()
        {
            // With a Channel A RX interrupt pending and Status Low (WR9 bit 4 = 0),
            // RR2 read on Channel B returns vector with the 3-bit status code in
            // bits 3:1. Ch A Receive Char Available = code 110 (0b110). With base
            // vector 0x00: (0b110 << 1) = 0x0C.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 2, 0x00);  // base vector 0
            WriteReg(chip, AddrChAControl, 9, WR9_MIE); // MIE, Status Low
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.TryQueueReceiveData(channelA: true, data: 0x77); // raises Ch A Rx pending

            byte rr2 = ReadReg(chip, AddrChBControl, 2);
            Assert.That(rr2, Is.EqualTo((byte)0x0C),
                "RR2 ch B (Status Low) must encode Ch A Receive (110) in bits 3:1 -> 0x0C");
        }

        [Test]
        public void RR2_ChannelB_StatusModifiedVector_StatusHigh_PlacesCodeInBits6Through4()
        {
            // Same pending source but Status High (WR9 bit 4 = 1): the 3-bit code stands in
            // V4 V5 V6, in that order (table 4-2, page 4-3), so its first bit is the lowest of the
            // three. Ch A Receive = 110: V4 = 1, V5 = 1, V6 = 0 -> 0x30.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 2, 0x00);
            WriteReg(chip, AddrChAControl, 9, (byte)(WR9_MIE | WR9_StatusHigh));
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.TryQueueReceiveData(channelA: true, data: 0x77);

            byte rr2 = ReadReg(chip, AddrChBControl, 2);
            Assert.That(rr2, Is.EqualTo((byte)0x30),
                "RR2 ch B (Status High) must place Ch A Receive (110) in V4 V5 V6 -> 0x30");
        }

        /// <summary>
        /// With nothing pending "the status is V3, V2, V1 = 011, or V6, V5, V4 = 110" (section 7.2.3, page 7-21).
        /// The other bits are those of WR2, and channel A shows WR2 itself.
        /// </summary>
        /// <param name="wr9">
        /// Status Low or Status High.
        /// </param>
        /// <param name="expected">
        /// The vector with the status in it, from a WR2 of FFh.
        /// </param>
        [TestCase((byte)0x00, (byte)0xF7)]
        [TestCase(WR9_StatusHigh, (byte)0xEF)]
        public void RR2_ChannelB_NothingPending_GivesTheCodeOfTheManual(byte wr9, byte expected)
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 2, 0xFF);
            WriteReg(chip, AddrChAControl, 9, wr9);
            Assert.That(ReadReg(chip, AddrChBControl, 2), Is.EqualTo(expected));
            Assert.That(ReadReg(chip, AddrChAControl, 2), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// The status in RR2 is that of the highest interrupt pending: in a channel receive, transmit, External/Status,
        /// and channel A before channel B (table 4-1, page 4-2). Each is served in turn and the next one shows. A debug
        /// read gives the same value.
        /// </summary>
        [Test]
        public void RR2_ChannelB_FollowsThePriorityOfTheManual()
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            RaiseAllThree(chip, channelA: false, AddrChBControl, AddrChBData);
            RaiseAllThree(chip, channelA: true, AddrChAControl, AddrChAData);
            Assert.That(ReadReg(chip, AddrChAControl, 3), Is.EqualTo(0x3F), "all six are pending");

            uint[] control = { AddrChAControl, AddrChBControl };
            uint[] data = { AddrChAData, AddrChBData };
            int[] receive = { 0b110, 0b010 };
            int[] transmit = { 0b100, 0b000 };
            int[] external = { 0b101, 0b001 };
            for (int i = 0; i < 2; i++)
            {
                AssertStatusCode(chip, receive[i]);
                chip.ReadByte(data[i]);
                AssertStatusCode(chip, transmit[i]);
                chip.WriteByte(control[i], 0x28);       // Reset Tx Interrupt Pending
                AssertStatusCode(chip, external[i]);
                chip.WriteByte(control[i], 0x10);       // Reset External/Status Interrupts
            }
            AssertStatusCode(chip, 0b011);
            Assert.That(chip.HasPendingInterrupt, Is.False);
        }

        private static void RaiseAllThree(Z8530SCC chip, bool channelA, uint control, uint data)
        {
            WriteReg(chip, control, 1, WR1_RxIntOnAllChars | 0x03);
            WriteReg(chip, control, 15, (byte)Z8530ExternalEnableBits.Dcd);
            chip.SetDCD(channelA || chip.DCD_A, !channelA || chip.DCD_B);
            chip.WriteByte(data, 0x55);
            chip.QueueReceiveData(channelA, 0x41);
        }

        private static void AssertStatusCode(Z8530SCC chip, int code)
        {
            PointAt(chip, AddrChBControl, 2);
            Assert.That(chip.PeekByte(AddrChBControl), Is.EqualTo(code << 1), "debug read");
            Assert.That(chip.ReadByte(AddrChBControl), Is.EqualTo(code << 1), "RR2 of channel B");
        }

        /// <summary>
        /// Force Hardware Reset clears the chip, but the master interrupt enable, Status High and Disable Lower Chain
        /// "take the programmed values that accompany this command" (page 7-11). /INT goes inactive with it.
        /// </summary>
        [Test]
        public void ForceHardwareReset_TakesTheSettingsWrittenWithIt_AndDropsTheInterrupt()
        {
            Z8530SCC chip = NewChip();
            System.Collections.Generic.List<bool> line = new System.Collections.Generic.List<bool>();
            chip.OnInterruptChanged += asserted => line.Add(asserted);
            WriteReg(chip, AddrChAControl, 2, 0x40);
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.QueueReceiveData(channelA: true, data: 0x41);

            WriteReg(chip, AddrChAControl, 9, 0xDF);
            Assert.That(chip.DiagWR9, Is.EqualTo(0x1C));
            Assert.That(line, Is.EqualTo(new[] { true, false }));
            Assert.That(ReadReg(chip, AddrChAControl, 2), Is.Zero, "the vector is cleared");
            Assert.That(chip.DiagChannelA_FifoCount, Is.Zero);
        }

        /// <summary>
        /// The reset pins make /INT inactive, and the board is told.
        /// </summary>
        [Test]
        public void Reset_WhileTheInterruptIsActive_TellsTheBoardItDropped()
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.QueueReceiveData(channelA: true, data: 0x41);
            bool? line = null;
            chip.OnInterruptChanged += asserted => line = asserted;

            chip.Reset();
            Assert.That(line, Is.False);
            Assert.That(chip.HasPendingInterrupt, Is.False);
        }

        /// <summary>
        /// RR10 is a status register: loop and clock state, all 0 without a loop and without the phase-locked loop
        /// (pages 7-21 and 7-22). What was written to WR10 does not show in it.
        /// </summary>
        [Test]
        public void RR10_DoesNotShowWR10()
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 10, 0xFF);
            Assert.That(ReadReg(chip, AddrChAControl, 10), Is.Zero);
        }

        /// <summary>
        /// The Tx Underrun/EOM latch of RR0: its reset command clears it and Send Abort sets it (pages 7-2 and 7-3).
        /// </summary>
        [Test]
        public void TxUnderrun_IsClearedByItsCommand_AndSetBySendAbort()
        {
            Z8530SCC chip = NewChip();
            chip.WriteByte(AddrChAControl, 0xC0);
            Assert.That(chip.ReadByte(AddrChAControl) & (byte)Z8530StatusBits.TxUnderrunEom, Is.Zero);
            chip.WriteByte(AddrChAControl, 0x18);
            Assert.That(chip.ReadByte(AddrChAControl) & (byte)Z8530StatusBits.TxUnderrunEom, Is.Not.Zero);
        }

        [Test]
        public void RR3_OnChannelB_AlwaysReadsZero()
        {
            // RR3 (interrupt pending) is a Channel-A-only register; reading it on
            // Channel B always returns 0 even when interrupts are pending.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.TryQueueReceiveData(channelA: true, data: 0x77);

            // Ch A RR3 shows the pending bit...
            byte rr3a = ReadReg(chip, AddrChAControl, 3);
            Assert.That(rr3a, Is.Not.EqualTo((byte)0), "Ch A RR3 reflects pending interrupts");

            // ...but Ch B RR3 is always 0.
            byte rr3b = ReadReg(chip, AddrChBControl, 3);
            Assert.That(rr3b, Is.EqualTo((byte)0), "RR3 on Channel B must always read 0");
        }

        [Test]
        public void InterruptAck_ReAsserts_WhenSourceStillActive()
        {
            // After ack, if the RX FIFO still holds data the SCC re-asserts /INT
            // immediately (CheckIrq inside InterruptAck). The byte is still pending.
            Z8530SCC chip = NewChip();
            bool state = false;
            chip.OnInterruptChanged += a => state = a;

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            chip.TryQueueReceiveData(channelA: true, data: 0x77);
            Assert.That(state, Is.True, "precondition: /INT asserted");

            bool acked = chip.InterruptAck(0);
            Assert.That(acked, Is.True);

            // Source (RX byte) still in FIFO -> /INT must be re-asserted after ack.
            Assert.That(state, Is.True, "still-pending RX source must re-assert /INT after ack");
            Assert.That(chip.HasPendingInterrupt, Is.True);
        }

        // ─────────────────────────────────────────────────────────────────────────
        // 5. Baud-rate generator WR12/WR13 time-constant readback
        // ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void BaudRateTimeConstant_WR12WR13_ReadBackViaRR12RR13()
        {
            // WR12 (low) and WR13 (high) hold the baud-rate-generator time constant.
            // RR12/RR13 read those back. The chip stores them behaviourally (no
            // actual bit-clock generation modelled), so a write must round-trip.
            Z8530SCC chip = NewChip();

            // 9600 baud @ 3.6864 MHz / 16x clock => TC = 11 = 0x000B (low=0x0B, high=0x00).
            WriteReg(chip, AddrChAControl, 12, 0x0B);
            WriteReg(chip, AddrChAControl, 13, 0x00);

            byte rr12 = ReadReg(chip, AddrChAControl, 12);
            byte rr13 = ReadReg(chip, AddrChAControl, 13);
            Assert.That(rr12, Is.EqualTo((byte)0x0B), "RR12 must read back WR12 time-constant low byte");
            Assert.That(rr13, Is.EqualTo((byte)0x00), "RR13 must read back WR13 time-constant high byte");
        }

        [Test]
        public void BaudRateTimeConstant_IsPerChannel()
        {
            // WR12/WR13 are per-channel; channel A's time constant must not bleed
            // into channel B.
            Z8530SCC chip = NewChip();

            WriteReg(chip, AddrChAControl, 12, 0x2A);
            WriteReg(chip, AddrChBControl, 12, 0x55);

            Assert.That(ReadReg(chip, AddrChAControl, 12), Is.EqualTo((byte)0x2A));
            Assert.That(ReadReg(chip, AddrChBControl, 12), Is.EqualTo((byte)0x55),
                "WR12 time constant must be independent per channel");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // OnInterruptChanged surface
        // ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void OnInterruptChanged_EmitsRisingThenFallingEdge_AroundRxByteLifecycle()
        {
            // Full edge lifecycle: RX byte raises /INT (rising edge), draining the
            // FIFO releases it (falling edge). Exactly one of each across the cycle.
            Z8530SCC chip = NewChip();
            int risingEdges = 0;
            int fallingEdges = 0;
            chip.OnInterruptChanged += a =>
            {
                if (a) risingEdges++;
                else fallingEdges++;
            };

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);

            chip.TryQueueReceiveData(channelA: true, data: 0x99); // rising
            chip.ReadByte(AddrChAData);                           // falling

            Assert.That(risingEdges, Is.EqualTo(1), "exactly one rising edge for the RX byte");
            Assert.That(fallingEdges, Is.EqualTo(1), "exactly one falling edge when the FIFO drains");
        }

        [Test]
        public void OnRegisterAccess_TraceFires_OnLiveAccess_NotOnPeek()
        {
            // The OnRegisterAccess trace hook fires from ReadByte/WriteByte but
            // never from PeekByte. Verify a write, a live read, and that a peek is silent.
            Z8530SCC chip = NewChip();
            int writes = 0;
            int reads = 0;
            chip.OnRegisterAccess += (addr, val, isWrite) =>
            {
                if (isWrite) writes++;
                else reads++;
            };

            chip.WriteByte(AddrChAControl, 0x00); // 1 write
            chip.ReadByte(AddrChAControl);        // 1 read
            chip.PeekByte(AddrChAControl);        // must NOT fire

            Assert.That(writes, Is.EqualTo(1), "WriteByte must fire OnRegisterAccess once");
            Assert.That(reads, Is.EqualTo(1), "ReadByte must fire OnRegisterAccess once");
        }

        // ───────────────────────────────────────────────────────────────────────
        // 4. Local-loopback RECEIVE INTERRUPT round-trip — the Mac IIci POST SCC
        //    self-test. This is the exact gauntlet step our boot fails on: the ROM
        //    installs an ISR at the level-4 SCC autovector, programs the SCC for
        //    WR9 MIE + WR1 Rx-int-on-all + WR14 local loopback, writes a Tx byte,
        //    and WAITS for the receive interrupt. In loopback the Tx byte is tied
        //    back to RxD, so it lands in the RX FIFO and MUST raise /INT on the SAME
        //    write — exactly as an externally-arriving byte does via the eager
        //    TryQueueReceiveData path. If only the lazy Tick() poll raised it, the
        //    ROM's tight timeout loop expires first and the POST drops to DiagMon.
        //    The ROM code that waits is at ROM+0x44D6C.
        // ───────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Writing a transmit byte while WR14 local loopback + WR1 Rx-int-on-all +
        /// WR9 MIE are enabled must raise <see cref="Z8530SCC.OnInterruptChanged"/>
        /// immediately (the looped-back byte is a received character), and set the
        /// channel-A Rx bit in RR3 — the Mac IIci POST SCC interrupt self-test.
        /// </summary>
        [Test]
        public void LocalLoopback_TxWrite_RaisesRxInterrupt_MacIIciPostSelfTest()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            // Program exactly like the IIci diagnostic: master int enable, RX int on
            // every character, and local loopback (TxD internally tied to RxD).
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback);

            // Transmit a byte: in loopback this is received on channel A's RxD.
            chip.WriteByte(AddrChAData, 0x5A);

            Assert.That(asserted, Is.True,
                "loopback Tx byte is a received character — it must assert /INT on the write " +
                "(the IIci POST waits for this interrupt; the lazy Tick poll is too late).");
            byte rr3 = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelAReceive), Is.Not.EqualTo(0),
                "RR3 channel-A Rx pending bit must be set by the looped-back receive.");
        }

        /// <summary>
        /// The looped-back receive byte must still be readable from the RX FIFO after
        /// it raised the interrupt — the interrupt must not consume the data.
        /// </summary>
        [Test]
        public void LocalLoopback_TxWrite_RxInterrupt_DataStillReadable()
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback);

            chip.WriteByte(AddrChAData, 0xC7);

            Assert.That(chip.ReadByte(AddrChAData), Is.EqualTo((byte)0xC7),
                "the looped-back byte must remain in the RX FIFO for the ISR to read.");
        }

        /// <summary>
        /// With local loopback enabled but RX interrupts NOT enabled in WR1, a Tx
        /// write must NOT raise the receive interrupt (negative control — proves the
        /// raise is gated on the WR1 Rx-int-enable, not unconditional).
        /// </summary>
        [Test]
        public void LocalLoopback_TxWrite_NoRxInterrupt_WhenRxIntDisabled()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            // MIE on + loopback on, but WR1 leaves RX interrupts DISABLED.
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback);

            chip.WriteByte(AddrChAData, 0x42);

            Assert.That(asserted, Is.False,
                "no WR1 RX-int enable -> a looped-back byte must not assert /INT.");
        }

        /// <summary>
        /// With local loopback enabled and WR1 Rx-int-on-all set but the master
        /// interrupt enable (WR9 MIE) CLEARED, a Tx write must NOT raise /INT — MIE
        /// is the global gate (matches <see cref="TxInterrupt_NotRaised_WhenMieDisabled"/>).
        /// </summary>
        [Test]
        public void LocalLoopback_TxWrite_NoRxInterrupt_WhenMieDisabled()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            // RX int enabled + loopback on, but WR9 MIE is NOT set.
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.LocalLoopback);

            chip.WriteByte(AddrChAData, 0x42);

            Assert.That(asserted, Is.False,
                "WR9 MIE cleared -> a looped-back receive must not assert /INT.");
        }

        // ───────────────────────────────────────────────────────────────────────
        // 5. Baud-rate generator ZERO-COUNT External/Status interrupt — the Mac
        //    IIci POST SCC interrupt self-test. The ROM programs WR12/WR13 (time
        //    constant), WR14 bit0 (BRG enable), WR15 bit1 (Zero-Count int enable),
        //    WR1 bit0 (Ext-int enable) and WR9 MIE, then waits at IPL 4 for the
        //    generator to count down to zero and raise the External/Status interrupt.
        //    Zilog SCC Technical Manual, section 6 (reload = time constant + 2) and RR0
        //    bit 1, page 7-20 (Zero Count, the enables of WR1, WR15 and WR9).
        //    The ROM code that waits is at ROM+0x44D6C.
        // ───────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Programs the BRG exactly like the Mac IIci POST and ticks it down: the
        /// zero count must assert <see cref="Z8530SCC.OnInterruptChanged"/>, set the
        /// RR3 channel-A External pending bit, and set RR0 bit1 (Zero Count).
        /// </summary>
        [Test]
        public void Brg_ZeroCount_RaisesExtInterrupt_MacIIciPostSelfTest()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            // Small time constant so the test ticks quickly: TC = 6 -> period = TC + 2 = 8.
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);                                   // MIE
            WriteReg(chip, AddrChAControl, 12, 0x06);                                     // WR12 time const low
            WriteReg(chip, AddrChAControl, 13, 0x00);                                     // WR13 time const high
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);               // WR14 BRG enable
            WriteReg(chip, AddrChAControl, 15, (byte)Z8530ExternalEnableBits.ZeroCount);             // WR15 Zero-Count IE
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);              // WR1 Ext-int enable

            for (int i = 0; i < 8; i++)
            {
                chip.Tick();
            }

            Assert.That(asserted, Is.True,
                "BRG zero count with WR14 enable + WR15 ZC-IE + WR1 Ext + MIE must assert /INT.");
            byte rr3 = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelAExternalStatus), Is.Not.EqualTo(0),
                "RR3 channel-A External pending bit must be set by the zero count.");
            byte rr0 = ReadReg(chip, AddrChAControl, 0);
            Assert.That((byte)(rr0 & (byte)Z8530StatusBits.ZeroCount), Is.Not.EqualTo(0),
                "RR0 bit1 (Zero Count) must be set at the zero count.");
        }

        /// <summary>
        /// The zero-count interrupt period equals the WR13:WR12 time constant plus 2
        /// — one decrement per <see cref="Z8530SCC.Tick"/>.
        /// </summary>
        [Test]
        public void Brg_ZeroCount_Period_EqualsTimeConstantPlus2()
        {
            Z8530SCC chip = NewChip();
            int ticksToFirstInt = -1;
            int t = 0;
            chip.OnInterruptChanged += a => { if (a && ticksToFirstInt < 0) ticksToFirstInt = t; };

            // TC = 0x0A (10) -> period = 12.
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 12, 0x0A);
            WriteReg(chip, AddrChAControl, 13, 0x00);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);
            WriteReg(chip, AddrChAControl, 15, (byte)Z8530ExternalEnableBits.ZeroCount);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            for (t = 1; t <= 32 && ticksToFirstInt < 0; t++)
            {
                chip.Tick();
            }

            Assert.That(ticksToFirstInt, Is.EqualTo(12),
                "first zero-count interrupt must fire after (time constant + 2) ticks.");
        }

        /// <summary>
        /// After the zero-count interrupt, WR0 Reset-Ext/Status clears RR0 Zero Count,
        /// and the generator re-arms so the next period fires again — the repeating
        /// cadence the IIci POST measures.
        /// </summary>
        [Test]
        public void Brg_ResetExtStatus_ClearsZeroCount_AndReArmsForNextPeriod()
        {
            Z8530SCC chip = NewChip();
            int rises = 0;
            chip.OnInterruptChanged += a => { if (a) rises++; };

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 12, 0x06);   // period = 8
            WriteReg(chip, AddrChAControl, 13, 0x00);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);
            WriteReg(chip, AddrChAControl, 15, (byte)Z8530ExternalEnableBits.ZeroCount);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            // First period -> first interrupt.
            for (int i = 0; i < 8; i++) chip.Tick();
            Assert.That(rises, Is.EqualTo(1), "first zero count must produce one rise.");

            // Acknowledge: WR0 cmd 2 (Reset Ext/Status, 0x10) clears Zero Count + de-asserts.
            WriteReg(chip, AddrChAControl, 0, 0x10);
            byte rr0 = ReadReg(chip, AddrChAControl, 0);
            Assert.That((byte)(rr0 & (byte)Z8530StatusBits.ZeroCount), Is.EqualTo(0),
                "Reset-Ext/Status must clear RR0 Zero Count.");

            // Second period -> second interrupt (cadence continues).
            for (int i = 0; i < 8; i++) chip.Tick();
            Assert.That(rises, Is.EqualTo(2), "BRG must re-arm and fire a second zero count.");
        }

        /// <summary>
        /// With WR14 BRG-enable clear, the generator does not run and no zero-count
        /// interrupt is produced (negative control).
        /// </summary>
        [Test]
        public void Brg_NoInterrupt_WhenBrgDisabled()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 12, 0x06);
            WriteReg(chip, AddrChAControl, 13, 0x00);
            // WR14 BRG-enable NOT set.
            WriteReg(chip, AddrChAControl, 15, (byte)Z8530ExternalEnableBits.ZeroCount);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            for (int i = 0; i < 64; i++) chip.Tick();

            Assert.That(asserted, Is.False, "BRG disabled -> no zero-count interrupt.");
        }

        /// <summary>
        /// With WR15 Zero-Count-IE clear, the generator does not arm even when WR14
        /// BRG-enable is set — no zero-count interrupt (negative control).
        /// </summary>
        [Test]
        public void Brg_NoInterrupt_WhenZeroCountIeDisabled()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 12, 0x06);
            WriteReg(chip, AddrChAControl, 13, 0x00);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);
            // WR15 Zero-Count-IE NOT set.
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            for (int i = 0; i < 64; i++) chip.Tick();

            Assert.That(asserted, Is.False, "WR15 Zero-Count-IE clear -> generator must not arm.");
        }

        /// <summary>
        /// With WR9 MIE clear, a zero count must NOT assert /INT (master gate), even
        /// though the generator runs and RR0 Zero Count is set.
        /// </summary>
        [Test]
        public void Brg_NoInterrupt_WhenMieDisabled_ButZeroCountStillLatches()
        {
            Z8530SCC chip = NewChip();
            bool asserted = false;
            chip.OnInterruptChanged += a => { if (a) asserted = true; };

            // No WR9 MIE.
            WriteReg(chip, AddrChAControl, 12, 0x06);
            WriteReg(chip, AddrChAControl, 13, 0x00);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);
            WriteReg(chip, AddrChAControl, 15, (byte)Z8530ExternalEnableBits.ZeroCount);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            for (int i = 0; i < 8; i++) chip.Tick();

            Assert.That(asserted, Is.False, "MIE clear -> no /INT asserted.");
            byte rr0 = ReadReg(chip, AddrChAControl, 0);
            Assert.That((byte)(rr0 & (byte)Z8530StatusBits.ZeroCount), Is.Not.EqualTo(0),
                "RR0 Zero Count still latches at the count even with MIE clear.");
        }

        /// <summary>
        /// The BRG is per-channel: programming channel A's generator must not produce
        /// a channel-B External interrupt.
        /// </summary>
        [Test]
        public void Brg_IsPerChannel_AOnly()
        {
            Z8530SCC chip = NewChip();
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 12, 0x06);
            WriteReg(chip, AddrChAControl, 13, 0x00);
            WriteReg(chip, AddrChAControl, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);
            WriteReg(chip, AddrChAControl, 15, (byte)Z8530ExternalEnableBits.ZeroCount);
            WriteReg(chip, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);

            for (int i = 0; i < 8; i++) chip.Tick();

            byte rr3 = ReadReg(chip, AddrChAControl, 3);
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelBExternalStatus), Is.EqualTo(0),
                "channel A's BRG must not raise a channel-B External interrupt.");
            Assert.That((byte)(rr3 & (byte)Z8530PendingBits.ChannelAExternalStatus), Is.Not.EqualTo(0),
                "channel A's BRG must raise channel A's External interrupt.");
        }
    }
}
