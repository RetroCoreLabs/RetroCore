//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Console.Tests
{
    /// <summary>
    /// The console printer-keyboard against GA24-3557-3 pages 15-19 (commands, status, sense)
    /// and GA24-3550-1 Figure 4 (3215 timing).
    /// </summary>
    [TestFixture]
    public sealed class S370ConsolePrinterKeyboardTests
    {
        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        private const long Ms = 1_000_000;

        private S370ConsolePrinterKeyboard _con = null!;
        private List<byte> _printed = null!;

        [SetUp]
        public void SetUp()
        {
            _con = new S370ConsolePrinterKeyboard(S370ConsoleModel.Ibm3215, "console0");
            _printed = new List<byte>();
            _con.Console.OnBytesOutput += data =>
            {
                for (int i = 0; i < data.Length; i++) _printed.Add(data[i]);
            };
        }

        [Test]
        public void Device_types_follow_the_model()
        {
            Assert.That(_con.DeviceType, Is.EqualTo((ushort)0x3215));
            Assert.That(new S370ConsolePrinterKeyboard(S370ConsoleModel.Ibm1052, "c").DeviceType, Is.EqualTo((ushort)0x1052));
            Assert.That(new S370ConsolePrinterKeyboard(S370ConsoleModel.Ibm3210, "c").DeviceType, Is.EqualTo((ushort)0x3210));
        }

        [Test]
        public void Write_without_carrier_return_prints_the_EBCDIC_text_and_leaves_the_head_there()
        {
            FakePath path = FakePath.Out(0xC8, 0xC5, 0xD3, 0xD3, 0xD6); // HELLO
            Assert.That(_con.Select(0x01), Is.EqualTo(S370UnitStatus.None));
            S370UnitStatus end = _con.Execute(0x01, path, out long ns);
            Assert.That(end, Is.EqualTo(CeDe));
            Assert.That(Printed(), Is.EqualTo("HELLO"));
            Assert.That(_con.Column, Is.EqualTo(5));
            Assert.That(ns, Is.EqualTo(5 * 12 * Ms), "12 ms per print position (GA24-3550-1 Figure 4)");
            Assert.That(path.AskedPastEnd, Is.True, "the attachment asks one more cycle after count zero (page 16)");
        }

        [Test]
        public void Write_with_ACR_ends_with_a_new_line_and_its_time()
        {
            FakePath path = FakePath.Out(0xC1, 0xC2, 0xC3);
            _con.Select(0x09);
            _con.Execute(0x09, path, out long ns);
            Assert.That(Printed(), Is.EqualTo("ABC\r\n"));
            Assert.That(_con.Column, Is.EqualTo(0));
            // 3 positions: under 7, so 12 ms each for the return; no overlap under 17; + 140 ms feed.
            Assert.That(ns, Is.EqualTo((3 * 12 * Ms) + (3 * 12 * Ms) + (140 * Ms)));
        }

        [Test]
        public void Instant_printing_takes_no_time_and_prints_the_same()
        {
            _con.InstantPrinting = true;
            _con.Execute(0x09, FakePath.Out(0xC1, 0xC2, 0xC3), out long ns);
            Assert.That(ns, Is.EqualTo(0));
            Assert.That(Printed(), Is.EqualTo("ABC\r\n"));
            _con.InstantPrinting = false;
            _con.Execute(0x09, FakePath.Out(0xC1, 0xC2, 0xC3), out ns);
            Assert.That(ns, Is.EqualTo((3 * 12 * Ms) + (3 * 12 * Ms) + (140 * Ms)), "real speed again");
        }

        [Test]
        public void Long_return_is_overlapped_with_the_line_feed()
        {
            byte[] text = new byte[100];
            for (int i = 0; i < text.Length; i++) text[i] = 0xC1;
            _con.Execute(0x09, FakePath.Out(text), out long ns);
            // 100 positions * 6.67 ms = 667 ms return, more than the 140 ms feed it overlaps.
            Assert.That(ns, Is.EqualTo((100 * 12 * Ms) + (100 * 6_670_000L)));
        }

        [Test]
        public void NL_code_in_write_data_is_a_new_line()
        {
            _con.Execute(0x01, FakePath.Out(0xC1, 0x15, 0xC2), out _);
            Assert.That(Printed(), Is.EqualTo("A\r\nB"));
        }

        [Test]
        public void End_of_line_switch_gives_a_new_line_at_the_last_position()
        {
            _con.LineWidth = 4;
            _con.Execute(0x01, FakePath.Out(0xC1, 0xC2, 0xC3, 0xC4, 0xC5), out _);
            Assert.That(Printed(), Is.EqualTo("ABCD\r\nE"));
        }

        [Test]
        public void Undefined_command_is_rejected_with_unit_check_and_command_reject()
        {
            Assert.That(_con.Select(0x02), Is.EqualTo(S370UnitStatus.UnitCheck));
            Assert.That(_con.Sense, Is.EqualTo(S370ConsolePrinterKeyboard.SenseCommandReject));
            FakePath sense = FakePath.In(1);
            Assert.That(_con.Select(0x04), Is.EqualTo(S370UnitStatus.None));
            Assert.That(_con.Execute(0x04, sense, out _), Is.EqualTo(CeDe));
            Assert.That(sense.Received, Is.EqualTo(new byte[] { 0x80 }));
        }

        [Test]
        public void Write_and_read_while_not_ready_give_intervention_required_but_noop_sense_alarm_run()
        {
            _con.SetReady(false);
            Assert.That(_con.Select(0x01), Is.EqualTo(S370UnitStatus.UnitCheck));
            Assert.That(_con.Sense, Is.EqualTo(S370ConsolePrinterKeyboard.SenseInterventionRequired));
            Assert.That(_con.Select(0x0A), Is.EqualTo(S370UnitStatus.UnitCheck));
            Assert.That(_con.Select(0x03), Is.EqualTo(CeDe), "no-op runs when not ready, ends at selection");
            Assert.That(_con.Select(0x0B), Is.EqualTo(CeDe), "alarm runs when not ready, ends at selection");
        }

        [Test]
        public void Ready_after_not_ready_holds_device_end()
        {
            _con.SetReady(false);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            _con.SetReady(true);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void Request_key_holds_attention_and_tells_the_listener()
        {
            S370UnitStatus told = S370UnitStatus.None;
            _con.StatusPendingRaised += (c, s) => told = s;
            _con.PressRequestKey();
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            Assert.That(told, Is.EqualTo(S370UnitStatus.Attention));
            _con.ClearPendingStatus();
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void Alarm_is_an_immediate_command_and_rings_the_host()
        {
            bool rang = false;
            _con.AlarmSounded += c => rang = true;
            Assert.That(_con.Select(0x0B), Is.EqualTo(CeDe), "channel end and device end at initial selection (GA24-3557-3 pages 17-18)");
            Assert.That(rang, Is.True);
            Assert.That(_printed, Is.EqualTo(new byte[] { 0x07 }));
        }

        [Test]
        public void Read_gives_the_typed_line_in_EBCDIC_and_prints_it()
        {
            Type("d u\r\n");
            FakePath path = FakePath.In(80);
            Assert.That(_con.Select(0x0A), Is.EqualTo(S370UnitStatus.None));
            Assert.That(_con.Execute(0x0A, path, out _), Is.EqualTo(CeDe));
            Assert.That(path.Received, Is.EqualTo(new byte[] { 0x84, 0x40, 0xA4 }), "d, space, u in code page 037; END sends nothing");
            Assert.That(Printed(), Is.EqualTo("d u\r\n"));
        }

        [Test]
        public void CR_LF_is_one_END_key()
        {
            Type("A\r\nB\r");
            FakePath first = FakePath.In(10);
            _con.Execute(0x0A, first, out _);
            FakePath second = FakePath.In(10);
            _con.Execute(0x0A, second, out _);
            Assert.That(second.Received, Is.EqualTo(new byte[] { 0xC2 }));
        }

        [Test]
        public void Read_longer_than_the_count_stops_at_the_count_and_asks_once_more()
        {
            Type("ABCDE\r");
            FakePath path = FakePath.In(3);
            _con.Execute(0x0A, path, out _);
            Assert.That(path.Received, Is.EqualTo(new byte[] { 0xC1, 0xC2, 0xC3 }));
            Assert.That(path.AskedPastEnd, Is.True, "the next key makes incorrect length (page 16)");
            Assert.That(Printed(), Is.EqualTo("ABCDE\b \b\b \b\r\n"), "the refused keys, shown while typed ahead, are taken off the screen");
        }

        [Test]
        public void Cancel_sends_nothing_prints_an_asterisk_and_gives_unit_exception()
        {
            Type("ABC\u001B");
            FakePath path = FakePath.In(10);
            Assert.That(_con.Execute(0x0A, path, out _), Is.EqualTo(CeDe | S370UnitStatus.UnitException));
            Assert.That(path.Received, Is.Empty);
            // Page 16: each key is printed as it is typed, and CANCEL prints an asterisk.
            Assert.That(Printed(), Is.EqualTo("ABC*\r\n"));
        }

        [Test]
        public void Read_before_the_line_is_typed_waits_and_ends_on_END()
        {
            FakeSignals signals = new FakeSignals();
            _con.Connect(signals);
            Type("AB");
            FakePath path = FakePath.In(10);
            _con.Execute(0x0A, path, out long ns);
            Assert.That(ns, Is.EqualTo(IS370SignalingDevice.NoEndYet));
            Assert.That(_con.ReadWaiting, Is.True);
            Assert.That(signals.Endings, Is.Empty);
            Type("C\r");
            Assert.That(signals.Endings, Is.EqualTo(new[] { CeDe }));
            Assert.That(path.Received, Is.EqualTo(new byte[] { 0xC1, 0xC2, 0xC3 }));
            Assert.That(_con.ReadWaiting, Is.False);
        }

        [Test]
        public void A_typed_line_no_read_asks_for_presses_REQUEST_after_the_delay()
        {
            Tick(1000);
            Type("S SNASOL");
            Tick(5000);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None), "the line is not ended yet");
            Assert.That(Printed(), Is.EqualTo("S SNASOL"), "the keys are shown as they are typed");
            Type("\r");
            Tick(5499);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Tick(5500);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.Attention), "REQUEST was pressed for the operator");
            _con.ClearPendingStatus();
            Tick(9000);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None), "once for one line");
            FakePath path = FakePath.In(80);
            _con.Execute(0x0A, path, out _);
            Assert.That(path.Received, Has.Length.EqualTo(8));
            Assert.That(Printed(), Is.EqualTo("S SNASOL\r\n"), "not shown twice");
        }

        [Test]
        public void A_read_that_comes_in_time_takes_the_line_without_an_attention()
        {
            Tick(1000);
            Type("\r");
            Tick(1400);
            _con.Execute(0x0A, FakePath.In(80), out _);
            Tick(9000);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void The_request_waits_for_the_print_in_progress_to_end()
        {
            Tick(1000);
            byte[] text = new byte[100];
            for (int i = 0; i < text.Length; i++) text[i] = 0xC1;
            _con.Execute(0x01, FakePath.Out(text), out _); // 1.2 seconds
            Type("\r");
            Tick(2699);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Tick(2700);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
        }

        [Test]
        public void Prints_that_follow_each_other_do_not_keep_the_operator_out()
        {
            Tick(1000);
            Type("\r");
            Tick(1300);
            _con.Execute(0x09, FakePath.Out(0xC1), out _);
            Tick(1499);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Tick(1500);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.Attention), "a print after the line does not move the request");
        }

        [Test]
        public void A_second_typed_line_presses_REQUEST_in_its_turn()
        {
            Tick(1000);
            Type("A\rB\r");
            _con.Execute(0x0A, FakePath.In(80), out _);
            Tick(2000);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
        }

        [Test]
        public void Backspace_takes_back_the_last_typed_character()
        {
            Type("AX\bB\r");
            FakePath path = FakePath.In(10);
            _con.Execute(0x0A, path, out _);
            Assert.That(path.Received, Is.EqualTo(new byte[] { 0xC1, 0xC2 }));
            Assert.That(Printed(), Is.EqualTo("AX\b \bB\r\n"));
        }

        [Test]
        public void A_print_while_a_line_is_being_typed_starts_under_it_and_the_read_prints_the_line()
        {
            Type("AB");
            _con.Execute(0x09, FakePath.Out(0xC3), out _);
            Type("D\r");
            _con.Execute(0x0A, FakePath.In(10), out _);
            Assert.That(Printed(), Is.EqualTo("AB\r\nC\r\nABD\r\n"));
        }

        [Test]
        public void Waiting_read_cancelled_ends_with_unit_exception()
        {
            FakeSignals signals = new FakeSignals();
            _con.Connect(signals);
            _con.Execute(0x0A, FakePath.In(10), out _);
            Type("X\u001B");
            Assert.That(signals.Endings, Is.EqualTo(new[] { CeDe | S370UnitStatus.UnitException }));
        }

        [Test]
        public void System_reset_ends_a_waiting_read_and_drops_held_status()
        {
            // GA22-7000-4 page 195: data transfer is concluded and status information in the
            // device is reset. The read never ends afterwards, even when the line is finished.
            FakeSignals signals = new FakeSignals();
            _con.Connect(signals);
            _con.Execute(0x0A, FakePath.In(10), out _);
            _con.PressRequestKey();
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));

            _con.SystemReset();

            Assert.That(_con.ReadWaiting, Is.False);
            Assert.That(_con.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Type("X\r");
            Assert.That(signals.Endings, Is.Empty, "no late end for the dropped read");
        }

        [Test]
        public void Request_and_ready_tell_the_channel_through_the_signals()
        {
            FakeSignals signals = new FakeSignals();
            _con.Connect(signals);
            _con.PressRequestKey();
            _con.SetReady(false);
            _con.SetReady(true);
            Assert.That(signals.StatusPendingCalls, Is.EqualTo(2));
        }

        [Test]
        public void Through_the_channel_a_read_waits_for_the_operator_and_then_interrupts()
        {
            byte[] mem = new byte[64 * 1024];
            S370ChannelSubsystem channels = MakeChannels(mem);
            Put32(mem, 72, 0x00000100);
            Put32(mem, 0x100, 0x0A000200); // read into 0x200
            Put32(mem, 0x104, 0x20000050); // SLI, count 80
            Assert.That(channels.StartIo(0x009, false), Is.EqualTo(0));
            channels.Clock(new SchedulerTick(10_000 * Ms, 0));
            Assert.That(channels.TryTakeInterruption(0x80000000u, out _, out _), Is.False, "the read waits");
            Type("OK\r");
            channels.Clock(new SchedulerTick(10_001 * Ms, 0));
            Assert.That(channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That((byte)(csw >> 24), Is.EqualTo((byte)CeDe));
            Assert.That(mem[0x200], Is.EqualTo((byte)0xD6));
            Assert.That(mem[0x201], Is.EqualTo((byte)0xD2));
        }

        [Test]
        public void Through_the_channel_the_request_key_queues_an_attention_interruption()
        {
            byte[] mem = new byte[64 * 1024];
            S370ChannelSubsystem channels = MakeChannels(mem);
            _con.PressRequestKey();
            channels.Clock(new SchedulerTick(1 * Ms, 0));
            Assert.That(channels.TryTakeInterruption(0x80000000u, out ushort addr, out ulong csw), Is.True);
            Assert.That(addr, Is.EqualTo((ushort)0x009));
            Assert.That((byte)(csw >> 24), Is.EqualTo((byte)S370UnitStatus.Attention));
        }

        [Test]
        public void Through_the_channel_no_op_is_an_immediate_operation()
        {
            byte[] mem = new byte[64 * 1024];
            S370ChannelSubsystem channels = MakeChannels(mem);
            Put32(mem, 72, 0x00000100);
            Put32(mem, 0x100, 0x03000200);
            Put32(mem, 0x104, 0x20000001);
            Assert.That(channels.StartIo(0x009, false), Is.EqualTo(1), "CC 1 with CE DE stored (GA24-3557-3 page 16)");
            Assert.That(mem[68], Is.EqualTo((byte)CeDe));
        }

        private S370ChannelSubsystem MakeChannels(byte[] mem)
        {
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, (uint)mem.Length - 1, mem, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, (uint)mem.Length);
            S370ChannelSubsystem channels = new S370ChannelSubsystem(bus, cpu);
            channels.InstallChannel(0);
            channels.Attach(0x009, _con);
            return channels;
        }

        [Test]
        public void Ebcdic_table_matches_dotnet_code_page_037_both_ways()
        {
            Encoding cp037 = CodePagesEncodingProvider.Instance.GetEncoding(37)!;
            byte[] all = new byte[256];
            for (int i = 0; i < 256; i++) all[i] = (byte)i;
            string text = cp037.GetString(all);
            for (int i = 0; i < 256; i++)
            {
                Assert.That(S370Ebcdic037.ToUnicode((byte)i), Is.EqualTo(text[i]), "code " + i.ToString("X2"));
                Assert.That(S370Ebcdic037.TryFromUnicode(text[i], out byte back), Is.True);
                Assert.That(back, Is.EqualTo((byte)i));
            }
        }

        [Test]
        public void Through_the_channel_a_write_ends_after_its_print_time_with_CE_DE()
        {
            byte[] mem = new byte[64 * 1024];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, (uint)mem.Length - 1, mem, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, (uint)mem.Length);
            S370ChannelSubsystem channels = new S370ChannelSubsystem(bus, cpu);
            channels.InstallChannel(0);
            channels.Attach(0x009, _con);

            Put32(mem, 72, 0x00000100);   // CAW: CCW at 0x100
            Put32(mem, 0x100, 0x09000200); // write ACR, data at 0x200
            Put32(mem, 0x104, 0x20000002); // SLI, count 2
            Put32(mem, 0x200, 0xC8C90000); // HI
            Assert.That(channels.StartIo(0x009, false), Is.EqualTo(0));

            // HI: 2 x 12 ms print, 2 x 12 ms return, 140 ms feed = 188 ms.
            channels.Clock(new SchedulerTick(187 * Ms, 0));
            Assert.That(channels.TryTakeInterruption(0x80000000u, out _, out _), Is.False, "not yet");
            channels.Clock(new SchedulerTick(188 * Ms, 0));
            Assert.That(channels.TryTakeInterruption(0x80000000u, out ushort addr, out ulong csw), Is.True);
            Assert.That(addr, Is.EqualTo((ushort)0x009));
            Assert.That(csw, Is.EqualTo(0x00000108_0C000000ul), "CE DE, no incorrect length with SLI, count 0");
            Assert.That(Printed(), Is.EqualTo("HI\r\n"));
        }

        [Test]
        public void Through_the_channel_a_write_without_SLI_has_incorrect_length()
        {
            byte[] mem = new byte[64 * 1024];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, (uint)mem.Length - 1, mem, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, (uint)mem.Length);
            S370ChannelSubsystem channels = new S370ChannelSubsystem(bus, cpu);
            channels.InstallChannel(0);
            channels.Attach(0x009, _con);
            Put32(mem, 72, 0x00000100);
            Put32(mem, 0x100, 0x01000200);
            Put32(mem, 0x104, 0x00000002);
            Put32(mem, 0x200, 0xC8C90000);
            channels.StartIo(0x009, false);
            channels.Clock(new SchedulerTick(1000 * Ms, 0));
            Assert.That(channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That((byte)(csw >> 16), Is.EqualTo((byte)S370ChannelStatus.IncorrectLength), "GA24-3557-3 page 17 item 4");
        }

        private static void Put32(byte[] mem, int at, uint value)
        {
            mem[at] = (byte)(value >> 24);
            mem[at + 1] = (byte)(value >> 16);
            mem[at + 2] = (byte)(value >> 8);
            mem[at + 3] = (byte)value;
        }

        private void Tick(long milliseconds) => _con.Clock(new SchedulerTick(milliseconds * Ms, 0));

        private void Type(string text)
        {
            Assert.That(_con.Console.TryWriteBytes(Encoding.UTF8.GetBytes(text)), Is.True);
        }

        private string Printed() => Encoding.UTF8.GetString(_printed.ToArray());

        /// <summary>Records what the device tells the channel.</summary>
        private sealed class FakeSignals : IS370DeviceSignals
        {
            public List<S370UnitStatus> Endings { get; } = new List<S370UnitStatus>();

            public int StatusPendingCalls { get; private set; }

            public void EndOperation(S370UnitStatus ending) => Endings.Add(ending);

            public void StatusPending() => StatusPendingCalls++;
        }

        /// <summary>A data path with a fixed output area or input count.</summary>
        private sealed class FakePath : IS370DataPath
        {
            private readonly byte[] _out;
            private readonly int _inCount;
            private readonly List<byte> _received = new List<byte>();
            private int _taken;

            private FakePath(byte[] output, int inCount)
            {
                _out = output;
                _inCount = inCount;
            }

            public bool AskedPastEnd { get; private set; }

            public byte[] Received => _received.ToArray();

            public static FakePath Out(params byte[] data) => new FakePath(data, 0);

            public static FakePath In(int count) => new FakePath(Array.Empty<byte>(), count);

            public bool TryTakeByte(out byte value)
            {
                if (_taken >= _out.Length)
                {
                    AskedPastEnd = true;
                    value = 0;
                    return false;
                }

                value = _out[_taken++];
                return true;
            }

            public bool TryPutByte(byte value)
            {
                if (_received.Count >= _inCount)
                {
                    AskedPastEnd = true;
                    return false;
                }

                _received.Add(value);
                return true;
            }
        }
    }
}
