//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.CPU.IBM3705;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>
    /// The type 2 scanner with the test as the control program (GC30-3004-6 chapter 7; SY27-0107-6
    /// volume 2 chapter B). Level 2 is entered by the test as the processor would.
    /// </summary>
    [TestFixture]
    public sealed class Type2ScannerTests
    {
        private const int LevelTwo = 0x4000;

        /// <summary>Set mode: data terminal ready, synchronous, external clock.</summary>
        private const int Mode = 0x038;

        private Comm3705TestRig _rig = null!;
        private BitStation _far = null!;

        [Test]
        public void Nothing_answers_without_lines()
        {
            Comm3705TestRig rig = Comm3705TestRig.Parked();
            Assert.That(rig.Controller.Cpu.Adapters!.TryInput(0x40, out _), Is.False);
            Assert.That(rig.Controller.Scanner, Is.Null);
        }

        [Test]
        public void The_address_register_is_read_back_and_only_levels_3_and_4_load_the_input_register()
        {
            Start();
            Out(0x40, 0x020 << 1);
            Out(0x44, 0x035A);
            Assert.That(In(0x40), Is.EqualTo(0x0840));
            Assert.That(In(0x44), Is.Zero, "as it was loaded");
            Out(0x40, 0x020 << 1, 2);
            Assert.That(In(0x44), Is.Zero);
            Out(0x40, 0x020 << 1);
            Assert.That(In(0x44), Is.EqualTo(0x035A));
            Out(0x40, 0x0A0 << 1);
            Assert.That(TryIn(0x44), Is.False, "scanner 2 is not there");
        }

        [Test]
        public void Every_control_word_field_goes_to_its_bits()
        {
            Start();
            Out(0x44, 0x03A5);
            Out(0x45, 0x0097);
            Out(0x46, 0x82A7);
            Out(0x47, 0x02D9 | 0x0002);
            Select();
            Assert.That(In(0x44), Is.EqualTo(0x03A5));
            Assert.That(In(0x45), Is.EqualTo(0x9700 | (0x2A7 >> 2)));

            // SDF 8-9 = 3; ones counter 101; last line state 1; reserved 11; priority 3; NRZI.
            Assert.That(In(0x47), Is.EqualTo(0xC000 | (5 << 11) | 0x0400 | (3 << 7) | (3 << 4) | 0x0008));
            Out(0x44, 0x0100);
            Select();
            Assert.That(In(0x44), Is.EqualTo(0x0100), "program flag off, pad flag on");
            Out(0x47, 0);
            Out(0x46, 0x0155);
            Select();
            Assert.That((In(0x45) & 0xFF, In(0x47)), Is.EqualTo((0x155 >> 2, 0x4000)));
        }

        [Test]
        public void Output_44_resets_only_the_check_bits_it_names()
        {
            Start();
            SetMode();
            TakeInterrupt();
            Out(0x44, 0xB400);
            Select();
            Assert.That(In(0x44), Is.EqualTo(0x4000), "service request left");
            Out(0x44, 0x4000);
            Select();
            Assert.That(In(0x44), Is.Zero);
        }

        [Test]
        public void Output_44_resets_the_flag_bit()
        {
            StartWithFarEnd();
            Pcf(0x85);
            Run(2);
            ReceiveFrame("111" + "01111110" + "01111110" + "10000011" + "1110" + "11000" + "01111110", new List<int>());
            Select();
            Assert.That((In(0x44) >> 8) & 0x04, Is.EqualTo(0x04), "flag seen");
            Out(0x44, 0x0400);
            Select();
            Assert.That((In(0x44) >> 8) & 0x04, Is.Zero);
        }

        [Test]
        public void An_address_below_the_first_base_stops_loudly()
        {
            Start();
            Out(0x40, 0x010 << 1, 1);
            Assert.Throws<NotSupportedException>(() => Out(0x44, 0));
        }

        [Test]
        public void Set_mode_drives_data_terminal_ready_and_ends_with_a_level_2_request()
        {
            Start(string.Empty, "modem=switched");
            SetMode();
            Assert.That(_rig.Controller.Scanner!.Lines[0].DataTerminalReady, Is.True);
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0840));
            Assert.That(In(0x45) & 0x0F00, Is.Zero, "PCF 0");
            Assert.That(In(0x44) & 0x4000, Is.EqualTo(0x4000), "service request");
            Assert.That(_rig.Controller.Cpu.Registers.State.Requests77 & LevelTwo, Is.Zero);
        }

        [Test]
        public void Input_40_frees_the_register_once_and_the_highest_priority_comes_first()
        {
            Start("line 021\nline 022\n");
            for (int i = 0; i < 3; i++)
            {
                Out(0x40, (0x020 + i) << 1);
                Out(0x47, 0x0004 | i);
            }

            Run(1);
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0844));
            Assert.That(In(0x40, 2), Is.EqualTo(0x0844), "the same");
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0842));
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0840));
            Assert.That(Requested, Is.False);
        }

        /// <summary>A look at X'40' in level 2 leaves the priority register taken; the program's own read frees it.</summary>
        [Test]
        public void A_look_at_the_registers_frees_nothing_and_moves_no_time()
        {
            Start("line 021\n");
            Out(0x41, 0x0024);
            Out(0x42, 0x0003);
            Out(0x40, 0x021 << 1);
            Out(0x47, 0x0004);
            Run(1);
            Type2Scanner scanner = _rig.Controller.Scanner!;
            ((IIbm3705LevelTwoAdapters)_rig.Controller.Cpu.Adapters!).EnterLevelTwo();
            _rig.Controller.Cpu.Registers.State.Level = 2;
            long next = scanner.NextEvent;
            for (int i = 0; i < 3; i++)
            {
                for (int register = 0x40; register <= 0x47; register++) scanner.PeekIndirectRegister16(0, register);
                Assert.That(scanner.PeekIndirectRegister16(0, 0x40), Is.EqualTo(0x0842), "look " + i);
                Assert.That(scanner.PeekIndirectRegister16(0, 0x41), Is.EqualTo(0x0024), "look " + i);
                Assert.That(scanner.PeekIndirectRegister16(0, 0x42), Is.EqualTo(0x0003), "look " + i);
            }
            Assert.That(scanner.NextEvent, Is.EqualTo(next));
            Assert.That(Requested, Is.True, "the priority register is still taken");
            Assert.That(In(0x40, 2), Is.EqualTo(0x0842), "the program's read");
            Assert.That(Requested, Is.False, "frees it");
        }

        [Test]
        public void A_request_whose_register_is_taken_waits_in_the_control_word()
        {
            Start("line 021\n");
            Out(0x47, 0x0004);
            Run(1);
            Out(0x40, 0x021 << 1);
            Out(0x47, 0x0004);
            Run(1);
            Select(0x021);
            Assert.That(In(0x47) & 0x0040, Is.EqualTo(0x0040), "ICW 41");
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0840));
            Run(1);
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0842));
            Assert.That(In(0x47) & 0x0040, Is.Zero);
        }

        [Test]
        public void The_processor_enters_level_2_with_the_interface_address()
        {
            // Level 1: store, LA 1,8000, OUT 1,77, LA 1,20, OUT 1,7F (level 2 unmasked), EXIT.
            byte[] ros = Comm3705TestRig.Image(0x10, 0x0082, 0xB920, 0x8000, Comm3705TestRig.Out(0x77), 0xB920, 0x0020, Comm3705TestRig.Out(0x7F), 0xB840);
            _rig = new Comm3705TestRig(ros, lines: CommLineFile.Parse("line 020"));
            _rig.Tick(1_000_000);
            Comm3705TestRig.Put(_rig.Controller.Storage, 0x80, Comm3705TestRig.In(0x40), 0xB840);
            Enable();
            Out(0x47, 0x0004, 4, 0);
            Run(1);
            Assert.That(_rig.Controller.LastProblem, Is.Empty);
            bool found = false;
            for (int i = 0; i < 32; i++) found |= _rig.Controller.Cpu.Registers.State.General[i] == 0x0840;
            Assert.That(found, Is.True, "the level 2 program's Input 40");
            Assert.That(Requested, Is.False);
            Assert.That(_rig.Controller.Cpu.Registers.State.Level, Is.Zero, "left again");
        }

        [Test]
        public void Monitoring_data_set_ready_and_ring_indicator()
        {
            Start(string.Empty, "modem=switched station=3274");
            Pcf(0x83);
            Run(5);
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0840));
            Assert.That(In(0x45) >> 8, Is.EqualTo(0x80), "ring: state 0");
            SetMode();
            TakeInterrupt();
            Pcf(0x82);
            Run(5);
            TakeInterrupt();
            Assert.That(In(0x45) >> 8, Is.EqualTo(0x84), "data set ready: state 4");
            Pcf(0x8F);
            Run(10);
            TakeInterrupt();
            Assert.That(In(0x45) >> 8, Is.EqualTo(0x80), "disabled");
            Assert.That(_rig.Controller.Scanner!.Lines[0].DataTerminalReady, Is.False);
        }

        [Test]
        public void Initial_transmit_holds_marks_until_clear_to_send_and_flags_have_no_inserted_zero()
        {
            StartWithFarEnd();
            List<int> interrupts = Transmit(new[] { 0x7E, 0xFF, 0x7E }, new[] { true, false, true });
            string bits = _far.Text;
            Assert.That(bits, Does.StartWith("1"));
            Assert.That(bits.TrimStart('1'), Does.StartWith("01111110" + "01111110" + "111110111" + "01111110"));
            Assert.That(interrupts.Count, Is.EqualTo(4), "three characters and the end");
            Assert.That(_rig.Controller.Scanner!.Lines[0].RequestToSend, Is.False);
            Assert.That(_far.CarrierTimes.Count, Is.EqualTo(2));
            Assert.That(_far.FirstBit - _far.CarrierTimes[0], Is.GreaterThanOrEqualTo(10_000_000));
        }

        [Test]
        public void Nrzi_complements_the_line_for_a_zero()
        {
            StartWithFarEnd();
            Transmit(new[] { 0x7E, 0x12, 0x7E }, new[] { true, false, true }, 0x8000);
            string plain = string.Empty;
            char last = '1';
            for (int i = 0; i < _far.Text.Length; i++)
            {
                plain += _far.Text[i] == last ? '1' : '0';
                last = _far.Text[i];
            }

            Assert.That(plain, Does.Contain("01111110" + "01111110" + "01001000" + "01111110"));
        }

        [Test]
        public void An_underrun_sends_the_character_again_and_sets_the_check()
        {
            StartWithFarEnd();
            BeginTransmit(0);
            RunTo(() => Requested);
            TakeInterrupt();

            // The service request interlock is left on.
            Run(20);
            Select();
            Assert.That((In(0x44) >> 8) & 0x60, Is.EqualTo(0x20));
        }

        [Test]
        public void State_D_repeats_the_flag_with_one_interrupt()
        {
            StartWithFarEnd();
            BeginTransmit(0);
            RunTo(() => Requested);
            TakeInterrupt();
            Out(0x44, 0x417E);
            Out(0x45, 0x009D);
            RunTo(() => Requested);
            TakeInterrupt();
            Out(0x44, 0x417E);
            Run(20);
            Assert.That(Requested, Is.False);
            Assert.That(_far.Text, Does.EndWith("0111111001111110011111100").Or.Contain("011111100111111001111110011111100111111001111110"));
            Assert.That(_rig.Controller.Scanner!.Lines[0].RequestToSend, Is.True);
        }

        [Test]
        public void Data_after_a_flag_is_framed_and_a_flag_in_its_place_ends_it()
        {
            StartWithFarEnd();
            Pcf(0x85);
            Run(2);
            List<int> states = new List<int>();
            List<int> data = ReceiveFrame("111" + "01111110" + "01111110" + "10000011" + "1110" + "11000" + "01111110", states);
            Assert.That(data, Is.EqualTo(new[] { 0xC1, 0x1F }));
            Assert.That(states[0], Is.EqualTo(0x96), "flag: LCD 9, state 6, no service request");
            Select();
            Assert.That((In(0x44) >> 8) & 0xE4, Is.EqualTo(0x04), "flag seen, no checks");
        }

        [Test]
        public void A_flag_off_its_place_sets_the_overrun_check()
        {
            StartWithFarEnd();
            Pcf(0x85);
            Run(2);
            ReceiveFrame("111" + "01111110" + "10000011" + "101" + "01111110", new List<int>());
            Select();
            Assert.That((In(0x44) >> 8) & 0x64, Is.EqualTo(0x24));
        }

        [Test]
        public void Seven_ones_set_the_abort_check()
        {
            StartWithFarEnd();
            Pcf(0x85);
            Run(2);
            ReceiveFrame("111" + "01111110" + "10000011" + "1111111", new List<int>());
            Select();
            Assert.That((In(0x44) >> 8) & 0x80, Is.EqualTo(0x80));
        }

        [Test]
        public void Nrzi_is_undone_on_receive()
        {
            StartWithFarEnd();
            Out(0x46, 0x8000);
            Out(0x47, 0x0040);
            Pcf(0x85);
            string level = string.Empty;
            char last = '1';
            string bits = "111" + "01111110" + "10000011" + "01111110";
            for (int i = 0; i < bits.Length; i++)
            {
                if (bits[i] == '0') last = last == '1' ? '0' : '1';
                level += last;
            }

            Assert.That(ReceiveFrame(level, new List<int>()), Is.EqualTo(new[] { 0xC1 }));
        }

        [TestCase(0xC, "01001100", 0xC7)]
        [TestCase(0xD, "01101000", 0xD7)]
        public void A_syn_character_frames_a_binary_synchronous_line_without_an_interrupt(int lineControl, string syn, int state)
        {
            StartWithFarEnd();
            Pcf((lineControl << 4) | 0x5);
            Run(2);
            _far.Play("1" + syn + "11000001" + "1");
            RunTo(() => Requested);
            TakeInterrupt();
            Assert.That(In(0x45) >> 8, Is.EqualTo(state));
            Assert.That(In(0x44) & 0xFF, Is.EqualTo(0x83));
        }

        [Test]
        public void Modem_check_when_data_set_ready_goes()
        {
            StartWithFarEnd("modem=switched");
            Pcf(0x85);
            _far.There = false;
            _far.Play("1");
            Run(3);
            Select();
            Assert.That((In(0x44) >> 8) & 0x10, Is.EqualTo(0x10));
        }

        [Test]
        public void The_display_register_gives_the_signals_at_the_scan()
        {
            Start();
            Out(0x43, 0xA000);
            Run(1);
            Assert.That(In(0x46) & 0xF000, Is.EqualTo(0x2000), "data set ready of a leased line");
            Out(0x43, 0x6000);
            Select();
            Assert.That(In(0x47) & 0x0200, Is.Zero);
        }

        [Test]
        public void The_display_register_follows_the_signals_from_scan_to_scan()
        {
            Start(string.Empty, "modem=switched station=3274");
            Out(0x43, 0xA000);
            Run(1);
            Assert.That(In(0x46) & 0xF000, Is.EqualTo(0x4000), "ring, no data set ready");
            SetMode();
            Assert.That(In(0x46) & 0xF000, Is.EqualTo(0x2000), "data terminal ready answered: data set ready, no ring");
        }

        [Test]
        public void A_disabled_scanner_and_a_disabled_base_do_nothing()
        {
            Start();
            Out(0x43, 0x8002);
            SetMode();
            Run(10);
            Assert.That(Requested, Is.False);
            Out(0x43, 0x4002);
            SetMode();
            Assert.That(Requested, Is.True);
            TakeInterrupt();
            Out(0x43, 0x8100);
            SetMode();
            Run(10);
            Assert.That(Requested, Is.False);
            Out(0x43, 0x4100);
            SetMode();
            Assert.That(Requested, Is.True);
        }

        [TestCase(0, 0x02E, true)]
        [TestCase(3, 0x02E, true)]
        [TestCase(3, 0x030, false)]
        [TestCase(2, 0x040, true)]
        [TestCase(2, 0x050, false)]
        [TestCase(1, 0x027, true)]
        [TestCase(1, 0x024, true)]
        [TestCase(1, 0x028, false)]
        public void The_upper_scan_limit_decides_what_is_scanned(int limit, int address, bool scanned)
        {
            _rig = Comm3705TestRig.Parked(lines: CommLineFile.Parse("line " + address.ToString("X3", CultureInfo.InvariantCulture)));
            Enable();
            Out(0x42, limit);
            Out(0x40, address << 1);
            Out(0x47, 0x0004);
            Run(1);
            Assert.That(Requested, Is.EqualTo(scanned));
        }

        [TestCase(0x20, 0x03E, false)]
        [TestCase(0x10, 0x03E, true)]
        [TestCase(0x10, 0x03D, false)]
        [TestCase(0x04, 0x038, false)]
        public void An_address_that_is_substituted_is_not_scanned(int control, int address, bool scanned)
        {
            _rig = Comm3705TestRig.Parked(lines: CommLineFile.Parse("line " + address.ToString("X3", CultureInfo.InvariantCulture)));
            Enable();
            Out(0x41, control);
            Out(0x40, address << 1);
            Out(0x47, 0x0004);
            Run(1);
            Assert.That(Requested, Is.EqualTo(scanned));
        }

        [Test]
        public void A_substituted_position_scans_the_first_address_of_the_first_base()
        {
            // Output X'41' X'0020' (E and F give 0, page B-220): the positions of E and F of every
            // base, every eighth step, scan interface 020; without it 020 comes once in 96 steps.
            _rig = Comm3705TestRig.Parked(lines: CommLineFile.Parse("line 020"));
            Enable();
            Out(0x41, 0x20);
            Out(0x40, 0x020 << 1);
            Out(0x47, 0x0004);
            const long Step = 2000;
            long position = _rig.Controller.Scanner!.NextEvent / Step % 96;
            Assert.That(position % 8, Is.EqualTo(7), "a position of E or F, at " + position);
            Assert.That(_rig.Controller.Scanner!.NextEvent - _rig.Now, Is.LessThanOrEqualTo(9 * Step));
        }

        [TestCase(Ibm3705Model.Ibm3705I, 1600)]
        [TestCase(Ibm3705Model.Ibm3705IIModelsEToH, 2000)]
        public void The_scan_comes_at_the_counter_position_of_the_interface(Ibm3705Model model, int step)
        {
            _rig = Comm3705TestRig.Parked(model, model == Ibm3705Model.Ibm3705I ? 48u * 1024 : 128u * 1024, lines: CommLineFile.Parse("line 021"));
            Enable();
            Out(0x40, 0x021 << 1);
            Out(0x47, 0x0004);

            // 021 is the ninth position of 96.
            long time = _rig.Controller.Scanner!.NextEvent;
            Assert.That(time / step % 96, Is.EqualTo(8));
            Assert.That(time % step, Is.Zero);
        }

        [Test]
        public void A_scan_of_96_addresses_loses_bits_at_9600_bits_a_second()
        {
            StartWithFarEnd();
            Out(0x42, 0);
            Pcf(0x85);
            ReceiveFrame("111" + "01111110" + "10000011" + "01111110", new List<int>());
            Select();
            Assert.That((In(0x44) >> 8) & 0x04, Is.Zero, "no flag seen");
        }

        [Test]
        public void Data_with_a_business_machine_clock_stops_loudly()
        {
            Start();
            Pcf(0x85);
            Run(5);
            Assert.That(_rig.Controller.LastProblem, Does.Contain("business machine clock"));
        }

        [Test]
        public void Sending_with_a_business_machine_clock_stops_loudly()
        {
            Start();
            Out(0x46, 0x017E);
            Out(0x44, 0x417E);
            Pcf(0x98);
            Run(5);
            Assert.That(_rig.Controller.LastProblem, Does.Contain("business machine clock"));
        }

        [Test]
        public void Diagnostic_wrap_stops_loudly()
        {
            Start();
            Out(0x46, 0x0040);
            Pcf(0x81);
            Run(5);
            Assert.That(_rig.Controller.LastProblem, Does.Contain("diagnostic"));
        }

        [Test]
        public void An_idle_line_sleeps_and_the_far_end_wakes_it()
        {
            StartWithFarEnd();
            Pcf(0x85);
            Run(30);
            Assert.That(_rig.Controller.Scanner!.NextEvent, Is.EqualTo(long.MaxValue));
            _far.Play("01111110");
            RunTo(() => Requested);
            Assert.That(TakeInterrupt(), Is.EqualTo(0x0840));
        }

        [Test]
        public void One_long_tick_gives_the_bits_and_times_of_many_short_ones()
        {
            string[] text = new string[2];
            long[] first = new long[2];
            for (int i = 0; i < 2; i++)
            {
                StartWithFarEnd();
                BeginTransmit(0);
                long ticks = i == 0 ? 1 : 2000;
                for (long n = 0; n < ticks; n++) _rig.Tick(60_000_000 / ticks);
                text[i] = _far.Text;
                first[i] = _far.FirstBit;
            }

            Assert.That(text[1], Is.EqualTo(text[0]));
            Assert.That(text[0].Length, Is.GreaterThan(300));
            Assert.That(first[1], Is.EqualTo(first[0]));
        }

        [Test]
        public void A_running_line_allocates_nothing()
        {
            StartWithFarEnd();
            BeginTransmit(0);
            _far.Keep = false;
            _rig.Tick(100_000_000);
            SchedulerTick tick = new SchedulerTick(_rig.Now + 1_000_000_000, 0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            _rig.Controller.Clock(tick);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        [Test]
        public void A_3274_answers_snrm_over_the_line()
        {
            Start(string.Empty, "station=3274 address=C1");
            SetMode();
            TakeInterrupt();
            Assert.That(Poll(0xC1, 0x93), Is.EqualTo(new[] { 0xC1, 0x73 }));
            Assert.That(Poll(0xC1, 0xBF), Is.EqualTo(new[] { 0xC1, 0xBF, 0x02, 0x00, 0x01, 0x70, 0x00, 0x00 }));
            Assert.That(Poll(0xC1, 0x11), Is.EqualTo(new[] { 0xC1, 0x11 }));
            Assert.That(_rig.Controller.Scanner!.Describe(0), Does.Contain("020 9600 bps Ibm3274"));
        }

        [Test]
        public void A_reset_of_the_machine_time_does_not_move_the_line_time_back()
        {
            Start(string.Empty, "station=3274 address=C1");
            SetMode();
            TakeInterrupt();
            _rig.RestartTime();
            Assert.That(Poll(0xC1, 0x93), Is.EqualTo(new[] { 0xC1, 0x73 }));
        }

        [Test]
        public void A_reset_of_the_machine_time_after_two_seconds_keeps_the_line_going_at_once()
        {
            // Without the line time going on over the reset, the line's next bit would lie two
            // seconds of machine time ahead and the poll below would get no answer in time.
            Start(string.Empty, "station=3274 address=C1");
            SetMode();
            TakeInterrupt();
            Run(2000);
            _rig.RestartTime();
            Assert.That(Poll(0xC1, 0x93), Is.EqualTo(new[] { 0xC1, 0x73 }));
            Assert.That(_rig.Now, Is.LessThan(200_000_000L), "answered within 200 ms of the reset");
        }

        private static ushort Crc(IReadOnlyList<int> bytes)
        {
            int crc = 0xFFFF;
            for (int i = 0; i < bytes.Count; i++)
            {
                crc ^= bytes[i];
                for (int b = 0; b < 8; b++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x8408 : crc >> 1;
            }

            return (ushort)~crc;
        }

        /// <summary>Send a frame as a control program does, receive the answer and check its frame check.</summary>
        private int[] Poll(int address, int control)
        {
            ushort check = Crc(new[] { address, control });
            Transmit(new[] { address, control, check & 0xFF, check >> 8, 0x7E }, new[] { false, false, false, false, true });
            Pcf(0x85);
            List<int> data = ReceiveFrame(null, new List<int>());
            List<int> body = data.GetRange(0, data.Count - 2);
            Assert.That(data[^2] | (data[^1] << 8), Is.EqualTo(Crc(body)));
            return body.ToArray();
        }

        private void Start(string more = "", string settings = "")
        {
            _rig = Comm3705TestRig.Parked(lines: CommLineFile.Parse("line 020 " + settings + "\n" + more));
            Enable();
            Out(0x40, 0x020 << 1);
            ScanSixteen();
        }

        private void StartWithFarEnd(string settings = "")
        {
            _far = new BitStation();
            CommLineFile lines = new CommLineFile();
            lines.Add(0x020, new CommLineSettings { Switched = settings.Length != 0, FarEnd = _far });
            _rig = Comm3705TestRig.Parked(lines: lines);
            Enable();
            Out(0x40, 0x020 << 1);
            ScanSixteen();
            SetMode();
            TakeInterrupt();
            Out(0x44, 0x4000);
        }

        private void Enable() => Out(0x43, 0x4002);

        /// <summary>Scan 16 addresses: a scan of 96 takes 192 us, too long for 9600 bits a second.</summary>
        private void ScanSixteen() => Out(0x42, 3);

        private void SetMode()
        {
            Out(0x46, Mode);
            Pcf(0x81);
            Run(5);
        }

        private void Pcf(int lineControlAndState) => Out(0x45, lineControlAndState);

        /// <summary>Initial flag in the SDF, the first character in the PDF.</summary>
        private void BeginTransmit(int nrzi)
        {
            Out(0x46, 0x017E | nrzi);
            Out(0x44, 0x417E);
            Pcf(0x98);
        }

        private List<int> Transmit(int[] characters, bool[] flags, int nrzi = 0)
        {
            List<int> interrupts = new List<int>();
            Out(0x46, 0x017E | nrzi);
            for (int i = 0; i <= characters.Length; i++)
            {
                if (i < characters.Length) Out(0x44, (flags[i] ? 0x4100 : 0x4000) | characters[i]);
                else
                {
                    Out(0x44, 0x4000);
                    Pcf(0x9C);
                }

                if (i == 0) Pcf(0x98);
                RunTo(() => Requested);
                Assert.That(TakeInterrupt(), Is.EqualTo(0x0840));
                interrupts.Add(In(0x45) >> 8);
            }

            Out(0x44, 0x4000);
            Run(1);
            return interrupts;
        }

        private List<int> ReceiveFrame(string? bits, List<int> states)
        {
            if (bits != null) _far.Play(bits);
            List<int> data = new List<int>();
            for (int i = 0; i < 40; i++)
            {
                long limit = _rig.Now + 200_000_000;
                while (!Requested && _rig.Now < limit) _rig.Tick(50_000);
                if (!Requested) return data;
                TakeInterrupt();
                int state = In(0x45) >> 8;
                int word = In(0x44);
                states.Add(state);
                if ((word & 0x4000) != 0) data.Add(word & 0xFF);
                else if (state == 0x96 && data.Count != 0) return data;
                Out(0x44, 0x4000 | ((word & 0x0400) != 0 && data.Count == 0 ? 0x0400 : 0));
            }

            return data;
        }

        private bool Requested => (_rig.Controller.Cpu.Registers.State.Requests77 & LevelTwo) != 0;

        /// <summary>Enter level 2 as the processor does, and read the interface address.</summary>
        private int TakeInterrupt()
        {
            Assert.That(Requested, Is.True, "no level 2 request");
            ((IIbm3705LevelTwoAdapters)_rig.Controller.Cpu.Adapters!).EnterLevelTwo();
            return In(0x40, 2);
        }

        private void Select(int address = 0x020) => Out(0x40, address << 1);

        private void Out(int register, int value, byte level = 3, int address = -1)
        {
            if (address >= 0) Out(0x40, 0x020 << 1);
            _rig.Controller.Cpu.Registers.State.Level = level;
            bool known = _rig.Controller.Cpu.Adapters!.TryOutput(register, (ushort)value);
            _rig.Controller.Cpu.Registers.State.Level = 0;
            Assert.That(known, Is.True);
        }

        private bool TryIn(int register) => _rig.Controller.Cpu.Adapters!.TryInput(register, out _);

        private int In(int register, byte level = 3)
        {
            _rig.Controller.Cpu.Registers.State.Level = level;
            bool known = _rig.Controller.Cpu.Adapters!.TryInput(register, out ushort value);
            _rig.Controller.Cpu.Registers.State.Level = 0;
            Assert.That(known, Is.True);
            return value;
        }

        private void Run(int milliseconds)
        {
            for (int i = 0; i < milliseconds * 10; i++) _rig.Tick(100_000);
        }

        private void RunTo(Func<bool> until)
        {
            for (int i = 0; i < 10_000; i++)
            {
                if (until()) return;
                _rig.Tick(50_000);
            }

            Assert.Fail("not in time");
        }

        /// <summary>A far end that keeps the bits it gets and plays the bits it is given.</summary>
        private sealed class BitStation : ILineStation
        {
            private readonly System.Text.StringBuilder _received = new System.Text.StringBuilder(4096);
            private string _play = string.Empty;
            private int _at;
            private LineWake? _wake;
            private long _time;

            public List<long> CarrierTimes { get; } = new List<long>();

            public long FirstBit { get; private set; } = -1;

            public bool Keep { get; set; } = true;

            public bool There { get; set; } = true;

            public string Text => _received.ToString();

            public bool Connected => There;

            public bool Carrier => _at < _play.Length;

            public long NextChange => long.MaxValue;

            public void AttachWake(LineWake wake) => _wake = wake;

            public void Advance(long time) => _time = time;

            public void LineCarrier(bool on, long time) => CarrierTimes.Add(time);

            public void ReceiveBit(bool mark)
            {
                if (FirstBit < 0) FirstBit = _time;
                if (Keep) _received.Append(mark ? '1' : '0');
            }

            public bool SendBit() => _play[_at++] == '1';

            public void Play(string bits)
            {
                _play = bits;
                _at = 0;
                _wake!.Invoke();
            }
        }
    }
}
