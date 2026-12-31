//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The clock of the CPU (5107 sheet 4): how long a microword takes, and W,XD, which stops it.
    /// </summary>
    [TestFixture]
    public class CycleTimeTests
    {
        private const int StopWord = 0xFFE;             // 007776B, PRF,CLEAR W,XD: the only word with W,XD

        /// <summary>
        /// A normal word takes 200 ns (guide chapter 5). The delay line taps of the drawing give what the two slow cycles add:
        /// 40 ns in the low half for SLOW1, 60 ns in the low half and 50 ns in the high half for SLOW2.
        /// </summary>
        /// <param name="address">
        /// A word with that cycle: 007566B, 007567B and 007565B.
        /// </param>
        /// <param name="nanoseconds">
        /// The length of the word.
        /// </param>
        [TestCase(0xF76, 200, TestName = "CycleLength_Normal")]
        [TestCase(0xF77, 240, TestName = "CycleLength_Slow1")]
        [TestCase(0xF75, 310, TestName = "CycleLength_Slow2")]
        public void CycleLength_GoesByTheTimField(int address, int nanoseconds)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            Assert.That(cpu.Cache.Words[address].CycleNanoseconds, Is.EqualTo(nanoseconds));
        }

        /// <summary>
        /// The time of the start of the microprogram is the sum of the lengths of the words it ran.
        /// </summary>
        [Test]
        public void ElapsedTime_IsTheSumOfTheWords()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            Assert.That(cpu.RunUntil(0x120C, 0x120E, 10_000), Is.True, "the start ends in the idle loop, 011014B");

            long expected = 0;
            for (int i = 0; i < cpu.ExecCount.Length; i++)
            {
                expected += cpu.ExecCount[i] * cpu.Cache.Words[i].CycleNanoseconds;
            }

            Assert.That(expected, Is.GreaterThan(cpu.TickCount * 200), "the start has slow words");
            Assert.That(cpu.State.Nanoseconds, Is.EqualTo(expected));
        }

        /// <summary>
        /// W,XD holds the clock: no word is run and no time is counted until the start pulse, and then the word goes on.
        /// </summary>
        [Test]
        public void WaitXd_StopsTheClockUntilTheStartPulse()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.State.Mpc = StopWord;
            cpu.Run(5);

            Assert.That(cpu.State.ClockStopped, Is.True);
            Assert.That(cpu.State.Mpc, Is.EqualTo(StopWord), "it stands in the word with W,XD");
            Assert.That(cpu.TickCount, Is.Zero);
            Assert.That(cpu.State.Nanoseconds, Is.Zero);

            cpu.StartPulse();
            cpu.Run(1);

            Assert.That(cpu.State.ClockStopped, Is.False);
            Assert.That(cpu.State.Mpc, Is.EqualTo(StopWord + 1));
            Assert.That(cpu.ExecCount[StopWord], Is.EqualTo(1), "the word has run once");
        }

        /// <summary>
        /// The master clear lets a stopped clock go, and the microprogram starts at word 0.
        /// </summary>
        [Test]
        public void MasterClear_StartsAStoppedClock()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.State.Mpc = StopWord;
            cpu.Run(1);
            cpu.Reset();

            Assert.That(cpu.State.ClockStopped, Is.False);
            Assert.That(cpu.RunUntil(0x120C, 0x120E, 10_000), Is.True);
        }

        /// <summary>
        /// Running until an address ends at once when the clock is stopped, and says that the address was not reached.
        /// </summary>
        [Test]
        public void RunUntil_EndsWhenTheClockStops()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.State.Mpc = StopWord;

            Assert.That(cpu.RunUntil(0x120C, 0x120E, long.MaxValue), Is.False);
        }
    }
}
