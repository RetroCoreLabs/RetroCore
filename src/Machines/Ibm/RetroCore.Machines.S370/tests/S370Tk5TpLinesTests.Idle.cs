//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// How much host CPU an idle TK5 costs: MVS up (VTAM and TP started), nobody logged on, the
    /// CPU mostly in the enabled wait state.
    /// </summary>
    public partial class S370Tk5TpLinesTests
    {
        /// <summary>
        /// Seconds of MACHINE time to wait after VTAM and TP are up before measuring. Measured
        /// 2026-12-06: with only 20 s, the windows still caught TK5 starting its later jobs (HTTPD,
        /// FTPD, UFSD, the MF/1 sampler), so they measured start-up, not idle. Ten minutes of
        /// machine time is past all of that.
        /// </summary>
        private const int IdleSettleSeconds = 600;

        /// <summary>
        /// Boot TK5 at full speed (the default: machine time is real time), wait until VTAM and TP
        /// are up, let it settle for ten minutes of machine time, then measure three windows of ten seconds: the process's CPU time
        /// against the wall clock, the share of the machine thread's time not asleep, and the
        /// instructions run. Prints the numbers; fails only when MVS does not come up.
        /// </summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS at full speed and measures the host CPU of the idle system for 30 seconds after 10 minutes of settling. Long; needs the TK5 download.")]
        public void Measure_host_CPU_of_an_idle_TK5_at_full_speed()
        {
            MeasureIdle("full");
        }

        /// <summary>
        /// The same at a fixed 1,000,000 instructions a second: the host's frame loop gives the
        /// machine one sixtieth of a second of slots per frame and sleeps out the rest, so the
        /// host time one second of idle machine time takes is the host CPU share. Prints it.
        /// </summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS at 1 MIPS and measures the host time of 30 seconds of idle machine time after 10 minutes of settling. Long; needs the TK5 download.")]
        public void Measure_host_time_of_an_idle_TK5_at_one_million_instructions_a_second()
        {
            MeasureIdle("1000000");
        }

        /// <summary>Boot TK5 at a speed setting and measure the idle system.</summary>
        /// <param name="speed">The instructions-per-second setting.</param>
        private void MeasureIdle(string speed)
        {
            bool full = speed == "full";
            System370Machine m = BootTk5(ncpHle: true, speed: speed);
            string hardcopy = Path.Combine(_folder, "hardcopy.log");
            Stopwatch wall = Stopwatch.StartNew();
            bool up = false;
            while (!up && wall.Elapsed.TotalMinutes < 30)
            {
                for (int i = 0; i < 2_000; i++) RunSlice(m);
                string text = ReadShared(hardcopy);
                up = text.Contains("IST020I", StringComparison.Ordinal) && text.Contains("IEF403I TP", StringComparison.Ordinal);
            }

            Assert.That(up, Is.True, "VTAM (IST020I) and TP (IEF403I TP) up within 30 minutes");
            TestContext.Out.WriteLine("up after " + wall.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
            // Settle on machine time in both modes: TK5's later start-up jobs run on machine time.
            RunFor(m, false, IdleSettleSeconds);
            TestContext.Out.WriteLine("settled after " + wall.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");

            Process me = Process.GetCurrentProcess();
            for (int w = 0; w < 3; w++)
            {
                me.Refresh();
                TimeSpan cpu0 = me.TotalProcessorTime;
                double busy0 = m.HostSpeedMeter.BusySeconds;
                double wait0 = m.HostSpeedMeter.WaitSeconds;
                long ins0 = m.S370.TotalInstructionsExecuted;
                long tick0 = m.DeviceScheduler!.CurrentTick;
                Stopwatch window = Stopwatch.StartNew();
                RunFor(m, full, 10);
                double seconds = window.Elapsed.TotalSeconds;
                me.Refresh();
                double cpu = (me.TotalProcessorTime - cpu0).TotalSeconds;
                double busy = m.HostSpeedMeter.BusySeconds - busy0;
                double wait = m.HostSpeedMeter.WaitSeconds - wait0;
                TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "window {0}: {1:F2} s wall, process CPU {2:F1} % of one core, machine thread awake {3:F1} %, {4:F0} instructions/s, machine ticks {5}",
                    w + 1, seconds, 100.0 * cpu / seconds, 100.0 * busy / Math.Max(busy + wait, 1e-9),
                    (m.S370.TotalInstructionsExecuted - ins0) / seconds, m.DeviceScheduler.CurrentTick - tick0));
            }
        }

        /// <summary>Run slices for a number of seconds: of the wall clock at full speed, of machine time otherwise.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="full">True at full speed.</param>
        /// <param name="seconds">How long.</param>
        private void RunFor(System370Machine m, bool full, int seconds)
        {
            Stopwatch watch = Stopwatch.StartNew();
            long end = m.DeviceScheduler!.CurrentTime.Nanoseconds + (seconds * 1_000_000_000L);
            while (full ? watch.Elapsed.TotalSeconds < seconds : m.DeviceScheduler.CurrentTime.Nanoseconds < end) RunSlice(m);
        }
    }
}
