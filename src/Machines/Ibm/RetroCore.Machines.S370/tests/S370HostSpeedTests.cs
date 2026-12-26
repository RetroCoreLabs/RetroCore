//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// instructions-per-second=full, the default: the CPU runs as fast as the host can and machine
    /// time is real time.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class S370HostSpeedTests
    {
        [Test]
        public void Full_is_the_default_and_a_number_is_a_limit()
        {
            using System370Machine m = new System370Machine();
            Assert.That(m.RunsAtHostSpeed, Is.True);
            m.ConfigureFromArgs(new[] { "--instructions-per-second=5000000" });
            Assert.That((m.RunsAtHostSpeed, m.CpuClockHz), Is.EqualTo((false, 5_000_000.0)));
            m.ConfigureFromArgs(new[] { "--instructions-per-second=limit:2000000" });
            Assert.That((m.RunsAtHostSpeed, m.CpuClockHz), Is.EqualTo((false, 2_000_000.0)));
            m.ConfigureFromArgs(new[] { "--instructions-per-second=full" });
            Assert.That((m.RunsAtHostSpeed, m.CpuClockHz), Is.EqualTo((true, 1_000_000.0)));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--instructions-per-second=fast" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--instructions-per-second=limit:999" }));
        }

        /// <summary>
        /// coprocessor-run-behind: 0 by default, a number of microseconds into the scheduler, kept
        /// over a speed change (which registers the devices again), and refused outside 0-1000000.
        /// The 3705s take at most 32 us of it (Ibm3705Controller.RunBehindLimitNanoseconds).
        /// </summary>
        [Test]
        public void Coprocessor_run_behind_is_a_setting_in_microseconds()
        {
            using System370Machine m = new System370Machine();
            Assert.That(m.DeviceScheduler!.RunBehindNanoseconds, Is.Zero);
            m.ConfigureFromArgs(new[] { "--coprocessor-run-behind=32" });
            Assert.That(m.DeviceScheduler.RunBehindNanoseconds, Is.EqualTo(32_000));
            m.ConfigureFromArgs(new[] { "--instructions-per-second=2000000" });
            Assert.That(m.DeviceScheduler.RunBehindNanoseconds, Is.EqualTo(32_000));
            m.ConfigureFromArgs(new[] { "--coprocessor-run-behind=0" });
            Assert.That(m.DeviceScheduler.RunBehindNanoseconds, Is.Zero);
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--coprocessor-run-behind=-1" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--coprocessor-run-behind=1000001" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--coprocessor-run-behind=32us" }));
            Assert.That(RetroCore.Devices.S370.Comm3705.Ibm3705Controller.RunBehindLimitNanoseconds, Is.EqualTo(32_000));
        }

        [Test]
        public void Machine_time_is_real_time_however_many_instructions_run()
        {
            using System370Machine m = NewMachine(0x000C0000, 0x47F00700);      // BC 15,700
            m.Run(1000);
            Stopwatch inner = Stopwatch.StartNew();
            long start = m.DeviceScheduler!.CurrentTick;
            long startCycles = m.S370.TotalInstructionsExecuted;
            while (inner.ElapsedMilliseconds < 300) m.Run(16_667);
            double real = inner.Elapsed.TotalMicroseconds;
            long time = m.DeviceScheduler.CurrentTick - start;

            TestContext.Out.WriteLine(((m.S370.TotalInstructionsExecuted - startCycles) / real).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " million instructions a second");

            // Time is counted at the start of each batch of 64 instructions.
            Assert.That(time, Is.InRange(real - 60_000, real + 60_000));
            Assert.That(m.S370.TotalInstructionsExecuted - startCycles, Is.GreaterThan(1_000_000), "more than the 300,000 a 1 MHz machine runs");
        }

        [Test]
        public void A_waiting_CPU_lets_the_host_sleep()
        {
            using System370Machine m = NewMachine(0x010A0000, 0);
            Stopwatch sw = Stopwatch.StartNew();
            int slices = 0;
            while (sw.ElapsedMilliseconds < 200)
            {
                m.Run(16_667);
                slices++;
            }

            Assert.That(slices, Is.InRange(2, 210), "one sleep of a millisecond or more a slice");
            Assert.That(m.DeviceScheduler!.CurrentTick, Is.GreaterThan(100_000), "and time goes on");
        }

        [Test]
        public void An_idle_wait_wakes_the_host_only_for_its_next_event()
        {
            // An enabled wait with no device due: the host thread sleeps until the next timer event
            // or the wake bell. The interval timer is no event of its own: a waiting CPU brings
            // location 80 up to date only when the word is needed (GA22-7000-4 page 49), so the
            // only wake-up left is the 100 ms cap: about 3 in 300 ms. Before that change the
            // interval timer woke the host once every 1/300 s (90 in 300 ms), and before the bell
            // the host woke once a millisecond to look for input (300 in 300 ms).
            using System370Machine m = NewMachine(0x010A0000, 0);
            m.Run(16_667);
            Stopwatch sw = Stopwatch.StartNew();
            int slices = 0;
            while (sw.ElapsedMilliseconds < 300)
            {
                m.Run(16_667);
                slices++;
            }

            TestContext.Out.WriteLine(slices + " wake-ups in 300 ms");
            Assert.That(slices, Is.LessThanOrEqualTo(10), "the 100 ms cap only, not one per interval-timer period (90)");
            Assert.That(m.DeviceScheduler!.CurrentTick, Is.GreaterThan(250_000), "and machine time goes on with the host's clock");
        }

        [Test]
        public void A_key_typed_during_an_idle_sleep_is_taken_at_once()
        {
            // The host thread sleeps in the enabled wait; a transport's thread types a line on the
            // console at times that do not follow the machine. Each key rings the wake bell: the
            // slice ends at once and the console takes the line on the machine thread. Without the
            // bell the key waits for the next wake-up, up to 100 ms.
            using System370Machine m = NewMachine(0x010A0000, 0);
            m.Run(16_667);
            RetroCore.Devices.S370.Console.S370ConsolePrinterKeyboard? console = null;
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                if (m.InstalledDevices[i].Device is RetroCore.Devices.S370.Console.S370ConsolePrinterKeyboard c) console = c;
            }

            Assert.That(console, Is.Not.Null, "the default console at 009");
            const int Keys = 40;
            long typedAt = 0;
            double total = 0;
            Random random = new Random(1);
            for (int k = 0; k < Keys; k++)
            {
                int delayMicroseconds = 500 + random.Next(4000);
                Interlocked.Exchange(ref typedAt, 0);
                Thread typist = new Thread(() =>
                {
                    long until = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * delayMicroseconds / 1_000_000);
                    while (Stopwatch.GetTimestamp() < until) Thread.SpinWait(50);
                    Interlocked.Exchange(ref typedAt, Stopwatch.GetTimestamp());
                    console!.Console.TryWriteBytes("A\r"u8);
                });
                typist.Start();
                // The last slice of this loop is the one the key came in: it ends when the key wakes the host.
                while (Interlocked.Read(ref typedAt) == 0) m.Run(16_667);
                total += (Stopwatch.GetTimestamp() - Interlocked.Read(ref typedAt)) * 1000.0 / Stopwatch.Frequency;
                typist.Join();
            }

            Assert.That(console!.LineWaiting, Is.True, "the console took the typed line on the machine thread");

            double average = total / Keys;
            TestContext.Out.WriteLine("a key ended the sleep " + average.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " ms after it came, on average");
            Assert.That(average, Is.LessThan(0.8), "at once, not at the next wake-up (up to 100 ms)");
        }

        [Test]
        public void The_clock_comparator_ends_a_wait_on_time()
        {
            using System370Machine m = NewMachine(0x010A0000, 0);
            Put(m, 0x58, 0x00080000);
            Put(m, 0x5C, 0x00000800);
            Put(m, 0x700, 0xB2060948);      // SCKC 948
            Put(m, 0x704, 0x82000960);      // LPSW 960
            Put(m, 0x800, 0x47F00800);      // BC 15,800
            m.S370.Registers.SetControl(0, 0x800);
            m.S370.Registers.Psw = 0x0008000000000700ul;
            Stopwatch sw = Stopwatch.StartNew();
            BinaryPrimitives.WriteUInt64BigEndian(m.MainStorage.AsSpan(0x948), m.TodClock!.ValueAt(m.TodClock.Source.Nanoseconds) + (100_000ul << 12));
            while (m.S370.Registers.PC != 0x800 && sw.ElapsedMilliseconds < 10_000) m.Run(16_667);
            Assert.That(sw.ElapsedMilliseconds, Is.InRange(99, 1000));
        }

        [Test]
        public void Machine_time_stands_still_in_a_pause()
        {
            using System370Machine m = NewMachine(0x000C0000, 0x47F00700);
            m.Run(1000);
            long before = m.DeviceScheduler!.CurrentTick;
            Thread.Sleep(400);
            m.Run(64);
            Assert.That(m.DeviceScheduler.CurrentTick - before, Is.LessThan(200_000));
        }

        /// <summary>A machine with a wait or loop PSW at 960 and an instruction at 700, started.</summary>
        private static System370Machine NewMachine(uint psw, uint instruction)
        {
            System370Machine m = new System370Machine();
            Put(m, 0x960, psw);
            Put(m, 0x964, 0x700);
            Put(m, 0x700, instruction);
            m.S370.Registers.SetControl(0, 0);
            m.S370.Registers.Psw = ((ulong)psw << 32) | 0x700;
            m.PressStartKey();
            return m;
        }

        private static void Put(S370MachineBase m, int at, uint v) => BinaryPrimitives.WriteUInt32BigEndian(m.MainStorage.AsSpan(at), v);
    }
}
