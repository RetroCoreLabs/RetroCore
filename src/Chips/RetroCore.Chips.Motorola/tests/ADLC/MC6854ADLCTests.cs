//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.Motorola.ADLC.MC6854;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.ADLC
{
    /// <summary>
    /// Tests for the MC6854 ADLC frame-level model: register decode (CR1.AC mux), reset
    /// state, transmit-frame assembly + close, receive-frame delivery (RDA/AP/FV), and the
    /// IRQ gating (RIE/TIE). Behaviour cross-checked against MAME mc6854.cpp.
    /// </summary>
    [TestFixture]
    public class MC6854ADLCTests
    {
        private const uint Base = 0xFEA0;
        private const uint Sr1 = Base + 0;   // read SR1 / write CR1
        private const uint Sr2 = Base + 1;   // read SR2 / write CR2 (AC=0) or CR3 (AC=1)
        private const uint Fifo = Base + 2;  // read Rx / write Tx continue
        private const uint FifoLast = Base + 3; // read Rx / write Tx last (AC=0) or CR4 (AC=1)

        // Register-bit masks — single source of truth = the chip's own [Flags] enums (no magic numbers).
        // SR1 bits.
        private const byte Sr1Rda = (byte)MC6854Status1Bits.RDA;
        private const byte Sr1S2rq = (byte)MC6854Status1Bits.S2RQ;
        private const byte Sr1Tdra = (byte)MC6854Status1Bits.TDRA;
        private const byte Sr1Irq = (byte)MC6854Status1Bits.IRQ;
        // SR2 bits.
        private const byte Sr2Ap = (byte)MC6854Status2Bits.AP;
        private const byte Sr2Fv = (byte)MC6854Status2Bits.FV;
        private const byte Sr2RxIdle = (byte)MC6854Status2Bits.RxIdle;
        // CR1 bits.
        private const byte Cr1Ac = (byte)MC6854Control1Bits.Ac;
        private const byte Cr1Rie = (byte)MC6854Control1Bits.Rie;
        private const byte Cr1Tie = (byte)MC6854Control1Bits.Tie;
        // CR2 bits.
        private const byte Cr2Pse = (byte)MC6854Control2Bits.Pse;
        private const byte Cr2TxLast = (byte)MC6854Control2Bits.TxLast;
        private const byte Cr2ClrRxStatus = (byte)MC6854Control2Bits.ClearRxStatus;
        private const byte Cr2Rts = (byte)MC6854Control2Bits.Rts;

        private MC6854ADLC _adlc = null!;

        [SetUp]
        public void SetUp()
        {
            _adlc = new MC6854ADLC(Base, 32, "TestADLC");
        }

        /// <summary>Clear both resets (CR1=0) and assert RTS so the transmitter is ready.</summary>
        private void EnableTransmit()
        {
            _adlc.WriteByte(Sr1, 0x00);     // CR1 = 0 → clear Rx/Tx reset, AC = 0
            _adlc.WriteByte(Sr2, Cr2Rts);   // CR2 = RTS (AC=0)
        }

        [Test]
        public void IMemoryDevice_Bounds_AreCorrect()
        {
            Assert.That(_adlc.StartAddress, Is.EqualTo(Base));
            Assert.That(_adlc.EndAddress, Is.EqualTo(Base + 31));
            Assert.That(_adlc.Size, Is.EqualTo(32u));
            Assert.That(_adlc.IsMappedAddress(Base + 4), Is.True);
            Assert.That(_adlc.IsMappedAddress(Base + 32), Is.False);
        }

        [Test]
        public void Reset_HoldsBothResets_NoTdra()
        {
            // Power-on holds Rx+Tx in reset; TDRA must NOT be asserted (mc6854.cpp:221).
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Tdra), Is.EqualTo(0), "TDRA must be clear while Tx is reset");
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.EqualTo(0), "no IRQ at power-on");
        }

        [Test]
        public void Rts_AssertsTdra_OnlyAfterReleasingTxReset()
        {
            // RTS alone is not enough while Tx-reset is held.
            _adlc.WriteByte(Sr2, Cr2Rts);
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Tdra), Is.EqualTo(0), "Tx-reset blocks TDRA even with RTS");

            // Clear the resets, re-assert RTS → TDRA.
            _adlc.WriteByte(Sr1, 0x00);
            _adlc.WriteByte(Sr2, Cr2Rts);
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Tdra), Is.Not.EqualTo(0), "RTS + no reset → TDRA");
        }

        [Test]
        public void Ac_Multiplexes_Offset1_Cr2VsCr3()
        {
            // The AC bit multiplexes offset 1 between CR2 (AC=0) and CR3 (AC=1). Probe it via
            // the CR2 TxLast bit: only a write that actually reaches CR2 closes the Tx frame.
            EnableTransmit();
            List<byte[]> frames = new List<byte[]>();
            _adlc.OnFrameTransmitted += f => frames.Add(f.ToArray());

            _adlc.WriteByte(Fifo, 0x10);
            _adlc.WriteByte(Fifo, 0x20);

            // AC=1: the write to offset 1 lands on CR3 (inert here), NOT CR2 → frame NOT closed.
            _adlc.WriteByte(Sr1, Cr1Ac);          // CR1 = AC (resets cleared, AC=1)
            _adlc.WriteByte(Sr2, Cr2TxLast);      // AC=1 → CR3, so TxLast does NOT reach CR2
            Assert.That(frames.Count, Is.EqualTo(0), "AC=1 routes offset 1 to CR3, not CR2 — frame must NOT close");

            // AC=0: the same write hits CR2 → TxLast → frame closes.
            _adlc.WriteByte(Sr1, 0x00);           // CR1 = 0 → AC = 0
            _adlc.WriteByte(Sr2, Cr2TxLast);      // AC=0 → CR2 → close the frame
            Assert.That(frames.Count, Is.EqualTo(1), "AC=0 routes offset 1 to CR2 — frame closes");
            Assert.That(frames[0], Is.EqualTo(new byte[] { 0x10, 0x20 }));
        }

        [Test]
        public void Transmit_Frame_ClosedByLastDataWrite_FiresWholeFrame()
        {
            EnableTransmit();
            List<byte[]> frames = new List<byte[]>();
            _adlc.OnFrameTransmitted += f => frames.Add(f.ToArray());

            _adlc.WriteByte(Fifo, 0xAA);         // data
            _adlc.WriteByte(Fifo, 0xBB);         // data
            _adlc.WriteByte(FifoLast, 0xCC);     // last data (AC=0) → close frame

            Assert.That(frames.Count, Is.EqualTo(1), "exactly one frame closed");
            Assert.That(frames[0], Is.EqualTo(new byte[] { 0xAA, 0xBB, 0xCC }));
        }

        [Test]
        public void Transmit_Frame_ClosedByCr2TxLastBit()
        {
            EnableTransmit();
            List<byte[]> frames = new List<byte[]>();
            _adlc.OnFrameTransmitted += f => frames.Add(f.ToArray());

            _adlc.WriteByte(Fifo, 0x10);
            _adlc.WriteByte(Fifo, 0x20);
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | Cr2TxLast));   // CR2: keep RTS + TxLast → close

            Assert.That(frames.Count, Is.EqualTo(1));
            Assert.That(frames[0], Is.EqualTo(new byte[] { 0x10, 0x20 }));
        }

        [Test]
        public void Transmit_WhileTxReset_IsIgnored()
        {
            // No EnableTransmit → Tx-reset still held from power-on.
            bool fired = false;
            _adlc.OnFrameTransmitted += _ => fired = true;

            _adlc.WriteByte(Fifo, 0x55);
            _adlc.WriteByte(FifoLast, 0x66);

            Assert.That(fired, Is.False, "a transmitter held in reset ignores Tx writes");
        }

        [Test]
        public void Receive_Frame_DeliversBytes_WithApAndFv()
        {
            _adlc.WriteByte(Sr1, 0x00);          // clear Rx reset
            bool accepted = _adlc.InjectFrame(new byte[] { 0x01, 0x02, 0x03 });
            Assert.That(accepted, Is.True);

            // First byte: RDA set, AP set (address present), FV not yet.
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Rda), Is.Not.EqualTo(0), "RDA set on inbound frame");
            Assert.That((_adlc.ReadByte(Sr2) & Sr2Ap), Is.Not.EqualTo(0), "AP set on the first (address) byte");
            Assert.That((_adlc.ReadByte(Sr2) & Sr2Fv), Is.EqualTo(0), "FV not set until the last byte is the head");
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo((byte)0x01));

            // Second byte: AP clears.
            Assert.That((_adlc.ReadByte(Sr2) & Sr2Ap), Is.EqualTo(0), "AP clears after the address byte");
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo((byte)0x02));

            // Now the last byte (0x03) is the head → FV asserts.
            Assert.That((_adlc.ReadByte(Sr2) & Sr2Fv), Is.Not.EqualTo(0), "FV set when the last byte is the FIFO head");
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo((byte)0x03));

            // Drained: RDA clears.
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Rda), Is.EqualTo(0), "RDA clears once the frame is drained");
        }

        [Test]
        public void Receive_RaisesIrq_WhenRieEnabled()
        {
            List<bool> irqEdges = new List<bool>();
            _adlc.OnIRQ += a => irqEdges.Add(a);

            _adlc.WriteByte(Sr1, Cr1Rie);        // CR1 = RIE (clears resets too)
            _adlc.InjectFrame(new byte[] { 0xAB, 0xCD });

            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.Not.EqualTo(0), "IRQ asserts on inbound data with RIE");
            Assert.That(irqEdges.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(irqEdges[irqEdges.Count - 1], Is.True, "last edge is an assertion");
        }

        [Test]
        public void Receive_NoIrq_WhenRieDisabled()
        {
            bool anyAssert = false;
            _adlc.OnIRQ += a => { if (a) anyAssert = true; };

            _adlc.WriteByte(Sr1, 0x00);          // clear resets, RIE off
            _adlc.InjectFrame(new byte[] { 0x01, 0x02 });

            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.EqualTo(0), "no IRQ when RIE disabled");
            Assert.That(anyAssert, Is.False);
        }

        [Test]
        public void Transmit_RaisesIrq_WhenTieEnabledAndReady()
        {
            // TIE + ready transmitter (TDRA) → IRQ.
            _adlc.WriteByte(Sr1, Cr1Tie);        // CR1 = TIE, resets cleared
            _adlc.WriteByte(Sr2, Cr2Rts);        // RTS → TDRA
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.Not.EqualTo(0), "TIE + TDRA → IRQ");
        }

        // ── Inactive-idle line model — the piece DNFS's "*I AM" line-claim depends on ──

        [Test]
        public void IdleLine_PresentsIdleBitAndRaisesOneIrq_OnPoll_UnderRie()
        {
            // Track every IRQ edge so we can prove the idle line interrupts EXACTLY ONCE per poll (a
            // re-firing idle is what stormed the Econet NMI before).
            List<bool> edges = new List<bool>();
            _adlc.OnIRQ += a => edges.Add(a);

            // Clear the resets AND arm RIE. The idle bit is NOT asserted by the CPU write — only the
            // free-running line poll asserts it (PollLine, once in each byte time), so it must
            // not appear yet.
            _adlc.WriteByte(Sr1, Cr1Rie);
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.EqualTo(0), "a CPU access must NOT assert inactive-idle");

            // The host's 128-cycle poll asserts inactive-idle on the now-drained live line.
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "the poll asserts inactive-idle on a drained live line");
            Assert.That((_adlc.ReadByte(Sr1) & Sr1S2rq), Is.Not.EqualTo(0), "the idle SR2 bit raises S2RQ");
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.Not.EqualTo(0), "the idle line raises IRQ under RIE");

            // Further polls while the line STAYS idle must not re-fire (no 0->1 transition).
            _adlc.PollLine();
            _adlc.PollLine();

            int asserts = 0;
            for (int i = 0; i < edges.Count; i++) if (edges[i]) asserts++;
            Assert.That(asserts, Is.EqualTo(1), "a continuously-idle line interrupts once, not once per poll");
        }

        [Test]
        public void IdleLine_AckViaClearRxStatus_DropsIrq_AndTheIdleBitStays()
        {
            List<bool> edges = new List<bool>();

            // DNFS-style setup: PSE on (CR2) while still in reset, then clear the resets + arm RIE,
            // then the line poll asserts the idle interrupt.
            _adlc.WriteByte(Sr2, Cr2Pse);
            _adlc.WriteByte(Sr1, Cr1Rie);
            _adlc.PollLine();
            _adlc.OnIRQ += a => edges.Add(a);   // attach AFTER the first (expected) assertion

            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.Not.EqualTo(0), "idle IRQ asserted by the poll");
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "PSE presents the idle bit at its priority");

            // Acknowledge exactly as DNFS does — Clear-Rx-Status. The interrupt and the stored idle
            // condition go. The bit still reads 1: it is the OR of the stored condition and the idle
            // detector, "which continues to reflect idling until a 0 is received" (US patent
            // 4,346,440, Status Register #2 b2; the data sheet has the same words).
            _adlc.WriteByte(Sr2, (byte)(Cr2Pse | Cr2ClrRxStatus));
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.EqualTo(0), "acking the idle clears the IRQ");
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "the line is still idle");

            // The same idle period does not interrupt a second time.
            _adlc.WriteByte(Sr2, Cr2Pse);
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "still idle after another byte time");
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.EqualTo(0), "no second interrupt for the same idle period");
            Assert.That(edges, Is.EqualTo(new[] { false }), "the line dropped once and did not come back");
        }

        [Test]
        public void Transmit_EndsTheIdlePeriod_AndANewOneComesAfterTheReply()
        {
            // Poll a live, RIE-armed receiver on a drained line → idle asserted.
            _adlc.WriteByte(Sr1, Cr1Rie);
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "idle asserted before transmit");

            // Transmit a frame: the line is no longer idle. The stored idle condition goes only with
            // Clear Rx Status or a receiver reset, so it is cleared in the write that sets RTS.
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | Cr2ClrRxStatus));
            _adlc.WriteByte(Fifo, 0x01);             // address byte
            _adlc.WriteByte(FifoLast, 0xFF);         // last data → close frame → flag-fill on
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.EqualTo(0), "our own frame is on the line");

            // The peer replies: flag-fill ends, the reply is delivered (RDA), and once drained a poll
            // re-arms inactive-idle so a NEW idle period can interrupt again.
            bool accepted = _adlc.InjectFrame(new byte[] { 0x01, 0x02 });
            Assert.That(accepted, Is.True);
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Rda), Is.Not.EqualTo(0), "reply delivered as RDA");
            _adlc.ReadByte(Fifo);                    // drain the 2-byte reply
            _adlc.ReadByte(Fifo);
            // Ack the frame (clear Rx status) — clears the Frame-Valid latch, as the NFS handler does;
            // only then can the line fall back to inactive-idle.
            // It takes a few byte times more: our own frame has to be out as well.
            _adlc.ReadByte(Sr2);
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            for (int i = 0; i < 8; i++) _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "the line is idle again after the reply");
        }

        // ── Values worked out from the MC6854 data sheet ────────────────────────────────

        private const byte Cr2TwoByte = (byte)MC6854Control2Bits.TwoByteTransfer;
        private const byte Cr2FrameComplete = (byte)MC6854Control2Bits.TdraSelect;
        private const byte Sr1FlagDetected = 0x08;   // bit 3, page 4-170

        [Test]
        public void Idle_AfterClearRxStatus_DropsTheInterrupt_ButStillShowsTheIdleLine()
        {
            // Page 4-171, b2: the status bit is the OR of the idling detector and the stored
            // condition, and page 4-172, note 2: the stored one interrupts and is what is cleared.
            _adlc.WriteByte(Sr1, Cr1Rie);
            _adlc.PollLine();
            _adlc.ReadByte(Sr2);
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            Assert.That(_adlc.IrqAsserted, Is.False);
            Assert.That(_adlc.ReadByte(Sr2) & Sr2RxIdle, Is.Not.EqualTo(0));
            Assert.That(_adlc.ReadByte(Sr1) & Sr1S2rq, Is.EqualTo(0));

            _adlc.PollLine();
            Assert.That(_adlc.IrqAsserted, Is.False, "a line that stays idle does not interrupt again");
        }

        [Test]
        public void ClearRxStatus_DoesNotClearAConditionThatWasNotRead()
        {
            // Page 4-167, b5, and page 4-172, note 3.
            _adlc.WriteByte(Sr1, Cr1Rie);
            _adlc.PollLine();
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            Assert.That(_adlc.IrqAsserted, Is.True);
        }

        [Test]
        public void Tdra_OneByteAndTwoByteMode_FollowTheThreeRegisterFifo()
        {
            // Page 4-170, b6: one free register in the 1-byte mode, two in the 2-byte mode.
            EnableTransmit();
            _adlc.WriteByte(Fifo, 1);
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.Not.EqualTo(0));
            _adlc.WriteByte(Fifo, 2);
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.Not.EqualTo(0));
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | Cr2TwoByte));
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.EqualTo(0));
            _adlc.WriteByte(Sr2, Cr2Rts);
            _adlc.WriteByte(Fifo, 3);
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.EqualTo(0));

            _adlc.PollLine();   // the opening flag
            _adlc.PollLine();   // the first byte leaves the FIFO
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.Not.EqualTo(0));
        }

        [Test]
        public void Transmit_WithoutRts_IsHeldBackByCts()
        {
            // Page 4-164: with CTS high TDRA is suppressed and data loading is inhibited.
            bool fired = false;
            _adlc.OnFrameTransmitted += _ => fired = true;
            _adlc.WriteByte(Sr1, 0);
            Assert.That(_adlc.StatusRegister1 & 0x50, Is.EqualTo(0x10));
            _adlc.WriteByte(Fifo, 1);
            _adlc.WriteByte(FifoLast, 2);
            Assert.That(fired, Is.False);
        }

        [Test]
        public void Underrun_InTheMiddleOfAFrame_SetsTxU_AndDropsTheFrame()
        {
            // Page 4-170, b5.
            bool fired = false;
            _adlc.OnFrameTransmitted += _ => fired = true;
            EnableTransmit();
            _adlc.WriteByte(Fifo, 1);
            for (int i = 0; i < 4; i++) _adlc.PollLine();
            Assert.That(_adlc.StatusRegister1 & 0x20, Is.Not.EqualTo(0));
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | Cr2TxLast));
            Assert.That(fired, Is.False);

            _adlc.ReadByte(Sr1);
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | (byte)MC6854Control2Bits.ClearTxStatus));
            Assert.That(_adlc.StatusRegister1 & 0x20, Is.EqualTo(0));
        }

        [Test]
        public void FrameComplete_ComesAfterTheClosingFlag_AndStaysUntilItsSelectBitIsCleared()
        {
            // Page 4-170, b6. Opening flag, two bytes, two bytes of frame check sequence, closing flag.
            EnableTransmit();
            _adlc.WriteByte(Fifo, 1);
            _adlc.WriteByte(FifoLast, 2);
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | Cr2FrameComplete));
            for (int i = 0; i < 6; i++) _adlc.PollLine();
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.EqualTo(0));
            _adlc.PollLine();
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.Not.EqualTo(0));

            _adlc.WriteByte(Fifo, 1);
            _adlc.WriteByte(Fifo, 1);
            _adlc.WriteByte(Fifo, 1);
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.Not.EqualTo(0));
            _adlc.WriteByte(Sr2, Cr2Rts);
            Assert.That(_adlc.StatusRegister1 & Sr1Tdra, Is.EqualTo(0), "now TDRA, with a full FIFO");
        }

        [Test]
        public void PrioritizedStatus_ShowsOnlyTheHighestReceiverCondition()
        {
            // Page 4-169, figure 10: FV above AP above RDA.
            _adlc.WriteByte(Sr1, 0);
            _adlc.WriteByte(Sr2, Cr2Pse);
            _adlc.InjectFrame(new byte[] { 1, 2, 3 });
            Assert.That(_adlc.ReadByte(Sr2), Is.EqualTo(Sr2Ap));
            Assert.That(_adlc.ReadByte(Sr1) & Sr1Rda, Is.EqualTo(0), "S2RQ is above RDA");
            _adlc.ReadByte(Fifo);
            Assert.That(_adlc.ReadByte(Sr2), Is.EqualTo((byte)MC6854Status2Bits.RDA));
            _adlc.ReadByte(Fifo);
            Assert.That(_adlc.ReadByte(Sr2), Is.EqualTo(Sr2Fv));
        }

        [Test]
        public void SecondFrame_StaysBehindFrameValid_UntilItIsCleared()
        {
            // Page 4-171, b1.
            _adlc.WriteByte(Sr1, 0);
            _adlc.InjectFrame(new byte[] { 1, 2 });
            _adlc.ReadByte(Fifo);
            _adlc.ReadByte(Fifo);
            Assert.That(_adlc.InjectFrame(new byte[] { 3, 4 }), Is.True);
            Assert.That(_adlc.ReadByte(Sr2), Is.EqualTo(Sr2Fv));
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            Assert.That(_adlc.ReadByte(Sr2), Is.EqualTo((byte)(Sr2Ap | (byte)MC6854Status2Bits.RDA)));
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo(3));
        }

        [Test]
        public void Overrun_WhenNobodyReads_DestroysOnlyTheByteFilledLast()
        {
            // Page 4-171, b6. Three bytes at once, then three byte times, then the fourth byte.
            _adlc.WriteByte(Sr1, 0);
            _adlc.InjectFrame(new byte[] { 1, 2, 3, 4, 5, 6 });
            for (int i = 0; i < 3; i++) _adlc.PollLine();
            Assert.That(_adlc.StatusRegister2 & 0x40, Is.EqualTo(0));
            _adlc.PollLine();
            Assert.That(_adlc.StatusRegister2 & 0x40, Is.Not.EqualTo(0));
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo(1));
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo(2));
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo(4));
        }

        [Test]
        public void Discontinue_ThrowsAwayTheRestOfTheFrame_AndTheNextOneArrives()
        {
            // Page 4-166, b5.
            _adlc.WriteByte(Sr1, 0);
            _adlc.InjectFrame(new byte[] { 1, 2, 3, 4, 5, 6 });
            _adlc.ReadByte(Fifo);
            _adlc.WriteByte(Sr1, (byte)MC6854Control1Bits.Disc);
            Assert.That(_adlc.StatusRegister2 & 0x83, Is.EqualTo(0));
            _adlc.InjectFrame(new byte[] { 7, 8 });
            Assert.That(_adlc.ReadByte(Fifo), Is.EqualTo(7));
        }

        [Test]
        public void Idle_ComesBackAndInterruptsAgain_AfterAFrameAndItsAnswer([Values(0, 10)] int pollsBeforeTheAnswer)
        {
            // Page 4-171, b2: flags on the line are not idle, and each new idle period is stored.
            _adlc.WriteByte(Sr1, Cr1Rie);
            _adlc.PollLine();
            _adlc.ReadByte(Sr2);
            _adlc.WriteByte(Sr2, (byte)(Cr2Rts | Cr2ClrRxStatus));
            _adlc.WriteByte(Fifo, 1);
            _adlc.WriteByte(FifoLast, 2);
            _adlc.WriteByte(Sr2, 0);   // RTS stays on until the frame is out
            _adlc.PollLine();
            Assert.That(_adlc.StatusRegister2 & Sr2RxIdle, Is.EqualTo(0), "our own frame is on the line");
            for (int i = 0; i < pollsBeforeTheAnswer; i++) _adlc.PollLine();
            Assert.That(_adlc.StatusRegister2 & Sr2RxIdle, Is.EqualTo(0), "the line waits for the answer");

            Assert.That(_adlc.InjectFrame(new byte[] { 3, 4 }), Is.True);
            _adlc.ReadByte(Fifo);
            _adlc.ReadByte(Fifo);
            _adlc.ReadByte(Sr2);
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            Assert.That(_adlc.IrqAsserted, Is.False);
            for (int i = 0; i < 8; i++) _adlc.PollLine();
            Assert.That(_adlc.StatusRegister2 & Sr2RxIdle, Is.Not.EqualTo(0));
            Assert.That(_adlc.IrqAsserted, Is.True);
        }

        [Test]
        public void FlagDetect_IsStoredAtBit3_WhenEnabled()
        {
            // Page 4-168, b4, and page 4-170, b3.
            _adlc.WriteByte(Sr1, Cr1Ac);
            _adlc.WriteByte(Sr2, 0x10);   // control register 3, FDSE
            _adlc.WriteByte(Sr1, 0);
            _adlc.InjectFrame(new byte[] { 1, 2 });
            Assert.That(_adlc.ReadByte(Sr1) & Sr1FlagDetected, Is.Not.EqualTo(0));
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            Assert.That(_adlc.ReadByte(Sr1) & Sr1FlagDetected, Is.EqualTo(0));
        }

        [Test]
        public void Answer_ThatComesBeforeTheTransmitterIsDone_WaitsForTheReceiver()
        {
            // A half duplex program: receiver in reset while it sends, then transmitter in reset.
            _adlc.OnFrameTransmitted += _ => _adlc.InjectFrame(new byte[] { 9, 8, 7, 6 });
            _adlc.WriteByte(Sr1, (byte)MC6854Control1Bits.RxReset);
            _adlc.WriteByte(Sr2, Cr2Rts);
            _adlc.WriteByte(Fifo, 1);
            _adlc.WriteByte(FifoLast, 2);
            for (int i = 0; i < 7; i++) _adlc.PollLine();
            _adlc.WriteByte(Sr1, (byte)((byte)MC6854Control1Bits.TxReset | Cr1Rie));
            Assert.That(_adlc.IrqAsserted, Is.False);

            byte[] got = new byte[4];
            int count = 0;
            for (int i = 0; i < 20 && count < 4; i++)
            {
                _adlc.PollLine();
                Assert.That(_adlc.StatusRegister2 & Sr2RxIdle, Is.EqualTo(0), "the line is not idle before the answer");
                if ((_adlc.ReadByte(Sr1) & Sr1Rda) != 0) got[count++] = _adlc.ReadByte(Fifo);
            }
            Assert.That(got, Is.EqualTo(new byte[] { 9, 8, 7, 6 }));
        }
    }
}
