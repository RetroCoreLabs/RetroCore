//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Testing;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The 6522 sleeps while its timers only count, and does the same as one that is clocked on every
    /// clock.
    /// </summary>
    [TestFixture]
    public sealed class MOS6522VIASleepTests
    {
        private const double ChipHz = 1_000_000.0;
        private const double CpuHz = 2_000_000.0;

        /// <summary>
        /// Random reads, writes, debugger reads, pin changes and resets on both chips. Every byte read and,
        /// on every clock of the CPU, the interrupt line, PB7 and the bits asked for by the shift register
        /// must be the same.
        /// </summary>
        /// <param name="seed">
        /// Start of the random numbers.
        /// </param>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void Sleeping_DoesTheSameAsEveryClock(int seed)
        {
            Random random = new Random(seed);
            MOS6522VIA sleeper = new MOS6522VIA("sleeps");
            MOS6522VIA awake = new MOS6522VIA("every clock");
            bool sleeperIrq = false;
            bool awakeIrq = false;
            int sleeperBits = 0;
            int awakeBits = 0;
            int interrupts = 0;
            sleeper.OnInterruptChanged += asserted => sleeperIrq = asserted;
            awake.OnInterruptChanged += asserted =>
            {
                awakeIrq = asserted;
                if (asserted) interrupts++;
            };
            sleeper.OnShiftInClock += () => sleeperBits++;
            awake.OnShiftInClock += () => awakeBits++;
            SleepCheck check = new SleepCheck(CpuHz, ChipHz, sleeper, awake);
            int nextAccess = 10;

            for (int tick = 0; tick < 2_000_000; tick++)
            {
                check.Tick();
                if (sleeperIrq != awakeIrq || sleeperBits != awakeBits || sleeper.PortBPin7 != awake.PortBPin7)
                {
                    Assert.Fail($"interrupt, shift register or PB7 differ at tick {tick}");
                }
                if (tick < nextAccess) continue;
                nextAccess = tick + random.Next(1, 3000);

                int action = random.Next(100);
                uint register = (uint)random.Next(16);
                byte value = (byte)random.Next(256);
                if (action < 40)
                {
                    // High bytes up to 7, so that the timers run out between two accesses.
                    if (register == (uint)Register.T1CH || register == (uint)Register.T2CH || register == (uint)Register.T1LH) value &= 7;

                    // Both timers' interrupts are switched on more often than chance would.
                    if (register == (uint)Register.IER && random.Next(4) != 0) value |= 0xE0;
                    sleeper.WriteByte(register, value);
                    awake.WriteByte(register, value);
                }
                else if (action < 75)
                {
                    Assert.That(sleeper.ReadByte(register), Is.EqualTo(awake.ReadByte(register)), $"register {register} at tick {tick}");
                }
                else if (action < 88)
                {
                    Assert.That(sleeper.PeekByte(register), Is.EqualTo(awake.PeekByte(register)), $"debugger read of register {register} at tick {tick}");
                }
                else if (action < 94)
                {
                    sleeper.SetCb1((value & 1) != 0);
                    awake.SetCb1((value & 1) != 0);
                }
                else if (action < 99)
                {
                    sleeper.PulsePb6Negative();
                    awake.PulsePb6Negative();
                }
                else
                {
                    sleeper.Reset();
                    awake.Reset();
                }
            }

            Assert.That(interrupts, Is.GreaterThan(20), "the timers ran out");
            Assert.That(check.SleeperCalls, Is.LessThan(check.Clocks / 2), "the shift register keeps it awake part of the time");
        }

        /// <summary>
        /// Timer 1 as the BBC Micro uses it, an interrupt every 10 ms: one call for each.
        /// </summary>
        [Test]
        public void FreeRunningTimer_IsCalledOnceForEachInterrupt()
        {
            MOS6522VIA sleeper = new MOS6522VIA("sleeps");
            MOS6522VIA awake = new MOS6522VIA("every clock");
            SleepCheck check = new SleepCheck(CpuHz, ChipHz, sleeper, awake);
            StartTimer1(sleeper);
            StartTimer1(awake);
            for (int tick = 0; tick < 2_000_000; tick++) check.Tick();

            Assert.That(check.Clocks, Is.EqualTo(1_000_000));
            Assert.That(check.SleeperCalls, Is.InRange(99, 103));
            Assert.That(sleeper.PeekByte((uint)Register.T1CL), Is.EqualTo(awake.PeekByte((uint)Register.T1CL)));
        }

        /// <summary>
        /// Starts timer 1 with 9999 in its latches, running on by itself.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        private static void StartTimer1(MOS6522VIA via)
        {
            via.WriteByte((uint)Register.ACR, 0x40);
            via.WriteByte((uint)Register.T1CL, 9999 & 0xFF);
            via.WriteByte((uint)Register.T1CH, 9999 >> 8);
        }
    }
}
