//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Buses.S370Channel.Tests
{
    /// <summary>
    /// The IPL I/O operation (GA22-7000-4 "Initial Program Loading", pages 54-55) and I/O
    /// system reset reaching the devices (page 195).
    /// </summary>
    [TestFixture]
    public sealed class S370ChannelIplTests
    {
        private const uint Storage = 64 * 1024;
        private const S370UnitStatus Ce = S370UnitStatus.ChannelEnd;
        private const S370UnitStatus De = S370UnitStatus.DeviceEnd;
        private const S370UnitStatus CeDe = Ce | De;
        private const ushort Dev = 0x00C;

        /// <summary>The implied read reaches the device 1 ms after the reset (GA22-6974-4 page 20).</summary>
        private const long IplDelay = 1_000_000;

        private byte[] _mem = null!;
        private S370ChannelSubsystem _channels = null!;
        private IplDevice _dev = null!;
        private S370Cpu _cpu = null!;
        private long _now;
        private int _endedCount;
        private bool _completed;
        private S370UnitStatus _unit;
        private S370ChannelStatus _channel;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _endedCount = 0;
            _mem = new byte[Storage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, Storage - 1, _mem, "main storage").Build();
            _cpu = new S370Cpu(bus, S370Model.System370, Storage);
            _channels = new S370ChannelSubsystem(bus, _cpu);
            _cpu.Channels = _channels;
            _channels.InstallChannel(0);
            _dev = new IplDevice();
            _channels.Attach(Dev, _dev);
        }

        // ------------------------------------------------------------------ the IPL chain

        [Test]
        public void The_implied_ccw_reads_24_bytes_to_0_and_chaining_goes_on_at_8()
        {
            // IPL record: PSW, CCW at 8 = read (02) 4 bytes into 0x300 with SLI, CCW at 16 unused.
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x20000004));
            _dev.Records.Enqueue(new byte[] { 1, 2, 3, 4 });

            Assert.That(_channels.StartInitialProgramLoad(Dev, Ended), Is.EqualTo(0));
            Settle();

            Assert.That(_dev.Commands, Is.EqualTo("02 02 "), "the implied read, then the CCW at 8");
            Assert.That(_endedCount, Is.EqualTo(1));
            Assert.That(_completed, Is.True);
            Assert.That(_unit, Is.EqualTo(CeDe));
            Assert.That(_channel, Is.EqualTo(S370ChannelStatus.None));
            Assert.That(_mem[8], Is.EqualTo((byte)0x02), "the 24 bytes landed at 0");
            Assert.That(_mem[0x300], Is.EqualTo((byte)1));
            Assert.That(_mem[0x303], Is.EqualTo((byte)4));
        }

        [Test]
        public void The_implied_read_goes_to_the_device_1_ms_after_the_reset()
        {
            _dev.Records.Enqueue(IplRecord(0, 0));
            _channels.StartInitialProgramLoad(Dev, Ended);
            Tick(IplDelay - 1);
            Assert.That(_dev.Commands, Is.EqualTo(string.Empty), "not sooner than 1 ms (GA22-6974-4 page 20)");
            Tick(1);
            Assert.That(_dev.Commands, Is.EqualTo("02 "));
        }

        [Test]
        public void The_implied_ccw_ends_the_chain_when_the_record_holds_no_chaining()
        {
            // The implied CCW chains commands; the CCW at 8 has no command code (00) -> program
            // check, so the record must hold a real CCW. Here CCW 8 is a no-op control (03) with
            // count 1, SLI and no chaining: the chain ends at its channel end.
            _dev.Records.Enqueue(IplRecord(0x03000000, 0x20000001));
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("02 03 "));
            Assert.That(_completed, Is.True);
        }

        [Test]
        public void Status_modifier_sends_chaining_to_the_ccw_at_16()
        {
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x20000004, 0x02000400, 0x20000002));
            _dev.Records.Enqueue(new byte[] { 9, 9 });
            _dev.Endings.Enqueue(CeDe | S370UnitStatus.StatusModifier);
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_mem[0x400], Is.EqualTo((byte)9), "the CCW at 16 ran");
            Assert.That(_mem[0x300], Is.EqualTo((byte)0), "the CCW at 8 was skipped");
            Assert.That(_completed, Is.True);
        }

        [Test]
        public void No_interruption_condition_comes_at_the_channel_end_of_the_last_operation()
        {
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x20000004));
            _dev.Records.Enqueue(new byte[] { 1, 2, 3, 4 });
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_completed, Is.True);
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "page 55: no I/O interruption condition");
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));
            Assert.That(_channels.IsWorking(Dev), Is.False);
        }

        [Test]
        public void A_device_end_given_after_the_channel_end_is_an_interruption_condition()
        {
            // Page 55: "If the device-end status for the IPL operation is provided separately
            // after channel-end status, it causes an I/O interruption condition to be generated."
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x20000004));
            _dev.Records.Enqueue(new byte[] { 1, 2, 3, 4 });
            _dev.Endings.Enqueue(CeDe);
            _dev.Endings.Enqueue(Ce);
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_completed, Is.True, "the load completes at channel end");
            Assert.That(_unit, Is.EqualTo(Ce));
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False);

            _dev.Pending = De;
            _dev.Signals!.StatusPending();
            Assert.That(_channels.TryTakeInterruption(0x80000000u, out ushort address, out ulong csw), Is.True);
            Assert.That(address, Is.EqualTo(Dev));
            Assert.That(csw, Is.EqualTo(0x00000000_04000000ul), "unit status device end only");
        }

        [Test]
        public void PCI_flags_in_the_ipl_ccws_are_ignored()
        {
            // CCW at 8 with PCI (flag 0x08) and SLI: page 54, "with the exception that the PCI
            // flag is ignored".
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x28000004));
            _dev.Records.Enqueue(new byte[] { 1, 2, 3, 4 });
            _dev.Hold = true;
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("02 02 "));
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "no PCI interruption while the CCW runs");
            _dev.Release();
            Settle();
            Assert.That(_completed, Is.True);
            Assert.That(_channel, Is.EqualTo(S370ChannelStatus.None), "no PCI bit either");
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False);
        }

        [Test]
        public void Unit_check_ends_the_load_as_not_completed_without_an_interruption()
        {
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x20000004));
            _dev.Endings.Enqueue(CeDe | S370UnitStatus.UnitCheck);
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_dev.Commands, Is.EqualTo("02 "), "unit check stops chaining");
            Assert.That(_endedCount, Is.EqualTo(1));
            Assert.That(_completed, Is.False, "page 55: a condition other than CE, DE or SM");
            Assert.That(_unit, Is.EqualTo(CeDe | S370UnitStatus.UnitCheck));
            Assert.That(_channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False);
        }

        [Test]
        public void Incorrect_length_on_a_later_ccw_without_sli_ends_the_load_as_not_completed()
        {
            // CCW at 8: read 2 bytes, no SLI; the device offers 4.
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x00000002));
            _dev.Records.Enqueue(new byte[] { 1, 2, 3, 4 });
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_completed, Is.False);
            Assert.That(_channel, Is.EqualTo(S370ChannelStatus.IncorrectLength));
        }

        [Test]
        public void A_device_holding_status_at_the_implied_read_ends_the_load_with_busy()
        {
            // As START I/O, condition 4: busy plus the status. A device without a reset entry
            // keeps it; here the status arrives after the reset, before the read goes out.
            _dev.Records.Enqueue(IplRecord(0, 0));
            _channels.StartInitialProgramLoad(Dev, Ended);
            _dev.Pending = S370UnitStatus.Attention;
            Settle();
            Assert.That(_completed, Is.False);
            Assert.That(_unit, Is.EqualTo(S370UnitStatus.Busy | S370UnitStatus.Attention));
            Assert.That(_dev.Commands, Is.EqualTo(string.Empty));
        }

        [Test]
        public void An_address_with_no_device_is_not_operational()
        {
            Assert.That(_channels.StartInitialProgramLoad(0x0C1, Ended), Is.EqualTo(3));
            Assert.That(_channels.StartInitialProgramLoad(0x5C0, Ended), Is.EqualTo(3), "channel not installed");
            Settle();
            Assert.That(_endedCount, Is.EqualTo(0));
        }

        // ------------------------------------------------------------------ I/O system reset

        [Test]
        public void IO_system_reset_signals_system_reset_to_every_resettable_device()
        {
            IplDevice second = new IplDevice();
            _channels.Attach(0x00D, second);
            _channels.IoSystemReset();
            Assert.That(_dev.Resets, Is.EqualTo(1));
            Assert.That(second.Resets, Is.EqualTo(1));
        }

        [Test]
        public void IO_system_reset_clears_interruption_conditions_and_drops_a_running_ipl()
        {
            _dev.Records.Enqueue(IplRecord(0x02000300, 0x20000004));
            _dev.Records.Enqueue(new byte[] { 1, 2, 3, 4 });
            _dev.Hold = true;
            _channels.StartInitialProgramLoad(Dev, Ended);
            Settle();
            Assert.That(_channels.IsWorking(Dev), Is.True);

            _channels.IoSystemReset();
            Assert.That(_channels.IsWorking(Dev), Is.False, "subchannel available (page 195)");
            Settle();
            Assert.That(_endedCount, Is.EqualTo(0), "the IPL was dropped");
        }

        [Test]
        public void IO_system_reset_clears_the_status_and_drops_the_ending_of_a_device_without_a_reset_entry()
        {
            // Page 195: status and interruption conditions reset, subchannels available.
            StandInDevice plain = new StandInDevice();
            _channels.Attach(0x00E, plain);
            plain.Pending = S370UnitStatus.Attention;
            plain.Signals!.StatusPending();
            _channels.IoSystemReset();
            Assert.That(plain.Pending, Is.EqualTo(S370UnitStatus.None));
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));

            Put(_mem, 72, 0x500);
            Put(_mem, 0x500, 0x02000300);
            Put(_mem, 0x504, 0x20000004);
            plain.EndLater = true;
            Assert.That(_channels.StartIo(0x00E, false), Is.EqualTo(0));
            _channels.IoSystemReset();
            Assert.That(_channels.IsWorking(0x00E), Is.False);
            Assert.DoesNotThrow(() => plain.Signals!.EndOperation(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd), "belongs to an operation the reset ended");
            Assert.That(_channels.TestChannel(0), Is.EqualTo(0));
            Assert.That(_channels.StartIo(0x00E, false), Is.EqualTo(0));
            plain.Signals!.EndOperation(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd);
            Settle();
            Assert.That(_channels.TestChannel(0), Is.EqualTo(1), "the next operation ends as usual");
        }

        [Test]
        public void SIGP_program_reset_and_initial_program_reset_to_this_CPU_reset_the_channels()
        {
            // GA22-7000-4 page 51: program reset and initial program reset cause "I/O system
            // reset to be performed in all channels configured to the CPU"; SIGP orders 07
            // (program reset) and 08 (initial program reset) start them (page 97).
            byte[] orders = { 0x07, 0x08 };
            for (int n = 0; n < orders.Length; n++)
            {
                _dev.Pending = S370UnitStatus.Attention;
                _dev.Signals!.StatusPending();
                Assert.That(_channels.TestChannel(0), Is.EqualTo(1), "order " + orders[n].ToString("X2") + ": an interruption is queued");
                int before = _dev.Resets;

                // SIGP 1,3,order at 0x200, R3 = this CPU's address.
                _mem[0x200] = 0xAE;
                _mem[0x201] = 0x13;
                _mem[0x202] = 0x00;
                _mem[0x203] = orders[n];
                _cpu.Registers.SetGeneral(3, (uint)_cpu.CpuAddress);
                _cpu.Registers.Psw = 0x200;
                _cpu.Start();
                _cpu.ExecuteOne();
                Assert.That(_cpu.Stopped, Is.True, "the reset leaves the CPU stopped (page 51)");

                Assert.That(_dev.Resets, Is.EqualTo(before + 1), "order " + orders[n].ToString("X2") + ": system reset reached the device");
                Assert.That(_channels.TestChannel(0), Is.EqualTo(0), "order " + orders[n].ToString("X2") + ": the interruption condition was cleared");
            }
        }

        // ------------------------------------------------------------------ helpers

        private void Ended(ushort ioAddress, bool completed, S370UnitStatus unit, S370ChannelStatus channel)
        {
            Assert.That(ioAddress, Is.EqualTo(Dev));
            _endedCount++;
            _completed = completed;
            _unit = unit;
            _channel = channel;
        }

        /// <summary>A 24-byte IPL record: a PSW, then the CCWs at 8 and 16.</summary>
        private static byte[] IplRecord(uint ccw8a, uint ccw8b, uint ccw16a = 0, uint ccw16b = 0)
        {
            byte[] r = new byte[24];
            Put(r, 0, 0x00000000);
            Put(r, 4, 0x00000200);
            Put(r, 8, ccw8a);
            Put(r, 12, ccw8b);
            Put(r, 16, ccw16a);
            Put(r, 20, ccw16b);
            return r;
        }

        private static void Put(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        private void Tick(long nanoseconds)
        {
            _now += nanoseconds;
            _channels.Clock(new SchedulerTick(_now, 0));
        }

        private void Settle()
        {
            Tick(IplDelay);
            for (int n = 0; n < 16; n++) Tick(1000);
        }

        /// <summary>
        /// A stand-in IPL device: each read gives the next queued record; each operation ends
        /// with the next queued ending (channel end and device end when none is queued). With
        /// <see cref="Hold"/> the second operation waits for <see cref="Release"/>.
        /// </summary>
        private sealed class IplDevice : IS370Device, IS370SignalingDevice, IS370ResettableDevice
        {
            private S370UnitStatus _held;

            public Queue<byte[]> Records { get; } = new Queue<byte[]>();

            public Queue<S370UnitStatus> Endings { get; } = new Queue<S370UnitStatus>();

            public string Commands { get; private set; } = string.Empty;

            public S370UnitStatus Pending { get; set; }

            public bool Hold { get; set; }

            public int Resets { get; private set; }

            public IS370DeviceSignals? Signals { get; private set; }

            public ushort DeviceType => 0x9998;

            public S370UnitStatus PendingStatus => Pending;

            public bool Busy => false;

            public void ClearPendingStatus() => Pending = S370UnitStatus.None;

            public S370UnitStatus Select(byte command) => S370UnitStatus.None;

            public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
            {
                Commands += command.ToString("X2") + " ";
                if ((command & 3) == 2 && Records.Count > 0)
                {
                    byte[] r = Records.Dequeue();
                    for (int i = 0; i < r.Length && data.TryPutByte(r[i]); i++)
                    {
                    }
                }

                S370UnitStatus end = Endings.Count > 0 ? Endings.Dequeue() : CeDe;
                if (Hold && Commands.Length > 3)
                {
                    _held = end;
                    nanoseconds = IS370SignalingDevice.NoEndYet;
                    return S370UnitStatus.None;
                }

                nanoseconds = 0;
                return end;
            }

            public void Release()
            {
                Hold = false;
                Signals!.EndOperation(_held);
            }

            public void Connect(IS370DeviceSignals signals) => Signals = signals;

            public void SystemReset()
            {
                Resets++;
                Pending = S370UnitStatus.None;
            }
        }
    }
}
