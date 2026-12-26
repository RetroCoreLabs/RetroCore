//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Ctc.Tests
{
    /// <summary>
    /// Two machines through the real <see cref="S370ChannelSubsystem"/> and one adapter over a
    /// loopback TCP link (GA22-6983-0 pages 7-14).
    /// </summary>
    [TestFixture]
    public sealed class S370CtcAdapterTests
    {
        private const byte Attention = 0x80;
        private const byte Busy = 0x10;
        private const byte ChannelEnd = 0x08;
        private const byte DeviceEnd = 0x04;
        private const byte UnitCheck = 0x02;
        private const byte UnitException = 0x01;
        private const byte IncorrectLength = 0x40;

        private CtcTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new CtcTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void A_write_on_x_is_read_on_y_after_attention_and_sense_command_byte()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            // X writes "HELLO" (write with modifier bits 00101: X'15'), no SLI.
            x.Bytes(0x200, 0xC8, 0xC5, 0xD3, 0xD3, 0xD6);
            Assert.That(x.Start(0x15, 0x200, 0, 5), Is.EqualTo(0), "write accepted with zero initial status (page 9)");

            // Y: attention (page 9, "An attention interruption is immediately sent to channel Y").
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));

            // Y: sense command byte gives X's command byte (page 9).
            Assert.That(y.Start(0x14, 0x300, CtcTestRig.SLI, 1), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(y.Memory[0x300], Is.EqualTo(0x15));

            // Y reads with the same count: data moves; page 13 row 1, equal counts: wrong length on
            // the writing channel only.
            Assert.That(y.Start(0x02, 0x400, 0, 5), Is.EqualTo(0));
            ulong ycsw = _rig.WaitInterruption(y);
            ulong xcsw = _rig.WaitInterruption(x);
            Assert.That(y.Slice(0x400, 5), Is.EqualTo(new byte[] { 0xC8, 0xC5, 0xD3, 0xD3, 0xD6 }));
            Assert.That(CtcTestRig.Status(ycsw), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(CtcTestRig.Status(xcsw), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(CtcTestRig.ChannelStatus(ycsw), Is.EqualTo(0), "reader: no wrong length");
            Assert.That(CtcTestRig.ChannelStatus(xcsw), Is.EqualTo(IncorrectLength), "writer: wrong length");
        }

        [Test]
        public void A_reader_with_a_smaller_count_stops_the_transfer_and_the_writer_gives_one_byte_more()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            // Page 13 row 4: X (reader) count equal to Y (writer) count less one: wrong length on
            // the reader, not on the writer ("one more byte of data than is required is sent").
            Assert.That(x.Start(0x02, 0x400, 0, 3), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));
            y.Bytes(0x200, 1, 2, 3, 4);
            Assert.That(y.Start(0x01, 0x200, 0, 4), Is.EqualTo(0));
            ulong xcsw = _rig.WaitInterruption(x);
            ulong ycsw = _rig.WaitInterruption(y);
            Assert.That(x.Slice(0x400, 4), Is.EqualTo(new byte[] { 1, 2, 3, 0 }));
            Assert.That(CtcTestRig.ChannelStatus(xcsw), Is.EqualTo(IncorrectLength), "reader: wrong length");
            Assert.That(CtcTestRig.ChannelStatus(ycsw), Is.EqualTo(0), "writer: none");
            Assert.That(CtcTestRig.Count(ycsw), Is.EqualTo(0), "the writer gave all four bytes");
        }

        [Test]
        public void A_control_is_immediate_and_its_device_end_comes_when_the_other_side_senses_it()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            // Y control X'07' with modifiers 10101: X'AF'. Channel end alone at once (page 8).
            Assert.That(y.Start(0xAF, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(ChannelEnd));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(x)), Is.EqualTo(Attention));

            // Y's next command while the control waits: busy alone (Figure 3 note).
            Assert.That(y.Start(0x03, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(Busy));

            Assert.That(x.Start(0x14, 0x300, CtcTestRig.SLI, 1), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(x)), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(x.Memory[0x300], Is.EqualTo(0xAF), "the control's command byte with its modifier bits");
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void A_command_that_does_not_match_gets_busy_and_attention()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;
            Assert.That(x.Start(0x01, 0x200, 0, 1), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));

            // Figure 3: Y write against an X write: busy, attention.
            Assert.That(y.Start(0x01, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(Busy | Attention));
        }

        [Test]
        public void Extended_mode_write_end_of_file_rejects_the_next_read_with_unit_exception()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            // Modified no-operation X'C3' (11---011): disable compatibility (page 10).
            Assert.That(x.Start(0xC3, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(x.Csw()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(x.Adapter.ExtendedMode, Is.True);

            // Write EOF X'81' (1-----01): a no-operation on X, the EOF latch on Y (page 10).
            Assert.That(x.Start(0x81, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(x.Csw()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(y.Start(0x02, 0x400, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(UnitException));

            // Not stackable: the next read waits normally.
            Assert.That(y.Start(0x02, 0x400, 0, 1), Is.EqualTo(0));
        }

        [Test]
        public void Extended_mode_halt_makes_the_side_not_ready_and_sense_adapter_state_says_why()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;
            Assert.That(x.Start(0xC3, 0x200, 0, 1), Is.EqualTo(1));

            // HALT I/O on X with the adapter idle: X side not ready (page 5 item 4).
            Assert.That(x.Channels.HaltIo(x.Address, false), Is.EqualTo(1));

            // Y's write: unit check (page 8). Sense adapter state X'04': bits 1 and 7 (page 9 item 3).
            Assert.That(y.Start(0x01, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(UnitCheck));
            Assert.That(y.Start(0x04, 0x300, CtcTestRig.SLI, 1), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(y.Memory[0x300], Is.EqualTo(0x41));

            // Any X command but sense adapter state makes X ready: device end to Y (page 8).
            Assert.That(x.Start(0x03, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void High_speed_data_mode_a_reader_two_bytes_short_gets_wrong_length_and_the_writer_none()
        {
            // Page 13 row 5 (high-speed data mode): X read count equal to Y write count less two:
            // wrong length on X only. The adapter takes two bytes ahead (page 13 note; page 10:
            // "Two more bytes are required if operating in high-speed data mode").
            _rig.Dispose();
            _rig = new CtcTestRig(true);
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;
            Assert.That(x.Adapter.HighSpeedDataMode, Is.True);

            Assert.That(x.Start(0x02, 0x400, 0, 3), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));
            y.Bytes(0x200, 1, 2, 3, 4, 5);
            Assert.That(y.Start(0x01, 0x200, 0, 5), Is.EqualTo(0));
            ulong xcsw = _rig.WaitInterruption(x);
            ulong ycsw = _rig.WaitInterruption(y);
            Assert.That(x.Slice(0x400, 4), Is.EqualTo(new byte[] { 1, 2, 3, 0 }));
            Assert.That(CtcTestRig.ChannelStatus(xcsw), Is.EqualTo(IncorrectLength), "reader: wrong length");
            Assert.That(CtcTestRig.ChannelStatus(ycsw), Is.EqualTo(0), "writer: none");
            Assert.That(CtcTestRig.Count(ycsw), Is.EqualTo(0), "the writer gave all five bytes, two more than the reader took");
        }

        [Test]
        public void High_speed_data_mode_a_reader_one_byte_short_gives_wrong_length_on_both()
        {
            // The row 4 exception (reader one short, no wrong length on the writer) is the normal
            // mode's: with two bytes taken ahead, the writer is asked for one byte past its count,
            // which is row 3 (X count less than Y count): wrong length on both.
            _rig.Dispose();
            _rig = new CtcTestRig(true);
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            Assert.That(x.Start(0x02, 0x400, 0, 3), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));
            y.Bytes(0x200, 1, 2, 3, 4);
            Assert.That(y.Start(0x01, 0x200, 0, 4), Is.EqualTo(0));
            ulong xcsw = _rig.WaitInterruption(x);
            ulong ycsw = _rig.WaitInterruption(y);
            Assert.That(x.Slice(0x400, 4), Is.EqualTo(new byte[] { 1, 2, 3, 0 }));
            Assert.That(CtcTestRig.ChannelStatus(xcsw), Is.EqualTo(IncorrectLength), "reader: wrong length");
            Assert.That(CtcTestRig.ChannelStatus(ycsw), Is.EqualTo(IncorrectLength), "writer: wrong length");
        }

        [Test]
        public void The_interface_switch_takes_the_adapter_offline_only_when_both_sides_are_idle_and_holds_status_for_y()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            // X write waiting at the adapter: page 11 condition 1 is not met, the indicator stays out.
            x.Bytes(0x200, 0x11, 0x22);
            Assert.That(x.Start(0x01, 0x200, 0, 2), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));
            x.Adapter.SetInterfaceSwitch(false);
            Assert.That(_rig.NoInterruption(x, 100), Is.True);
            Assert.That(x.Adapter.InterfaceDisabledIndicator, Is.False, "an operation is in progress");

            // The operation completes; with every status taken the indicator lights (Figure 2).
            Assert.That(y.Start(0x02, 0x400, CtcTestRig.SLI, 2), Is.EqualTo(0));
            _rig.WaitInterruption(y);
            _rig.WaitInterruption(x);
            _rig.TickUntil(() => x.Adapter.InterfaceDisabledIndicator, "the I/O INTF DSBLD indicator did not light");

            // Offline to Y: the adapter "does not respond to its address" (page 11): condition
            // code 3 (GA22-7000-4 page 193).
            Assert.That(y.Start(0x02, 0x400, 0, 2), Is.EqualTo(3));
            Assert.That(y.Channels.TestIo(y.Address, false), Is.EqualTo(3));
            Assert.That(y.Channels.HaltIo(y.Address, false), Is.EqualTo(3));

            // X read in compatibility mode: zero initial status; the attention for Y is held while
            // the adapter cannot signal Y's channel.
            Assert.That(x.Start(0x02, 0x500, 0, 2), Is.EqualTo(0));
            Assert.That(_rig.NoInterruption(y, 100), Is.True, "no attention reaches Y while offline");

            // ENBL: the indicator goes out and Y gets the attention; the transfer works.
            x.Adapter.SetInterfaceSwitch(true);
            _rig.Tick();
            Assert.That(x.Adapter.InterfaceDisabledIndicator, Is.False);
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(Attention));
            y.Bytes(0x300, 0x33, 0x44);
            Assert.That(y.Start(0x01, 0x300, CtcTestRig.SLI, 2), Is.EqualTo(0));
            _rig.WaitInterruption(x);
            Assert.That(x.Slice(0x500, 2), Is.EqualTo(new byte[] { 0x33, 0x44 }));
        }

        [Test]
        public void The_indicator_waits_while_the_adapter_still_holds_status_for_a_side()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;
            Assert.That(x.Start(0xC3, 0x200, 0, 1), Is.EqualTo(1));

            // X reads: attention to Y, which stays pending in the adapter until Y's CPU accepts
            // the interruption (GA22-7000-4 page 226). X halts before that: page 11, X's read ends
            // with channel end and device end, X not ready; page 13: "A pending or stacked
            // attention on one side of the adapter is reset by an interface disconnect issued to
            // either side", so Y's attention is gone and never reaches Y's program.
            Assert.That(x.Start(0x02, 0x400, 0, 1), Is.EqualTo(0));
            _rig.TickFor(50);
            Assert.That(x.Channels.HaltIo(x.Address, false), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(x)), Is.EqualTo(ChannelEnd | DeviceEnd));
            _rig.TickFor(50);
            Assert.That(y.Adapter.PendingStatus, Is.EqualTo(S370UnitStatus.None), "the halt resets Y's pending attention (page 13)");

            // X's no-operation makes X ready: device end to Y (page 8). It stays in the adapter
            // until Y's CPU accepts the interruption (GA22-7000-4 page 226): pending status, page
            // 11 condition 3. The indicator must stay out until Y has taken it.
            Assert.That(x.Start(0x03, 0x200, 0, 1), Is.EqualTo(1));
            x.Adapter.SetInterfaceSwitch(false);
            _rig.TickFor(100);
            Assert.That(x.Adapter.InterfaceDisabledIndicator, Is.False, "the adapter holds a device end for Y");
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(y)), Is.EqualTo(DeviceEnd));
            _rig.TickUntil(() => x.Adapter.InterfaceDisabledIndicator, "the I/O INTF DSBLD indicator did not light");
        }

        [Test]
        public void Extended_mode_offline_makes_the_y_side_not_ready_until_y_gives_a_command()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;
            Assert.That(x.Start(0xC3, 0x200, 0, 1), Is.EqualTo(1));
            x.Adapter.SetInterfaceSwitch(false);
            _rig.TickUntil(() => x.Adapter.InterfaceDisabledIndicator, "the I/O INTF DSBLD indicator did not light");

            // Figure 2: offline, "The adapter is not ready"; page 8: "When the Y side is not ready,
            // a control command from channel X to the adapter receives unit check status."
            Assert.That(x.Start(0x07, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(x.Csw()), Is.EqualTo(UnitCheck));

            // ENBL: "ready status is a program function" (Figure 2): Y's no-operation makes the Y
            // side ready and X gets the device end of page 8.
            x.Adapter.SetInterfaceSwitch(true);
            _rig.Tick();
            Assert.That(y.Start(0x03, 0x200, 0, 1), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(x)), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void A_lost_link_is_a_system_reset_of_the_y_side()
        {
            CtcTestRig.Machine x = _rig.X;
            CtcTestRig.Machine y = _rig.Y;

            // Y write waiting at the adapter, X has its attention.
            Assert.That(y.Start(0x01, 0x200, 0, 1), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(x)), Is.EqualTo(Attention));

            // The Y machine goes away: its channel is offline to the interface, a system reset
            // (GA22-6974-4 page 24), handled like an interface disconnect on Y's side (GA22-6983-0
            // page 11): Y's command is gone, so X's sense command byte finds the adapter idle.
            y.Adapter.Dispose();
            _rig.TickUntil(() => !x.Adapter.LinkUp, "X did not see the link go");
            x.Bytes(0x300, 0xFF);
            Assert.That(x.Start(0x14, 0x300, CtcTestRig.SLI, 1), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(_rig.WaitInterruption(x)), Is.EqualTo(ChannelEnd | DeviceEnd));
            Assert.That(x.Memory[0x300], Is.EqualTo(0), "page 9: adapter idle, all zeros");
        }

        [Test]
        public void The_command_decode_follows_figure_1()
        {
            Assert.That(CtcCommand.Decode(0x01, false), Is.EqualTo(CtcCommandKind.Write));
            Assert.That(CtcCommand.Decode(0x81, false), Is.EqualTo(CtcCommandKind.Write), "note 2: write EOF is a write in compatibility mode");
            Assert.That(CtcCommand.Decode(0x81, true), Is.EqualTo(CtcCommandKind.WriteEndOfFile));
            Assert.That(CtcCommand.Decode(0xFE, true), Is.EqualTo(CtcCommandKind.Read));
            Assert.That(CtcCommand.Decode(0x0C, true), Is.EqualTo(CtcCommandKind.ReadBackward));
            Assert.That(CtcCommand.Decode(0x03, true), Is.EqualTo(CtcCommandKind.NoOperation));
            Assert.That(CtcCommand.Decode(0xC3, true), Is.EqualTo(CtcCommandKind.DisableCompatibility));
            Assert.That(CtcCommand.Decode(0x43, true), Is.EqualTo(CtcCommandKind.EnableCompatibility));
            Assert.That(CtcCommand.Decode(0x07, true), Is.EqualTo(CtcCommandKind.Control));
            Assert.That(CtcCommand.Decode(0x04, true), Is.EqualTo(CtcCommandKind.SenseAdapterState));
            Assert.That(CtcCommand.Decode(0x04, false), Is.EqualTo(CtcCommandKind.SenseCommandByte), "note 3");
            Assert.That(CtcCommand.Decode(0x14, true), Is.EqualTo(CtcCommandKind.SenseCommandByte));
            Assert.That(CtcCommand.Decode(0xE4, true), Is.EqualTo(CtcCommandKind.SenseAdapterState), "X'E4' is no Sense ID here");
        }
    }
}
