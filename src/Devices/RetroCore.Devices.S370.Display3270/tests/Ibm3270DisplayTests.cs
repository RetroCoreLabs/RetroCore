//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The 3270 display on a local 3274 D unit as the channel sees it: command codes, sense,
    /// immediate commands (GA23-0061-2 Figure 1-8, Figure 1-19, Figure 3-4, pages 1-70 to 1-74)
    /// and the local read states with Attention (Figure 1-16 part B, Figure 3-6).
    /// </summary>
    [TestFixture]
    public sealed class Ibm3270DisplayTests
    {
        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        private Ibm3270Display _device = null!;
        private FakeStation _station = null!;
        private long _now;
        private List<string> _problems = null!;
        private List<S370UnitStatus> _raised = null!;
        private FakeSignals _signals = null!;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _device = new Ibm3270Display(new Ibm3270Settings { Port = 0 });
            _signals = new FakeSignals();
            _device.Connect(_signals);
            _problems = new List<string>();
            _raised = new List<S370UnitStatus>();
            _device.Problem += m => _problems.Add(m);
            _device.StatusRaised += (d, s) => _raised.Add(s);
            _station = new FakeStation(_device);
            Attach();
        }

        [Test]
        public void SenseId_reports_a_3274_D_unit()
        {
            Assert.That(_device.Select(Ibm3274Command.SenseId), Is.EqualTo(S370UnitStatus.None));
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Assert.That(_device.Execute(Ibm3274Command.SenseId, path, out _), Is.EqualTo(CeDe));
            Assert.That(path.Input.ToArray(), Is.EqualTo(new byte[] { 0xFF, 0x32, 0x74, 0x1D }));
        }

        [Test]
        public void System_reset_drops_status_sense_busy_and_the_alternate_size()
        {
            // GA22-7000-4 page 195, GA23-0061-2 page 1-20.
            _device = new Ibm3270Display(new Ibm3270Settings { Port = 0, Model = 3 });
            _device.Connect(_signals);
            _station = new FakeStation(_device);
            Attach();
            Run(Ibm3274Command.EraseWriteAlternate, new byte[] { 0x00 });
            Assert.That(_device.Screen.Rows, Is.EqualTo(32));
            _device.Select(0x07);
            Assert.That(_device.SenseByte, Is.EqualTo(Ibm3274Sense.CommandReject));
            _device.Select(Ibm3274Command.EraseAllUnprotected);
            Assert.That(_device.Busy, Is.True);
            _device.SystemReset();
            Assert.That(_device.Busy, Is.False);
            Assert.That(_device.SenseByte, Is.EqualTo(0));
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Assert.That(_device.Screen.Rows, Is.EqualTo(24));
        }

        [TestCase((byte)0x0E)]
        [TestCase((byte)0x07)]
        [TestCase((byte)0xF1)]
        public void A_command_not_in_figure_1_8_is_rejected_with_command_reject(byte command)
        {
            // 0x0E is Read Modified All, which Figure 1-8 gives no 3274 B/D code; 0xF1 is the SNA
            // Write code, not a channel code.
            Assert.That(_device.Select(command), Is.EqualTo(S370UnitStatus.UnitCheck));
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.CommandReject));
        }

        [Test]
        public void Sense_resets_the_sense_byte_and_so_does_any_other_command_but_no_operation()
        {
            _device.Select(0x07);
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.CommandReject));
            Assert.That(Sense(), Is.EqualTo(0), "reset when Device End of the sense is accepted");

            _device.Select(0x07);
            Assert.That(_device.Select(Ibm3274Command.NoOperation), Is.EqualTo(CeDe));
            Assert.That(_device.SenseByte, Is.EqualTo(Ibm3274Sense.CommandReject), "No Operation keeps it (page 1-73)");
            Run(Ibm3274Command.ReadBuffer, Array.Empty<byte>());
            Assert.That(_device.SenseByte, Is.EqualTo(0), "any other command resets it (page 1-73)");
        }

        [Test]
        public void No_operation_ends_with_channel_end_and_device_end_as_initial_status()
        {
            Assert.That(_device.Select(Ibm3274Command.NoOperation), Is.EqualTo(CeDe));
        }

        [Test]
        public void EraseWrite_fills_the_buffer_and_goes_to_the_station_with_the_tn3270_command_code()
        {
            Attach();
            byte[] stream = Form();
            Assert.That(Run(Ibm3274Command.EraseWrite, stream), Is.EqualTo(CeDe));

            Assert.That(_device.Screen.IsFieldAttribute(0), Is.True);
            Assert.That(_device.Screen.GetByte(1), Is.EqualTo(0xD5), "N");
            Assert.That(_device.Screen.CursorAddress, Is.EqualTo(6));

            byte[] last = _station.Sent[_station.Sent.Count - 1];
            Assert.That(last[0], Is.EqualTo(Command3270.EraseWrite), "X'05' on the channel is X'F5' to the client");
            Assert.That(last.AsSpan(1).ToArray(), Is.EqualTo(stream));
            Assert.That(_station.Terminal.GetByte(1), Is.EqualTo(0xD5));
        }

        [Test]
        public void ReadBuffer_returns_aid_cursor_and_every_position()
        {
            Run(Ibm3274Command.EraseWrite, Form());
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Assert.That(Run(Ibm3274Command.ReadBuffer, path), Is.EqualTo(CeDe));
            Assert.That(path.Input.ToArray(), Is.EqualTo(_station.Answers[_station.Answers.Count - 1]), "the client's own Read Buffer reply");
            Assert.That(path.Input[0], Is.EqualTo(Aid.None));
            Assert.That(Address(path.Input[1], path.Input[2]), Is.EqualTo(6));
            Assert.That(path.Input[3], Is.EqualTo(Order3270.StartField));
            Assert.That(path.Input[5], Is.EqualTo(0xD5));
        }

        [Test]
        public void A_write_with_a_buffer_address_outside_the_buffer_ends_with_unit_check_and_operation_check()
        {
            // SBA to X'7F7F' in 12-bit form is address 4095, beyond a 1920-byte buffer.
            S370UnitStatus status = Run(Ibm3274Command.Write, new byte[] { 0xC3, Order3270.SetBufferAddress, 0x7F, 0x7F, 0xC1 });
            Assert.That(status, Is.EqualTo(CeDe | S370UnitStatus.UnitCheck));
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.OperationCheck));
        }

        [Test]
        public void Enter_at_the_station_raises_attention_and_read_modified_gets_the_typed_field()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("ABC", takeAttention: false);

            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            Assert.That(_raised, Does.Contain(S370UnitStatus.Attention));
            Assert.That(_device.DataPending, Is.True);
            Assert.That(_problems, Is.Empty);

            _device.ClearPendingStatus();
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Assert.That(Run(Ibm3274Command.ReadModified, path), Is.EqualTo(CeDe));
            byte[] got = path.Input.ToArray();
            Assert.That(got[0], Is.EqualTo(Aid.Enter));
            Assert.That(Address(got[1], got[2]), Is.EqualTo(9), "cursor after ABC");
            Assert.That(got[3], Is.EqualTo(Order3270.SetBufferAddress));
            Assert.That(Address(got[4], got[5]), Is.EqualTo(6));
            Assert.That(got.AsSpan(6).ToArray(), Is.EqualTo(new byte[] { 0xC1, 0xC2, 0xC3 }));
            Assert.That(_device.RetryPending, Is.True, "Data Pending Enter -> Retry Enter (Figure 1-16 part B)");
        }

        [Test]
        public void Read_buffer_in_data_pending_enter_sends_the_enter_data()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("X");
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Run(Ibm3274Command.ReadBuffer, path);
            Assert.That(path.Input[0], Is.EqualTo(Aid.Enter));
            Assert.That(path.Input.Count, Is.EqualTo(7), "AID, cursor, SBA, address, X - not the whole buffer");
        }

        [Test]
        public void Read_modified_in_retry_enter_retries_until_a_write_with_keyboard_restore()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("AB");
            byte[] first = ReadModified();
            Assert.That(ReadModified(), Is.EqualTo(first), "retry (page 1-61)");

            // A write without keyboard restore is no acknowledgment in Retry Enter (page 1-62).
            Run(Ibm3274Command.Write, new byte[] { 0x40 });
            Assert.That(_device.RetryPending, Is.True);

            Run(Ibm3274Command.Write, new byte[] { 0xC2 });
            Assert.That(_device.RetryPending, Is.False);
            Assert.That(_device.DataPending, Is.False);
        }

        [Test]
        public void Any_write_in_data_pending_enter_acknowledges_and_drops_the_enter_data()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("A");
            Run(Ibm3274Command.Write, new byte[] { 0x40 });
            Assert.That(_device.DataPending, Is.False);
            Assert.That(_device.RetryPending, Is.False);
        }

        [Test]
        public void Enter_while_enter_data_is_pending_is_refused()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("A");
            _device.StationRecord(new byte[] { Aid.PA1 });
            Pump();
            Assert.That(_problems.Count, Is.EqualTo(1));
            Assert.That(_device.DataPending, Is.True);
        }

        [Test]
        public void Clear_is_a_short_read_and_clears_the_device_buffer()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            Assert.That(_station.Press(Aid.Clear), Is.True);
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            _device.ClearPendingStatus();
            Assert.That(_device.Screen.IsFieldAttribute(0), Is.False);
            Assert.That(ReadModified(), Is.EqualTo(new byte[] { Aid.Clear }));
        }

        [Test]
        public void Erase_all_unprotected_gives_channel_end_first_and_device_end_later()
        {
            Run(Ibm3274Command.EraseWrite, Form());
            Assert.That(_device.Select(Ibm3274Command.EraseAllUnprotected), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Assert.That(_device.Busy, Is.True);
            Assert.That(_device.Select(Ibm3274Command.ReadBuffer), Is.EqualTo(S370UnitStatus.Busy));
            Pump();
            Assert.That(_device.Busy, Is.False);
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
            Assert.That(_raised, Does.Contain(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void A_command_with_status_pending_gets_busy_and_the_pending_status()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("A", takeAttention: false);
            Assert.That(_device.Select(Ibm3274Command.ReadModified), Is.EqualTo(S370UnitStatus.Busy | S370UnitStatus.Attention));
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void Select_read_modified_prepares_the_stream_for_a_chained_read_modified()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("Q");
            Assert.That(_device.Select(Ibm3274Command.SelectReadModified), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            byte[] got = ReadModified();
            Assert.That(got[0], Is.EqualTo(Aid.Enter));
            Assert.That(got[got.Length - 1], Is.EqualTo(0xD8), "Q");
        }

        [Test]
        public void A_negative_response_sends_the_whole_screen()
        {
            Run(Ibm3274Command.EraseWrite, Form());
            _station.Sent.Clear();
            _device.StationResponse(false, 1);
            Pump();
            Assert.That(_station.Sent.Count, Is.EqualTo(1));
            Assert.That(_station.Sent[0][0], Is.EqualTo(Command3270.EraseWrite));
            for (int a = 0; a < 1920; a++)
            {
                Assert.That(_station.Terminal.GetByte(a), Is.EqualTo(_device.Screen.GetByte(a)), "address " + a);
            }

            Assert.That(_station.Terminal.CursorAddress, Is.EqualTo(6));
        }

        [Test]
        public void A_client_that_goes_is_a_display_switched_off_and_the_next_one_starts_empty()
        {
            // Figure 1-19 bit 1, Figure 3-4: UC with IR; Figure 3-6 part 1: DE when available again;
            // "the device buffer is cleared to all nulls when the operator turns power on".
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("AB", false);
            Assert.That(_device.DataPending, Is.True);
            _device.ClearPendingStatus();
            _raised.Clear();

            _device.StationDisconnected(_station);
            Pump();
            Assert.That(_device.StationAttached, Is.False);
            Assert.That(_raised, Is.Empty, "a 3274 raises no status for a display switched off");
            Assert.That(_device.Select(Ibm3274Command.EraseWrite), Is.EqualTo(S370UnitStatus.UnitCheck));
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.InterventionRequired));

            FakeStation next = new FakeStation(_device);
            _device.StationConnected(next);
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
            Assert.That(_device.DataPending, Is.False);
            Assert.That(next.Terminal.Lock, Is.EqualTo(KeyboardLock.None));
            for (int a = 0; a < 1920; a++)
            {
                Assert.That(next.Terminal.GetByte(a), Is.EqualTo(0), "address " + a);
            }
        }

        [TestCase(Ibm3274Command.SelectReadBuffer, Ibm3274Command.ReadModified)]
        [TestCase(Ibm3274Command.SelectReadBuffer, Ibm3274Command.Write)]
        [TestCase(Ibm3274Command.SelectWrite, Ibm3274Command.ReadBuffer)]
        [TestCase(Ibm3274Command.SelectReadModifiedFromPosition, Ibm3274Command.ReadModified)]
        [TestCase(Ibm3274Command.SelectReadBufferFromPosition, Ibm3274Command.ReadBuffer)]
        public void The_wrong_command_after_a_select_ends_ce_de_uc_with_operation_check(byte select, byte next)
        {
            Run(Ibm3274Command.EraseWrite, Form());
            Assert.That(_device.Select(select), Is.EqualTo(S370UnitStatus.ChannelEnd), "immediate (pages 1-71, 1-72)");
            Pump();
            _device.ClearPendingStatus();
            Assert.That(_device.Select(next), Is.EqualTo(CeDe | S370UnitStatus.UnitCheck), "Figure 3-5: incorrect Select chain sequence");
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.OperationCheck));
        }

        [TestCase(Ibm3274Command.SelectReadBuffer, Ibm3274Command.ReadBuffer)]
        [TestCase(Ibm3274Command.SelectWrite, Ibm3274Command.Write)]
        [TestCase(Ibm3274Command.SelectWrite, Ibm3274Command.WriteStructuredField)]
        [TestCase(Ibm3274Command.SelectReadModifiedFromPosition, Ibm3274Command.Write)]
        public void The_right_command_after_a_select_is_accepted(byte select, byte next)
        {
            Assert.That(_device.Select(select), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            Assert.That(_device.Select(next), Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void A_select_whose_program_ended_asks_nothing_of_the_next_program()
        {
            Assert.That(_device.Select(Ibm3274Command.SelectReadBuffer), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            _device.ChainEnded();
            Assert.That(_device.Select(Ibm3274Command.Write), Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void Select_rbp_reads_the_buffer_from_the_address_its_write_set()
        {
            Run(Ibm3274Command.EraseWrite, Form());
            FakeDataPath whole = new FakeDataPath(Array.Empty<byte>());
            Run(Ibm3274Command.ReadBuffer, whole);

            Assert.That(_device.Select(Ibm3274Command.SelectReadBufferFromPosition), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            Assert.That(Run(Ibm3274Command.Write, PositionWrite(6)), Is.EqualTo(CeDe));
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Assert.That(Run(Ibm3274Command.ReadBuffer, path), Is.EqualTo(CeDe));

            // Addresses 0-5 are SF attr, N A M E, SF attr: 2 + 4 + 2 bytes after the 3-byte heading.
            byte[] all = whole.Input.ToArray();
            byte[] got = path.Input.ToArray();
            Assert.That(got.AsSpan(0, 3).ToArray(), Is.EqualTo(all.AsSpan(0, 3).ToArray()), "heading");
            Assert.That(got.AsSpan(3).ToArray(), Is.EqualTo(all.AsSpan(11).ToArray()));
        }

        [Test]
        public void Select_rmp_leaves_out_fields_before_the_address_its_write_set()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("AB");
            Run(Ibm3274Command.Write, new byte[] { 0xC2 });
            Assert.That(_device.DataPending || _device.RetryPending, Is.False);

            Assert.That(_device.Select(Ibm3274Command.SelectReadModifiedFromPosition), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            Assert.That(Run(Ibm3274Command.Write, PositionWrite(10)), Is.EqualTo(CeDe));
            byte[] got = ReadModified();
            Assert.That(got.Length, Is.EqualTo(3), "the modified field's attribute is at 5, before 10: only the heading");
        }

        [Test]
        public void A_position_write_that_is_not_four_bytes_ends_with_operation_check()
        {
            Assert.That(_device.Select(Ibm3274Command.SelectReadBufferFromPosition), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            byte[] tooLong = new byte[] { 0xC3, Order3270.SetBufferAddress, 0x40, 0x40, 0xC1 };
            Assert.That(Run(Ibm3274Command.Write, tooLong), Is.EqualTo(CeDe | S370UnitStatus.UnitCheck));
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.OperationCheck));
        }

        [Test]
        public void Read_partition_query_raises_attention_and_read_modified_gets_the_query_reply()
        {
            Run(Ibm3274Command.EraseWrite, Form());
            Assert.That(Run(Ibm3274Command.WriteStructuredField, Query()), Is.EqualTo(CeDe));
            _device.ChainEnded();
            Assert.That(_device.QueryPending, Is.True, "Data Pending Read (page 1-65)");
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention), "page 1-35");
            _device.ClearPendingStatus();

            byte[] reply = ReadModified();
            Assert.That(reply[0], Is.EqualTo(Aid.StructuredField), "query replies come as structured fields");
            Assert.That(reply, Is.EqualTo(_station.Answers[_station.Answers.Count - 1]), "the client's own query reply, unchanged");
            Assert.That(_device.QueryPending, Is.False);
            Assert.That(ReadModified(), Is.EqualTo(reply), "Retry Read: Read Modified sends it again");

            // Any write acknowledges a query reply (page 1-62); then Read Modified reads the screen.
            Run(Ibm3274Command.Write, new byte[] { 0x40 });
            Assert.That(ReadModified()[0], Is.Not.EqualTo(Aid.StructuredField));
        }

        [Test]
        public void A_query_after_enter_stacks_the_enter_data_behind_it()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("Z");
            Assert.That(Run(Ibm3274Command.WriteStructuredField, Query()), Is.EqualTo(CeDe));
            _device.ChainEnded();
            Assert.That(_device.EnterStacked, Is.True, "Data Pending Stacked Enter (page 1-66)");
            Pump();
            _device.ClearPendingStatus();

            Assert.That(ReadModified()[0], Is.EqualTo(Aid.StructuredField));
            Run(Ibm3274Command.Write, new byte[] { 0x40 });
            Assert.That(_device.DataPending, Is.True, "Figure 1-16 part B: acknowledged query goes back to Data Pending Enter");
            byte[] enter = ReadModified();
            Assert.That(enter[0], Is.EqualTo(Aid.Enter));
            Assert.That(enter[enter.Length - 1], Is.EqualTo(0xE9), "Z");
        }

        [Test]
        public void A_query_that_is_not_the_last_field_ends_with_operation_check()
        {
            byte[] fields = new byte[] { 0x00, 0x05, 0x01, 0xFF, 0x02, 0x00, 0x04, 0x0F, 0x00 };
            Assert.That(Run(Ibm3274Command.WriteStructuredField, fields), Is.EqualTo(CeDe | S370UnitStatus.UnitCheck));
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.OperationCheck));
            Assert.That(_device.QueryPending, Is.False);
        }

        [Test]
        public void The_query_goes_to_the_client_and_its_reply_reaches_the_program()
        {
            // The reference local 3270 passes the Read Partition Query on to the client; the
            // client's Query Reply (AID X'88') is what the program reads (pages 1-35, 1-65).
            Attach();
            _station.HoldAnswers = true;
            Run(Ibm3274Command.WriteStructuredField, Query());
            _device.ChainEnded();
            byte[] sent = _station.Sent[_station.Sent.Count - 1];
            Assert.That(sent, Is.EqualTo(new byte[] { Command3270.WriteStructuredField, 0x00, 0x05, 0x01, 0xFF, 0x02 }), "the WSF reaches the client unchanged, query included");
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.None), "no Attention before the client's reply");

            byte[] answer = _station.HeldAnswer!;
            Assert.That(answer[0], Is.EqualTo(Aid.StructuredField));
            _station.ReleaseAnswer();
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention), "page 1-35");
            _device.ClearPendingStatus();
            Assert.That(ReadModified(), Is.EqualTo(answer), "the program reads the client's reply unchanged");
        }

        [Test]
        public void Enter_sends_no_read_command_to_the_client()
        {
            // The reference local 3270 never asks the client for its buffer on a key: the
            // client's inbound record is the enter data.
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            _station.Sent.Clear();
            TypeAndEnter("ABC");
            Assert.That(_station.Sent, Is.Empty, "nothing goes to the client on Enter");
        }

        [Test]
        public void The_clients_record_reaches_the_programs_read_modified_unchanged()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("ABC");
            byte[] record = _station.LastKeyRecord;
            int before = _station.Sent.Count;
            Assert.That(ReadModified(), Is.EqualTo(record));
            Assert.That(_station.Sent.Count, Is.EqualTo(before), "the read was not passed to the client");
        }

        [Test]
        public void A_model_4_client_gives_the_device_a_43_row_alternate_buffer_that_Erase_Write_Alternate_switches_to()
        {
            // A 3278-4 has the standard 24x80 size and the alternate 43x80 size (RFC 1576 section 4;
            // GA23-0061-2: Erase/Write uses the default size, Erase/Write Alternate the alternate one).
            _device.StationDisconnected(_station);
            Pump();
            _station = new FakeStation(_device, 43, 80) { Model = 4 };
            Attach();
            Assert.That(_device.Screen.AlternateRows, Is.EqualTo(43), "the device took the client's model");
            Assert.That(_device.Screen.AlternateColumns, Is.EqualTo(80));

            // Erase/Write Alternate, then 'A' (C1) at the last position, 3439, by a 14-bit address.
            Assert.That(Run(Ibm3274Command.EraseWriteAlternate, new byte[] { 0xC3, Order3270.SetBufferAddress, 0x0D, 0x6F, 0xC1 }), Is.EqualTo(CeDe));
            Assert.That(_device.Screen.Rows, Is.EqualTo(43));
            Assert.That(_device.Screen.Size, Is.EqualTo(3440));
            Assert.That(_station.Terminal.Size, Is.EqualTo(3440), "the client switched too");

            // Read Buffer: AID, cursor, then all 3440 positions; the last one is the 'A'.
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Assert.That(Run(Ibm3274Command.ReadBuffer, path), Is.EqualTo(CeDe));
            Assert.That(path.Input.Count, Is.EqualTo(3 + 3440));
            Assert.That(path.Input[path.Input.Count - 1], Is.EqualTo(0xC1));

            // Erase/Write goes back to 24x80.
            Assert.That(Run(Ibm3274Command.EraseWrite, new byte[] { 0xC3 }), Is.EqualTo(CeDe));
            Assert.That(_device.Screen.Size, Is.EqualTo(1920));

            // The client leaves: the display is off, back to the model in the settings.
            _device.StationDisconnected(_station);
            Pump();
            Assert.That(_device.Screen.AlternateRows, Is.EqualTo(24));
        }

        [Test]
        public void A_read_buffer_from_the_program_asks_the_client_and_ends_when_it_answers()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            _station.HoldAnswers = true;
            _station.Sent.Clear();
            Assert.That(_device.Select(Ibm3274Command.ReadBuffer), Is.EqualTo(S370UnitStatus.None));
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            _device.Execute(Ibm3274Command.ReadBuffer, path, out long nanoseconds);
            Assert.That(_station.Sent.Count, Is.EqualTo(1));
            Assert.That(_station.Sent[0], Is.EqualTo(new byte[] { Command3270.ReadBuffer }), "a Read Buffer goes to the client");
            Assert.That(nanoseconds, Is.EqualTo(IS370SignalingDevice.NoEndYet), "the operation waits for the client");
            Pump();
            Assert.That(_signals.Endings, Is.Empty);
            Assert.That(path.Input, Is.Empty);

            byte[] answer = _station.HeldAnswer!;
            _station.ReleaseAnswer();
            Pump();
            Assert.That(_signals.Endings, Is.EqualTo(new[] { CeDe }));
            Assert.That(path.Input.ToArray(), Is.EqualTo(answer));
        }

        [Test]
        public void A_client_that_goes_while_the_device_waits_for_it_ends_the_read_with_unit_check()
        {
            Attach();
            _station.HoldAnswers = true;
            Assert.That(_device.Select(Ibm3274Command.ReadModified), Is.EqualTo(S370UnitStatus.None));
            _device.Execute(Ibm3274Command.ReadModified, new FakeDataPath(Array.Empty<byte>()), out _);
            _device.StationDisconnected(_station);
            Pump();
            Assert.That(_signals.Endings, Is.EqualTo(new[] { CeDe | S370UnitStatus.UnitCheck }));
            Assert.That(_device.SenseByte, Is.EqualTo(Ibm3274Sense.DataCheck));
        }

        [Test]
        public void Select_read_modified_in_normal_state_sends_the_client_nothing_and_gives_device_end()
        {
            // Page 1-71: Select RM prepares the read-modified stream inside the control unit and
            // gives Device End when it is ready; nothing goes to the display. TK5's VTAM chains it
            // in front of plain writes (CCW 0B, command chaining, then 01).
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            _station.HoldAnswers = true;
            _station.Sent.Clear();
            Assert.That(_device.Select(Ibm3274Command.SelectReadModified), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            Assert.That(_station.Sent, Is.Empty, "no read command goes to the client");
            Assert.That(_device.Busy, Is.False);
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void A_write_chained_after_select_read_modified_reaches_the_client_with_no_read_before_it()
        {
            // The chain TK5's VTAM runs at the TSO *** screens: Select RM, then a Write.
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            _station.Sent.Clear();
            Assert.That(_device.Select(Ibm3274Command.SelectReadModified), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            Assert.That(Run(Ibm3274Command.Write, new byte[] { Wcc.KeyboardRestore, 0xC1 }), Is.EqualTo(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd));
            Assert.That(_station.Sent.Count, Is.EqualTo(1));
            Assert.That(_station.Sent[0][0], Is.EqualTo(Command3270.Write), "only the write goes to the client");
        }

        [Test]
        public void A_read_modified_chained_after_select_read_modified_in_normal_state_asks_the_client()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            Assert.That(_device.Select(Ibm3274Command.SelectReadModified), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Pump();
            _device.ClearPendingStatus();
            _station.HoldAnswers = true;
            _station.Sent.Clear();
            Assert.That(_device.Select(Ibm3274Command.ReadModified), Is.EqualTo(S370UnitStatus.None));
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            _device.Execute(Ibm3274Command.ReadModified, path, out long nanoseconds);
            Assert.That(_station.Sent.Count, Is.EqualTo(1));
            Assert.That(_station.Sent[0], Is.EqualTo(new byte[] { Command3270.ReadModified }));
            Assert.That(nanoseconds, Is.EqualTo(IS370SignalingDevice.NoEndYet), "the operation waits for the client");
            byte[] answer = _station.HeldAnswer!;
            _station.ReleaseAnswer();
            Pump();
            Assert.That(_signals.Endings, Is.EqualTo(new[] { CeDe }));
            Assert.That(path.Input.ToArray(), Is.EqualTo(answer));
        }

        [TestCase(Ibm3274Command.Write)]
        [TestCase(Ibm3274Command.EraseWrite)]
        [TestCase(Ibm3274Command.EraseWriteAlternate)]
        public void A_write_ends_with_channel_end_alone_and_device_end_after_the_transfer(byte command)
        {
            // GA23-0061-2 page 3-7: "Normal ending status for a Write, Erase/Write, or
            // Erase/Write Alternate command is Channel End alone"; Device End is asynchronous.
            Assert.That(_device.Select(command), Is.EqualTo(S370UnitStatus.None));
            Assert.That(_device.Execute(command, new FakeDataPath(Form()), out _), Is.EqualTo(S370UnitStatus.ChannelEnd));
            Assert.That(_device.Busy, Is.True);
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.None), "no Device End before the channel took the Channel End");
            _device.StatusTaken(S370UnitStatus.ChannelEnd, false);
            Assert.That(_device.Select(Ibm3274Command.ReadBuffer), Is.EqualTo(S370UnitStatus.Busy), "Figure 3-4: B while completing a command");
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void A_write_structured_field_ends_with_channel_end_alone_and_device_end_after()
        {
            // Figure 3-5 (page 3-8): CE "at end of data stream on Write, Write Structured Field ...".
            // Set Reply Mode, partition 0, field mode (GA23-0059-4 page 5-61).
            byte[] fields = new byte[] { 0x00, 0x05, 0x09, 0x00, 0x00 };
            Assert.That(_device.Select(Ibm3274Command.WriteStructuredField), Is.EqualTo(S370UnitStatus.None));
            Assert.That(_device.Execute(Ibm3274Command.WriteStructuredField, new FakeDataPath(fields), out _), Is.EqualTo(S370UnitStatus.ChannelEnd));
            _device.StatusTaken(S370UnitStatus.ChannelEnd, false);
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void A_refused_write_ends_channel_end_then_device_end_with_unit_check()
        {
            // Figure 3-6 part 2 (page 3-10): the 3274 D unit "received an invalid buffer address
            // in data stream of Write-type command": DE, UC asynchronous, sense OC.
            Assert.That(_device.Select(Ibm3274Command.Write), Is.EqualTo(S370UnitStatus.None));
            byte[] bad = new byte[] { 0xC3, Order3270.SetBufferAddress, 0x7F, 0x7F, 0xC1 };
            Assert.That(_device.Execute(Ibm3274Command.Write, new FakeDataPath(bad), out _), Is.EqualTo(S370UnitStatus.ChannelEnd));
            _device.StatusTaken(S370UnitStatus.ChannelEnd, false);
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck));
            _device.ClearPendingStatus();
            Assert.That(Sense(), Is.EqualTo(Ibm3274Sense.OperationCheck));
        }

        [Test]
        public void After_a_write_without_keyboard_restore_a_key_from_the_client_is_taken_after_its_reset()
        {
            // The host answers the enter with a write that does not restore the keyboard: System
            // Lock at the client (GA23-0059-4 page 3-21). The operator presses RESET at the client,
            // which clears it there and is not sent (Figure 1-16 part B row "Reset Key", Normal: no
            // change), then Enter; the device takes the enter.
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            TypeAndEnter("A");
            Run(Ibm3274Command.Write, new byte[] { 0x40 });
            Assert.That(_device.DataPending || _device.RetryPending, Is.False, "any write in Data Pending Enter acknowledges");
            Assert.That(_station.Terminal.Lock, Is.EqualTo(KeyboardLock.SystemLock));

            _station.Terminal.Reset();
            Assert.That(_station.Press(Aid.Enter), Is.True);
            Pump();
            Assert.That(_problems, Is.Empty);
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            Assert.That(_device.DataPending, Is.True);
        }

        [Test]
        public void Sys_req_from_the_client_is_a_test_request_read()
        {
            Attach();
            Run(Ibm3274Command.EraseWrite, Form());
            _device.StationRecord(new byte[] { 0x01, 0x6C, 0x61, 0x02 });
            Pump();
            Assert.That(_problems, Is.Empty);
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            _device.ClearPendingStatus();
            byte[] got = ReadModified();
            Assert.That(got.AsSpan(0, 4).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x6C, 0x61, 0x02 }), "SOH % / STX (page 1-48)");
        }

        [TestCase((byte)0, Ibm3274Sense.CommandReject)]
        [TestCase((byte)1, Ibm3274Sense.InterventionRequired)]
        [TestCase((byte)2, Ibm3274Sense.OperationCheck)]
        public void A_negative_response_is_unit_check_with_its_sense_and_the_screen_is_sent_again(byte status, byte sense)
        {
            Attach();
            int before = _station.Sent.Count;
            _device.StationResponse(false, status);
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.UnitCheck), "RFC 2355 section 10.4.1");
            _device.ClearPendingStatus();
            Assert.That(Sense(), Is.EqualTo(sense));
            Assert.That(_station.Sent.Count, Is.EqualTo(before + 1));
        }

        [Test]
        public void Err_cond_cleared_is_device_end()
        {
            _device.StationResponse(true, 0);
            _device.StationErrorCleared();
            Pump();
            Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        // ---- helpers -------------------------------------------------------------------------

        /// <summary>EW data: protected "NAME", an unprotected field from 6 with the cursor in it, protected from 20.</summary>
        private static byte[] Form()
        {
            byte[] sba = new byte[2];
            BufferAddress.Encode(20, 1920, sba);
            return new byte[]
            {
                0xC3,                                // WCC: reset, keyboard restore, reset MDT
                Order3270.StartField, 0x60,          // protected
                0xD5, 0xC1, 0xD4, 0xC5,              // NAME
                Order3270.StartField, 0x40,          // unprotected, data from address 6
                Order3270.InsertCursor,
                Order3270.SetBufferAddress, sba[0], sba[1],
                Order3270.StartField, 0x60,
            };
        }

        /// <summary>Read Partition Query as a 3274 D unit takes it: L L X'01' X'FF' X'02' (GA23-0061-2 page 1-35).</summary>
        private static byte[] Query() => new byte[] { 0x00, 0x05, 0x01, 0xFF, 0x02 };

        /// <summary>The four-byte Write after Select RMP or RBP: WCC 0, SBA to an address.</summary>
        private static byte[] PositionWrite(int address)
        {
            byte[] write = new byte[] { 0x00, Order3270.SetBufferAddress, 0, 0 };
            BufferAddress.Encode(address, 1920, write.AsSpan(2));
            return write;
        }

        private static int Address(byte a, byte b)
        {
            Assert.That(BufferAddress.TryDecode(a, b, out int address), Is.True);
            return address;
        }

        /// <summary>Switch the display on (a client connects) and take its Device End; nothing when it is on.</summary>
        private void Attach()
        {
            if (!_device.StationAttached)
            {
                _device.StationConnected(_station);
                Pump();
                Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
                _device.ClearPendingStatus();
                _station.Sent.Clear();
                _raised.Clear();
            }
        }

        private void Pump()
        {
            for (int i = 0; i < 4; i++)
            {
                _now += 1000;
                _device.Clock(new SchedulerTick(_now, 0));
            }
        }

        /// <summary>
        /// Type at the station, press Enter, and (unless told not to) take the Attention the way
        /// TEST I/O or the interruption would, so the next START I/O is accepted.
        /// </summary>
        private void TypeAndEnter(string text, bool takeAttention = true)
        {
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(_station.Terminal.Type(text[i]), Is.True);
            }

            Assert.That(_station.Press(Aid.Enter), Is.True);
            Pump();
            if (takeAttention)
            {
                Assert.That(_device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
                _device.ClearPendingStatus();
            }
        }

        private byte[] ReadModified()
        {
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>());
            Assert.That(Run(Ibm3274Command.ReadModified, path), Is.EqualTo(CeDe));
            return path.Input.ToArray();
        }

        private byte Sense()
        {
            Assert.That(_device.Select(Ibm3274Command.Sense), Is.EqualTo(S370UnitStatus.None));
            FakeDataPath path = new FakeDataPath(Array.Empty<byte>(), 1);
            Assert.That(_device.Execute(Ibm3274Command.Sense, path, out _), Is.EqualTo(CeDe));
            return path.Input[0];
        }

        private S370UnitStatus Run(byte command, byte[] output) => Run(command, new FakeDataPath(output));

        /// <summary>
        /// Select and execute one command as the channel would, outside a channel program. A
        /// write-type command ends with Channel End alone (page 3-7); then the device is ticked
        /// until its asynchronous Device End, which is taken and added to the returned status, so
        /// the result is everything the command ended with.
        /// </summary>
        private S370UnitStatus Run(byte command, FakeDataPath path)
        {
            S370UnitStatus initial = _device.Select(command);
            Assert.That(initial, Is.EqualTo(S370UnitStatus.None), "initial status");
            S370UnitStatus ending = _device.Execute(command, path, out long nanoseconds);
            if (nanoseconds == IS370SignalingDevice.NoEndYet)
            {
                // The device asked the client first; the ending comes when the client answered.
                int before = _signals.Endings.Count;
                for (int i = 0; i < 4 && _signals.Endings.Count == before; i++)
                {
                    _now += 1000;
                    _device.Clock(new SchedulerTick(_now, 0));
                }

                Assert.That(_signals.Endings.Count, Is.EqualTo(before + 1), "the late ending");
                return _signals.Endings[_signals.Endings.Count - 1];
            }


            // The channel takes the ending status (IS370CommandChainingDevice.StatusTaken), with
            // no command chained.
            _device.StatusTaken(ending, false);
            if ((ending & S370UnitStatus.DeviceEnd) != 0)
            {
                return ending;
            }

            for (int i = 0; i < 4 && (_device.PendingStatus & S370UnitStatus.DeviceEnd) == 0; i++)
            {
                _now += 1000;
                _device.Clock(new SchedulerTick(_now, 0));
            }

            S370UnitStatus later = _device.PendingStatus;
            Assert.That(later & S370UnitStatus.DeviceEnd, Is.EqualTo(S370UnitStatus.DeviceEnd), "the asynchronous Device End");
            _device.ClearPendingStatus();
            return ending | later;
        }
    }
}
