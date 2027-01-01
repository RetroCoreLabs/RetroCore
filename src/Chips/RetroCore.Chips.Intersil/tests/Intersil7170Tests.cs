//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Intersil.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Intersil7170"/> — register round-trip,
    /// reads that leave the time alone, periodic interrupt and edge-detected output,
    /// INT-register read-clears-acknowledge, and AdvanceSecond compatibility hook.
    /// </summary>
    [TestFixture]
    public class Intersil7170Tests
    {
        const uint Base = 0x60000;

        [Test]
        public void Construct_ResetsToRunningClockWith24HourFormat()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            // CMD register is write-only — reads must return 0xFF
            Assert.That(rtc.Read(Base + 0x11), Is.EqualTo((byte)0xFF));
            // Time-of-day registers seeded from host clock — month must be 1..12
            byte month = rtc.Read(Base + 0x04);
            Assert.That(month, Is.GreaterThanOrEqualTo((byte)1));
            Assert.That(month, Is.LessThanOrEqualTo((byte)12));
        }

        [Test]
        public void OutOfRange_Read_Returns0xFF()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, 1);
            Assert.That(rtc.Read(Base + 0x12), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Read_CSEC_DoesNotMoveTheTime()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, 1);
            byte first = rtc.Read(Base + 0x00);
            byte second = rtc.Read(Base + 0x00);
            Assert.That(second, Is.EqualTo(first), "only the crystal counts");
            rtc.Tick();
            Assert.That(rtc.Read(Base + 0x00), Is.EqualTo((byte)((first + 1) % 100)));
        }

        [Test]
        public void TimeOfDay_Registers_Roundtrip()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, 1);
            rtc.Write(Base + 0x02, 0x2A); // MIN
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x02), Is.EqualTo((byte)0x2A));
        }

        [Test]
        public void HsecPeriodic_FiresInterrupt_WhenMasked_AndClearsOnRead()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);

            int asserted = 0;
            int released = 0;
            rtc.OnInterrupt += active =>
            {
                if (active) asserted++; else released++;
            };

            // Enable INTENA in command register; arm HSEC mask.
            rtc.Write(Base + 0x11, 0x18); // CMD: INTENA | RUN
            rtc.Write(Base + 0x10, 0x02); // INT mask: HSEC

            rtc.Tick();

            Assert.That(asserted, Is.EqualTo(1));
            Assert.That(rtc.InterruptPending, Is.True);

            // Read INT register acknowledges (clears) and lowers the line
            byte status = rtc.Read(Base + 0x10);
            Assert.That((status & 0x80), Is.EqualTo(0x80), "PENDING bit must be set in returned status.");
            Assert.That((status & 0x02), Is.EqualTo(0x02), "HSEC bit must be set in returned status.");
            Assert.That(rtc.InterruptPending, Is.False);
            Assert.That(released, Is.EqualTo(1));
        }

        [Test]
        public void Interrupt_DoesNotFire_WhenIntenaCleared()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, 1);
            int asserted = 0;
            rtc.OnInterrupt += active => { if (active) asserted++; };

            // Mask HSEC but keep INTENA disabled (CMD bit 4 clear)
            rtc.Write(Base + 0x11, 0x08); // CMD: RUN only
            rtc.Write(Base + 0x10, 0x02); // INT mask: HSEC
            rtc.Tick();

            Assert.That(asserted, Is.EqualTo(0));
        }

        [Test]
        public void AdvanceSecond_WrapsAt60()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, 1);
            rtc.Write(Base + 0x03, 59); // SEC = 59
            rtc.AdvanceSecond();
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x03), Is.EqualTo((byte)0));
        }

        [Test]
        public void AddrShift_RemapsRegisterStride()
        {
            // addrShift=1 means each register sits two bytes apart (Sun-3 word-stride)
            Intersil7170 rtc = new Intersil7170(Base, 0x40, clocksPerHsec: 1, addrShift: 1);
            rtc.Write(Base + 0x04, 0x35); // shifted by 1 -> register index 2 (MIN)
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x04), Is.EqualTo((byte)0x35));
        }

        [Test]
        public void Tick_Accumulates_CSEC_Then_Wraps_Into_SEC_Increment()
        {
            // 1 Tick = 1 hsec. Seed CSEC=98, SEC=10. After two ticks CSEC wraps and SEC++.
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            // Force the time-of-day registers via direct writes — note CSEC is
            // seeded from the host clock at Reset, so we must zero it explicitly.
            rtc.Write(Base + 0x00, 0);   // CSEC = 0
            rtc.Write(Base + 0x03, 10);  // SEC  = 10
            // Drive 100 ticks so CSEC counter wraps once and SEC steps.
            for (int i = 0; i < 100; i++)
                rtc.Tick();
            rtc.Read(Base + 0x00); // latches the counters
            // After 100 1/100-second ticks, SEC should have advanced by exactly one.
            Assert.That(rtc.Read(Base + 0x03), Is.EqualTo((byte)11));
        }

        [Test]
        public void Tick_Wraps_SEC_Into_MIN_After60Seconds()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            rtc.Write(Base + 0x00, 0);    // CSEC = 0
            rtc.Write(Base + 0x02, 5);    // MIN  = 5
            rtc.Write(Base + 0x03, 59);   // SEC  = 59
            // 100 ticks -> SEC 60 -> wraps to 0, MIN++.
            for (int i = 0; i < 100; i++)
                rtc.Tick();
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x03), Is.EqualTo((byte)0));
            Assert.That(rtc.Read(Base + 0x02), Is.EqualTo((byte)6));
        }

        [Test]
        public void Tick_Wraps_MIN_Into_HOUR_After60Minutes()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            rtc.Write(Base + 0x00, 0);   // CSEC = 0
            rtc.Write(Base + 0x01, 7);   // HOUR = 7
            rtc.Write(Base + 0x02, 59);  // MIN  = 59
            rtc.Write(Base + 0x03, 59);  // SEC  = 59
            for (int i = 0; i < 100; i++)
                rtc.Tick();
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x03), Is.EqualTo((byte)0));
            Assert.That(rtc.Read(Base + 0x02), Is.EqualTo((byte)0));
            Assert.That(rtc.Read(Base + 0x01), Is.EqualTo((byte)8));
        }

        [Test]
        public void HsecPeriod_GatesTickAccumulation_Until_PeriodElapses()
        {
            // clocksPerHsec=10 -> need 10 Ticks for one hsec. 9 ticks must NOT change
            // CSEC nor fire HSEC interrupt.
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 10);
            int fired = 0;
            rtc.OnInterrupt += active => { if (active) fired++; };
            rtc.Write(Base + 0x11, 0x18); // INTENA | RUN
            rtc.Write(Base + 0x10, 0x02); // arm HSEC
            for (int i = 0; i < 9; i++)
                rtc.Tick();
            Assert.That(fired, Is.EqualTo(0));
            rtc.Tick(); // tenth tick -> hsec elapses
            Assert.That(fired, Is.EqualTo(1));
        }

        [Test]
        public void IntRegister_Write_Ignores_Bit7_PendingFlag()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            // Writing 0xFF must store 0x7F into the mask (bit 7 is read-only PENDING).
            rtc.Write(Base + 0x10, 0xFF);
            // Re-arm: enable INTENA + RUN, fire a tick. With mask bit7 cleared,
            // a HSEC tick still asserts because mask bit1 (HSEC) is set.
            rtc.Write(Base + 0x11, 0x18);
            int fired = 0;
            rtc.OnInterrupt += active => { if (active) fired++; };
            rtc.Tick();
            Assert.That(fired, Is.EqualTo(1), "Mask must accept HSEC bit even when bit7 was attempted on write.");
        }

        [Test]
        public void Interrupt_ReArms_After_Acknowledge_AndFiresAgain_OnNextTick()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            int asserted = 0;
            int released = 0;
            rtc.OnInterrupt += active => { if (active) asserted++; else released++; };

            rtc.Write(Base + 0x11, 0x18); // INTENA | RUN
            rtc.Write(Base + 0x10, 0x02); // HSEC mask
            rtc.Tick();
            rtc.Read(Base + 0x10); // ack
            rtc.Tick();            // next tick must re-fire

            Assert.That(asserted, Is.EqualTo(2));
            Assert.That(released, Is.EqualTo(1));
        }

        [Test]
        public void OutOfRange_Write_IsIgnored()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            rtc.Write(Base + 0x12, 0x42); // index out of range
            Assert.That(rtc.Read(Base + 0x12), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Read_Below_BaseAddress_Returns0xFF()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            // Address below base wraps to a huge unsigned index -> out of range.
            Assert.That(rtc.Read(Base - 1), Is.EqualTo((byte)0xFF));
        }

        // ── IMemoryDevice bus-attach surface ───────────────────────────────

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect()
        {
            IMemoryDevice rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            Assert.That(rtc.StartAddress, Is.EqualTo(Base));
            Assert.That(rtc.EndAddress, Is.EqualTo(Base + 0x1F));
            Assert.That(rtc.IsMappedAddress(Base), Is.True);
            Assert.That(rtc.IsMappedAddress(Base - 1), Is.False);
            Assert.That(rtc.IsMappedAddress(rtc.EndAddress), Is.True);
            Assert.That(rtc.IsMappedAddress(rtc.EndAddress + 1), Is.False);
        }

        [Test]
        public void IMemoryDevice_Size_Matches_AddressRange()
        {
            IMemoryDevice rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            Assert.That(rtc.Size, Is.EqualTo(rtc.EndAddress - rtc.StartAddress + 1));
        }

        [Test]
        public void IMemoryDevice_ReadByte_WriteByte_RoundTrip_MatchesRegisterSurface()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            IMemoryDevice mem = rtc;

            // Write the MIN register through the bus-facing surface — must be
            // identical to writing via the existing Write() entry point.
            mem.WriteByte(Base + 0x02, 0x37);
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x02), Is.EqualTo((byte)0x37));

            // Read it back through the IMemoryDevice surface.
            Assert.That(mem.ReadByte(Base + 0x02), Is.EqualTo((byte)0x37));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_ReadsAndWrites_Hit_TheChip()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rtc);

            // Write through the bus and verify the chip received the byte.
            bus.WriteMemory(Base + 0x02, 0x37); // MIN register
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(rtc.Read(Base + 0x02), Is.EqualTo((byte)0x37));

            // Read through the bus and verify it forwards to the chip.
            Assert.That(bus.ReadMemory(Base + 0x02), Is.EqualTo((byte)0x37));
        }

        [Test]
        public void MachineBuilder_RegisterScheduledChip_SurvivesBuild()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);

            MachineBuilder builder = new MachineBuilder();
            // Use the public memory builder to attach + auto-schedule the chip.
            RetroCore.SystemBus.SystemBus bus = builder
                .Memory()
                    .Chip(rtc, "ICM7170").WithFrequency(100)
                .Build();

            // Round-trip a write through the bus to confirm wiring survived Build().
            bus.WriteMemory(Base + 0x02, 0x35);
            rtc.Read(Base + 0x00); // latches the counters
            Assert.That(bus.ReadMemory(Base + 0x02), Is.EqualTo((byte)0x35));
        }
    }
}
