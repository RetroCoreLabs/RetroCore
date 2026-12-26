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
    /// Channel end now and device end later, command chaining on that device end, the
    /// status-modifier skip in a search loop, and a channel that does not retry commands
    /// (GA22-7000-4 pages 189, 205, 213-214, 220, 222, 224, 229, 235).
    /// </summary>
    [TestFixture]
    public sealed class S370ChannelDeviceEndTests
    {
        private const uint Storage = 64 * 1024;
        private const S370UnitStatus Ce = S370UnitStatus.ChannelEnd;
        private const S370UnitStatus De = S370UnitStatus.DeviceEnd;
        private const S370UnitStatus Sm = S370UnitStatus.StatusModifier;
        private const ushort Dev = 0x00C;
        private const ushort Disk = 0x00D;

        private byte[] _mem = null!;
        private S370ChannelSubsystem _channels = null!;
        private StandInDevice _dev = null!;
        private SearchDevice _disk = null!;
        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _mem = new byte[Storage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, Storage - 1, _mem, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, Storage);
            _channels = new S370ChannelSubsystem(bus, cpu);
            _channels.InstallChannel(0);
            _dev = new StandInDevice();
            _disk = new SearchDevice();
            _channels.Attach(Dev, _dev);
            _channels.Attach(Disk, _disk);
        }

        // ------------------------------------------ channel end now, device end later

        [Test]
        public void Immediate_channel_end_with_chaining_waits_for_device_end_then_chains()
        {
            // A 3270 Select (immediate, channel end only) chained to a no-op: page 222 "neither
            // START I/O nor START I/O FAST RELEASE causes the immediate storing of CSW status";
            // page 214: chaining happens on the device end that follows.
            Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001);
            _dev.Initial = Ce;
            _dev.InitialOnce = true;
            Fill(64, 0xEE, 8);
            Assert.That(_channels.StartIo(Dev, false), Is.EqualTo(0));
            Assert.That(ReadCsw(), Is.EqualTo(0xEEEEEEEE_EEEEEEEEul), "nothing stored");
            Settle();
            Assert.That(_channels.IsWorking(Dev), Is.True, "subchannel working until device end");
            Assert.That(_channels.TestIo(Dev, false), Is.EqualTo(2));
            Assert.That(_dev.LastCommand, Is.EqualTo(0x0B), "next command not offered yet");
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));

            _dev.Pending = De;
            _dev.Signals!.StatusPending();
            Assert.That(_dev.Pending, Is.EqualTo(S370UnitStatus.None), "accepted from the device");
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("03 "), "chained command ran on device end");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000110_0C000001ul));
        }

        [Test]
        public void Device_end_with_unit_check_ends_the_chain_without_channel_end()
        {
            // Page 235: unusual condition with device end -> CSW with current key, command
            // address and count and the device-end status, channel end not shown.
            Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001, key: 3);
            _dev.Initial = Ce;
            _dev.InitialOnce = true;
            Assert.That(_channels.StartIo(Dev, false), Is.EqualTo(0));
            _dev.Pending = De | S370UnitStatus.UnitCheck;
            _dev.Signals!.StatusPending();
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo(""), "chaining suppressed");
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x30000108_06000010ul));
            Assert.That(_channels.IsWorking(Dev), Is.False);
        }

        [Test]
        public void Data_operation_channel_end_then_device_end_chains()
        {
            // Page 189: "The device-end condition can occur concurrently with the channel-end
            // condition or later"; a write whose device end comes after the channel end.
            Program(0x100, 0x01000200, 0x40000002, 0x03000200, 0x20000001);
            _dev.WantOut = 2;
            _dev.Ending = Ce;
            _dev.EndingOnce = true;
            Assert.That(_channels.StartIo(Dev, false), Is.EqualTo(0));
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("01 "));
            Assert.That(_channels.IsWorking(Dev), Is.True);
            _dev.Pending = De;
            _dev.Signals!.StatusPending();
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("01 03 "));
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000110_0C000001ul));
        }

        [Test]
        public void Channel_end_without_chaining_interrupts_then_device_end_interrupts_alone()
        {
            // Page 224: "The device-end signal subsequently is processed as an interruption
            // condition"; page 235: zero key, address and count.
            Program(0x100, 0x01000200, 0x00000002, key: 2);
            _dev.WantOut = 2;
            _dev.Ending = Ce;
            _channels.StartIo(Dev, false);
            Settle();
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x20000108_08000000ul));
            _dev.Pending = De;
            _dev.Signals!.StatusPending();
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000000_04000000ul));
        }

        [Test]
        public void Halt_while_waiting_for_device_end_suppresses_chaining()
        {
            // Page 224: chaining suppressed at once, the subchannel works until the device's
            // next status.
            Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001);
            _dev.Initial = Ce;
            _dev.InitialOnce = true;
            _channels.StartIo(Dev, false);
            Assert.That(_channels.HaltIo(Dev, false), Is.EqualTo(1));
            Assert.That(_channels.IsWorking(Dev), Is.True);
            _dev.Pending = De;
            _dev.Signals!.StatusPending();
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo(""));
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000108_04000010ul));
        }

        [Test]
        public void EndOperation_while_waiting_for_device_end_throws()
        {
            Program(0x100, 0x0B000200, 0x40000010, 0x03000200, 0x20000001);
            _dev.Initial = Ce;
            _dev.InitialOnce = true;
            _channels.StartIo(Dev, false);
            Assert.Throws<InvalidOperationException>(() => _dev.Signals!.EndOperation(De));
        }

        // --------------------------------------------------- search loop, status modifier

        [TestCase(false)]
        [TestCase(true)]
        public void Search_loop_reads_after_the_third_search_matches(bool deviceEndLater)
        {
            // SEARCH ID EQUAL / TIC *-8 / READ DATA. Pages 214 and 229: device end with status
            // modifier and command chaining fetches the CCW 16 higher; without it the next CCW
            // (the TIC) sends the channel back to the search.
            Program(0x100, 0x31000200, 0x40000005, 0x08000100, 0x00000000);
            Put32(0x110, 0x06000300);
            Put32(0x114, 0x00000004);
            _disk.MatchOn = 3;
            _disk.DeviceEndLater = deviceEndLater;
            Assert.That(_channels.StartIo(Disk, false), Is.EqualTo(0));
            for (int n = 0; n < 20 && _channels.IsWorking(Disk); n++)
            {
                Tick(1000);
                if (deviceEndLater) _disk.PresentDeviceEnd();
            }

            Assert.That(_disk.Commands, Is.EqualTo("31 31 31 06 "));
            Assert.That(_disk.SearchBytes, Is.EqualTo(15), "five search bytes each try");
            Assert.That(Get32(0x300), Is.EqualTo(0xD1D2D3D4u));
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out _, out ulong csw), Is.True);
            Assert.That(csw, Is.EqualTo(0x00000118_0C000000ul), "the read: CCW + 8, nothing left");
        }

        [Test]
        public void Status_modifier_without_command_chaining_goes_to_the_CSW()
        {
            // Page 229: "If the I/O device signals the status modifier condition at a time when
            // no command chaining is specified ... no action is taken in the channel, and the
            // status modifier bit is placed in the CSW."
            Program(0x100, 0x31000200, 0x00000005);
            _disk.MatchOn = 1;
            _channels.StartIo(Disk, false);
            Settle();
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000108_4C000000ul));
        }

        // ------------------------------------------------------------- command retry

        [Test]
        public void Command_retry_request_is_not_performed_and_reaches_the_program()
        {
            // Page 220: "When the channel is not capable of performing command retry ... the
            // retry is suppressed, and an interruption condition is generated. The CSW will
            // contain the channel-end, unit-check, and status-modifier status indications,
            // along with any other appropriate status." These channels do not retry.
            Program(0x100, 0x01000200, 0x40000002, 0x03000200, 0x20000001);
            _dev.WantOut = 2;
            _dev.Ending = Ce | De | Sm | S370UnitStatus.UnitCheck;
            _channels.StartIo(Dev, false);
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("01 "), "neither retried nor chained");
            _channels.TryTakeInterruption(0x80000000u, out _, out ulong csw);
            Assert.That(csw, Is.EqualTo(0x00000108_4E000000ul));
        }

        // ------------------------------------------------------------------- helpers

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

        /// <summary>
        /// A stand-in disk: SEARCH ID EQUAL (0x31) takes five bytes and matches on the
        /// <see cref="MatchOn"/>-th try (status modifier with device end); READ DATA (0x06) gives
        /// four bytes. With <see cref="DeviceEndLater"/> the search gives channel end alone and
        /// the device end (with status modifier on a match) comes from <see cref="PresentDeviceEnd"/>.
        /// </summary>
        private sealed class SearchDevice : IS370Device, IS370SignalingDevice
        {
            private IS370DeviceSignals? _signals;
            private S370UnitStatus _held;
            private int _tries;

            public ushort DeviceType => 0x9998;

            public S370UnitStatus PendingStatus { get; private set; }

            public bool Busy => false;

            public int MatchOn { get; set; }

            public bool DeviceEndLater { get; set; }

            public string Commands { get; private set; } = "";

            public int SearchBytes { get; private set; }

            public void ClearPendingStatus() => PendingStatus = S370UnitStatus.None;

            public S370UnitStatus Select(byte command) => S370UnitStatus.None;

            public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
            {
                nanoseconds = 0;
                Commands += command.ToString("X2") + " ";
                if (command == 0x06)
                {
                    for (int i = 0; i < 4 && data.TryPutByte((byte)(0xD1 + i)); i++)
                    {
                    }

                    return Ce | De;
                }

                for (int i = 0; i < 5 && data.TryTakeByte(out _); i++) SearchBytes++;
                _tries++;
                S370UnitStatus deviceEnd = _tries == MatchOn ? De | Sm : De;
                if (!DeviceEndLater) return Ce | deviceEnd;
                _held = deviceEnd;
                return Ce;
            }

            /// <summary>Present the held device end, as the device does when it finishes.</summary>
            public void PresentDeviceEnd()
            {
                if (_held == S370UnitStatus.None) return;
                PendingStatus = _held;
                _held = S370UnitStatus.None;
                _signals!.StatusPending();
            }

            public void Connect(IS370DeviceSignals signals) => _signals = signals;
        }
    }
}
