//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroIO.Protocols.Tn3270;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The 3287 printer through the real <see cref="S370ChannelSubsystem"/>: channel programs
    /// write a print stream, the host file gets the printed text, the status follows GA23-0061-2
    /// Figures 3-4 to 3-6, and a TN3270 printer client gets the records.
    /// </summary>
    [TestFixture]
    public sealed class Ibm3287PrinterTests
    {
        private const ushort Address = 0x0C7;
        private const uint StorageSize = 64 * 1024;
        private const byte ChannelEnd = 0x08;
        private const byte DeviceEnd = 0x04;
        private const byte UnitCheck = 0x02;
        private const byte Busy = 0x10;
        private const byte Attention = 0x80;

        private byte[] _memory = null!;
        private S370ChannelSubsystem _channels = null!;
        private Ibm3287Printer _printer = null!;
        private string _folder = null!;
        private string _file = null!;
        private long _now;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-3287-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _file = Path.Combine(_folder, "printer.txt");
            _now = 0;
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still open by a failed test; NUnit reports the failure itself.
            }
        }

        [Test]
        public void An_unformatted_print_stream_reaches_the_host_file_with_channel_end_then_device_end()
        {
            Build(new Ibm3287Settings { OutputFile = _file });

            // Erase/Write, WCC Start Print (X'08'), unformatted; "HELLO", NL, "AB", EM.
            Program(0x05, 0x08, 0xC8, 0xC5, 0xD3, 0xD3, 0xD6, Ibm3287Printout.NewLine, 0xC1, 0xC2, Ibm3287Printout.EndOfMessage);
            Assert.That(StartIo(), Is.EqualTo(0));

            // Figure 3-5: Channel End alone at the end of the data stream.
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));

            // Figure 3-6: Device End when the printer is not busy after the printout.
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
            Assert.That(File.ReadAllText(_file), Is.EqualTo("HELLO\nAB\n"));
        }

        [Test]
        public void A_formatted_printout_of_40_positions_leaves_out_lines_of_nulls()
        {
            Build(new Ibm3287Settings { OutputFile = _file });

            // WCC X'18': bits 2-3 = 01 (40 positions per line), Start Print. "AB" at 0, "C" at 80;
            // the line 40-79 holds only nulls and is not printed (GA23-0061-2 page 2-23).
            Program(0x05, 0x18, 0xC1, 0xC2, Order3270.SetBufferAddress, 0xC1, 0x50, 0xC3);
            Assert.That(StartIo(), Is.EqualTo(0));
            WaitInterruption();
            WaitInterruption();

            string expected = "AB" + new string(' ', 38) + "\n" + "C" + new string(' ', 39) + "\n";
            Assert.That(File.ReadAllText(_file), Is.EqualTo(expected));
        }

        [Test]
        public void A_write_without_start_print_prints_nothing()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            Program(0x01, 0x00, 0xC1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
            Assert.That(File.Exists(_file), Is.False);
        }

        [Test]
        public void The_printer_is_busy_while_it_prints()
        {
            Build(new Ibm3287Settings { OutputFile = _file, PrintNanoseconds = 1_000_000 });
            Program(0x05, 0x08, 0xC1, Ibm3287Printout.EndOfMessage);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));

            // Figure 3-3 bit 3: Busy alone while printing.
            Program(0x03, 0x00);
            Assert.That(StartIo(), Is.EqualTo(1));
            Assert.That(Status(ReadCsw()), Is.EqualTo(Busy));

            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
            Assert.That(StartIo(), Is.EqualTo(1), "No Operation: CE, DE as initial status");
            Assert.That(Status(ReadCsw()), Is.EqualTo(ChannelEnd | DeviceEnd));
        }

        [Test]
        public void Without_a_host_file_or_client_the_printer_is_not_ready_and_a_client_makes_it_ready()
        {
            Build(new Ibm3287Settings());
            Program(0x05, 0x08, 0xC1);

            // Figure 3-4: UC, sense IR for a command to a not-ready device.
            Assert.That(StartIo(), Is.EqualTo(1));
            Assert.That(Status(ReadCsw()), Is.EqualTo(UnitCheck));
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.InterventionRequired));

            // A TN3270 printer client: not ready to ready gives Device End (Figure 3-6).
            RecordingLink client = new RecordingLink();
            _printer.StationConnected(client);
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));

            Program(0x05, 0x08, 0xC1);
            Assert.That(StartIo(), Is.EqualTo(0));
            WaitInterruption();
            WaitInterruption();
            Assert.That(client.Records.Count, Is.EqualTo(1));
            Assert.That(client.Records[0], Is.EqualTo(new byte[] { Command3270.EraseWrite, 0x08, 0xC1 }), "the record in the TN3270 command code X'F5'");
        }

        [Test]
        public void Sense_id_names_the_3274_d_unit()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            Ccw(0x100, 0xE4, 0x200, 0x20, 4);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(_memory.AsSpan(0x200, 4).ToArray(), Is.EqualTo(new byte[] { 0xFF, 0x32, 0x74, 0x1D }));
        }

        [Test]
        public void An_unknown_command_is_rejected_with_command_reject()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            Ccw(0x100, 0x09, 0x200, 0x20, 1);
            Assert.That(StartIo(), Is.EqualTo(1));
            Assert.That(Status(ReadCsw()), Is.EqualTo(UnitCheck));
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.CommandReject));
        }

        [Test]
        public void Unformatted_lines_wrap_at_the_maximum_print_position_and_nl_there_gives_a_second_line_feed()
        {
            // GA23-0061-2 page 2-22: an NL "at one position past the maximum print position" gives
            // two NL functions on the 3287.
            Ibm3287Printout printout = new Ibm3287Printout();
            RetroIO.Protocols.Tn3270.Display3270 buffer = new RetroIO.Protocols.Tn3270.Display3270(24, 80, 24, 80);
            Assert.That(buffer.ProcessOutbound(new byte[] { Command3270.EraseWrite, 0x08, 0xC1, 0xC2, 0xC3, 0xC4, Ibm3287Printout.NewLine, 0xC5, Ibm3287Printout.EndOfMessage }), Is.True);
            Assert.That(printout.Print(buffer, 0x08, 4), Is.EqualTo("ABCD\n\nE\n"));
        }

        [Test]
        public void An_unformatted_printout_without_em_runs_to_the_end_of_the_buffer_and_ends_with_a_line_feed()
        {
            // GA23-0061-2 page 2-23: printout "continues until the last position of the buffer is
            // printed", then "a final line feed is executed". 1920 positions at 1000 per line.
            Ibm3287Printout printout = new Ibm3287Printout();
            RetroIO.Protocols.Tn3270.Display3270 buffer = new RetroIO.Protocols.Tn3270.Display3270(24, 80, 24, 80);
            Assert.That(buffer.ProcessOutbound(new byte[] { Command3270.EraseWrite, 0x08, 0xC1 }), Is.True);
            string expected = "A" + new string(' ', 999) + "\n" + new string(' ', 920) + "\n";
            Assert.That(printout.Print(buffer, 0x08, 1000), Is.EqualTo(expected));
        }

        [Test]
        public void A_form_feed_in_the_first_position_skips_unless_the_form_is_at_its_first_line()
        {
            Ibm3287Printout printout = new Ibm3287Printout();
            RetroIO.Protocols.Tn3270.Display3270 buffer = new RetroIO.Protocols.Tn3270.Display3270(24, 80, 24, 80);
            byte[] stream = { Command3270.EraseWrite, 0x08, Ibm3287Printout.FormFeed, 0xC1, Ibm3287Printout.EndOfMessage };
            Assert.That(buffer.ProcessOutbound(stream), Is.True);

            // A new form stands at its first line: "The 3287 ... will not skip a blank form".
            Assert.That(printout.Print(buffer, 0x08, 132), Is.EqualTo(" A\n"));
            Assert.That(printout.Print(buffer, 0x08, 132), Is.EqualTo("\f A\n"));
        }

        [Test]
        public void A_printer_session_takes_ibm_3287_1_and_nothing_else()
        {
            Assert.That(Negotiate(new Tn3270SessionOptions { Printer = true }, 1, "IBM-3287-1"), Is.True);
            Assert.That(Negotiate(new Tn3270SessionOptions { Printer = true }, 1, "IBM-3278-2"), Is.False);
            Assert.That(Negotiate(new Tn3270SessionOptions(), 2, "IBM-3287-1"), Is.False, "a display session refuses the printer type");
        }

        [Test]
        public void A_write_with_start_print_chained_to_another_command_never_prints()
        {
            Build(new Ibm3287Settings { OutputFile = _file });

            // EW, WCC Start Print, "AB", EM - command-chained to a No Operation. Figure 1-19
            // (Operation Check item 3): the print is suppressed; Figure 3-6 part 2 (page 3-10):
            // DE, UC on the write's own Device End with sense OC, which ends the chain.
            byte[] data = new byte[] { 0x08, 0xC1, 0xC2, Ibm3287Printout.EndOfMessage };
            Array.Copy(data, 0, _memory, 0x200, data.Length);
            Ccw(0x100, 0x05, 0x200, 0x60, (ushort)data.Length);
            Ccw(0x108, 0x03, 0x200, 0x20, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd | UnitCheck));
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.OperationCheck));
            Assert.That(File.Exists(_file), Is.False, "nothing printed");
        }

        [Test]
        public void A_write_structured_field_chained_to_another_command_ends_device_end_unit_check()
        {
            // "A WSF command was chained to a subsequent command" (Figure 3-6 part 2): the WSF's
            // Device End carries UC, sense OC, and its Start Print write is not printed.
            byte[] data = new byte[] { 0x00, 0x08, 0x40, 0x00, 0xF5, 0x08, 0xC1, Ibm3287Printout.EndOfMessage };
            Array.Copy(data, 0, _memory, 0x200, data.Length);
            Ccw(0x100, 0x11, 0x200, 0x60, (ushort)data.Length);
            Ccw(0x108, 0x03, 0x200, 0x20, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd | UnitCheck));
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.OperationCheck));
            Assert.That(File.Exists(_file), Is.False, "nothing printed");
        }

        [Test]
        public void A_write_without_start_print_chained_to_no_operation_ends_normally()
        {
            byte[] data = new byte[] { 0x00, 0xC1 };
            Array.Copy(data, 0, _memory, 0x200, data.Length);
            Ccw(0x100, 0x01, 0x200, 0x60, (ushort)data.Length);
            Ccw(0x108, 0x03, 0x200, 0x20, 1);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(_printer.SenseByte, Is.EqualTo(0));
        }

        [Test]
        public void The_print_of_a_start_print_write_waits_for_the_end_of_its_channel_program()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            Program(0x05, 0x08, 0xC1, Ibm3287Printout.EndOfMessage);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(File.Exists(_file), Is.False, "the program has not ended yet");
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(File.ReadAllText(_file), Is.EqualTo("A\n"));
        }

        [Test]
        public void Write_structured_field_with_an_outbound_3270ds_start_print_write_prints()
        {
            Build(new Ibm3287Settings { OutputFile = _file });

            // L L X'40' PID 0, EW (X'F5'), WCC Start Print, "HELLO", EM (GA23-0061-2 page 1-24:
            // on a D unit the length of the first field is the first byte).
            Program(0x11, 0x00, 0x0C, 0x40, 0x00, 0xF5, 0x08, 0xC8, 0xC5, 0xD3, 0xD3, 0xD6, Ibm3287Printout.EndOfMessage);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
            Assert.That(File.ReadAllText(_file), Is.EqualTo("HELLO\n"));
        }

        [Test]
        public void A_query_to_the_printer_raises_attention_and_read_modified_gets_the_printer_reply()
        {
            // GA23-0061-2 page 1-35 (DE, then Attention), page 1-65 (Data Pending Read), pages
            // 1-50 to 1-58 (the reply "without an EAB": Usable Area, Implicit Partition in its
            // printer form "in reply to a Query directed to ... any non-SNA printer device").
            Build(new Ibm3287Settings { OutputFile = _file, AlternateRows = 32 });
            Program(0x11, 0x00, 0x05, 0x01, 0xFF, 0x02);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
            Assert.That(_printer.QueryPending, Is.True);
            Assert.That(Status(WaitInterruption()), Is.EqualTo(Attention));

            byte[] expected = new byte[]
            {
                0x88,
                0x00, 0x17, 0x81, 0x81, 0x11, 0x00, 0x00, 0x84, 0x00, 0x66, 0x00,
                0x00, 0x01, 0x00, 0x64, 0x00, 0x02, 0x00, 0x8C, 0x0A, 0x08, 0x0A, 0x00,
                0x00, 0x11, 0x81, 0xA6, 0x00, 0x00, 0x0B, 0x03, 0x00,
                0x00, 0x00, 0x07, 0x80, 0x00, 0x00, 0x0A, 0x00,
            };
            Assert.That(Read(0x06), Is.EqualTo(expected));
            Assert.That(_printer.QueryRetry, Is.True, "Figure 1-16 part B: Data Pending Read to Retry Read");
            Assert.That(Read(0x06), Is.EqualTo(expected), "Retry Read: Read Modified sends it again (page 1-64)");

            // Any write acknowledges the reply (page 1-62): back to Normal, Read Modified reads the buffer.
            Program(0x01, 0x00, 0xC1);
            Assert.That(StartIo(), Is.EqualTo(0));
            WaitInterruption();
            WaitInterruption();
            Assert.That(_printer.QueryRetry || _printer.QueryPending, Is.False);
            Assert.That(Read(0x06)[0], Is.Not.EqualTo((byte)0x88));
        }

        [Test]
        public void A_query_that_is_not_the_last_field_to_the_printer_ends_with_operation_check()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            Program(0x11, 0x00, 0x05, 0x01, 0xFF, 0x02, 0x00, 0x04, 0x0F, 0x00);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd | UnitCheck));
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.OperationCheck));
            Assert.That(_printer.QueryPending, Is.False);
        }

        [Test]
        public void The_write_after_select_rbp_ends_channel_end_then_device_end()
        {
            // Pages 1-71, 1-72: "return Device End to the host when the data stream is completed".
            Build(new Ibm3287Settings { OutputFile = _file });
            Assert.That(_printer.Select(Ibm3274Command.SelectReadBufferFromPosition), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Tick();
            _printer.ClearPendingStatus();
            Assert.That(_printer.Select(Ibm3274Command.Write), Is.EqualTo(S370UnitStatus.None));
            byte[] write = new byte[] { 0x00, 0x11, 0x40, 0x40 };
            Assert.That(_printer.Execute(Ibm3274Command.Write, new FakeDataPath(write), out _), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Assert.That(_printer.Busy, Is.True);
            _printer.StatusTaken(S370UnitStatus.ChannelEnd, false);
            Tick();
            Assert.That(_printer.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void A_select_rbp_chain_through_the_channel_waits_for_the_write_device_end_and_reads()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            byte[] write = new byte[] { 0x00, 0x11, 0x40, 0x40 };
            Array.Copy(write, 0, _memory, 0x200, write.Length);
            Ccw(0x100, 0x3B, 0x200, 0x60, 1);
            Ccw(0x108, 0x01, 0x200, 0x60, 4);
            Ccw(0x110, 0x02, 0x400, 0x20, 256);
            Assert.That(StartIo(), Is.EqualTo(0));
            Assert.That(Status(WaitInterruption()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(_printer.SenseByte, Is.EqualTo(0));
        }

        [TestCase(Ibm3274Command.SelectWrite, Ibm3274Command.ReadBuffer)]
        [TestCase(Ibm3274Command.SelectReadBuffer, Ibm3274Command.Write)]
        public void The_wrong_command_after_a_select_ends_ce_de_uc_with_operation_check(byte select, byte next)
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            Assert.That(_printer.Select(select), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Tick();
            _printer.ClearPendingStatus();
            Assert.That(_printer.Select(next), Is.EqualTo(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck));
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.OperationCheck));
        }

        [Test]
        public void System_reset_returns_the_printer_from_the_alternate_size()
        {
            Build(new Ibm3287Settings { OutputFile = _file, AlternateRows = 32 });
            Program(0x0D, 0x00, 0xC1);
            Assert.That(StartIo(), Is.EqualTo(0));
            WaitInterruption();
            Assert.That(_printer.Buffer.Rows, Is.EqualTo(32));
            _printer.SystemReset();
            Assert.That(_printer.Buffer.Rows, Is.EqualTo(24), "GA23-0061-2 page 1-20");
        }

        [Test]
        public void A_negative_response_is_unit_check_and_err_cond_cleared_is_device_end()
        {
            Build(new Ibm3287Settings { OutputFile = _file });
            _printer.StationResponse(false, 1);
            Assert.That(Status(WaitInterruption()), Is.EqualTo(UnitCheck), "RFC 2355 section 10.4.1");
            Assert.That(_printer.SenseByte, Is.EqualTo(Ibm3274Sense.InterventionRequired));
            _printer.StationErrorCleared();
            Assert.That(Status(WaitInterruption()), Is.EqualTo(DeviceEnd));
        }

        private void Tick()
        {
            _now += 10_000;
            _printer.Clock(new SchedulerTick(_now, 0));
        }

        private static bool Negotiate(Tn3270SessionOptions options, int model, string type)
        {
            Tn3270ServerSession session = new Tn3270ServerSession(model, _ => { }, options);
            bool ready = false;
            session.Ready += _ => ready = true;
            session.Start();
            List<byte> reply = new List<byte> { 255, 251, 24, 255, 250, 24, 0 };
            reply.AddRange(System.Text.Encoding.ASCII.GetBytes(type));
            reply.AddRange(new byte[] { 255, 240, 255, 251, 25, 255, 253, 25, 255, 251, 0, 255, 253, 0 });
            session.Feed(reply.ToArray());
            return ready;
        }

        private static byte Status(ulong csw) => (byte)(csw >> 24);

        /// <summary>Run one read command through the channel and return what it put in storage.</summary>
        private byte[] Read(byte command)
        {
            Array.Clear(_memory, 0x400, 256);
            Ccw(0x100, command, 0x400, 0x20, 256);
            Assert.That(StartIo(), Is.EqualTo(0));
            ulong csw = WaitInterruption();
            Assert.That(Status(csw), Is.EqualTo(ChannelEnd | DeviceEnd));
            int residual = (int)(csw & 0xFFFF);
            byte[] got = new byte[256 - residual];
            Array.Copy(_memory, 0x400, got, 0, got.Length);
            return got;
        }

        private void Build(Ibm3287Settings settings)
        {
            _memory = new byte[StorageSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageSize - 1, _memory, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, StorageSize);
            _channels = new S370ChannelSubsystem(bus, cpu);
            _channels.InstallChannel(0);
            _printer = new Ibm3287Printer(settings);
            _channels.Attach(Address, _printer);
        }

        // One CCW at 0x100 with its data at 0x200 (SLI set).
        private void Program(byte command, params byte[] data)
        {
            Array.Copy(data, 0, _memory, 0x200, data.Length);
            Ccw(0x100, command, 0x200, 0x20, (ushort)Math.Max(1, data.Length));
        }

        private void Ccw(uint at, byte command, uint data, byte flags, ushort count)
        {
            Put32(at, ((uint)command << 24) | data);
            Put32(at + 4, ((uint)flags << 24) | count);
        }

        private void Put32(uint a, uint v)
        {
            _memory[a] = (byte)(v >> 24);
            _memory[a + 1] = (byte)(v >> 16);
            _memory[a + 2] = (byte)(v >> 8);
            _memory[a + 3] = (byte)v;
        }

        private int StartIo()
        {
            Put32(72, 0x100);
            return _channels.StartIo(Address, false);
        }

        private ulong ReadCsw()
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | _memory[64 + i];
            return v;
        }

        private ulong WaitInterruption()
        {
            for (int i = 0; i < 10_000; i++)
            {
                if (_channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    Assert.That(addr, Is.EqualTo(Address));
                    return csw;
                }

                _now += 10_000;
                SchedulerTick tick = new SchedulerTick(_now, 0);
                _printer.Clock(tick);
                _channels.Clock(tick);
            }

            throw new TimeoutException("no interruption from the printer");
        }

        /// <summary>A TN3270 printer client in memory: keeps every record.</summary>
        private sealed class RecordingLink : IDisplayStationLink
        {
            public List<byte[]> Records { get; } = new List<byte[]>();

            public void SendRecord(ReadOnlySpan<byte> record) => Records.Add(record.ToArray());
        }
    }
}
