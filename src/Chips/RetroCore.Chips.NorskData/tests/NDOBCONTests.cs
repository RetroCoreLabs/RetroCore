//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.NorskData.OBCON;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.NorskData.Tests
{
    /// <summary>Tests for the OBCON OCTObus adapter gate array.</summary>
    [TestFixture]
    public sealed class NDOBCONTests
    {
        private const uint TxAddress = 0x00770004;
        private const uint TxStatusAddress = 0x00770007;
        private const uint RxAddress = 0x00880000;

        /// <summary>Writes a 16-bit frame big-endian, the way the 68000 bus splits it.</summary>
        private static void WriteFrame(IMemoryDevice port, uint address, ushort frame)
        {
            port.WriteByte(address, (byte)(frame >> 8));
            port.WriteByte(address + 1, (byte)(frame & 0xFF));
        }

        /// <summary>Reads a 16-bit frame big-endian.</summary>
        private static ushort ReadFrame(IMemoryDevice port, uint address)
        {
            byte high = port.ReadByte(address);
            byte low = port.ReadByte(address + 1);
            return (ushort)((high << 8) | low);
        }

        // ── Transmit ──────────────────────────────────────────────────────────

        /// <summary>A frame is only committed once the LOW byte lands.</summary>
        [Test]
        public void Transmit_CommitsOnLowByteWrite()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyEnabled = false };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);

            tx.WriteByte(TxAddress, 0x12);
            Assert.That(obcon.TransmittedFrameCount, Is.EqualTo(0), "high byte alone must not transmit");

            tx.WriteByte(TxAddress + 1, 0x34);
            Assert.That(obcon.TransmittedFrameCount, Is.EqualTo(1));
            Assert.That(obcon.TransmittedFrames(), Is.EqualTo(new ushort[] { 0x1234 }));
        }

        /// <summary>Transmitted frames are reported to a subscriber — the seam for a real peer.</summary>
        [Test]
        public void Transmit_RaisesOnFrameTransmitted()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyEnabled = false };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);
            List<ushort> seen = new List<ushort>();
            obcon.OnFrameTransmitted += f => seen.Add(f);

            WriteFrame(tx, TxAddress, 0xC0DE);

            Assert.That(seen, Is.EqualTo(new ushort[] { 0xC0DE }));
        }

        /// <summary>
        /// The transmit-ready bit must be permanently set — the firmware polls it
        /// without a timeout, so a busy transmitter hangs the card.
        /// </summary>
        [Test]
        public void TransmitStatus_ReadyBitAlwaysSet()
        {
            NDOBCON obcon = new NDOBCON();
            IMemoryDevice status = obcon.CreateStatusPort(TxStatusAddress);

            Assert.That(status.ReadByte(TxStatusAddress) & 0x08, Is.Not.Zero);

            // Still ready after a burst — nothing about transmitting makes it busy.
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);
            for (int i = 0; i < 64; i++) WriteFrame(tx, TxAddress, (ushort)i);

            Assert.That(status.ReadByte(TxStatusAddress) & 0x08, Is.Not.Zero);
        }

        // ── Receive ───────────────────────────────────────────────────────────

        /// <summary>An empty FIFO reports nothing available — a quiet bus, not a fake frame.</summary>
        [Test]
        public void Receive_EmptyFifoReportsNothingAvailable()
        {
            NDOBCON obcon = new NDOBCON();
            Assert.That(obcon.ReceiveAvailable, Is.False);
            Assert.That(obcon.ReceiveCount, Is.EqualTo(0));
        }

        /// <summary>A queued frame reads back intact, big-endian, and drains the FIFO.</summary>
        [Test]
        public void Receive_QueuedFrameReadsBackIntact()
        {
            NDOBCON obcon = new NDOBCON();
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);

            Assert.That(obcon.QueueReceiveFrame(0xBEEF), Is.True);
            Assert.That(obcon.ReceiveAvailable, Is.True);

            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0xBEEF));
            Assert.That(obcon.ReceiveAvailable, Is.False, "reading the frame must drain it");
        }

        /// <summary>Frames come out in the order they went in.</summary>
        [Test]
        public void Receive_IsFirstInFirstOut()
        {
            NDOBCON obcon = new NDOBCON();
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);

            obcon.QueueReceiveFrame(0x1111);
            obcon.QueueReceiveFrame(0x2222);
            obcon.QueueReceiveFrame(0x3333);

            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0x1111));
            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0x2222));
            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0x3333));
            Assert.That(obcon.ReceiveAvailable, Is.False);
        }

        /// <summary>The FIFO is bounded and refuses frames when full rather than growing.</summary>
        [Test]
        public void Receive_FifoIsBounded()
        {
            NDOBCON obcon = new NDOBCON();
            for (int i = 0; i < NDOBCON.ReceiveFifoDepth; i++)
            {
                Assert.That(obcon.QueueReceiveFrame((ushort)i), Is.True);
            }

            Assert.That(obcon.QueueReceiveFrame(0xFFFF), Is.False, "a full FIFO must reject the frame");
            Assert.That(obcon.ReceiveCount, Is.EqualTo(NDOBCON.ReceiveFifoDepth));
        }

        /// <summary>The documented frame fields assemble into the right bit positions.</summary>
        [Test]
        public void Receive_FrameFieldsAssembleCorrectly()
        {
            NDOBCON obcon = new NDOBCON();
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);

            // Source 0x2A (6 bits), information 0x5B, control set, broadcast clear.
            obcon.QueueReceiveFrame(source: 0x2A, information: 0x5B, control: true, broadcast: false);

            ushort frame = ReadFrame(rx, RxAddress);
            Assert.Multiple(() =>
            {
                Assert.That(frame & 0x00FF, Is.EqualTo(0x5B), "information byte in bits 7-0");
                Assert.That((frame >> 8) & 0x3F, Is.EqualTo(0x2A), "source in bits 13-8");
                Assert.That(frame & (ushort)ObconFrameBits.Control, Is.Not.Zero, "C bit set");
                Assert.That(frame & (ushort)ObconFrameBits.Broadcast, Is.Zero, "B bit clear");
            });
        }

        // ── Auto-reply ────────────────────────────────────────────────────────

        /// <summary>
        /// A transmitted frame produces no reply until enough ticks have elapsed, and
        /// then exactly one.
        /// </summary>
        [Test]
        public void AutoReply_ArrivesOnlyAfterTheConfiguredDelay()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyEnabled = true, AutoReplyDelayTicks = 5 };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);

            WriteFrame(tx, TxAddress, 0x4321);
            Assert.That(obcon.PendingReplyCount, Is.EqualTo(1));
            Assert.That(obcon.ReceiveAvailable, Is.False, "no reply before the delay elapses");

            obcon.Tick(4);
            Assert.That(obcon.ReceiveAvailable, Is.False, "still one tick short");

            obcon.Tick(1);
            Assert.That(obcon.ReceiveAvailable, Is.True, "reply must land on the fifth tick");
            Assert.That(obcon.PendingReplyCount, Is.EqualTo(0));
        }

        /// <summary>The default reply is a loopback of the transmitted frame.</summary>
        [Test]
        public void AutoReply_DefaultsToLoopback()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyDelayTicks = 1 };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);

            WriteFrame(tx, TxAddress, 0xA55A);
            obcon.Tick(1);

            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0xA55A));
        }

        /// <summary>A ReplyBuilder overrides the loopback — the seam for a real peer.</summary>
        [Test]
        public void AutoReply_ReplyBuilderOverridesLoopback()
        {
            NDOBCON obcon = new NDOBCON
            {
                AutoReplyDelayTicks = 1,
                ReplyBuilder = sent => (ushort)(sent ^ 0xFFFF)
            };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);

            WriteFrame(tx, TxAddress, 0x0F0F);
            obcon.Tick(1);

            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0xF0F0));
        }

        /// <summary>A ReplyBuilder returning null declines to answer that frame.</summary>
        [Test]
        public void AutoReply_ReplyBuilderCanDecline()
        {
            NDOBCON obcon = new NDOBCON
            {
                AutoReplyDelayTicks = 1,
                ReplyBuilder = _ => null
            };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);

            WriteFrame(tx, TxAddress, 0x1234);
            obcon.Tick(10);

            Assert.That(obcon.ReceiveAvailable, Is.False, "a declined reply must produce nothing");
        }

        /// <summary>
        /// With auto-reply off nothing ever arrives — the honest dead-bus model.
        /// </summary>
        [Test]
        public void AutoReply_DisabledMeansSilence()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyEnabled = false };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);

            WriteFrame(tx, TxAddress, 0x1234);
            obcon.Tick(1000);

            Assert.That(obcon.PendingReplyCount, Is.EqualTo(0));
            Assert.That(obcon.ReceiveAvailable, Is.False);
        }

        /// <summary>Several outstanding replies each land at their own time, in order.</summary>
        [Test]
        public void AutoReply_MultipleRepliesLandIndependently()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyDelayTicks = 4 };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);

            WriteFrame(tx, TxAddress, 0x0001);
            obcon.Tick(2);                       // first is half-way
            WriteFrame(tx, TxAddress, 0x0002);
            obcon.Tick(2);                       // first due, second half-way

            Assert.That(obcon.ReceiveCount, Is.EqualTo(1), "only the first reply should have landed");
            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0x0001));

            obcon.Tick(2);
            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo((ushort)0x0002));
        }

        /// <summary>Reset clears pending replies and counters.</summary>
        [Test]
        public void Reset_ClearsPendingRepliesAndCounters()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyDelayTicks = 50 };
            IMemoryDevice tx = obcon.CreateTransmitPort(TxAddress);

            WriteFrame(tx, TxAddress, 0x1234);
            obcon.QueueReceiveFrame(0x5678);
            Assert.That(obcon.PendingReplyCount, Is.EqualTo(1));

            obcon.Reset();

            Assert.That(obcon.PendingReplyCount, Is.EqualTo(0));
            Assert.That(obcon.ReceiveCount, Is.EqualTo(0));
            Assert.That(obcon.TransmittedFrameCount, Is.EqualTo(0));
        }

        /// <summary>The chip sleeps until the next reply is due, and one call for the clocks slept brings it.</summary>
        [Test]
        public void ClocksUntilWork_EndsAtTheNextReply()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyDelayTicks = 6 };
            IMemoryDevice transmit = obcon.CreateTransmitPort(0);
            Assert.That(obcon.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));

            transmit.WriteByte(0, 0x12);
            transmit.WriteByte(1, 0x34);
            Assert.That(obcon.ClocksUntilWork(), Is.EqualTo(5));

            obcon.Clock(new SchedulerTick(0, 0, 5));
            Assert.That(obcon.ReceiveAvailable, Is.False);
            Assert.That(obcon.ClocksUntilWork(), Is.Zero);
            obcon.Clock(new SchedulerTick(0, 0, 1));
            Assert.That(obcon.ReceiveAvailable, Is.True);
        }

        /// <summary>
        /// A look at the receive register shows the frame at the head and leaves it there, also in the
        /// middle of the two-byte read of the program.
        /// </summary>
        [Test]
        public void Receive_ALookTakesNoFrame()
        {
            NDOBCON obcon = new NDOBCON { AutoReplyEnabled = false };
            IMemoryDevice rx = obcon.CreateReceivePort(RxAddress);
            obcon.QueueReceiveFrame(0x1234);
            obcon.QueueReceiveFrame(0x5678);

            Assert.That(rx.PeekByte(RxAddress), Is.EqualTo(0x12));
            Assert.That(rx.PeekByte(RxAddress + 1), Is.EqualTo(0x34));

            byte high = rx.ReadByte(RxAddress);
            Assert.That(rx.PeekByte(RxAddress + 1), Is.EqualTo(0x34), "the low half the program reads next");
            byte low = rx.ReadByte(RxAddress + 1);
            Assert.That((high << 8) | low, Is.EqualTo(0x1234));
            Assert.That(ReadFrame(rx, RxAddress), Is.EqualTo(0x5678));
        }
    }
}
