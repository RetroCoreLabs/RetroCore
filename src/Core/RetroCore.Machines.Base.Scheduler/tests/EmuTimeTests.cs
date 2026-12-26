//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Base.Scheduler.Tests
{
    [TestFixture]
    public class EmuTimeTests
    {
        [Test]
        public void NanosecondsPerTick_At_1MHz_Equals_1000()
        {
            long ns = EmuTime.NanosecondsPerTick(1_000_000);
            Assert.That(ns, Is.EqualTo(1_000L));
        }

        [Test]
        public void NanosecondsPerTick_At_890kHz_LegacyDragonClock_IsApproximately_1123()
        {
            // Legacy Dragon clock is 890 kHz. 1_000_000_000 / 890_000 ≈ 1123.59...
            // EmuTime truncates (long-cast), so we expect 1123.
            long ns = EmuTime.NanosecondsPerTick(890_000);
            Assert.That(ns, Is.EqualTo(1123L));
        }

        [Test]
        public void NanosecondsPerTick_At_ZeroOrNegative_Returns_Zero()
        {
            Assert.That(EmuTime.NanosecondsPerTick(0), Is.EqualTo(0L));
            Assert.That(EmuTime.NanosecondsPerTick(-1_000), Is.EqualTo(0L));
        }

        [Test]
        public void Equality_SameNanoseconds_AreEqual()
        {
            EmuTime a = new EmuTime(12345);
            EmuTime b = new EmuTime(12345);
            Assert.That(a.Equals(b), Is.True);
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }

        [Test]
        public void Comparison_Ordering_Works()
        {
            EmuTime earlier = new EmuTime(100);
            EmuTime later = new EmuTime(200);

            Assert.That(earlier < later, Is.True);
            Assert.That(later > earlier, Is.True);
            Assert.That(earlier <= later, Is.True);
            Assert.That(later >= earlier, Is.True);
            Assert.That(earlier.CompareTo(later), Is.LessThan(0));
            Assert.That(later.CompareTo(earlier), Is.GreaterThan(0));
        }

        [Test]
        public void Zero_And_MaxValue_HaveExpectedValues()
        {
            Assert.That(EmuTime.Zero.Nanoseconds, Is.EqualTo(0L));
            Assert.That(EmuTime.MaxValue.Nanoseconds, Is.EqualTo(long.MaxValue));
        }

        [Test]
        public void Arithmetic_Add_Sub_Mul_Div_Work()
        {
            EmuTime a = new EmuTime(1_000);
            EmuTime b = new EmuTime(250);

            Assert.That((a + b).Nanoseconds, Is.EqualTo(1_250L));
            Assert.That((a - b).Nanoseconds, Is.EqualTo(750L));
            Assert.That((a * 3).Nanoseconds, Is.EqualTo(3_000L));
            Assert.That((a / 4).Nanoseconds, Is.EqualTo(250L));
        }

        [Test]
        public void FromFrequencyHz_50Hz_Is_20ms()
        {
            // One PAL frame @ 50 Hz = 20 ms = 20_000_000 ns
            EmuTime t = EmuTime.FromFrequencyHz(50);
            Assert.That(t.Nanoseconds, Is.EqualTo(20_000_000L));
        }

        [Test]
        public void FromTicks_1000_At_1MHz_Is_1ms()
        {
            // 1000 ticks at 1 MHz = 1 ms = 1_000_000 ns
            EmuTime t = EmuTime.FromTicks(1000, 1_000_000);
            Assert.That(t.Nanoseconds, Is.EqualTo(1_000_000L));
        }
    }
}
