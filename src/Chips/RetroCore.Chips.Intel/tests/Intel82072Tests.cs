//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.Floppy;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The Intel 82072 floppy controller, one test per behaviour taken from the 82077AA
    /// data sheet (Intel 290166-007), section numbers as in the chip's remarks.
    /// </summary>
    [TestFixture]
    public class Intel82072Tests
    {
        private const uint Base = 0xF720_0000;
        private const uint Msr = Base;
        private const uint Fifo = Base + 1;

        // The 24 MHz the Sun machines clock the core at.
        private const double CoreClockHz = 24_000_000;
        private const long CoreClocksPerMillisecond = 24_000;

        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
        }

        [Test]
        public void Maps_TwoBytes()
        {
            Intel82072 fdc = new Intel82072(Base);
            Assert.That(fdc.StartAddress, Is.EqualTo(Base));
            Assert.That(fdc.EndAddress, Is.EqualTo(Base + 1));
            Assert.That(fdc.IsMappedAddress(Base + 1), Is.True);
            Assert.That(fdc.IsMappedAddress(Base + 2), Is.False);
            Assert.That(fdc.IsMappedAddress(Base - 1), Is.False);
        }

        [Test]
        public void AfterReset_MsrIsReadyForACommand()
        {
            // 77 2.1.6: RQM = 1, DIO = 0, CB = 0.
            Intel82072 fdc = new Intel82072(Base);
            Assert.That(fdc.ReadByte(Msr), Is.EqualTo(Intel82072.MSR_RQM));
        }

        [Test]
        public void Reset_DataRateIs250K()
        {
            // 77 8.2: reset sets 250 Kbps (DRATE 10).
            Intel82072 fdc = new Intel82072(Base);
            Assert.That(fdc.DataRateSelect & 3, Is.EqualTo(2));
        }

        [Test]
        public void Polling_AfterReset_RaisesOneInterrupt_ThenFourStatuses()
        {
            // 77 7.4 / 8.2: one interrupt, then four SENSE INTERRUPT STATUS with IC = 11.
            Intel82072 fdc = new Intel82072(Base);
            List<bool> seen = new List<bool>();
            fdc.OnInterruptChanged += a => seen.Add(a);

            Advance(fdc, 100_000);
            Assert.That(fdc.InterruptAsserted, Is.False, "not before the polling loop ends");
            Advance(fdc, 200_000);
            Assert.That(fdc.InterruptAsserted, Is.True, "polling loop done after 250 us at 250 Kbps");

            for (int unit = 0; unit < 4; unit++)
            {
                fdc.WriteByte(Fifo, 0x08);
                Assert.That(fdc.ReadByte(Msr) & (Intel82072.MSR_RQM | Intel82072.MSR_DIO),
                    Is.EqualTo(Intel82072.MSR_RQM | Intel82072.MSR_DIO), "result phase");
                byte st0 = fdc.ReadByte(Fifo);
                byte pcn = fdc.ReadByte(Fifo);
                Assert.That(st0, Is.EqualTo((byte)(Intel82072.ST0_POLLING | unit)), $"unit {unit}");
                Assert.That(pcn, Is.EqualTo((byte)0));
                Assert.That(fdc.InterruptAsserted, Is.False, "INT only until the first sense (77 8.2)");
            }
            Assert.That(seen, Is.EqualTo(new[] { true, false }));

            fdc.WriteByte(Fifo, 0x08);
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID), "nothing pending gives 0x80");
            Assert.That(fdc.ReadByte(Msr), Is.EqualTo(Intel82072.MSR_RQM));
        }

        [Test]
        public void SoftwareReset_TurnsPollingBackOn()
        {
            Intel82072 fdc = new Intel82072(Base);
            Configure(fdc, 0x00, 0x10, 0x00);   // POLL = 1 disables polling
            fdc.WriteByte(Msr, Intel82072.DSR_RESET | 0x02);
            Advance(fdc, 1_000_000);
            // A software reset returns CONFIGURE to its defaults (82072 has no LOCK, 77 5.3.2),
            // so polling is on again.
            Assert.That(fdc.InterruptAsserted, Is.True);
        }

        [Test]
        public void Configure_PollDisabled_StopsAPendingPoll()
        {
            Intel82072 fdc = new Intel82072(Base);
            Configure(fdc, 0x00, 0x10, 0x00);
            Advance(fdc, 1_000_000);
            Assert.That(fdc.InterruptAsserted, Is.False);
        }

        [Test]
        public void InvalidCommand_GivesOneResultByte0x80_NoInterrupt()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.WriteByte(Fifo, 0x00);
            Assert.That(fdc.ReadByte(Msr) & Intel82072.MSR_DIO, Is.EqualTo(Intel82072.MSR_DIO));
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID));
            Assert.That(fdc.ReadByte(Msr), Is.EqualTo(Intel82072.MSR_RQM));
            Assert.That(fdc.InterruptAsserted, Is.False);
        }

        [Test]
        public void Specify_StoresValues_DumpregReturnsThem()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.WriteByte(Fifo, 0x03);
            Assert.That(fdc.ReadByte(Msr) & Intel82072.MSR_CB, Is.EqualTo(Intel82072.MSR_CB), "command phase");
            fdc.WriteByte(Fifo, 0xDF);
            fdc.WriteByte(Fifo, 0x03);
            Assert.That(fdc.ReadByte(Msr), Is.EqualTo(Intel82072.MSR_RQM), "no result phase");

            Configure(fdc, 0x2A, 0x58, 0x07);

            fdc.WriteByte(Fifo, 0x0E);
            byte[] dump = new byte[10];
            for (int i = 0; i < 10; i++) dump[i] = fdc.ReadByte(Fifo);
            Assert.That(dump[4], Is.EqualTo((byte)0xDF), "SRT/HUT");
            Assert.That(dump[5], Is.EqualTo((byte)0x03), "HLT/ND");
            Assert.That(dump[7], Is.EqualTo((byte)0x2A), "82072 CONFIGURE byte 1 (motor-off timeout)");
            Assert.That(dump[8], Is.EqualTo((byte)0x58), "EIS/EFIFO/POLL/FIFOTHR");
            Assert.That(dump[9], Is.EqualTo((byte)0x07), "PRETRK");
            Assert.That(fdc.ReadByte(Msr), Is.EqualTo(Intel82072.MSR_RQM));
        }

        [Test]
        public void SoftwareReset_KeepsSpecify()
        {
            // 77 2.2.1: SPECIFY values survive a reset.
            Intel82072 fdc = new Intel82072(Base);
            Specify(fdc, 0xAF, 0x02);
            fdc.WriteByte(Msr, Intel82072.DSR_RESET | 0x02);
            DrainPolling(fdc);
            fdc.WriteByte(Fifo, 0x0E);
            byte[] dump = new byte[10];
            for (int i = 0; i < 10; i++) dump[i] = fdc.ReadByte(Fifo);
            Assert.That(dump[4], Is.EqualTo((byte)0xAF));
            Assert.That(dump[5], Is.EqualTo((byte)0x02));
        }

        [Test]
        public void SenseDriveStatus_NoDrive_LinesInactive()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.WriteByte(Fifo, 0x04);
            fdc.WriteByte(Fifo, 0x05);   // head 1, unit 1
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo((byte)(Intel82072.ST3_ALWAYS_ONE | 0x05)));
        }

        [Test]
        public void SenseDriveStatus_DriveOnTrack0_WriteProtected()
        {
            Intel82072 fdc = new Intel82072(Base);
            FakeDrive drive = new FakeDrive(0) { WriteProtect = true };
            fdc.DriveResolver = unit => unit == 1 ? drive : null;
            fdc.WriteByte(Fifo, 0x04);
            fdc.WriteByte(Fifo, 0x01);
            Assert.That(fdc.ReadByte(Fifo),
                Is.EqualTo((byte)(Intel82072.ST3_ALWAYS_ONE | Intel82072.ST3_TRACK0 | Intel82072.ST3_WRITE_PROTECT | 0x01)));
        }

        [Test]
        public void Recalibrate_StepsOutUntilTrack0_ThenSeekEnd()
        {
            Intel82072 fdc = new Intel82072(Base);
            DrainPolling(fdc);
            FakeDrive drive = new FakeDrive(5);
            fdc.DriveResolver = unit => unit == 1 ? drive : null;
            Specify(fdc, 0xC0, 0x02);   // SRT 0xC: 4 ms at 500K, 8 ms at 250K

            fdc.WriteByte(Fifo, 0x07);
            fdc.WriteByte(Fifo, 0x01);
            Assert.That(fdc.ReadByte(Msr) & 0x02, Is.EqualTo(0x02), "DRV1 BUSY");
            Assert.That(fdc.ReadByte(Msr) & Intel82072.MSR_CB, Is.EqualTo(0), "command phase over");
            Assert.That(drive.Track, Is.EqualTo(4), "first pulse at once");

            Advance(fdc, 8_000_000 * 4L);
            Assert.That(drive.Track, Is.EqualTo(0));
            Assert.That(fdc.InterruptAsserted, Is.False, "TRK0 is seen on the next step time");
            Advance(fdc, 8_000_000);
            Assert.That(fdc.InterruptAsserted, Is.True);

            fdc.WriteByte(Fifo, 0x08);
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo((byte)(Intel82072.ST0_SEEK_END | 1)));
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo((byte)0));
            Assert.That(fdc.ReadByte(Msr) & 0x02, Is.EqualTo(0), "busy ends at the sense");
            Assert.That(fdc.InterruptAsserted, Is.False);
            Assert.That(drive.StepsOut, Is.EqualTo(5));
        }

        [Test]
        public void Recalibrate_NoDrive_EquipmentCheckAfter79Steps()
        {
            // 77 5.2.2: no TRK0 after 79 pulses gives SE, EC and IC = 01.
            Intel82072 fdc = new Intel82072(Base);
            DrainPolling(fdc);
            Specify(fdc, 0xF0, 0x02);   // SRT 0xF: 1 ms at 500K, 2 ms at 250K

            fdc.WriteByte(Fifo, 0x07);
            fdc.WriteByte(Fifo, 0x01);
            Advance(fdc, 2_000_000L * 77);
            Assert.That(fdc.InterruptAsserted, Is.False);
            Advance(fdc, 2_000_000L * 2);
            Assert.That(fdc.InterruptAsserted, Is.True);

            fdc.WriteByte(Fifo, 0x08);
            Assert.That(fdc.ReadByte(Fifo),
                Is.EqualTo((byte)(Intel82072.ST0_ABNORMAL | Intel82072.ST0_SEEK_END | Intel82072.ST0_EQUIPMENT_CHECK | 1)));
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo((byte)0));
        }

        [Test]
        public void Seek_StepsToTheNewCylinder()
        {
            Intel82072 fdc = new Intel82072(Base);
            DrainPolling(fdc);
            FakeDrive drive = new FakeDrive(0);
            fdc.DriveResolver = unit => unit == 1 ? drive : null;
            Specify(fdc, 0xF0, 0x02);

            fdc.WriteByte(Fifo, 0x0F);
            fdc.WriteByte(Fifo, 0x01);
            fdc.WriteByte(Fifo, 3);
            Advance(fdc, 2_000_000L * 3);
            Assert.That(drive.Track, Is.EqualTo(3));
            Assert.That(fdc.PresentCylinder(1), Is.EqualTo((byte)3));
            Assert.That(fdc.InterruptAsserted, Is.True);

            fdc.WriteByte(Fifo, 0x08);
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo((byte)(Intel82072.ST0_SEEK_END | 1)));
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo((byte)3));
        }

        [Test]
        public void Seek_ToThePresentCylinder_EndsAtOnce()
        {
            Intel82072 fdc = new Intel82072(Base);
            DrainPolling(fdc);
            fdc.WriteByte(Fifo, 0x0F);
            fdc.WriteByte(Fifo, 0x00);
            fdc.WriteByte(Fifo, 0);
            Assert.That(fdc.InterruptAsserted, Is.True);
        }

        [Test]
        public void StepTime_ScalesWithDataRate()
        {
            // 77 Table 5-10: SRT 0xF is 0.5 ms at 1 Mbps.
            Intel82072 fdc = new Intel82072(Base);
            fdc.WriteByte(Msr, 0x03);
            DrainPolling(fdc);
            FakeDrive drive = new FakeDrive(0);
            fdc.DriveResolver = unit => drive;
            Specify(fdc, 0xF0, 0x02);
            fdc.WriteByte(Fifo, 0x0F);
            fdc.WriteByte(Fifo, 0x00);
            fdc.WriteByte(Fifo, 4);
            Assert.That(drive.Track, Is.EqualTo(1));
            Advance(fdc, 500_000L * 3);
            Assert.That(drive.Track, Is.EqualTo(4));
        }

        [Test]
        public void PowerDown_Throws()
        {
            Intel82072 fdc = new Intel82072(Base);
            Assert.Throws<NotSupportedException>(() => fdc.WriteByte(Msr, Intel82072.DSR_POWER_DOWN));
        }

        [TestCase((byte)0x46)]   // READ DATA, MFM
        [TestCase((byte)0x45)]   // WRITE DATA, MFM
        [TestCase((byte)0x4A)]   // READ ID
        [TestCase((byte)0x4D)]   // FORMAT TRACK
        public void DataCommands_Throw(byte command)
        {
            Intel82072 fdc = new Intel82072(Base);
            Assert.Throws<NotSupportedException>(() => fdc.WriteByte(Fifo, command));
        }

        [TestCase((byte)0x10)]   // VERSION
        [TestCase((byte)0x12)]   // PERPENDICULAR MODE
        [TestCase((byte)0x94)]   // LOCK
        [TestCase((byte)0x0B)]   // MOTOR (82072 only)
        [TestCase((byte)0x8F)]   // RELATIVE SEEK
        public void CommandsUnknownOnThe82072_Throw(byte command)
        {
            Intel82072 fdc = new Intel82072(Base);
            Assert.Throws<NotSupportedException>(() => fdc.WriteByte(Fifo, command));
        }

        [Test]
        public void FifoRead_WithNoResult_Throws()
        {
            Intel82072 fdc = new Intel82072(Base);
            Assert.Throws<InvalidOperationException>(() => fdc.ReadByte(Fifo));
        }

        [Test]
        public void PeekByte_DoesNotConsumeTheResult()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.WriteByte(Fifo, 0x08);
            Assert.That(fdc.PeekByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID));
            Assert.That(fdc.ReadByte(Msr) & Intel82072.MSR_DIO, Is.EqualTo(Intel82072.MSR_DIO));
            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID));
        }

        // Peek-does-not-mutate contract for the Cli chip browser: peeks leave the result
        // byte in the FIFO (MSR still shows the result phase); a live read takes it out.
        [Test]
        public void PeekFifo_LeavesResultPhase_LiveReadEndsIt()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.WriteByte(Fifo, 0x08);
            Assert.That(fdc.PeekByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID));
            Assert.That(fdc.PeekByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID));
            Assert.That(fdc.PeekByte(Msr) & Intel82072.MSR_DIO, Is.EqualTo(Intel82072.MSR_DIO), "peek must not take the byte");

            Assert.That(fdc.ReadByte(Fifo), Is.EqualTo(Intel82072.ST0_INVALID), "live read returns the byte");
            Assert.That(fdc.PeekByte(Msr), Is.EqualTo(Intel82072.MSR_RQM), "live read DID end the result phase");
            Assert.That(fdc.PeekByte(Fifo), Is.EqualTo(0), "an empty FIFO peeks as 0");
        }

        // The core tells the scheduler how many of its clocks pass before its next timer runs
        // out, so it is not clocked in between; with no timer armed it is not clocked at all.
        [Test]
        public void Sleeping_AnswersThePollingLoop_ThenNoWork()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.AttachWake(() => { }, CoreClockHz);
            fdc.Clock(new SchedulerTick(0, 0));
            long untilPoll = fdc.ClocksUntilWork();
            Assert.That(untilPoll, Is.GreaterThan(0));
            Assert.That(untilPoll, Is.LessThan(CoreClocksPerMillisecond), "the polling loop ends within a millisecond");

            DrainPolling(fdc);

            Assert.That(fdc.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void Sleeping_ASeekAnswersTheClockBeforeItsNextStep()
        {
            Intel82072 fdc = new Intel82072(Base);
            fdc.AttachWake(() => { }, CoreClockHz);
            DrainPolling(fdc);
            FakeDrive drive = new FakeDrive(0);
            fdc.DriveResolver = unit => drive;
            Specify(fdc, 0xF0, 0x02);   // SRT 0xF: 2 ms at 250K

            fdc.WriteByte(Fifo, 0x0F);
            fdc.WriteByte(Fifo, 0x00);
            fdc.WriteByte(Fifo, 3);

            // 2 ms is 48000 clocks at 24 MHz: skip 47999, the 48000th steps.
            Assert.That(fdc.ClocksUntilWork(), Is.EqualTo(2 * CoreClocksPerMillisecond - 1));
        }

        // A seek written after a long sleep must step from the write, not from the last clock:
        // the time slept is not step time.
        [Test]
        public void Sleeping_ASeekAfterALongSleep_StepsFromTheWrite()
        {
            Intel82072 fdc = new Intel82072(Base);
            DrainPolling(fdc);                          // last clock at 1 ms
            long wakeNow = 50_000_000;                  // the scheduler's time when the CPU writes
            int wakes = 0;
            // What the scheduler does on a wake: one clock call up to now.
            fdc.AttachWake(() => { wakes++; fdc.Clock(new SchedulerTick(wakeNow, 0, 1)); }, CoreClockHz);
            FakeDrive drive = new FakeDrive(0);
            fdc.DriveResolver = unit => drive;
            Specify(fdc, 0xF0, 0x02);   // SRT 0xF: 2 ms at 250K

            fdc.WriteByte(Fifo, 0x0F);
            fdc.WriteByte(Fifo, 0x00);
            fdc.WriteByte(Fifo, 3);
            Assert.That(drive.Track, Is.EqualTo(1), "the first pulse goes at once");

            fdc.Clock(new SchedulerTick(wakeNow + 1_900_000, 0));
            Assert.That(drive.Track, Is.EqualTo(1), "1.9 ms after the write is before the second pulse");

            fdc.Clock(new SchedulerTick(wakeNow + 2_000_000, 0));
            Assert.That(drive.Track, Is.EqualTo(2));
            Assert.That(wakes, Is.GreaterThan(0), "a register write wakes the scheduler");
        }

        private void Advance(Intel82072 fdc, long ns)
        {
            // Small ticks, as the scheduler would deliver them.
            if (_now == 0) fdc.Clock(new SchedulerTick(0, 0));
            long end = _now + ns;
            while (_now < end)
            {
                long step = end - _now;
                if (step > 100_000) step = 100_000;
                _now += step;
                fdc.Clock(new SchedulerTick(_now, 0));
            }
        }

        private void DrainPolling(Intel82072 fdc)
        {
            Advance(fdc, 1_000_000);
            for (int i = 0; i < 4; i++)
            {
                fdc.WriteByte(Fifo, 0x08);
                fdc.ReadByte(Fifo);
                fdc.ReadByte(Fifo);
            }
        }

        private static void Specify(Intel82072 fdc, byte srtHut, byte hltNd)
        {
            fdc.WriteByte(Fifo, 0x03);
            fdc.WriteByte(Fifo, srtHut);
            fdc.WriteByte(Fifo, hltNd);
        }

        private static void Configure(Intel82072 fdc, byte b1, byte b2, byte pretrk)
        {
            fdc.WriteByte(Fifo, 0x13);
            fdc.WriteByte(Fifo, b1);
            fdc.WriteByte(Fifo, b2);
            fdc.WriteByte(Fifo, pretrk);
        }

        private sealed class FakeDrive : Intel82072.IDrive
        {
            public FakeDrive(int track)
            {
                Track = track;
            }

            public int Track { get; private set; }

            public int StepsOut { get; private set; }

            public bool Track0 => Track == 0;

            public bool WriteProtect { get; set; }

            public void Step(bool towardSpindle)
            {
                if (towardSpindle)
                {
                    Track++;
                    return;
                }
                StepsOut++;
                if (Track > 0) Track--;
            }
        }
    }
}
