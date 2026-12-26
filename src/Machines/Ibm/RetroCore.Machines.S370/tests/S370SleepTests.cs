//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Display3270;
using RetroCore.Devices.S370.Tape;
using RetroCore.Devices.S370.UnitRecord;
using RetroIO.Protocols.Tn3270;
using RetroIO.Storage.Ckd;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// Sleeping devices and idle slots that go by in one step change nothing the guest can see:
    /// every device event comes at the same machine time as with every device called on every
    /// tick, and a run in large slices lands where single steps land.
    /// </summary>
    [TestFixture]
    public sealed class S370SleepTests
    {
        private const ushort Disk3350 = 0x190;
        private const ushort Disk3380 = 0x191;
        private const ushort Tape = 0x480;
        private const ushort Reader = 0x00C;
        private const ushort Punch = 0x00D;
        private const ushort Printer = 0x00E;
        private const ushort Reader2540 = 0x01C;
        private const ushort Display = 0x0C0;

        /// <summary>A folder in %TEMP% for this test's files, deleted after it.</summary>
        private string _folder = string.Empty;

        /// <summary>The machines a test made; disposed in TearDown so their files close.</summary>
        private readonly List<S370MachineBase> _machines = new List<S370MachineBase>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-sleep-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _machines.Count; i++) _machines[i].Dispose();
            _machines.Clear();
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still open after a failed test; NUnit reports the failure itself.
            }
        }

        // ---------------------------------------------------------------- devices

        [TestCase(1_000_000)]
        [TestCase(7_654_321)]
        [TestCase(20_000_000)]
        public void Every_device_event_comes_at_the_tick_it_comes_at_without_sleep(int rate)
        {
            string asleep = DeviceEvents(rate, everyTick: false);
            string awake = DeviceEvents(rate, everyTick: true);
            Assert.That(awake.Split('\n').Length, Is.GreaterThan(14), "the programs ran:\n" + awake);
            if (asleep != awake) Assert.Fail(LogDifference(rate, asleep, awake));
        }

        /// <summary>
        /// The failure report of the device-event test: every operation whose line differs, with the
        /// line from the run that sleeps over idle slots and the line from the run that clocks every
        /// device on every slot, the first event that differs, and then both whole logs. Each line is
        /// one channel program: its name, condition code, CSW, and every interruption as
        /// '| ticks-after-start device CSW' (or a TEST I/O status).
        /// </summary>
        private static string LogDifference(int rate, string asleep, string awake)
        {
            string[] a = asleep.Split('\n');
            string[] b = awake.Split('\n');
            StringBuilder t = new StringBuilder();
            t.Append("Device events differ at ").Append(rate).Append(" instructions a second: sleeping run ").Append(a.Length)
                .Append(" lines, every-tick run ").Append(b.Length).Append(" lines.").Append('\n');
            int lines = Math.Max(a.Length, b.Length);
            for (int i = 0; i < lines; i++)
            {
                string x = i < a.Length ? a[i] : "(no line)";
                string y = i < b.Length ? b[i] : "(no line)";
                if (x == y) continue;
                string[] ex = x.Split(" | ");
                string[] ey = y.Split(" | ");
                int e = 0;
                while (e < ex.Length && e < ey.Length && ex[e] == ey[e]) e++;
                t.Append("line ").Append(i + 1).Append(", event ").Append(e).Append(" is the first that differs:").Append('\n');
                t.Append("  sleeping   : ").Append(e < ex.Length ? ex[e] : "(none)").Append('\n');
                t.Append("  every tick : ").Append(e < ey.Length ? ey[e] : "(none)").Append('\n');
                t.Append("  sleeping line   : ").Append(x).Append('\n');
                t.Append("  every-tick line : ").Append(y).Append('\n');
            }
            t.Append("--- whole log, sleeping run ---").Append('\n').Append(asleep);
            t.Append("--- whole log, every-tick run ---").Append('\n').Append(awake);
            return t.ToString();
        }

        [Test]
        public void An_idle_machine_has_no_device_due_for_a_long_time()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.DeviceScheduler!.ProcessTicks(5000);
            long gap = 0;
            for (int i = 0; i < 20; i++)
            {
                m.DeviceScheduler.ProcessTicks(1);
                gap = Math.Max(gap, m.DeviceScheduler.NextDueTick - m.DeviceScheduler.CurrentTick);
            }

            Assert.That(gap, Is.GreaterThan(1_000_000), "no device looks for host input on a clock: host input rings the device's host wake");
        }

        [Test]
        public void The_instruction_rate_alone_leaves_every_device_on_every_instruction()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.DeviceScheduler!.UpdateCpuClockSpeed(1_000_000);
            m.ConfigureFromArgs(new[] { "--instructions-per-second=20000000" });
            List<string> info = m.DeviceScheduler.GetScheduledDeviceInfo();
            int intervals = 0;
            for (int i = 0; i < info.Count; i++)
            {
                if (!info[i].Contains("Interval:")) continue;
                intervals++;
                Assert.That(info[i], Does.Contain("Interval: 1 ticks"));
            }

            Assert.That(intervals, Is.EqualTo(m.DeviceScheduler.DeviceCount));
        }

        [Test]
        public void A_deck_from_the_host_reaches_a_sleeping_reader_within_a_millisecond()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.DeviceScheduler!.ProcessTicks(10_000);
            S370CardReaderBase reader = (S370CardReaderBase)Device(m, Reader);
            reader.QueueHostDeck(new[] { new byte[80], new byte[80], new byte[80] }, true, true);
            m.DeviceScheduler.ProcessTicks(1001);
            Assert.That(reader.DeviceEndDueAt, Is.GreaterThan(0), "the run-in has begun");
        }

        [Test]
        public void A_client_from_the_host_reaches_a_sleeping_display_within_a_millisecond()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.DeviceScheduler!.ProcessTicks(10_000);
            Ibm3270Display display = (Ibm3270Display)Device(m, Display);
            display.StationConnected(new Station(display));
            m.DeviceScheduler.ProcessTicks(1001);
            Assert.That(display.StationAttached, Is.True);
        }

        [Test]
        public void Devices_that_take_host_events_sleep_until_one_comes()
        {
            // I/O that wakes the display and the two readers at odd times, then nothing to do: no
            // device is due for a second of machine time. They looked for host events once a
            // millisecond until 2026-12-05; host events now ring their host wake.
            S370MachineBase m = NewMachine(1_000_000);
            Ccw(m, 0xA00, 0x03, 0x2000, 0x20, 1);
            PutWord(m, 72, 0xA00);
            m.DeviceScheduler!.ProcessTicks(10_333);
            m.Channels.StartIo(Display, false);
            m.DeviceScheduler.ProcessTicks(290);
            m.Channels.StartIo(Reader, false);
            m.DeviceScheduler.ProcessTicks(310);
            m.Channels.StartIo(Reader2540, false);
            m.DeviceScheduler.ProcessTicks(200_000);
            Assert.That(m.DeviceScheduler.NextDueTick - m.DeviceScheduler.CurrentTick, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void A_deck_from_a_host_thread_reaches_a_sleeping_reader_at_the_next_tick()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.DeviceScheduler!.ProcessTicks(10_000);
            S370CardReaderBase reader = (S370CardReaderBase)Device(m, Reader);
            long rings = m.DeviceScheduler.Bell.Rings;
            System.Threading.Thread host = new System.Threading.Thread(() => reader.QueueHostDeck(new[] { new byte[80], new byte[80], new byte[80] }, true, true));
            host.Start();
            host.Join();
            Assert.That(m.DeviceScheduler.Bell.Rings, Is.GreaterThan(rings), "the deck rang the wake bell");
            Assert.That(reader.DeviceEndDueAt, Is.EqualTo(0), "the host thread did nothing to the reader itself");
            m.DeviceScheduler.ProcessTicks(2);
            Assert.That(reader.DeviceEndDueAt, Is.GreaterThan(0), "the run-in has begun");
        }

        [Test]
        public void A_client_from_a_host_thread_reaches_a_sleeping_display_at_the_next_tick()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.DeviceScheduler!.ProcessTicks(10_000);
            Ibm3270Display display = (Ibm3270Display)Device(m, Display);
            System.Threading.Thread host = new System.Threading.Thread(() => display.StationConnected(new Station(display)));
            host.Start();
            host.Join();
            m.DeviceScheduler.ProcessTicks(2);
            Assert.That(display.StationAttached, Is.True);
        }

        // ---------------------------------------------------------------- idle slots

        [TestCase("comparator", 1_000_000)]
        [TestCase("comparator", 20_000_000)]
        [TestCase("cputimer", 1_000_000)]
        [TestCase("cputimer", 7_654_321)]
        [TestCase("interval", 1_000_000)]
        [TestCase("interval", 20_000_000)]
        [TestCase("intervallong", 1_000_000)]
        [TestCase("quiet", 1_000_000)]
        [TestCase("masked", 1_000_000)]
        [TestCase("io", 1_000_000)]
        [TestCase("io", 3_000_000)]
        public void A_wait_lands_where_single_steps_land(string what, int rate)
        {
            S370MachineBase skips = NewMachine(rate);
            S370MachineBase steps = NewMachine(rate);
            StartWait(skips, what);
            StartWait(steps, what);
            CompareRuns(skips, steps, rate == 20_000_000 ? 2500 : 300, 997);
            uint count = Word(skips, 0x920);
            if (what != "masked" && what != "quiet") Assert.That(count, Is.GreaterThanOrEqualTo(5), "the interruptions came");
        }

        [Test]
        public void A_channel_reads_the_interval_timer_after_a_long_wait_as_single_steps_do()
        {
            // Both machines wait with the interval timer counting, and a tape write started during
            // the wait takes the four bytes of location 80 while the CPU still waits. The waiting
            // CPU has left the updates out; the channel's read must bring the word up to date first
            // (GA22-7000-4 page 49), so the tape gets the exact count, the same on both machines.
            S370MachineBase skips = NewMachine(1_000_000);
            S370MachineBase steps = NewMachine(1_000_000);
            StartWait(skips, "quiet");
            StartWait(steps, "quiet");
            CompareRuns(skips, steps, 35, 997);

            // CompareRuns read location 80 at 34.895 ms (10 periods ended). The tape write starts
            // then: first a record of four other bytes, chained to a second record of location 80,
            // whose data the channel takes inside the next slice, about 4.3 ms later (one record's
            // time on the drive), while the CPU waits. By then the period that ended at 36.667 ms
            // is not subtracted yet; 11 whole periods of 1/300 s have ended since the timer
            // started from 0x7FFFF000.
            const uint expected = 0x7FFFF000u - (11u * 0x100u);
            Ccw(skips, 0x1030, 0x01, 0x934, 0x60, 4);
            Ccw(steps, 0x1030, 0x01, 0x934, 0x60, 4);
            Ccw(skips, 0x1038, 0x01, 0x50, 0x20, 4);
            Ccw(steps, 0x1038, 0x01, 0x50, 0x20, 4);
            StartDuringWait(skips, 0x1030);
            StartDuringWait(steps, 0x1030);
            skips.Run(100_000);
            for (int i = 0; i < 100_000; i++) steps.Run(1);
            Assert.That(skips.DeviceScheduler!.CurrentTick, Is.EqualTo(steps.DeviceScheduler!.CurrentTick), "tick");
            Assert.That(Word(skips, 0x920), Is.EqualTo(Word(steps, 0x920)), "I/O interruptions");

            string[] tapes = Directory.GetFiles(_folder, "*.aws");
            Assert.That(tapes.Length, Is.EqualTo(2));
            byte[] first = ReadShared(tapes[0]);
            byte[] second = ReadShared(tapes[1]);
            Assert.That(first.Length, Is.EqualTo(20), "two records of four bytes");
            Assert.That(first, Is.EqualTo(second), "the same four bytes on both tapes");

            // AWS blocks: a six-byte header, then the four data bytes, high byte first; the second
            // block holds location 80.
            uint written = ((uint)first[16] << 24) | ((uint)first[17] << 16) | ((uint)first[18] << 8) | first[19];
            Assert.That(written, Is.EqualTo(expected), "the channel read the exact count");
        }

        [Test]
        public void The_steps_of_a_wait_are_really_left_out()
        {
            S370MachineBase m = NewMachine(1_000_000);
            StartWait(m, "io");
            CountingChannels counter = new CountingChannels(m.Channels);
            m.S370.Channels = counter;
            m.Run(1_000_000);
            Assert.That(counter.Asked, Is.InRange(400, 20_000), "real steps in a million slots");
        }

        [Test]
        public void The_stopped_state_lands_where_single_steps_land()
        {
            S370MachineBase skips = NewMachine(1_000_000);
            S370MachineBase steps = NewMachine(1_000_000);
            PrinterProgram(skips);
            PrinterProgram(steps);
            skips.Channels.TestIo(Printer, false);
            steps.Channels.TestIo(Printer, false);
            Assert.That(skips.Channels.StartIo(Printer, false), Is.EqualTo(0));
            Assert.That(steps.Channels.StartIo(Printer, false), Is.EqualTo(0));
            bool came = false;
            for (int chunk = 0; chunk < 100; chunk++)
            {
                Assert.That(skips.Run(997), Is.EqualTo(0));
                for (int i = 0; i < 997; i++) Assert.That(steps.Run(1), Is.EqualTo(0));
                Assert.That(skips.DeviceScheduler!.CurrentTick, Is.EqualTo(steps.DeviceScheduler!.CurrentTick));
                bool a = skips.Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort from, out ulong csw);
                bool b = steps.Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort from2, out ulong csw2);
                Assert.That((a, from, csw), Is.EqualTo((b, from2, csw2)), "chunk " + chunk);
                came |= a;
            }

            Assert.That(came, Is.True, "the printer ended its line");
        }

        [Test]
        public void An_IPL_lands_where_single_steps_land()
        {
            S370MachineBase skips = NewIplMachine();
            S370MachineBase steps = NewIplMachine();
            CompareRuns(skips, steps, 1500, 997);
            Assert.That(skips.S370.Registers.Psw >> 32, Is.EqualTo(0x4002000Cul), "the PSW of the deck was loaded, the CPU waits");
        }

        [Test]
        public void On_the_host_clock_the_comparator_still_interrupts_a_wait()
        {
            S370MachineBase m = NewMachine(1_000_000);
            m.ConfigureFromArgs(new[] { "--clock=host" });
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            StartWait(m, "hostcomparator");
            while (Word(m, 0x920) == 0 && sw.ElapsedMilliseconds < 10_000) m.Run(16_667);
            Assert.That(Word(m, 0x920), Is.EqualTo(1));
            Assert.That(sw.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(49), "50 ms of host time from now, and not at once");
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// Run channel programs on every device and write down, tick by tick, every interruption
        /// taken and every change of a device's busy state as TEST I/O sees it.
        /// </summary>
        private string DeviceEvents(int rate, bool everyTick)
        {
            S370MachineBase m = NewMachine(rate);
            if (everyTick) CallEveryTick(m);

            // The start of the machine presses the punch's start key.
            m.Run(1);

            // Host input is taken at a machine time that depends on the poll: let it settle.
            ((Ibm3270Display)Device(m, Display)).StationConnected(new Station((Ibm3270Display)Device(m, Display)));
            ((S370CardReaderBase)Device(m, Reader)).QueueHostDeck(Deck(), true, true);
            ((S370CardReaderBase)Device(m, Reader2540)).QueueHostDeck(Deck(), true, true);
            long settle = m.DeviceScheduler!.CurrentTick + (rate * 4L);
            while (m.DeviceScheduler.CurrentTick < settle)
            {
                m.DeviceScheduler.ProcessTicks(1000);
                while (m.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _))
                {
                }
            }

            StringBuilder log = new StringBuilder();

            // 3350 (3830): seek, channel end then device end; search and read a record.
            Ccw(m, 0x1000, 0x07, 0x1800, 0x60, 6);
            Ccw(m, 0x1008, 0x03, 0x0, 0x20, 1);
            Put(m, 0x1800, 0, 0, 0, 2, 0, 1);
            Do(m, log, Disk3350, 0x1000, "3350 seek");
            Ccw(m, 0x1010, 0x07, 0x1800, 0x20, 6);
            Do(m, log, Disk3350, 0x1010, "3350 seek alone");
            Ccw(m, 0x1018, 0x13, 0x0, 0x20, 1);
            Do(m, log, Disk3350, 0x1018, "3350 recalibrate");

            // 3380 (3880): a seek saved until the chain ends, then a command while the arm moves.
            Put(m, 0x1808, 0, 0, 0, 2, 0, 2);
            Ccw(m, 0x1020, 0x07, 0x1808, 0x20, 6);
            Do(m, log, Disk3380, 0x1020, "3380 seek");

            // 3420: write, tape mark, rewind.
            Ccw(m, 0x1030, 0x01, 0x1800, 0x20, 800);
            Do(m, log, Tape, 0x1030, "tape write");
            Ccw(m, 0x1038, 0x1F, 0x0, 0x20, 1);
            Do(m, log, Tape, 0x1038, "tape mark");
            Ccw(m, 0x1040, 0x07, 0x0, 0x20, 1);
            Do(m, log, Tape, 0x1040, "tape rewind");

            // Unit record: channel end, then device end when the cycle is over.
            Ccw(m, 0x1050, 0x02, 0x2000, 0x20, 80);
            Do(m, log, Reader, 0x1050, "3505 read");
            Do(m, log, Reader2540, 0x1050, "2540 read");
            Do(m, log, Reader2540, 0x1050, "2540 read again");
            Ccw(m, 0x1058, 0x01, 0x2000, 0x20, 80);
            Do(m, log, Punch, 0x1058, "punch");
            Ccw(m, 0x1060, 0x09, 0x2000, 0x60, 132);
            Ccw(m, 0x1068, 0x19, 0x2000, 0x20, 132);
            Do(m, log, Printer, 0x1060, "print two lines");

            // 3270: erase/write, erase all unprotected.
            Put(m, 0x1810, 0xC3, 0x11, 0x40, 0x40, 0xC1, 0xC2, 0xC3);
            Ccw(m, 0x1070, 0x05, 0x1810, 0x20, 7);
            Do(m, log, Display, 0x1070, "3270 erase/write");
            Ccw(m, 0x1078, 0x0F, 0x0, 0x20, 1);
            Do(m, log, Display, 0x1078, "3270 erase all unprotected");

            // 3287: erase/write with the start-print bit.
            Put(m, 0x1820, 0xC8, 0x11, 0x40, 0x40, 0xC1, 0xC2, 0xC3);
            Ccw(m, 0x1080, 0x05, 0x1820, 0x20, 7);
            Do(m, log, 0x0C7, 0x1080, "3287 print");
            return log.ToString();
        }

        /// <summary>One channel program: its start, and every interruption of the half second after it with its tick.</summary>
        private static void Do(S370MachineBase m, StringBuilder log, ushort address, uint program, string name)
        {
            long start = m.DeviceScheduler!.CurrentTick;
            PutWord(m, 72, program);
            int cc = m.Channels.StartIo(address, false);
            if (cc == 1 && (Word(m, 68) & 0x10000000) != 0)
            {
                // The end of a mount is reported by the first START I/O; then the operation itself.
                log.Append(Word(m, 68).ToString("X8")).Append(' ');
                cc = m.Channels.StartIo(address, false);
            }

            log.Append(name).Append(" cc ").Append(cc).Append(" csw ").Append(cc == 1 ? Word(m, 68).ToString("X8") : "-");
            long limit = start + (long)(m.DeviceScheduler.CpuClockSpeed / 2);
            int polls = 0;
            while (m.DeviceScheduler.CurrentTick < limit)
            {
                m.DeviceScheduler.ProcessTicks(1);
                if (m.Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort from, out ulong csw))
                {
                    log.Append(" | ").Append(m.DeviceScheduler.CurrentTick - start).Append(' ').Append(from.ToString("X3")).Append(' ').Append(csw.ToString("X16"));
                }

                // The program looks at the device now and then while it runs.
                if ((++polls & 0x3FFF) == 0 && m.Channels.TestIo(address, false) == 1)
                {
                    log.Append(" | ").Append(m.DeviceScheduler.CurrentTick - start).Append(" TIO ").Append(Word(m, 68).ToString("X8"));
                }
            }

            log.Append('\n');
        }

        /// <summary>START I/O on the tape from outside the program, as the waiting CPU would.</summary>
        private static void StartDuringWait(S370MachineBase m, uint program)
        {
            PutWord(m, 72, program);
            int cc = m.Channels.StartIo(Tape, false);
            if (cc == 1 && (Word(m, 68) & 0x10000000) != 0) cc = m.Channels.StartIo(Tape, false);
            Assert.That(cc, Is.EqualTo(0), "the write started");
        }

        /// <summary>Read a whole file the tape drive still holds open.</summary>
        private static byte[] ReadShared(string path)
        {
            using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] bytes = new byte[f.Length];
            f.ReadExactly(bytes);
            return bytes;
        }

        /// <summary>Take every device and the channels off their sleep: call each one on every tick.</summary>
        private static void CallEveryTick(S370MachineBase m)
        {
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                ISchedulableDevice? d = m.InstalledDevices[i].Schedulable;
                if (d == null) continue;
                m.DeviceScheduler!.UnregisterDevice(d);
                m.DeviceScheduler.RegisterDeviceByInterval(new EveryTick(d), 1, "awake " + i);
            }

            m.DeviceScheduler!.UnregisterDevice(m.Channels);
            m.DeviceScheduler.RegisterDeviceByInterval(new EveryTick(m.Channels), 1, "awake channels");
        }

        /// <summary>
        /// Run one machine in slices and the other one slot at a time; they must agree after every
        /// slice. On the first difference the test fails with a report of both machines side by
        /// side (slice, tick, next device due, PSW, cycles, instructions, timers, the interruption
        /// count at 920, registers 0-3, the first differing storage byte, and the ticks of the last
        /// slices), so a failure seen once can be decoded from its message alone.
        /// </summary>
        private static void CompareRuns(S370MachineBase skips, S370MachineBase steps, int chunks, int slice)
        {
            const int History = 8;
            string[] history = new string[History];
            for (int chunk = 0; chunk < chunks; chunk++)
            {
                long a = skips.Run(slice);
                long b = 0;
                for (int i = 0; i < slice; i++) b += steps.Run(1);

                // Storage is read as every reader other than the CPU's own instructions reads it (a
                // channel): the interval timer at location 80 is brought up to date first. A waiting
                // CPU leaves those updates until the word is needed (GA22-7000-4 page 49).
                skips.S370.IntervalTimerWordUse(0, 4096);
                steps.S370.IntervalTimerWordUse(0, 4096);
                int firstDiff = -1;
                ReadOnlySpan<byte> left = skips.MainStorage.AsSpan(0, 4096);
                ReadOnlySpan<byte> right = steps.MainStorage.AsSpan(0, 4096);
                for (int i = 0; i < 4096 && firstDiff < 0; i++)
                {
                    if (left[i] != right[i]) firstDiff = i;
                }

                string what = a != b ? "slots run"
                    : skips.DeviceScheduler!.CurrentTick != steps.DeviceScheduler!.CurrentTick ? "tick"
                    : skips.S370.Registers.Psw != steps.S370.Registers.Psw ? "PSW"
                    : skips.S370.TotalCycles != steps.S370.TotalCycles ? "cycles"
                    : skips.S370.TotalInstructionsExecuted != steps.S370.TotalInstructionsExecuted ? "instructions"
                    : firstDiff >= 0 ? "storage 0-4095"
                    : string.Empty;
                if (what.Length > 0)
                {
                    Assert.Fail(Report(what, chunk, slice, a, b, skips, steps, firstDiff, history, chunk));
                }

                history[chunk % History] = "slice " + chunk + ": tick " + skips.DeviceScheduler!.CurrentTick
                    + ", next due " + skips.DeviceScheduler.NextDueTick + " / " + steps.DeviceScheduler!.NextDueTick
                    + ", count " + Word(skips, 0x920);
            }
        }

        /// <summary>The failure report of <see cref="CompareRuns"/>: both machines side by side.</summary>
        private static string Report(string what, int chunk, int slice, long ranSkips, long ranSteps, S370MachineBase skips, S370MachineBase steps,
            int firstDiff, string[] history, int done)
        {
            StringBuilder t = new StringBuilder();
            t.Append("The two runs differ in ").Append(what).Append(" after slice ").Append(chunk)
                .Append(" (").Append(slice).Append(" slots a slice).").Append('\n');
            t.Append("                      skipping waits        one slot at a time").Append('\n');
            Row(t, "slots run this slice", ranSkips.ToString(), ranSteps.ToString());
            Row(t, "tick", skips.DeviceScheduler!.CurrentTick.ToString(), steps.DeviceScheduler!.CurrentTick.ToString());
            Row(t, "next device due", skips.DeviceScheduler.NextDueTick.ToString(), steps.DeviceScheduler.NextDueTick.ToString());
            Row(t, "PSW", skips.S370.Registers.Psw.ToString("X16"), steps.S370.Registers.Psw.ToString("X16"));
            Row(t, "cycles", skips.S370.TotalCycles.ToString(), steps.S370.TotalCycles.ToString());
            Row(t, "instructions", skips.S370.TotalInstructionsExecuted.ToString(), steps.S370.TotalInstructionsExecuted.ToString());
            Row(t, "ns to timer event", skips.S370.NanosecondsToTimerEvent().ToString(), steps.S370.NanosecondsToTimerEvent().ToString());
            Row(t, "CPU timer", skips.S370.CpuTimer.ToString(), steps.S370.CpuTimer.ToString());
            Row(t, "clock comparator", skips.S370.ClockComparator.ToString("X16"), steps.S370.ClockComparator.ToString("X16"));
            Row(t, "interruptions (920)", Word(skips, 0x920).ToString(), Word(steps, 0x920).ToString());
            Row(t, "R0", skips.S370.Registers.R0.ToString("X8"), steps.S370.Registers.R0.ToString("X8"));
            Row(t, "R1", skips.S370.Registers.R1.ToString("X8"), steps.S370.Registers.R1.ToString("X8"));
            Row(t, "R2", skips.S370.Registers.R2.ToString("X8"), steps.S370.Registers.R2.ToString("X8"));
            Row(t, "R3", skips.S370.Registers.R3.ToString("X8"), steps.S370.Registers.R3.ToString("X8"));
            if (firstDiff >= 0)
            {
                int from = firstDiff & ~15;
                t.Append("first differing storage byte at ").Append(firstDiff.ToString("X3")).Append('\n');
                t.Append("  skipping  ").Append(Convert.ToHexString(skips.MainStorage.AsSpan(from, 16))).Append(" at ").Append(from.ToString("X3")).Append('\n');
                t.Append("  stepping  ").Append(Convert.ToHexString(steps.MainStorage.AsSpan(from, 16))).Append(" at ").Append(from.ToString("X3")).Append('\n');
            }
            t.Append("last slices that agreed (skipping / stepping next due):").Append('\n');
            for (int k = Math.Max(0, done - history.Length); k < done; k++)
            {
                t.Append("  ").Append(history[k % history.Length]).Append('\n');
            }
            return t.ToString();
        }

        private static void Row(StringBuilder t, string name, string left, string right)
        {
            t.Append("  ").Append(name.PadRight(20)).Append(left.PadLeft(18)).Append("    ").Append(right.PadLeft(18)).Append('\n');
        }

        /// <summary>Put the machine in an enabled wait with one kind of interruption that comes again and again.</summary>
        private static void StartWait(S370MachineBase m, string what)
        {
            bool host = what == "hostcomparator";
            if (!host) m.TodClock!.StartAt(0x1234_5678_9000_0000ul, S370TodClockState.Set);

            // External and I/O new PSW: EC mode, disabled, 800 and 840. The old PSW goes back to the wait.
            PutWord(m, 0x58, 0x00080000);
            PutWord(m, 0x5C, 0x00000800);
            PutWord(m, 0x78, 0x00080000);
            PutWord(m, 0x7C, 0x00000840);

            // 800: the timer again (one halfword pair of no-operations where it does not apply), the
            // count, back.
            int a = 0x800;
            if (what == "comparator")
            {
                a = Put(m, a, 0xB2, 0x05, 0x09, 0x00);          // STCK 900
                a = Put(m, a, 0x58, 0x30, 0x09, 0x04);          // L 3,904
                a = Put(m, a, 0x5E, 0x30, 0x09, 0x10);          // AL 3,910
                a = Put(m, a, 0x50, 0x30, 0x09, 0x04);          // ST 3,904
                a = Put(m, a, 0xB2, 0x06, 0x09, 0x00);          // SCKC 900
            }
            else if (what == "cputimer")
            {
                a = Put(m, a, 0xB2, 0x08, 0x09, 0x30);          // SPT 930
            }
            else if (what == "interval" || what == "intervallong")
            {
                a = Put(m, a, 0x58, 0x30, 0x09, 0x34);          // L 3,934
                a = Put(m, a, 0x50, 0x30, 0x00, 0x50);          // ST 3,80
            }
            else if (host)
            {
                a = Put(m, a, 0xB7, 0x00, 0x09, 0x3C);          // LCTL 0,0,93C: no more
            }

            a = Put(m, a, 0x58, 0x10, 0x09, 0x20);              // L 1,920
            a = Put(m, a, 0x41, 0x10, 0x10, 0x01);              // LA 1,1(1)
            a = Put(m, a, 0x50, 0x10, 0x09, 0x20);              // ST 1,920
            Put(m, a, 0x82, 0x00, 0x00, 0x18);                  // LPSW 24

            // 840: the printer again (CC 2 and 1 change nothing), the count, back.
            a = 0x840;
            a = Put(m, a, 0x9C, 0x00, 0x00, 0x0E);              // SIO 00E
            a = Put(m, a, 0x58, 0x10, 0x09, 0x20);
            a = Put(m, a, 0x41, 0x10, 0x10, 0x01);
            a = Put(m, a, 0x50, 0x10, 0x09, 0x20);
            Put(m, a, 0x82, 0x00, 0x00, 0x38);                  // LPSW 56

            PutWord(m, 0x910, 0x00A11000);                      // 2,577 microseconds in clock units
            PutWord(m, 0x930, 0x00000000);
            PutWord(m, 0x934, 0x00000300);                      // three interval-timer periods
            PutWord(m, 0x50, 0x00000300);
            PutWord(m, 0x934 + 4, 0);
            PutWord(m, 0x93C, 0);
            PutWord(m, 0x930, 0);
            S370Registers r = m.S370.Registers;
            uint cr0 = 0;
            if (what == "comparator" || host) cr0 = 0x00000800;
            if (what == "cputimer") cr0 = 0x00000400;
            if (what == "interval" || what == "intervallong" || what == "quiet") cr0 = 0x00000080;
            if (what == "quiet")
            {
                // No interruption for hours: the interval timer counts down from a large number, so
                // the wait sleeps the whole run and nobody needs location 80.
                PutWord(m, 0x50, 0x7FFFF000);
            }

            if (what == "intervallong")
            {
                // 15 periods (50 ms) between interruptions: the wait sleeps over 14 updates of
                // location 80 that its next step, or a channel, makes at once.
                PutWord(m, 0x934, 0x00000F00);
                PutWord(m, 0x50, 0x00000F00);
            }

            if (what == "masked")
            {
                // The clock comparator is long past and its subclass mask is off, the CPU timer's is
                // on: nothing is pending, and the wait must still be left to the CPU timer.
                cr0 = 0x00000400;
            }

            r.SetControl(0, cr0);
            r.SetControl(2, 0xFFFFFFFF);

            // The first time is set by instructions, like a program does: SPT, SCKC, the wait PSW.
            PutWord(m, 0x934 - 4, 0);
            PutWord(m, 0x934 - 8, 0);
            PutLong(m, 0x930 - 0x10, 0);
            ulong timer = (2500ul << 12);                        // 2.5 ms
            PutLong(m, 0x940, timer);
            if (what == "cputimer")
            {
                PutLong(m, 0x930, timer);
            }

            PutLong(m, 0x948, host ? m.TodClock!.ValueAt(m.TodClock.Source.Nanoseconds) + (50_000ul << 12)
                : what == "masked" ? 0ul
                : what == "comparator" ? m.TodClock!.ValueAt(m.TodClock.Source.Nanoseconds) + (3000ul << 12)
                : 0xFFFF_FFFF_FFFF_F000ul);
            PutLong(m, 0x950, what == "masked" ? (200_000ul << 12) : timer);
            int p = 0x700;
            p = Put(m, p, 0xB2, 0x08, 0x09, 0x50);              // SPT 950
            p = Put(m, p, 0xB2, 0x06, 0x09, 0x48);              // SCKC 948
            Put(m, p, 0x82, 0x00, 0x09, 0x60);                  // LPSW 960
            PutWord(m, 0x960, what == "io" ? 0x020A0000u : 0x010A0000u); // EC mode, I/O or external on, wait
            PutWord(m, 0x964, 0x00000700);
            if (what == "io")
            {
                PrinterProgram(m);
                m.Channels.TestIo(Printer, false);
                p = Put(m, 0x700, 0x9C, 0x00, 0x00, 0x0E);      // SIO 00E
                Put(m, p, 0x82, 0x00, 0x09, 0x60);              // LPSW 960
            }

            PutWord(m, 0x920, 0);
            r.Psw = 0x0008000000000700ul;
            m.PressStartKey();
        }

        /// <summary>A print line at 0xA00, its CAW at 72.</summary>
        private static void PrinterProgram(S370MachineBase m)
        {
            Ccw(m, 0xA00, 0x09, 0x2000, 0x20, 132);
            PutWord(m, 72, 0xA00);
        }

        private S370MachineBase NewMachine(int rate)
        {
            string id = Guid.NewGuid().ToString("N");
            System370Machine m = new System370Machine();
            _machines.Add(m);
            m.ConfigureFromArgs(new[]
            {
                "--instructions-per-second=" + rate.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--device1=3350:190:" + NewDisk(id, "3350"),
                "--device2=3380:191:" + NewDisk(id, "3380"),
                "--device3=3420:480:" + NewTape(id),
                "--device4=3505:00C",
                "--device5=2540R:01C",
                "--device6=3525:00D:" + Path.Combine(_folder, id + ".punch"),
                "--device7=1403:00E:" + Path.Combine(_folder, id + ".print"),
                "--device8=3270:0C0:shared:2:127.0.0.1:-",
                "--device9=3287:0C7:" + Path.Combine(_folder, id + ".3287"),
            });
            return m;
        }

        /// <summary>A machine whose load key reads a deck from the card reader.</summary>
        private S370MachineBase NewIplMachine()
        {
            byte[] deck = new byte[240];
            BitConverter.GetBytes(0x0C000240u).CopyTo(deck, 0);   // PSW 4002000C..., a wait enabled for channel 1 only
            PutCcw(deck, 8, 0x02, 0xB00, 0x60, 80);
            PutCcw(deck, 16, 0x02, 0xB80, 0x20, 80);
            string path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".deck");
            File.WriteAllBytes(path, deck);
            System370Machine m = new System370Machine();
            _machines.Add(m);
            m.ConfigureFromArgs(new[] { "--device1=3505:00C:" + path + ":binary", "--ipl-device=00C", "--instructions-per-second=1000000" });
            ((S370CardReaderBase)Device(m, Reader)).PressEndOfFile();
            ((S370CardReaderBase)Device(m, Reader)).PressStart();
            m.DeviceScheduler!.ProcessTicks(2_000_000);
            m.TodClock!.StartAt(0x1234_5678_9000_0000ul, S370TodClockState.Set);
            m.PressLoadKey();
            return m;
        }

        private string NewDisk(string id, string model)
        {
            string path = Path.Combine(_folder, id + "." + model);
            using CkdImage image = CkdImage.Create(path, CkdDeviceTable.FindByName(model), CkdImageFormat.Plain, 3, CkdCompression.None, "TEST");
            return path;
        }

        private string NewTape(string id)
        {
            string path = Path.Combine(_folder, id + ".aws");
            using AwsTapeImage image = AwsTapeImage.Create(path);
            return path;
        }

        private static List<byte[]> Deck()
        {
            List<byte[]> cards = new List<byte[]>();
            for (int i = 0; i < 10; i++) cards.Add(new byte[80]);
            return cards;
        }

        private static IS370Device Device(S370MachineBase m, ushort address)
        {
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                if (m.InstalledDevices[i].Entry.Address == address) return m.InstalledDevices[i].Device;
            }

            throw new InvalidOperationException("No device at " + address.ToString("X3"));
        }

        private static void Ccw(S370MachineBase m, int at, byte command, uint data, byte flags, ushort count) => PutCcw(m.MainStorage, at, command, data, flags, count);

        private static void PutCcw(byte[] to, int at, byte command, uint data, byte flags, ushort count)
        {
            to[at] = command;
            to[at + 1] = (byte)(data >> 16);
            to[at + 2] = (byte)(data >> 8);
            to[at + 3] = (byte)data;
            to[at + 4] = flags;
            to[at + 5] = 0;
            to[at + 6] = (byte)(count >> 8);
            to[at + 7] = (byte)count;
        }

        private static int Put(S370MachineBase m, int at, params byte[] bytes)
        {
            bytes.CopyTo(m.MainStorage, at);
            return at + bytes.Length;
        }

        private static void PutWord(S370MachineBase m, int at, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(m.MainStorage.AsSpan(at), v);

        private static void PutLong(S370MachineBase m, int at, ulong v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(m.MainStorage.AsSpan(at), v);

        private static uint Word(S370MachineBase m, int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.MainStorage.AsSpan(at));

        /// <summary>Passes every tick on to a device, so the scheduler does not see that it can sleep.</summary>
        private sealed class EveryTick : ISchedulableDevice
        {
            private readonly ISchedulableDevice _device;

            public EveryTick(ISchedulableDevice device) => _device = device;

            public void Clock(in SchedulerTick tick) => _device.Clock(in tick);
        }

        /// <summary>A 3270 station that answers a read buffer, as a client does.</summary>
        private sealed class Station : IDisplayStationLink
        {
            private readonly Ibm3270Display _device;
            private readonly ScreenModel _terminal = new ScreenModel(24, 80, 24, 80);
            private byte[] _last = Array.Empty<byte>();

            public Station(Ibm3270Display device)
            {
                _device = device;
                _terminal.InboundRecord += r => _last = r.ToArray();
            }

            public void SendRecord(ReadOnlySpan<byte> record)
            {
                _terminal.ProcessOutbound(record);
                if (record.Length == 1 && record[0] == Command3270.ReadBuffer) _device.StationRecord(_last);
            }
        }

        /// <summary>The machine's channels, counting how often the CPU asks for an interruption.</summary>
        private sealed class CountingChannels : IS370Channels
        {
            private readonly S370ChannelSubsystem _channels;

            public CountingChannels(S370ChannelSubsystem channels) => _channels = channels;

            public int Asked { get; private set; }

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                Asked++;
                return _channels.TryTakeInterruption(enabledChannels, out ioAddress, out csw);
            }

            public int StartIo(ushort ioAddress, bool fastRelease) => _channels.StartIo(ioAddress, fastRelease);

            public int TestIo(ushort ioAddress, bool clear) => _channels.TestIo(ioAddress, clear);

            public int HaltIo(ushort ioAddress, bool deviceOnly) => _channels.HaltIo(ioAddress, deviceOnly);

            public int TestChannel(int channel) => _channels.TestChannel(channel);

            public int StoreChannelId(int channel) => _channels.StoreChannelId(channel);
        }
    }
}
