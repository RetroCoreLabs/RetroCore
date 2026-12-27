//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Paula is not called on clocks where she only counts. Nothing outside may show it.
    /// </summary>
    [TestFixture]
    public class PaulaSleepTests
    {
        private const int ColourClockHz = 3_546_895;
        private const uint Wave = 0x1000;

        private static readonly int[] s_periods = { 1, 2, 124, 200, 443, 5000 };

        [Test]
        public void RandomPrograms_GiveTheSameSoundAndRegistersAsAPaulaCalledOnEveryClock([Range(0, 39)] int seed)
        {
            ChipSet every = NewSet(out Recorder everyHeard);
            ChipSet asleep = NewSet(out Recorder asleepHeard);
            DeviceScheduler scheduler = Schedule(asleep, out _);

            Random random = new Random(seed);
            for (int step = 0; step < 400; step++)
            {
                int clocks = random.Next(4) == 0 ? random.Next(1, 3000) : random.Next(1, 40);
                every.Clock(clocks);
                scheduler.ProcessTicks(clocks);

                int action = random.Next(12);
                int channel = 0xA0 + (0x10 * random.Next(4));
                int value = random.Next(0x10000);
                int bits = random.Next(2) == 0 ? 0x8000 : 0;
                bool cell = random.Next(2) == 0;
                int period = s_periods[random.Next(s_periods.Length)];
                Act(every, action, channel, value, bits, period, cell);
                Act(asleep, action, channel, value, bits, period, cell);

                string where = $"seed {seed}, step {step}";
                Assert.That(asleep.Get(AmigaRegister.INTREQR), Is.EqualTo(every.Get(AmigaRegister.INTREQR)), where);
                Assert.That(asleep.Paula.InterruptLevel, Is.EqualTo(every.Paula.InterruptLevel), where);
                // Not on every step, as reading it wakes the chip.
                if (random.Next(4) == 0) Assert.That(asleep.Get(AmigaRegister.SERDATR), Is.EqualTo(every.Get(AmigaRegister.SERDATR)), where);
            }

            // The last sound is handed over at the next change, at most 1000 clocks later.
            every.Clock(3000);
            scheduler.ProcessTicks(3000);
            Assert.That(everyHeard.Samples, Has.Count.GreaterThan(1000));
            Assert.That(asleepHeard.Samples, Is.EqualTo(everyHeard.Samples));
        }

        [Test]
        public void SilentPaula_IsCalledAboutOnceInAThousandClocks()
        {
            ChipSet set = NewSet(out _);
            DeviceScheduler scheduler = Schedule(set, out Counter counter);
            scheduler.ProcessTicks(100_000);
            Assert.That(counter.Calls, Is.InRange(90, 110));
        }

        [Test]
        public void SerialWord_AsksForTheNextOneOnTheSameClockAsAnAwakePaula()
        {
            // 10 bits of 100 clocks (chapter 8, SERPER: the value is the clocks less one).
            ChipSet set = NewSet(out _);
            DeviceScheduler scheduler = Schedule(set, out _);
            scheduler.ProcessTicks(50);
            set.Set(AmigaRegister.SERPER, 99);
            set.Set(AmigaRegister.SERDAT, 0x141);
            scheduler.ProcessTicks(1);
            set.Set(AmigaRegister.INTREQ, 1);
            set.Set(AmigaRegister.SERDAT, 0x142);
            scheduler.ProcessTicks(999);
            Assert.That(set.Get(AmigaRegister.INTREQR) & 1, Is.Zero);
            scheduler.ProcessTicks(1);
            Assert.That(set.Get(AmigaRegister.INTREQR) & 1, Is.EqualTo(1));
        }

        private static void Act(ChipSet set, int action, int channel, int value, int bits, int period, bool cell)
        {
            switch (action)
            {
                case 0: set.Set(AmigaRegister.DMACON, bits | 0x0200 | (value & 0x1F)); break;
                case 1: set.Set(AmigaRegister.ADKCON, bits | (value & 0x7FF)); break;
                case 2: set.Set(channel + 4, (value & 7) + 1); break;
                case 3: set.Set(channel + 6, period); break;
                case 4: set.Set(channel + 8, value & 0x7F); break;
                case 5: set.Set(channel + 0xA, value); break;
                case 6: set.Set(AmigaRegister.INTREQ, value & 0x7FFF); break;
                case 7: set.Set(AmigaRegister.INTENA, bits | 0x4000 | (value & 0x3FFF)); break;
                case 8: set.Set(AmigaRegister.SERPER, value & 0x7F); break;
                case 9: set.Set(AmigaRegister.SERDAT, value); break;
                case 10:
                    // Twice, which starts a transfer; or stops it.
                    set.Set(AmigaRegister.DSKLEN, bits | (value & 0x4007));
                    set.Set(AmigaRegister.DSKLEN, bits | (value & 0x4007));
                    break;
                default:
                    if (!set.Paula.DiskWriteBit(out _)) set.Paula.DiskBit(cell);
                    break;
            }
        }

        private static ChipSet NewSet(out Recorder heard)
        {
            ChipSet set = new ChipSet();
            heard = new Recorder();
            set.Paula.SetSampleRate(48_000);
            set.Paula.RegisterWithSoundMixer(heard);
            for (uint i = 0; i < 64; i++) set.Poke(Wave + (i * 2), (int)((i * 0x1357) & 0xFFFF));
            for (int channel = 0; channel < 4; channel++) set.SetPointer(0xA0 + (0x10 * channel), Wave);
            set.SetPointer(AmigaRegister.DSKPTH, 0x4000);
            return set;
        }

        // The three chips in the order of the machine.
        private static DeviceScheduler Schedule(ChipSet set, out Counter counter)
        {
            DeviceScheduler scheduler = new DeviceScheduler(ColourClockHz);
            counter = new Counter(set.Paula);
            scheduler.RegisterDeviceByInterval(set.Agnus, 1);
            scheduler.RegisterDeviceByInterval(set.Denise, 1);
            scheduler.RegisterDeviceByInterval(counter, 1);
            return scheduler;
        }

        /// <summary>
        /// Counts how often the scheduler calls a chip.
        /// </summary>
        private sealed class Counter : IWakeableDevice
        {
            private readonly IWakeableDevice _chip;

            public Counter(IWakeableDevice chip)
            {
                _chip = chip;
            }

            public int Calls { get; private set; }

            public void AttachWake(DeviceWake wake, double clockHz) => _chip.AttachWake(wake, clockHz);

            public long ClocksUntilWork() => _chip.ClocksUntilWork();

            public void Clock(in SchedulerTick tick)
            {
                Calls++;
                _chip.Clock(in tick);
            }
        }

        private sealed class Recorder : ISoundMixer
        {
            public List<(float Left, float Right)> Samples { get; } = new List<(float Left, float Right)>();

            public int SampleRate => 48_000;

            public void PushSample(ISoundChip chip, float sample) => Samples.Add((sample, sample));

            public void PushSample(ISoundChip chip, float left, float right) => Samples.Add((left, right));

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
