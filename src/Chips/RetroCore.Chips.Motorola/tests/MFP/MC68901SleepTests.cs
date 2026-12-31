//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Testing;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// The MFP sleeps until one of its timers runs out and shows the same as one that gets every clock.
    /// </summary>
    [TestFixture]
    public sealed class MC68901SleepTests
    {
        // The clocks of an Atari ST.
        private const double CpuHz = 8_000_000;
        private const double MfpHz = 2_457_600;
        private const uint Base = 0xFFFA00;

        private const int Iera = 3;
        private const int Imrb = 10;
        private const int Vr = 11;
        private const int Tacr = 12;
        private const int Tbcr = 13;
        private const int Tcdcr = 14;
        private const int Tadr = 15;
        private const int Tddr = 18;

        /// <summary>
        /// Random timer modes, counts, reads, timer inputs, acknowledges and resets at random moments: each
        /// register reads the same, and the interrupt line and the timer outputs change on the same tick.
        /// </summary>
        /// <param name="seed">
        /// The random numbers to use.
        /// </param>
        [Test]
        public void Sleeping_ShowsTheSameAsEveryClock([Values(1, 2, 3, 4)] int seed)
        {
            int tick = 0;
            List<string> sleeperEvents = new List<string>();
            List<string> awakeEvents = new List<string>();
            MC68901MFP sleeper = New(sleeperEvents, () => tick);
            MC68901MFP awake = New(awakeEvents, () => tick);
            SleepCheck check = new SleepCheck(CpuHz, MfpHz, sleeper, awake);
            Random random = new Random(seed);
            int nextAccess = 50;

            for (tick = 0; tick < 3_000_000; tick++)
            {
                check.Tick();
                if (tick != nextAccess) continue;
                nextAccess += random.Next(1, 6000);

                uint address = Base + 1 + 2 * (uint)random.Next(24);
                byte value = (byte)random.Next(256);
                switch (random.Next(12))
                {
                    case 0:
                    case 1:
                        Write(sleeper, awake, random.Next(Tacr, Tcdcr + 1), value);
                        break;
                    case 2:
                    case 3:
                        Write(sleeper, awake, random.Next(Tadr, Tddr + 1), value);
                        break;
                    case 4:
                        Write(sleeper, awake, random.Next(Iera, Vr + 1), value);
                        break;
                    case 5:
                        sleeper.TimerInputA(value > 127);
                        awake.TimerInputA(value > 127);
                        break;
                    case 6:
                        sleeper.TimerInputB(value > 127);
                        awake.TimerInputB(value > 127);
                        break;
                    case 7:
                        Assert.That(sleeper.HandleInterruptAcknowledge(), Is.EqualTo(awake.HandleInterruptAcknowledge()), $"vector at tick {tick}");
                        break;
                    case 8 when random.Next(40) == 0:
                        sleeper.Reset();
                        awake.Reset();
                        break;
                    default:
                        Assert.That(sleeper.PeekByte(address), Is.EqualTo(awake.PeekByte(address)), $"look at {address:X} at tick {tick}");
                        Assert.That(sleeper.ReadByte(address), Is.EqualTo(awake.ReadByte(address)), $"read of {address:X} at tick {tick}");
                        break;
                }
            }

            Assert.That(sleeperEvents, Is.EqualTo(awakeEvents));
            Assert.That(awakeEvents, Has.Count.GreaterThan(100));
        }

        /// <summary>
        /// The counter of a running timer is right at every moment, although the chip is called only when it runs out.
        /// </summary>
        [Test]
        public void ReadingACounter_WhileTheChipSleeps_GivesItsValueNow()
        {
            MC68901MFP sleeper = New(new List<string>(), () => 0);
            MC68901MFP awake = New(new List<string>(), () => 0);
            SleepCheck check = new SleepCheck(CpuHz, MfpHz, sleeper, awake);
            Write(sleeper, awake, Tddr, 0);        // 256 counts
            Write(sleeper, awake, Tcdcr, 0x07);    // timer D: one count in 200 clocks

            for (int tick = 0; tick < 160_000; tick++)
            {
                check.Tick();
                if (tick % 9_973 != 0) continue;
                long before = check.SleeperCalls;
                byte counter = sleeper.ReadByte(Base + 1 + 2 * Tddr);
                Assert.That(counter, Is.EqualTo(awake.ReadByte(Base + 1 + 2 * Tddr)), $"at tick {tick}");
                if (tick > 0) Assert.That(check.SleeperCalls, Is.GreaterThan(before), "the read woke the chip");
            }
            Assert.That(check.SleeperCalls, Is.LessThan(100), $"calls for {check.Clocks} clocks");
        }

        private static MC68901MFP New(List<string> events, Func<int> now)
        {
            MC68901MFP mfp = new MC68901MFP(Base, 0x40, "MFP");
            mfp.OnIRQ += state => events.Add($"{now()} irq {state}");
            mfp.OnTimerOutput += (timer, state) => events.Add($"{now()} timer {timer} {state}");
            mfp.Reset();
            for (int register = Iera; register <= Imrb; register++) Write(mfp, register, register is 3 or 4 or 9 or 10 ? (byte)0xFF : (byte)0);
            Write(mfp, Vr, 0x40);
            return mfp;
        }

        private static void Write(MC68901MFP mfp, int register, byte value) => mfp.WriteByte(Base + 1 + 2 * (uint)register, value);

        private static void Write(MC68901MFP sleeper, MC68901MFP awake, int register, byte value)
        {
            Write(sleeper, register, value);
            Write(awake, register, value);
        }
    }
}
