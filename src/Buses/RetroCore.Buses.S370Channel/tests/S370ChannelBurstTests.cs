//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Buses.S370Channel.Tests
{
    /// <summary>
    /// Selector channels, block-multiplexer channels with multiplexing inhibited, the
    /// channel-available interruption, status without device end in a chain, and the optional
    /// device interfaces (GA22-7000-4 pages 188-235).
    /// </summary>
    [TestFixture]
    public sealed class S370ChannelBurstTests
    {
        private const uint Storage = 64 * 1024;
        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        private const ushort SelA = 0x210;
        private const ushort SelB = 0x211;
        private const ushort BlkA = 0x10C;
        private const ushort BlkB = 0x10D;
        private const ushort ByteA = 0x00C;

        private byte[] _mem = null!;
        private S370Cpu _cpu = null!;
        private S370ChannelSubsystem _channels = null!;
        private FeatureDevice _selA = null!;
        private FeatureDevice _selB = null!;
        private FeatureDevice _blkA = null!;
        private FeatureDevice _blkB = null!;
        private FeatureDevice _byteA = null!;
        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _mem = new byte[Storage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, Storage - 1, _mem, "main storage").Build();
            _cpu = new S370Cpu(bus, S370Model.System370, Storage);
            _channels = new S370ChannelSubsystem(bus, _cpu);
            _channels.InstallChannel(0);
            _channels.InstallChannel(1, S370ChannelType.BlockMultiplexer);
            _channels.InstallChannel(2, S370ChannelType.Selector);
            _selA = Attach(SelA);
            _selB = Attach(SelB);
            _blkA = Attach(BlkA);
            _blkB = Attach(BlkB);
            _byteA = Attach(ByteA);
        }

        // ---------------------------------------------------------------- selector channel

        [Test]
        public void Selector_channel_is_working_for_the_whole_operation()
        {
            // Pages 188, 194 ("Channel Working"), 206-209 tables.
            Program(0x100, 0x03000200, 0x20000001);
            _selA.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(SelA, false), Is.EqualTo(0));
            Assert.That(_channels.TestChannel(2), Is.EqualTo(2), "burst mode");
            Assert.That(_channels.StartIo(SelB, false), Is.EqualTo(2), "channel working");
            Assert.That(_channels.TestIo(SelA, false), Is.EqualTo(2), "working with the addressed device");
            Assert.That(_channels.TestIo(SelB, false), Is.EqualTo(2), "page 209 table; page 194 leaves it to the model");
            Tick(5000);
            Assert.That(_channels.TestChannel(2), Is.EqualTo(1), "interruption pending");
            Assert.That(_channels.StartIo(SelB, false), Is.EqualTo(2), "the one subchannel holds A's condition");
            Assert.That(_channels.TestIo(SelB, false), Is.EqualTo(2), "page 209: I-not-addressed");
            Assert.That(_channels.HaltIo(SelB, false), Is.EqualTo(0), "page 203: subchannel I");
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out ushort at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(SelA));
            Assert.That(csw, Is.EqualTo(0x00000108_0C000001ul));
            Assert.That(_channels.TestChannel(2), Is.EqualTo(0));
            Assert.That(_channels.StartIo(SelB, false), Is.EqualTo(0));
        }

        [Test]
        public void Selector_chain_waiting_for_device_end_keeps_the_channel_working()
        {
            // Page 224: the whole channel works for the chain.
            Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001);
            _selA.Initial = S370UnitStatus.ChannelEnd;
            _selA.InitialOnce = true;
            Assert.That(_channels.StartIo(SelA, false), Is.EqualTo(0));
            Settle();
            Assert.That(_channels.TestChannel(2), Is.EqualTo(2));
            _selA.Pending = S370UnitStatus.DeviceEnd;
            _selA.Signals!.StatusPending();
            Settle();
            Assert.That(_selA.Commands, Is.EqualTo("03 "));
            Assert.That(_channels.TestChannel(2), Is.EqualTo(1));
        }

        [Test]
        public void Selector_halt_io_ends_the_burst_at_once()
        {
            // Pages 202-203 (CC 2, address ignored), 224-225: first interruption from the channel
            // with key, address, count, incorrect length; the channel end later with unit status
            // only.
            Program(0x100, 0x02000300, 0x00000010);
            _selA.ReadData = new byte[] { 1, 2, 3, 4 };
            _selA.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(SelA, false), Is.EqualTo(0));
            Assert.That(_channels.HaltIo(SelB, false), Is.EqualTo(2), "burst operation terminated");
            Assert.That(_selA.Halts, Is.EqualTo("T"));
            Assert.That(_channels.TestChannel(2), Is.EqualTo(1));
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out ushort at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(SelA));
            Assert.That(csw, Is.EqualTo(0x00000108_0040000Cul), "no unit status, incorrect length, 12 left");
            Assert.That(_channels.StartIo(SelB, false), Is.EqualTo(0), "available once the condition is cleared");
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out at, out csw), Is.True);
            Assert.That(at, Is.EqualTo(SelB));
            Tick(1000);
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out at, out csw), Is.True);
            Assert.That(at, Is.EqualTo(SelA));
            Assert.That(csw, Is.EqualTo(0x00000000_0C000000ul), "channel end after HALT I/O: zeros but unit status (page 237)");
        }

        [Test]
        public void Selector_halt_device_of_the_working_device_ends_the_burst()
        {
            // GA22-7000-7 pages 12-20, 12-21: the device got the signal, so CC 1 with zero status;
            // the channel and subchannel are interruption pending at once.
            Program(0x100, 0x02000300, 0x00000010);
            _selA.ReadData = new byte[] { 1, 2, 3, 4 };
            _selA.Nanoseconds = 5000;
            _channels.StartIo(SelA, false);
            Put32(68, 0xFFFFFFFF);
            Assert.That(_channels.HaltIo(SelA, true), Is.EqualTo(1));
            Assert.That(Get32(68), Is.EqualTo(0x0000FFFFu), "status part zero");
            Assert.That(_selA.Halts, Is.EqualTo("T"));
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out ushort at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(SelA));
            Assert.That(csw, Is.EqualTo(0x00000108_0040000Cul));
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out _, out csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_0C000000ul), "channel end alone later");
        }

        [Test]
        public void Selector_halt_device_of_another_device_changes_nothing()
        {
            // GA22-7000-4 page 201: 0 or 2 (2 when available); "no action is taken" (12-20).
            Program(0x100, 0x03000200, 0x20000001);
            _selA.Nanoseconds = 5000;
            _channels.StartIo(SelA, false);
            Assert.That(_channels.HaltIo(SelB, true), Is.EqualTo(2));
            Assert.That(_selA.Halts + _selB.Halts, Is.EqualTo(""));
            Assert.That(_channels.TestChannel(2), Is.EqualTo(2), "the burst goes on");
        }

        [Test]
        public void Halt_device_during_another_devices_burst_ends_the_addressed_transfer_at_its_next_byte()
        {
            // GA22-7000-7 page 12-20: chaining suppressed, termination signaled "the next time the
            // device requests or offers a byte of data". A multiplexes with a late end, B is a burst.
            BlockMultiplexingOn();
            Program(0x100, 0x02000300, 0x60000004, 0x03000200, 0x20000001);
            _blkA.EndLater = true;
            Assert.That(_channels.StartIo(BlkA, false), Is.EqualTo(0));
            _cpu.Registers.SetControl(0, 0);
            Program(0x140, 0x03000200, 0x20000001);
            _blkB.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(BlkB, false), Is.EqualTo(0));
            Assert.That(_channels.HaltIo(BlkA, true), Is.EqualTo(2));
            Assert.That(_blkA.Halts, Is.EqualTo(""), "the device cannot be signaled yet");
            Tick(5000);
            Assert.That(_blkA.Path!.TryPutByte(0x55), Is.False, "ended at the first byte offered");
            Assert.That(_mem[0x300], Is.EqualTo(0));
            _blkA.Signals!.EndOperation(CeDe);
            Settle();
            Assert.That(_blkA.Commands, Is.EqualTo("02 "), "chaining suppressed");
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort at, out _), Is.True);
            Assert.That(at, Is.EqualTo(BlkB));
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(BlkA));
            Assert.That(csw, Is.EqualTo(0x00000108_0C000004ul), "nothing moved (SLI on)");
        }

        [Test]
        public void Selector_takes_status_of_another_device_only_when_its_subchannel_is_free()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _selA.Nanoseconds = 5000;
            _channels.StartIo(SelA, false);
            _selB.Pending = S370UnitStatus.Attention;
            _selB.Signals!.StatusPending();
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out ushort at, out _), Is.True);
            Assert.That(at, Is.EqualTo(SelA));
            Assert.That(_channels.TryTakeInterruption(0x20000000u, out at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(SelB));
            Assert.That(csw, Is.EqualTo(0x00000000_80000000ul));
        }

        [Test]
        public void Selector_channel_id_and_ipl()
        {
            Assert.That(_channels.StoreChannelId(2), Is.EqualTo(0));
            Assert.That(Get32(168), Is.EqualTo(0u), "type 0000 selector (page 207)");
            bool done = false;
            string seen = "not ended";
            Put32(8, 0x03000000);
            Put32(12, 0x20000001);
            Assert.That(_channels.StartInitialProgramLoad(SelA, (a, completed, u, c) => { done = completed; seen = u + " " + c; }), Is.EqualTo(0));
            Tick(1_000_000);
            Settle();
            Assert.That(done, Is.True, seen);
        }

        // ---------------------------------------------------------- block multiplexer, inhibited

        [Test]
        public void Block_multiplexer_with_multiplexing_inhibited_acts_as_a_selector_channel()
        {
            // Page 189: decided at START I/O, kept until the subchannel is available.
            Program(0x100, 0x03000200, 0x20000001);
            _blkA.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(BlkA, false), Is.EqualTo(0));
            BlockMultiplexingOn();
            Assert.That(_channels.TestChannel(1), Is.EqualTo(2));
            Assert.That(_channels.StartIo(BlkB, false), Is.EqualTo(2));
            Assert.That(_channels.TestIo(BlkB, false), Is.EqualTo(2), "TEST I/O to another device (page 209)");
            Assert.That(_channels.TestIo(BlkB, true), Is.EqualTo(2), "CLEAR I/O, page 199: 0 or 2");
            Assert.That(_channels.TestIo(BlkA, true), Is.EqualTo(2), "CLEAR I/O, page 199: 1 or 2");
            Assert.That(_channels.IsWorking(BlkA), Is.True, "CLEAR I/O did nothing to it");
            Assert.That(_channels.HaltIo(BlkB, false), Is.EqualTo(2), "pages 202, 225: as a selector channel");
            Assert.That(_blkA.Halts, Is.EqualTo("T"));
            Assert.That(_channels.TestChannel(1), Is.EqualTo(1), "interruption pending at once");
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(BlkA));
            Assert.That(csw, Is.EqualTo(0x00000108_00000001ul), "no unit status; SLI suppresses incorrect length");
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out at, out csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_0C000000ul), "ending status later, unit status only");
        }

        [Test]
        public void Block_multiplexer_inhibited_start_io_fast_release_does_the_SIO_function()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _blkA.Initial = S370UnitStatus.UnitCheck;
            Assert.That(_channels.StartIo(BlkA, true), Is.EqualTo(1), "page 204: SIO function without block multiplexing");
        }

        // ---------------------------------------------------------- channel-available interruption

        [Test]
        public void Condition_code_2_on_a_block_multiplexer_brings_a_channel_available_interruption()
        {
            BlockMultiplexingOn();
            Program(0x100, 0x03000200, 0x20000001);
            _blkA.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(BlkA, false), Is.EqualTo(0));
            Assert.That(_channels.StartIo(BlkA, false), Is.EqualTo(2));
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort at, out _), Is.True);
            Assert.That(at, Is.EqualTo(BlkA));
            Assert.That(_channels.TestChannel(1), Is.EqualTo(1), "page 227 programming note");
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo((ushort)0x100), "zero device address");
            Assert.That(csw, Is.EqualTo(0ul));
            Assert.That(_channels.TestChannel(1), Is.EqualTo(0));
        }

        [Test]
        public void Another_condition_is_taken_before_the_channel_available_interruption_and_resets_it()
        {
            // Inhibited burst on A; CC 2 to B; at the end both A's ending and the CAI are pending,
            // and their order differs among models (page 227): the device's comes first, and any
            // interruption (not PCI) resets the CAI.
            Program(0x100, 0x03000200, 0x20000001);
            _blkA.Nanoseconds = 5000;
            _channels.StartIo(BlkA, false);
            Assert.That(_channels.StartIo(BlkB, false), Is.EqualTo(2));
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort at, out _), Is.True);
            Assert.That(at, Is.EqualTo(BlkA));
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out _, out _), Is.False, "the CAI was reset");
            Assert.That(_channels.TestChannel(1), Is.EqualTo(0));
        }

        [Test]
        public void Test_io_clearing_a_condition_leaves_the_channel_available_interruption_pending()
        {
            // Page 227: only "some channels" reset it then.
            Program(0x100, 0x03000200, 0x20000001);
            _blkA.Nanoseconds = 5000;
            _channels.StartIo(BlkA, false);
            Assert.That(_channels.StartIo(BlkB, false), Is.EqualTo(2));
            Tick(5000);
            Assert.That(_channels.TestIo(BlkA, false), Is.EqualTo(1));
            _blkB.Pending = S370UnitStatus.Attention;
            _blkB.Signals!.StatusPending();
            Assert.That(_channels.TestIo(BlkB, false), Is.EqualTo(1), "status held in the device");
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo((ushort)0x100));
            Assert.That(csw, Is.EqualTo(0ul));
        }

        [Test]
        public void Byte_multiplexer_condition_code_2_brings_no_channel_available_interruption()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _byteA.Nanoseconds = 5000;
            _channels.StartIo(ByteA, false);
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(2));
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out _), Is.True);
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));
        }

        // ---------------------------------------------------------- status without device end

        [Test]
        public void Control_unit_end_with_unit_check_ends_a_chain_waiting_for_device_end()
        {
            // Page 224: unit check with control unit end ends the working state; channel end
            // not shown. The device end after it is its own interruption.
            Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001, key: 3);
            _byteA.Initial = S370UnitStatus.ChannelEnd;
            _byteA.InitialOnce = true;
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(0));
            _byteA.Pending = S370UnitStatus.ControlUnitEnd | S370UnitStatus.UnitCheck;
            _byteA.Signals!.StatusPending();
            Settle();
            Assert.That(_byteA.Commands, Is.EqualTo(""), "chaining suppressed");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x30000108_22000010ul));
            _byteA.Pending = S370UnitStatus.DeviceEnd;
            _byteA.Signals!.StatusPending();
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_04000000ul));
        }

        [Test]
        public void Status_without_device_end_ends_a_chain_that_waits_for_device_end()
        {
            // GA22-6974-4 page 22: unit check, unit exception, busy, control unit end and
            // attention terminate command chaining in the channel.
            S370UnitStatus[] each = { S370UnitStatus.Attention, S370UnitStatus.ControlUnitEnd, S370UnitStatus.UnitCheck, S370UnitStatus.UnitException };
            for (int i = 0; i < each.Length; i++)
            {
                Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001);
                _byteA.Initial = S370UnitStatus.ChannelEnd;
                _byteA.InitialOnce = true;
                Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(0));
                _byteA.Pending = each[i];
                _byteA.Signals!.StatusPending();
                Settle();
                Assert.That(_byteA.Commands, Is.EqualTo(""), each[i] + ": chaining suppressed");
                Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
                Assert.That(csw, Is.EqualTo(0x00000108_00000010ul | ((ulong)each[i] << 24)), each[i].ToString());
            }
        }

        // ---------------------------------------------------------- optional device interfaces

        [Test]
        public void Test_io_status_is_shown_without_an_interruption()
        {
            _byteA.TestStatus = S370UnitStatus.Attention;
            Assert.That(_channels.TestIo(ByteA, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000000_80000000ul));
            Assert.That(_channels.TestIo(ByteA, false), Is.EqualTo(1), "stays on");
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False);
        }

        [Test]
        public void A_device_may_take_the_selection_while_holding_status()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _byteA.Pending = S370UnitStatus.Attention;
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(1), "default: busy and attention (page 205 condition 4)");
            Assert.That(ReadCsw() & 0xFFFF0000ul, Is.EqualTo(0x90000000ul));
            Assert.That(_byteA.Commands, Is.EqualTo(""));
            _byteA.Pending = S370UnitStatus.Attention;
            _byteA.SelectWithStatus = true;
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(0), "the device took the command");
            Assert.That(_byteA.Pending, Is.EqualTo(S370UnitStatus.Attention), "its status is its own business");
            Assert.That(_byteA.Commands, Is.EqualTo("03 "));
        }

        [Test]
        public void A_device_that_is_not_operational_gives_condition_code_3()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _byteA.IsOperational = false;
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(3));
            Assert.That(_channels.TestIo(ByteA, false), Is.EqualTo(3));
            Assert.That(_channels.HaltIo(ByteA, false), Is.EqualTo(3));
            Assert.That(_channels.HaltIo(ByteA, true), Is.EqualTo(3));
            Assert.That(_channels.StartInitialProgramLoad(ByteA, (a, c, u, s) => { }), Is.EqualTo(3));
            _byteA.Pending = S370UnitStatus.Attention;
            _byteA.Signals!.StatusPending();
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "no service request while not operational");
            _byteA.IsOperational = true;
            _byteA.Signals!.StatusPending();
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.True);
            BlockMultiplexingOn();
            _blkA.IsOperational = false;
            Program(0x100, 0x03000200, 0x20000001, key: 3);
            Assert.That(_channels.StartIo(BlkA, true), Is.EqualTo(0));
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort at, out ulong csw), Is.True);
            Assert.That(at, Is.EqualTo(BlkA));
            Assert.That(csw, Is.EqualTo(0x33000108_00000001ul), "deferred CC 3, new CCW + 8, its count (GA22-7000-7 pages 12-67, 12-68)");
        }

        [Test]
        public void A_device_not_operational_at_command_chaining_gives_interface_control_check_and_a_limited_logout()
        {
            // GA22-7000-4 pages 235, 238-240; GA22-7000-7 pages 12-64, 12-72 to 12-74.
            Program(0x100, 0x03000200, 0x60000001, 0x07000200, 0x20000002);
            _byteA.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(0));
            _byteA.IsOperational = false;
            Put32(176, 0xFFFFFFFF);
            Tick(5000);
            Assert.That(_byteA.Commands, Is.EqualTo("03 "));
            Assert.That(Get32(176), Is.EqualTo(0xFFFFFFFFu), "stored with the CSW, not before");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000110_00020002ul), "interface control check alone");
            Assert.That(Get32(176), Is.EqualTo(0x04081704u));
        }

        [Test]
        public void Command_chaining_is_told_to_the_device()
        {
            // CC on the first CCW, off on the second; GA22-6974-4 page 22.
            Program(0x100, 0x03000200, 0x60000001, 0x07000200, 0x20000001);
            Assert.That(_channels.StartIo(ByteA, false), Is.EqualTo(0));
            Settle();
            Assert.That(_byteA.Chaining, Is.EqualTo("S03+ T0C+ S07- T0C- "));
        }

        [Test]
        public void Command_chaining_is_not_indicated_when_the_next_ccw_cannot_be_fetched()
        {
            Program(0x100, 0x03000200, 0x60000001, 0x00000200, 0x00000001);
            _channels.StartIo(ByteA, false);
            Settle();
            Assert.That(_byteA.Chaining, Is.EqualTo("S03+ T0C- "));
        }

        [Test]
        public void The_device_is_told_its_channel_type()
        {
            Assert.That(_selA.Type, Is.EqualTo(S370ChannelType.Selector));
            Assert.That(_blkA.Type, Is.EqualTo(S370ChannelType.BlockMultiplexer));
            Assert.That(_byteA.Type, Is.EqualTo(S370ChannelType.ByteMultiplexer));
        }

        // ------------------------------------------------------------------- helpers

        private FeatureDevice Attach(ushort address)
        {
            FeatureDevice d = new FeatureDevice();
            _channels.Attach(address, d);
            return d;
        }

        private void BlockMultiplexingOn() => _cpu.Registers.SetControl(0, 0x80000000u);

        /// <summary>CAW at 72 pointing at <paramref name="at"/>, then CCW words.</summary>
        private void Program(uint at, uint w0, uint w1, uint w2 = 0, uint w3 = 0, int key = 0)
        {
            Put32(72, ((uint)key << 28) | at);
            Put32(at, w0);
            Put32(at + 4, w1);
            if (w2 != 0 || w3 != 0)
            {
                Put32(at + 8, w2);
                Put32(at + 12, w3);
            }
        }

        private void Tick(long nanoseconds)
        {
            _now += nanoseconds;
            _channels.Clock(new SchedulerTick(_now, 0));
        }

        private void Settle()
        {
            for (int n = 0; n < 16; n++) Tick(1000);
        }

        private void Put32(uint a, uint v)
        {
            _mem[a] = (byte)(v >> 24);
            _mem[a + 1] = (byte)(v >> 16);
            _mem[a + 2] = (byte)(v >> 8);
            _mem[a + 3] = (byte)v;
        }

        private uint Get32(uint a) => ((uint)_mem[a] << 24) | ((uint)_mem[a + 1] << 16) | ((uint)_mem[a + 2] << 8) | _mem[a + 3];

        private ulong ReadCsw()
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | _mem[64 + i];
            return v;
        }

        /// <summary>A stand-in device with every optional interface of the channel package.</summary>
        private sealed class FeatureDevice : IS370Device, IS370SignalingDevice, IS370HaltableDevice, IS370TestStatusDevice,
            IS370StatusSelectingDevice, IS370OperationalDevice, IS370CommandChainingDevice, IS370ChannelTypeAwareDevice
        {
            public ushort DeviceType => 0x9998;

            public S370UnitStatus Pending { get; set; }

            public S370UnitStatus Initial { get; set; }

            public bool InitialOnce { get; set; }

            public long Nanoseconds { get; set; }

            public byte[] ReadData { get; set; } = Array.Empty<byte>();

            public string Commands { get; private set; } = "";

            /// <summary>Execute answers "no end yet" and keeps the data path.</summary>
            public bool EndLater { get; set; }

            /// <summary>The data path of the last Execute.</summary>
            public IS370DataPath? Path { get; private set; }

            public string Halts { get; private set; } = "";

            public string Chaining { get; private set; } = "";

            public S370UnitStatus TestStatus { get; set; }

            public bool SelectWithStatus { get; set; }

            public bool IsOperational { get; set; } = true;

            public S370ChannelType? Type { get; private set; }

            public IS370DeviceSignals? Signals { get; private set; }

            public S370UnitStatus PendingStatus => Pending;

            public bool Busy => false;

            public S370UnitStatus TestIoStatus => TestStatus;

            public bool Operational => IsOperational;

            public void ClearPendingStatus() => Pending = S370UnitStatus.None;

            public S370UnitStatus Select(byte command)
            {
                S370UnitStatus s = Initial;
                if (InitialOnce) Initial = S370UnitStatus.None;
                return s;
            }

            public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
            {
                nanoseconds = EndLater ? IS370SignalingDevice.NoEndYet : Nanoseconds;
                Path = data;
                Commands += command.ToString("X2") + " ";
                if (EndLater) return S370UnitStatus.None;
                for (int i = 0; i < ReadData.Length && data.TryPutByte(ReadData[i]); i++)
                {
                }

                return CeDe;
            }

            public bool Halt(bool operationTimed, out S370UnitStatus ending, out long nanoseconds)
            {
                Halts += operationTimed ? "T" : "F";
                ending = S370UnitStatus.None;
                nanoseconds = 0;
                return false;
            }

            public void Connect(IS370DeviceSignals signals) => Signals = signals;

            public bool SelectsWithPendingStatus(byte command) => SelectWithStatus;

            public void CommandStarting(byte command, bool commandChaining) =>
                Chaining += "S" + command.ToString("X2") + (commandChaining ? "+ " : "- ");

            public void StatusTaken(S370UnitStatus status, bool commandChaining) =>
                Chaining += "T" + ((byte)status).ToString("X2") + (commandChaining ? "+ " : "- ");

            public void ChannelAttached(S370ChannelType type) => Type = type;
        }
    }
}
