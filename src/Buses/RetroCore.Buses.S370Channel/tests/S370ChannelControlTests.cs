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
    /// HALT I/O, HALT DEVICE, START I/O FAST RELEASE, CLEAR I/O, STORE CHANNEL ID, indirect data
    /// addressing, program-controlled interruption, immediate operations, late endings and status
    /// a device raises on its own (GA22-7000-4 pages 196-234).
    /// </summary>
    [TestFixture]
    public sealed class S370ChannelControlTests
    {
        private const uint Storage = 64 * 1024;
        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        private const ushort Byte = 0x00C;
        private const ushort Block = 0x10C;

        private byte[] _mem = null!;
        private S370Cpu _cpu = null!;
        private S370ChannelSubsystem _channels = null!;
        private StandInDevice _dev = null!;
        private StandInDevice _blk = null!;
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
            _dev = new StandInDevice();
            _blk = new StandInDevice();
            _channels.Attach(Byte, _dev);
            _channels.Attach(Block, _blk);
        }

        // ---------------------------------------------------------------- HALT I/O / HALT DEVICE

        [TestCase(false)]
        [TestCase(true)]
        public void Halt_working_subchannel_stores_zero_status_CC1_and_suppresses_chaining(bool deviceOnly)
        {
            // Pages 200/202 condition 1 and page 224 (multiplexer channel: chaining suppressed,
            // subchannel working until the device's next status).
            Program(0x100, 0x03000200, 0x60000001, 0x03000200, 0x20000001);
            _dev.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(0));
            Fill(64, 0xEE, 8);
            Assert.That(_channels.HaltIo(Byte, deviceOnly), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_0000EEEEul), "only bits 32-47 replaced, all zero");
            Assert.That(_dev.Halts, Is.EqualTo("T"));
            Assert.That(_channels.IsWorking(Byte), Is.True, "working until the device's status");
            Tick(5000);
            Assert.That(_dev.Commands, Is.EqualTo("03 "), "the chained command was not started");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000108_0C000001ul), "device status, CCW + 8 of the halted CCW, count 1 left");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Halt_subchannel_interruption_pending_is_CC0_and_takes_no_action(bool deviceOnly)
        {
            Program(0x100, 0x03000200, 0x20000001);
            _channels.StartIo(Byte, false);
            Settle();
            Fill(64, 0xEE, 8);
            Assert.That(_channels.HaltIo(Byte, deviceOnly), Is.EqualTo(0));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_EEEEEEEEul));
            Assert.That(_dev.Halts, Is.EqualTo(""));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1), "condition still queued");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Halt_subchannel_available_signals_the_device_and_keeps_its_pending_status(bool deviceOnly)
        {
            _dev.Pending = S370UnitStatus.Attention;
            Assert.That(_channels.HaltIo(Byte, deviceOnly), Is.EqualTo(1));
            Assert.That(_mem[68] | _mem[69], Is.EqualTo(0));
            Assert.That(_dev.Halts, Is.EqualTo("F"));
            Assert.That(_dev.Pending, Is.EqualTo(S370UnitStatus.Attention), "page 203: pending attention not reset");
        }

        [Test]
        public void Halt_no_device_is_not_operational()
        {
            Assert.That(_channels.HaltIo(0x00D, false), Is.EqualTo(3));
            Assert.That(_channels.HaltIo(0x00D, true), Is.EqualTo(3));
        }

        [Test]
        public void Halt_lets_a_haltable_device_end_its_operation_early()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _dev.Nanoseconds = 5000;
            _dev.HaltEnding = CeDe | S370UnitStatus.UnitException;
            _channels.StartIo(Byte, false);
            _channels.HaltIo(Byte, false);
            Tick(1);
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That((byte)(csw >> 24), Is.EqualTo((byte)(CeDe | S370UnitStatus.UnitException)));
        }

        // --------------------------------------------------------- START I/O FAST RELEASE

        [Test]
        public void SIOF_on_a_byte_multiplexer_channel_does_the_SIO_function()
        {
            Program(0x100, 0x01000200, 0x00000010);
            _dev.Initial = S370UnitStatus.UnitCheck;
            Assert.That(_channels.StartIo(Byte, true), Is.EqualTo(1));
            Assert.That(_mem[68], Is.EqualTo((byte)S370UnitStatus.UnitCheck));
        }

        [Test]
        public void SIOF_function_defers_a_refused_command_to_an_interruption_with_deferred_CC1()
        {
            // Pages 204-205: CC 0; the CSW stored at the interruption has bits 6-7 = 01.
            BlockMultiplexingOn();
            Program(0x100, 0x01000200, 0x00000010, key: 3);
            _blk.Initial = S370UnitStatus.UnitCheck;
            Fill(64, 0xEE, 8);
            Assert.That(_channels.StartIo(Block, true), Is.EqualTo(0));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_EEEEEEEEul), "nothing stored by the instruction");
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out ushort a, out ulong csw), Is.True);
            Assert.That(a, Is.EqualTo(Block));
            Assert.That(csw, Is.EqualTo(0x31000108_02000010ul));
        }

        [Test]
        public void SIOF_function_with_a_bad_CAW_still_stores_status_and_sets_CC1()
        {
            // Page 204 condition 1: "the first condition causes the same action as for the SIO function".
            BlockMultiplexingOn();
            Put32(72, 0x01000100);
            Assert.That(_channels.StartIo(Block, true), Is.EqualTo(1));
            Assert.That(_mem[69], Is.EqualTo((byte)S370ChannelStatus.ProgramCheck));
        }

        [Test]
        public void SIOF_function_started_ends_with_a_normal_CSW()
        {
            BlockMultiplexingOn();
            Program(0x100, 0x03000200, 0x20000001);
            Assert.That(_channels.StartIo(Block, true), Is.EqualTo(0));
            Settle();
            _channels.TryTakeInterruption(0x40000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000108_0C000001ul), "deferred condition code 00: normal");
        }

        // ------------------------------------------------------------------- CLEAR I/O

        [Test]
        public void CLRIO_subchannel_available_is_CC0_and_does_not_take_device_status()
        {
            BlockMultiplexingOn();
            _blk.Pending = S370UnitStatus.DeviceEnd;
            Fill(64, 0xEE, 8);
            Assert.That(_channels.TestIo(Block, true), Is.EqualTo(0));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_EEEEEEEEul));
            Assert.That(_blk.Pending, Is.EqualTo(S370UnitStatus.DeviceEnd));
        }

        [Test]
        public void CLRIO_on_a_byte_multiplexer_channel_does_the_TIO_function()
        {
            _dev.Pending = S370UnitStatus.DeviceEnd;
            Assert.That(_channels.TestIo(Byte, true), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000000_04000000ul));
        }

        [Test]
        public void CLRIO_working_stores_the_operation_state_and_frees_the_subchannel()
        {
            // Page 197 condition 1; page 225: later status comes with unit status only.
            BlockMultiplexingOn();
            Program(0x100, 0x02000300, 0x20000050);
            _blk.ReadData = new byte[] { 1, 2, 3 };
            _blk.Nanoseconds = 5000;
            _channels.StartIo(Block, false);
            Assert.That(_channels.TestIo(Block, true), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000108_0000004Dul));
            Assert.That(_channels.IsWorking(Block), Is.False);
            Assert.That(_channels.StartIo(Block, false), Is.EqualTo(1), "device still working: busy");
            Assert.That(_mem[68], Is.EqualTo((byte)S370UnitStatus.Busy));
            Tick(5000);
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_0C000000ul));
        }

        [Test]
        public void CLRIO_interruption_pending_stores_the_CSW_and_clears_it()
        {
            BlockMultiplexingOn();
            Program(0x100, 0x03000200, 0x20000001);
            _channels.StartIo(Block, false);
            Settle();
            Assert.That(_channels.TestIo(Block, true), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000108_0C000001ul));
            Assert.That(_channels.TestChannel(1), Is.EqualTo(0));
        }

        // ------------------------------------------------------------------ STORE CHANNEL ID

        [Test]
        public void STIDC_stores_the_channel_type_at_168()
        {
            Assert.That(_channels.StoreChannelId(0), Is.EqualTo(0));
            Assert.That(Get32(168), Is.EqualTo(0x10000000u), "0001 byte multiplexer");
            Assert.That(_channels.StoreChannelId(1), Is.EqualTo(0));
            Assert.That(Get32(168), Is.EqualTo(0x20000000u), "0010 block multiplexer");
            Assert.That(_channels.StoreChannelId(2), Is.EqualTo(3));
        }

        // --------------------------------------------------------- indirect data addressing

        [Test]
        public void IDA_write_crosses_a_2K_boundary_to_the_next_IDAW()
        {
            Program(0x100, 0x01000400, 0x04000004);   // write 4, IDA, IDAW list at 0x400
            Put32(0x400, 0x000007FE);
            Put32(0x404, 0x00001000);
            _mem[0x7FE] = 1; _mem[0x7FF] = 2; _mem[0x1000] = 3; _mem[0x1001] = 4;
            _mem[0x800] = 9;
            _dev.WantOut = 4;
            _channels.StartIo(Byte, false);
            Settle();
            Assert.That(_dev.Written, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        }

        [Test]
        public void IDA_read_backward_takes_the_next_IDAW_at_the_block_end()
        {
            Program(0x100, 0x0C000400, 0x04000004);
            Put32(0x400, 0x00000801);
            Put32(0x404, 0x000017FF);
            _dev.ReadData = new byte[] { 1, 2, 3, 4 };
            _channels.StartIo(Byte, false);
            Settle();
            Assert.That(new[] { _mem[0x801], _mem[0x800], _mem[0x17FF], _mem[0x17FE] }, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
            Assert.That(_mem[0x7FF], Is.EqualTo(0));
        }

        [Test]
        public void IDA_skipping_crosses_a_2K_boundary_without_fetching_the_next_IDAW()
        {
            // GA22-7000-7 page 12-39: "Skipping causes the suppression of storage references". The
            // second IDAW is bad (not at a block start), and nothing looks at it.
            Program(0x100, 0x02000400, 0x14000004);
            Put32(0x400, 0x000007FE);
            Put32(0x404, 0x00001004);
            _dev.ReadData = new byte[] { 1, 2, 3, 4 };
            _channels.StartIo(Byte, false);
            Settle();
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000108_0C000000ul), "four bytes counted, no program check");
            Assert.That(_mem[0x7FE] | _mem[0x7FF] | _mem[0x1004], Is.EqualTo(0));
        }

        [Test]
        public void IDA_second_IDAW_not_at_a_block_start_is_a_program_check()
        {
            Program(0x100, 0x02000400, 0x04000004);
            Put32(0x400, 0x000007FE);
            Put32(0x404, 0x00001004);
            _dev.ReadData = new byte[] { 1, 2, 3, 4 };
            _channels.StartIo(Byte, false);
            Settle();
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That((byte)(csw >> 16), Is.EqualTo((byte)S370ChannelStatus.ProgramCheck));
            Assert.That((ushort)csw, Is.EqualTo((ushort)2), "two bytes moved by the first IDAW");
            Assert.That(_mem[0x1004], Is.EqualTo(0));
        }

        [TestCase(0x00000402u, 0x00000800u, false, S370ChannelStatus.ProgramCheck)]   // IDAW list not on a word boundary
        [TestCase(0x00000400u, 0x01000800u, false, S370ChannelStatus.ProgramCheck)]   // IDAW bits 0-7 not zero
        [TestCase(0x00000400u, 0x00000800u, true, S370ChannelStatus.ProtectionCheck)] // first IDAW fetch protected
        public void IDA_first_IDAW_errors_are_stored_by_START_IO(uint list, uint idaw, bool protect, S370ChannelStatus expected)
        {
            // Page 196 items 9-12.
            // CAW key 3. Block 0 (CCW) has storage key 0, no fetch protection. For the protection
            // case the IDAW list sits in block 1 (0x800), storage key 5 with fetch protection.
            Put32(72, 0x30000100u);
            if (protect)
            {
                list = 0x800;
                _cpu.StorageKeys.Set(1, (5 << 3) | 0x04);
            }

            Put32(0x100, 0x02000000 | list);
            Put32(0x104, 0x04000004);
            Put32(list & ~3u, idaw);
            if ((list & 3) != 0)
            {
                // A word read at the unaligned address would find 0x00000008, a valid IDAW, so
                // only the boundary rule can give the program check.
                Put32(0x400, 0x00000000);
                Put32(0x404, 0x00080000);
            }

            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(1));
            Assert.That(_mem[69], Is.EqualTo((byte)expected));
            Assert.That(_dev.LastCommand, Is.EqualTo(-1), "device never selected");
        }

        // -------------------------------------------------------- program-controlled interruption

        [Test]
        public void PCI_interrupts_while_the_operation_goes_on()
        {
            // Page 216: unit status zero, CCW address + 8, PCI bit; TIO cannot store it while working.
            Program(0x100, 0x03000200, 0x28000001);   // SLI + PCI
            _dev.Nanoseconds = 5000;
            _channels.StartIo(Byte, false);
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1));
            Assert.That(_channels.TestIo(Byte, false), Is.EqualTo(2));
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000108_00800001ul));
            Assert.That(_channels.IsWorking(Byte), Is.True);
            Tick(5000);
            _channels.TryTakeInterruption(0x80000000u, out _, out csw);
            Assert.That(csw, Is.EqualTo(0x00000108_0C000001ul), "ending without PCI: it was already taken");
        }

        [Test]
        public void PCI_not_taken_before_the_end_is_added_to_the_ending_CSW_once()
        {
            // Two chained CCWs each with PCI: "The PCI conditions are not stacked."
            Program(0x100, 0x03000200, 0x68000001, 0x03000200, 0x28000001);
            _channels.StartIo(Byte, false);
            Settle();
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000110_0C800001ul));
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out _), Is.False);
        }

        [Test]
        public void PCI_bit_in_a_refused_first_CCW_is_stored_by_START_IO()
        {
            // Page 205 condition 6: "The CSW contains the PCI bit if specified in the first CCW."
            Program(0x100, 0x01000200, 0x08000010);
            _dev.Initial = S370UnitStatus.UnitCheck;
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(1));
            Assert.That(_mem[69], Is.EqualTo((byte)S370ChannelStatus.ProgramControlledInterruption));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0), "no interruption condition generated");
        }

        // --------------------------------------------------------------- immediate operations

        [Test]
        public void Immediate_operation_without_chaining_ends_START_IO_with_CC1()
        {
            // Page 214 table "Immediate Operation" End, and page 205 condition 3.
            Program(0x100, 0x03000200, 0x00000010);   // no SLI: still no incorrect length
            _dev.Initial = CeDe;
            Fill(64, 0xEE, 8);
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_0C00EEEEul));
            Assert.That(_dev.Commands, Is.EqualTo(""), "Execute not called");
            Assert.That(_channels.IsWorking(Byte), Is.False);
            Settle();
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0), "no interruption condition");
        }

        [Test]
        public void Immediate_operation_with_command_chaining_goes_on_with_CC0()
        {
            Program(0x100, 0x03000200, 0x40000010, 0x03000200, 0x20000001);
            _dev.Initial = CeDe;
            _dev.InitialOnce = true;
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(0));
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("03 "), "only the second command executed");
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000110_0C000001ul));
        }

        [Test]
        public void Immediate_operation_fetched_by_chaining_gives_no_incorrect_length()
        {
            Program(0x100, 0x03000200, 0x60000001, 0x07000200, 0x00000010);
            _dev.Initial = S370UnitStatus.None;
            _channels.StartIo(Byte, false);
            _dev.Initial = CeDe;
            Settle();
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000110_0C000010ul));
        }

        [Test]
        public void Immediate_operation_without_device_end_ends_SIO_then_device_end_interrupts()
        {
            // Page 205 condition 3: CC 1, CSW status channel end, subchannel available, "If
            // device end is not indicated, the device remains busy, and a subsequent device-end
            // condition is generated"; page 235: that CSW has zero key, address and count.
            Program(0x100, 0x03000200, 0x00000010);
            _dev.Initial = S370UnitStatus.ChannelEnd;
            _dev.InitialOnce = true;
            Fill(64, 0xEE, 8);
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_0800EEEEul), "channel end only, status part replaced");
            Assert.That(_channels.IsWorking(Byte), Is.False);
            _dev.IsBusy = true;
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(1), "device still busy (condition 5)");
            Assert.That(_mem[68], Is.EqualTo((byte)S370UnitStatus.Busy));
            _dev.IsBusy = false;
            _dev.Pending = S370UnitStatus.DeviceEnd;
            _dev.Signals!.StatusPending();
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out ushort a, out ulong csw), Is.True);
            Assert.That(a, Is.EqualTo(Byte));
            Assert.That(csw, Is.EqualTo(0x00000000_04000000ul));
        }

        // --------------------------------------------- START I/O with an interruption queued

        [Test]
        public void SIO_with_an_interruption_pending_in_the_subchannel_is_CC2()
        {
            // Page 206 table: subchannel interruption pending -> 2, nothing stored.
            Program(0x100, 0x03000200, 0x20000001);
            _channels.StartIo(Byte, false);
            Settle();
            Fill(64, 0xEE, 8);
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(2));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_EEEEEEEEul));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1), "condition still queued");
        }

        // -------------------------------------------------------------- late ending

        [Test]
        public void Late_ending_keeps_the_subchannel_working_then_ends_as_usual()
        {
            Program(0x100, 0x02000300, 0x00000050);
            _dev.EndLater = true;
            Assert.That(_channels.StartIo(Byte, false), Is.EqualTo(0));
            for (int n = 0; n < 50; n++) Tick(1_000_000);
            Assert.That(_channels.TestIo(Byte, false), Is.EqualTo(2));
            Assert.That(_dev.Path!.TryPutByte(0xC1), Is.True);
            Assert.That(_dev.Path!.TryPutByte(0xC2), Is.True);
            _dev.Signals!.EndOperation(CeDe);
            Tick(1);
            Assert.That(_mem[0x300], Is.EqualTo(0xC1));
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000108_0C40004Eul), "short read: incorrect length, 78 left");
        }

        [Test]
        public void Late_ending_with_nothing_waiting_throws()
        {
            Assert.Throws<InvalidOperationException>(() => _dev.Signals!.EndOperation(CeDe));
        }

        // -------------------------------------------------- status raised by the device

        [Test]
        public void Device_status_raised_while_idle_becomes_an_interruption()
        {
            _dev.Pending = S370UnitStatus.Attention;
            _dev.Signals!.StatusPending();
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1));
            Assert.That(_dev.Pending, Is.EqualTo(S370UnitStatus.Attention), "held in the device until the CPU accepts it (page 226)");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out ushort a, out ulong csw), Is.True);
            Assert.That(a, Is.EqualTo(Byte));
            Assert.That(csw, Is.EqualTo(0x00000000_80000000ul));
            Assert.That(_dev.Pending, Is.EqualTo(S370UnitStatus.None), "taken from the device when accepted");
        }

        [Test]
        public void Attention_waits_until_the_operations_status_is_accepted()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _dev.Nanoseconds = 5000;
            _channels.StartIo(Byte, false);
            _dev.Pending = S370UnitStatus.Attention;
            _dev.Signals!.StatusPending();
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0), "operation running: attention waits");
            Tick(5000);
            _dev.Signals!.StatusPending();
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000108_0C000001ul), "ending first, without attention");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_80000000ul));
        }

        [Test]
        public void TIO_clearing_a_condition_lets_waiting_device_status_in()
        {
            Program(0x100, 0x03000200, 0x20000001);
            _channels.StartIo(Byte, false);
            Settle();
            _dev.Pending = S370UnitStatus.Attention;
            _dev.Signals!.StatusPending();
            Assert.That(_channels.TestIo(Byte, false), Is.EqualTo(1));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1), "the attention is now an interruption condition");
            Assert.That(_dev.Pending, Is.EqualTo(S370UnitStatus.Attention), "held in the device until the CPU accepts it (page 226)");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_80000000ul));
            Assert.That(_dev.Pending, Is.EqualTo(S370UnitStatus.None));
        }

        // ------------------------------------------------------------------- helpers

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

        private void Fill(uint a, byte v, int n)
        {
            for (int i = 0; i < n; i++) _mem[a + i] = v;
        }

        private ulong ReadCsw()
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | _mem[64 + i];
            return v;
        }
    }
}
