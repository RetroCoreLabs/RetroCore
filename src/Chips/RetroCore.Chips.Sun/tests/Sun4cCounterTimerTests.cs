//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The Sun-4c counter/timers, one test per rule of the S4 Chip Set (960-1043-03) PDF
    /// p236-237 (S4-MMU p10-11) and the Programmer's Model 4.2.1.4 (PDF p20).
    /// </summary>
    [TestFixture]
    public class Sun4cCounterTimerTests
    {
        private const uint Base = 0xF300_0000;
        private const uint Counter0 = Base + 0x0;
        private const uint Limit0 = Base + 0x4;
        private const uint Counter1 = Base + 0x8;
        private const uint Limit1 = Base + 0xC;

        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
        }

        [Test]
        public void Reset_CountersOneMicrosecond_LimitsZero()
        {
            // "set to 1.0 uSec on SB_RESET_"; "The Comparator Value ... is set to all 0's on Reset".
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Usec(1)));
            Assert.That(ReadWord(ct, Counter1), Is.EqualTo(Usec(1)));
            Assert.That(ReadWord(ct, Limit0), Is.EqualTo(0u));
            Assert.That(ReadWord(ct, Limit1), Is.EqualTo(0u));
            Assert.That(ct.Level10Asserted, Is.False);
            Assert.That(ct.Level14Asserted, Is.False);
        }

        [Test]
        public void Count_GoesUpOnceAMicrosecond_AtBit10()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(100_000));
            Advance(ct, 5_000);
            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Usec(6)), "1 us after the limit write, +5");
            Assert.That(ReadWord(ct, Counter0) & 0x3FF, Is.EqualTo(0u), "bits 9:0 read 0");
        }

        [Test]
        public void LimitWrite_SetsCounterBackToOneMicrosecond()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(100_000));
            Advance(ct, 50_000);
            WriteWord(ct, Limit0, Usec(200_000));
            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Usec(1)));
            Assert.That(ReadWord(ct, Limit0), Is.EqualTo(Usec(200_000)));
        }

        [Test]
        public void Match_ThenNextIncrement_BackToOne_SetsLInBoth_RaisesLevel10()
        {
            // "If the Counter and Comparator bits match, the counter is set back to 1.0 on the
            // next increment. As the counter is set an interrupt occurs".
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            List<bool> seen = new List<bool>();
            ct.OnLevel10Changed += a => seen.Add(a);
            WriteWord(ct, Limit0, Usec(4));

            Advance(ct, 3_000);
            Assert.That(PeekWord(ct, Counter0), Is.EqualTo(Usec(4)), "the match is visible");
            Assert.That(ct.Level10Asserted, Is.False);
            Advance(ct, 1_000);
            Assert.That(ct.Level10Asserted, Is.True);
            Assert.That(ct.Level14Asserted, Is.False);

            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Sun4cCounterTimer.LimitReachedBit | Usec(1)));
            Assert.That(ct.Level10Asserted, Is.True, "a counter read does not clear the interrupt");
            Assert.That(seen, Is.EqualTo(new[] { true }));
        }

        [Test]
        public void WholeWordLimitRead_ClearsBothLBits_AndTheInterrupt()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit1, Usec(3));
            Advance(ct, 3_000);
            Assert.That(ct.Level14Asserted, Is.True);

            Assert.That(ReadWord(ct, Limit1), Is.EqualTo(Sun4cCounterTimer.LimitReachedBit | Usec(3)), "L shows in the limit too");
            Assert.That(ct.Level14Asserted, Is.False);
            Assert.That(ReadWord(ct, Counter1) & Sun4cCounterTimer.LimitReachedBit, Is.EqualTo(0u));
            Assert.That(ReadWord(ct, Limit1) & Sun4cCounterTimer.LimitReachedBit, Is.EqualTo(0u));
        }

        [Test]
        public void PartLimitRead_DoesNotClear()
        {
            // "Cleared when Limit Register is read (read Word only)".
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(3));
            Advance(ct, 3_000);
            Assert.That(ct.ReadByte(Limit0) & 0x80, Is.EqualTo(0x80), "a byte read of the L byte");
            Advance(ct, 100);
            ct.ReadByte(Limit0 + 2);
            ct.ReadByte(Limit0 + 3);
            Assert.That(ct.Level10Asserted, Is.True);
        }

        [Test]
        public void Interrupt_IsALevel_HeldUntilTheLimitIsRead()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            List<bool> seen = new List<bool>();
            ct.OnLevel10Changed += a => seen.Add(a);
            WriteWord(ct, Limit0, Usec(3));
            Advance(ct, 10_000);   // several periods, nobody reads
            Assert.That(ct.Level10Asserted, Is.True);
            Assert.That(seen, Is.EqualTo(new[] { true }));
            ReadWord(ct, Limit0);
            Advance(ct, 3_000);
            Assert.That(seen, Is.EqualTo(new[] { true, false, true }));
        }

        [Test]
        public void TwoTimers_AreIndependent()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(100_000));
            WriteWord(ct, Limit1, Usec(100_000));
            Advance(ct, 5_000);
            WriteWord(ct, Limit1, Usec(50));
            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Usec(6)));
            Assert.That(ReadWord(ct, Counter1), Is.EqualTo(Usec(1)));
        }

        [Test]
        public void TimeIsEmulatedTime_NotTicks()
        {
            // 999 ns is less than a microsecond, however many ticks carry it.
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(100_000));
            Tick(ct, 0);
            for (int i = 0; i < 999; i++) Tick(ct, 1);
            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Usec(1)));
            Tick(ct, 1);
            Assert.That(ReadWord(ct, Counter0), Is.EqualTo(Usec(2)));
        }

        [Test]
        public void WordRead_IsTakenAtItsFirstByte_ClearsAtItsLast()
        {
            // "Counter increments are internally held off until the read completes".
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(3));
            Advance(ct, 3_000);
            byte b0 = ct.ReadByte(Limit0);
            byte b1 = ct.ReadByte(Limit0 + 1);
            byte b2 = ct.ReadByte(Limit0 + 2);
            Assert.That(ct.Level10Asserted, Is.True, "not cleared before the word is complete");
            byte b3 = ct.ReadByte(Limit0 + 3);
            Assert.That(ct.Level10Asserted, Is.False);
            uint word = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
            Assert.That(word, Is.EqualTo(Sun4cCounterTimer.LimitReachedBit | Usec(3)), "the word as it was at byte 0");
        }

        [Test]
        public void HalfwordLimitWrite_SetsTheLowHalf()
        {
            // The 8-bit interface (PDF p237): the SS1+ PROM writes limit 0 with one sth to +6.
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(100_000));
            Advance(ct, 5_000);
            ct.WriteByte(Limit0 + 2, 0x28);
            ct.WriteByte(Limit0 + 3, 0x00);
            Assert.That(PeekWord(ct, Limit0), Is.EqualTo((Usec(100_000) & 0xFFFF_0000u) | 0x2800u));
            Assert.That(PeekWord(ct, Counter0), Is.EqualTo(Usec(1)));
        }

        [Test]
        public void CounterWrite_ForTesting_StoresTheValue()
        {
            // "Both Counters are separately writeable for testing purposes."
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Counter1, Usec(1234));
            Assert.That(PeekWord(ct, Counter1), Is.EqualTo(Usec(1234)));
            Assert.That(PeekWord(ct, Counter0), Is.EqualTo(Usec(1)));
        }

        [Test]
        public void PeekByte_ClearsNothing()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(3));
            Advance(ct, 3_000);
            Assert.That(PeekWord(ct, Limit0) & Sun4cCounterTimer.LimitReachedBit, Is.EqualTo(Sun4cCounterTimer.LimitReachedBit));
            Assert.That(ct.Level10Asserted, Is.True);
        }

        // Peek-does-not-mutate contract for the Cli chip browser: a whole-word peek of a
        // limit keeps L and the interrupt, and a peek of byte 0 does not start a word read
        // that later CPU byte reads would finish. A live whole-word read still clears both.
        [Test]
        public void PeekWord_KeepsLAndInterrupt_LiveWordReadStillClears()
        {
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            WriteWord(ct, Limit0, Usec(3));
            Advance(ct, 3_000);

            Assert.That(PeekWord(ct, Limit0), Is.EqualTo(Sun4cCounterTimer.LimitReachedBit | Usec(3)));
            Assert.That(ct.Level10Asserted, Is.True, "a whole-word peek must not clear the interrupt");
            Assert.That(PeekWord(ct, Counter0) & Sun4cCounterTimer.LimitReachedBit, Is.EqualTo(Sun4cCounterTimer.LimitReachedBit),
                "a whole-word peek must not clear L");

            // A peek of byte 0 then CPU reads of bytes 1-3: no word read was started, so
            // the last byte does not acknowledge the limit.
            ct.PeekByte(Limit0);
            ct.ReadByte(Limit0 + 1);
            ct.ReadByte(Limit0 + 2);
            ct.ReadByte(Limit0 + 3);
            Assert.That(ct.Level10Asserted, Is.True, "a peek of byte 0 must not start a word read");

            Assert.That(ReadWord(ct, Limit0), Is.EqualTo(Sun4cCounterTimer.LimitReachedBit | Usec(3)), "live read returns L");
            Assert.That(ct.Level10Asserted, Is.False, "live whole-word read DID clear the interrupt");
            Assert.That(PeekWord(ct, Limit0) & Sun4cCounterTimer.LimitReachedBit, Is.EqualTo(0u), "live whole-word read DID clear L");
        }

        [Test]
        public void FreeRun_OverflowsToZero_AndInterrupts()
        {
            // Limit 0: "Interrupts will occur when the counter overflows back to zero,
            // approximately every 2 seconds" (Programmer's Model p12).
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            Tick(ct, 0);
            Tick(ct, 0x1F_FFFEL * 1000);
            Assert.That(PeekWord(ct, Counter0), Is.EqualTo(Usec(0x1F_FFFF)));
            Assert.That(ct.Level10Asserted, Is.False);
            Tick(ct, 1000);
            Assert.That(PeekWord(ct, Counter0), Is.EqualTo(Sun4cCounterTimer.LimitReachedBit));
            Assert.That(ct.Level10Asserted, Is.True);
            Assert.That(ct.Level14Asserted, Is.True, "counter 1 free-runs the same way");
        }

        [Test]
        public void IMemoryDevice_AddressRange()
        {
            IMemoryDevice ct = new Sun4cCounterTimer(Base);
            Assert.That(ct.StartAddress, Is.EqualTo(Base));
            Assert.That(ct.EndAddress, Is.EqualTo(Base + 0x0Fu));
            Assert.That(ct.Size, Is.EqualTo(0x10u));
            Assert.That(ct.IsMappedAddress(Base - 1), Is.False);
            Assert.That(ct.IsMappedAddress(Base + 0x10), Is.False);
        }

        [Test]
        public void ThroughTheBus_WordWriteAndRead_ReachTheChip()
        {
            // A 32-bit bus access reaches the chip as bytes +0 to +3 in order.
            Sun4cCounterTimer ct = new Sun4cCounterTimer(Base);
            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(ct);
            bus.SetEndian(Endian.BigEndian);
            bus.WriteMemory32(Limit0, Usec(3));
            Advance(ct, 3_000);
            Assert.That(bus.ReadMemory32(Limit0), Is.EqualTo(Sun4cCounterTimer.LimitReachedBit | Usec(3)));
            Assert.That(ct.Level10Asserted, Is.False);
        }

        private static uint Usec(uint usec) => usec << Sun4cCounterTimer.CountShift;

        private static uint ReadWord(Sun4cCounterTimer ct, uint address)
        {
            uint b0 = ct.ReadByte(address);
            uint b1 = ct.ReadByte(address + 1);
            uint b2 = ct.ReadByte(address + 2);
            uint b3 = ct.ReadByte(address + 3);
            return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
        }

        private static uint PeekWord(Sun4cCounterTimer ct, uint address)
        {
            uint b0 = ct.PeekByte(address);
            uint b1 = ct.PeekByte(address + 1);
            uint b2 = ct.PeekByte(address + 2);
            uint b3 = ct.PeekByte(address + 3);
            return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
        }

        private static void WriteWord(Sun4cCounterTimer ct, uint address, uint value)
        {
            ct.WriteByte(address, (byte)(value >> 24));
            ct.WriteByte(address + 1, (byte)(value >> 16));
            ct.WriteByte(address + 2, (byte)(value >> 8));
            ct.WriteByte(address + 3, (byte)value);
        }

        private void Tick(Sun4cCounterTimer ct, long ns)
        {
            _now += ns;
            ct.Clock(new SchedulerTick(_now, 0));
        }

        private void Advance(Sun4cCounterTimer ct, long ns)
        {
            // In 100 ns ticks, about two instructions at 20 MHz each.
            if (_now == 0) Tick(ct, 0);
            long end = _now + ns;
            while (_now < end) Tick(ct, 100);
        }
    }
}
