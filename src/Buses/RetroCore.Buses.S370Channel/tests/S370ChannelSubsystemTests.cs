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
    /// The channel side of TEST CHANNEL, TEST I/O and START I/O up to initial selection
    /// (GA22-7000-4 pages 204-211), with a stand-in device.
    /// </summary>
    [TestFixture]
    public sealed class S370ChannelSubsystemTests
    {
        private const uint Storage = 64 * 1024;

        private byte[] _mem = null!;
        private S370Cpu _cpu = null!;
        private S370ChannelSubsystem _channels = null!;
        private StandInDevice _device = null!;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _mem = new byte[Storage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, Storage - 1, _mem, "main storage").Build();
            _cpu = new S370Cpu(bus, S370Model.System370, Storage);
            _channels = new S370ChannelSubsystem(bus, _cpu);
            _channels.InstallChannel(0);
            _device = new StandInDevice();
            _channels.Attach(0x00C, _device);
        }

        [Test]
        public void TCH_installed_channel_is_available_and_others_are_not_operational()
        {
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));
            Assert.That(_channels.TestChannel(1), Is.EqualTo(3));
        }

        [Test]
        public void TIO_no_device_at_the_address_is_not_operational()
        {
            Assert.That(_channels.TestIo(0x00D, false), Is.EqualTo(3));
            Assert.That(_channels.TestIo(0x10C, false), Is.EqualTo(3), "channel 1 not installed");
        }

        [Test]
        public void TIO_idle_device_is_available()
        {
            Assert.That(_channels.TestIo(0x00C, false), Is.EqualTo(0));
        }

        [Test]
        public void TIO_device_holding_status_stores_it_clears_it_and_sets_CC_1()
        {
            _device.Pending = S370UnitStatus.DeviceEnd;
            Fill(64, 0xFF, 8);
            Assert.That(_channels.TestIo(0x00C, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000000_04000000ul), "status only, other fields zero (page 208)");
            Assert.That(_device.Pending, Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void TIO_busy_device_stores_the_busy_bit()
        {
            _device.IsBusy = true;
            Assert.That(_channels.TestIo(0x00C, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000000_10000000ul));
        }

        [Test]
        public void SIO_CAW_with_bits_4_to_7_set_stores_program_check_in_the_status_only()
        {
            Put32(72, 0x01000100);
            Fill(64, 0xEE, 8);
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_0020EEEEul), "only bytes 68-69 replaced (page 204)");
            Assert.That(_device.LastCommand, Is.EqualTo(-1), "the device was never selected");
        }

        [Test]
        public void SIO_first_CCW_a_transfer_in_channel_is_a_program_check()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x08000200);
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(1));
            Assert.That(_mem[69], Is.EqualTo((byte)S370ChannelStatus.ProgramCheck));
        }

        [Test]
        public void SIO_CCW_fetch_protected_from_the_CAW_key_is_a_protection_check()
        {
            _cpu.StorageKeys.Set(0, (5 << 3) | 0x04);
            Put32(72, 0x30000100);
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(1));
            Assert.That(_mem[69], Is.EqualTo((byte)S370ChannelStatus.ProtectionCheck));
        }

        [Test]
        public void SIO_refused_command_reports_the_devices_initial_status()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x01000200);
            Put32(0x104, 0x00000010);
            _device.Initial = S370UnitStatus.UnitCheck;
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(1));
            Assert.That(_device.LastCommand, Is.EqualTo(0x01));
            Assert.That(_mem[68], Is.EqualTo((byte)S370UnitStatus.UnitCheck));
        }

        private const S370UnitStatus CeDe = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        [Test]
        public void Write_moves_the_area_to_the_device_and_queues_CE_DE_with_count_zero()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x01000200);   // write, 4 bytes from 0x200
            Put32(0x104, 0x00000004);
            Put32(0x200, 0xC1C2C3C4);
            _device.WantOut = 4;
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(0));
            Settle();
            Assert.That(_device.Written, Is.EqualTo(new byte[] { 0xC1, 0xC2, 0xC3, 0xC4 }));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1), "interruption pending");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out ushort addr, out ulong csw), Is.True);
            Assert.That(addr, Is.EqualTo((ushort)0x00C));
            Assert.That(csw, Is.EqualTo(0x00000108_0C000000ul), "CCW address + 8, CE DE, count 0 (page 227)");
        }

        [Test]
        public void Interruption_waits_while_its_channel_is_masked()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);   // no-op control, count 1
            Put32(0x104, 0x20000001);   // SLI
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_channels.TryTakeInterruption(0x40000000u, out _, out _), Is.False);
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out _), Is.True);
        }

        [Test]
        public void The_interruption_signal_is_up_while_a_condition_is_pending()
        {
            RetroCore.CPU.S370.S370InterruptionSignal signal = _channels.InterruptionSignal;
            Assert.That(signal.Raised, Is.False, "nothing has happened");
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);
            Put32(0x104, 0x20000001);
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(signal.Raised, Is.True);
            _channels.TryTakeInterruption(0x40000000u, out _, out _);
            Assert.That(signal.Raised, Is.True, "masked: still pending");
            _channels.TryTakeInterruption(0x80000000u, out _, out _);
            _channels.TryTakeInterruption(0x80000000u, out _, out _);
            Assert.That(signal.Raised, Is.False, "taken, and nothing else pending");
        }

        [Test]
        public void Read_with_data_chaining_fills_both_areas()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x02000300);   // read 2 to 0x300, chain data
            Put32(0x104, 0x80000002);
            Put32(0x108, 0x00000400);   // command ignored in data chaining: 2 to 0x400
            Put32(0x10C, 0x00000002);
            _device.ReadData = new byte[] { 1, 2, 3, 4 };
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_mem[0x300], Is.EqualTo(1));
            Assert.That(_mem[0x301], Is.EqualTo(2));
            Assert.That(_mem[0x400], Is.EqualTo(3));
            Assert.That(_mem[0x401], Is.EqualTo(4));
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000110_0C000000ul));
        }

        [Test]
        public void Short_read_gives_incorrect_length_and_the_residual_count()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x02000300);
            Put32(0x104, 0x00000050);   // 80 asked, device gives 3
            _device.ReadData = new byte[] { 9, 9, 9 };
            _channels.StartIo(0x00C, false);
            Settle();
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000108_0C40004Dul));
        }

        [Test]
        public void SLI_suppresses_incorrect_length()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x02000300);
            Put32(0x104, 0x20000050);
            _device.ReadData = new byte[] { 9, 9, 9 };
            _channels.StartIo(0x00C, false);
            Settle();
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw & 0xFFFF0000ul, Is.EqualTo(0x0C000000ul));
        }

        [Test]
        public void Command_chaining_runs_the_next_CCW_and_only_the_last_interrupts()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x01000200);   // write 1, chain command
            Put32(0x104, 0x40000001);
            Put32(0x108, 0x02000300);   // read 1
            Put32(0x10C, 0x00000001);
            _mem[0x200] = 0x55;
            _device.WantOut = 1;
            _device.ReadData = new byte[] { 0x66 };
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_device.Commands, Is.EqualTo("01 02 "));
            Assert.That(_mem[0x300], Is.EqualTo(0x66));
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw >> 32, Is.EqualTo(0x110ul));
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out _), Is.False);
        }

        [Test]
        public void Unit_check_stops_command_chaining()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);
            Put32(0x104, 0x60000001);   // CC + SLI
            Put32(0x108, 0x02000300);
            Put32(0x10C, 0x00000001);
            _device.Ending = CeDe | S370UnitStatus.UnitCheck;
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_device.Commands, Is.EqualTo("03 "));
        }

        [Test]
        public void Status_modifier_chains_to_the_CCW_16_on()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x31000200);   // a search-like control, CC + SLI
            Put32(0x104, 0x60000001);
            Put32(0x108, 0x08000100);   // TIC back (skipped by SM)
            Put32(0x110, 0x03000200);   // no-op
            Put32(0x114, 0x20000001);
            _device.Ending = CeDe | S370UnitStatus.StatusModifier;
            _device.EndingOnce = true;
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_device.Commands, Is.EqualTo("31 03 "));
        }

        [Test]
        public void Read_into_a_protected_block_stops_with_protection_check()
        {
            _cpu.StorageKeys.Set(1, 6 << 3);   // block 1 = 0x800-0xFFF
            Put32(72, 0x30000100);
            Put32(0x100, 0x02000800);
            Put32(0x104, 0x00000002);
            _device.ReadData = new byte[] { 1, 2 };
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_mem[0x800], Is.EqualTo(0));
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That((byte)(csw >> 16), Is.EqualTo((byte)S370ChannelStatus.ProtectionCheck));
        }

        [Test]
        public void A_looping_channel_program_keeps_running_alongside_the_CPU()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);   // no-op, CC + SLI
            Put32(0x104, 0x60000001);
            Put32(0x108, 0x08000100);   // TIC back to the no-op
            _channels.StartIo(0x00C, false);
            for (int n = 0; n < 1000; n++) Tick(1000);
            Assert.That(_channels.IsWorking(0x00C), Is.True);
            Assert.That(_device.Commands.Length, Is.GreaterThan(3 * 500), "the chain went round many times");
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False);
        }

        [Test]
        public void The_ending_status_arrives_after_the_devices_machine_time()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);
            Put32(0x104, 0x20000001);
            _device.Nanoseconds = 5000;
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(0));
            Tick(4999);
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0), "nothing pending yet");
            Assert.That(_channels.TestIo(0x00C, false), Is.EqualTo(2), "subchannel busy (page 208)");
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(2), "subchannel busy (page 204)");
            Tick(1);
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1));
            Assert.That(_channels.IsWorking(0x00C), Is.False);
        }

        [Test]
        public void Each_chained_command_takes_its_own_time()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);   // no-op, CC + SLI
            Put32(0x104, 0x60000001);
            Put32(0x108, 0x03000200);   // no-op, SLI
            Put32(0x10C, 0x20000001);
            _device.Nanoseconds = 1000;
            _channels.StartIo(0x00C, false);
            Tick(1000);
            Assert.That(_device.Commands, Is.EqualTo("03 03 "), "second command started at the first's end");
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));
            Tick(1000);
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1));
        }

        [Test]
        public void TIO_takes_a_queued_interruption_and_stores_its_CSW()
        {
            Put32(72, 0x00000100);
            Put32(0x100, 0x03000200);
            Put32(0x104, 0x20000001);
            _channels.StartIo(0x00C, false);
            Settle();
            Assert.That(_channels.TestIo(0x00C, false), Is.EqualTo(1));
            Assert.That(ReadCsw(), Is.EqualTo(0x00000108_0C000001ul));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));
        }

        private long _now;

        /// <summary>Move machine time on and give the channels one scheduler tick.</summary>
        private void Tick(long nanoseconds)
        {
            _now += nanoseconds;
            _channels.Clock(new SchedulerTick(_now, 0));
        }

        /// <summary>Enough ticks for a short chain of zero-time commands to finish.</summary>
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
