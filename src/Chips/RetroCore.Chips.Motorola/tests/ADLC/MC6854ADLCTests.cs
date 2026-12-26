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
            // (TDRA can no longer serve as the probe — it is no longer gated on RTS, matching
            // BeebEm Econet.cpp:2244-2257.)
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
            // free-running line poll asserts it (BeebEm Econet_poll @ TimeBetweenBytes), so it must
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
        public void IdleLine_AckViaClearRxStatus_DropsIrq_AndTogglesAcrossPolls()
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

            // Acknowledge exactly as DNFS does — Clear-Rx-Status. The IRQ drops, and the idle bit
            // reads 0 until the NEXT poll (the toggle DNFS's "*I AM" wait depends on).
            _adlc.WriteByte(Sr2, (byte)(Cr2Pse | Cr2ClrRxStatus));
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Irq), Is.EqualTo(0), "acking the idle clears the IRQ");
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.EqualTo(0), "after the ack the idle bit reads 0 until the next poll");

            // A non-poll access must NOT resurrect the bit (only a poll re-asserts it).
            _adlc.WriteByte(Sr2, Cr2Pse);
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.EqualTo(0), "a CPU access does not re-assert idle");

            // The next poll re-asserts it (line still idle) — the expected toggle.
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "the next poll re-asserts inactive-idle (toggle)");
        }

        [Test]
        public void Transmit_SuppressesIdleBit_ViaFlagFill_AndReArmsAfterReply()
        {
            // Poll a live, RIE-armed receiver on a drained line → idle asserted.
            _adlc.WriteByte(Sr1, Cr1Rie);
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "idle asserted before transmit");

            // Transmit a frame: the line goes into flag-fill, which suppresses inactive-idle even
            // across a poll.
            _adlc.WriteByte(Sr2, Cr2Rts);            // assert RTS
            _adlc.WriteByte(Fifo, 0x01);             // address byte
            _adlc.WriteByte(FifoLast, 0xFF);         // last data → close frame → flag-fill on
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.EqualTo(0), "flag-fill after a transmit suppresses the idle bit");

            // The peer replies: flag-fill ends, the reply is delivered (RDA), and once drained a poll
            // re-arms inactive-idle so a NEW idle period can interrupt again.
            bool accepted = _adlc.InjectFrame(new byte[] { 0x01, 0x02 });
            Assert.That(accepted, Is.True);
            Assert.That((_adlc.ReadByte(Sr1) & Sr1Rda), Is.Not.EqualTo(0), "reply delivered as RDA");
            _adlc.ReadByte(Fifo);                    // drain the 2-byte reply
            _adlc.ReadByte(Fifo);
            // Ack the frame (clear Rx status) — clears the Frame-Valid latch, as the NFS handler does;
            // only then can the line fall back to inactive-idle.
            _adlc.WriteByte(Sr2, Cr2ClrRxStatus);
            _adlc.PollLine();
            Assert.That((_adlc.ReadByte(Sr2) & Sr2RxIdle), Is.Not.EqualTo(0), "line re-arms inactive-idle after the reply is acked");
        }
    }
}
