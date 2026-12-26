//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Ctc.Tests
{
    /// <summary>
    /// The adapter's use of the channel package's optional device interfaces: TEST I/O status,
    /// selection while holding status, not operational, the command-chaining indication and the
    /// channel type (GA22-6983-0).
    /// </summary>
    [TestFixture]
    public sealed class S370CtcChannelFeatureTests
    {
        private const byte Attention = 0x80;
        private const byte ChannelEnd = 0x08;
        private const byte DeviceEnd = 0x04;

        [Test]
        public void Test_io_gives_attention_until_the_commands_match()
        {
            // Page 10 "Test I/O" item 3; page 13 "Attention".
            using CtcTestRig rig = new CtcTestRig();
            CtcTestRig.Machine x = rig.X;
            CtcTestRig.Machine y = rig.Y;
            x.Bytes(0x200, 0x11, 0x22);
            Assert.That(x.Start(0x01, 0x200, 0, 2), Is.EqualTo(0));
            Assert.That(CtcTestRig.Status(rig.WaitInterruption(y)), Is.EqualTo(Attention));
            Assert.That(y.Channels.TestIo(y.Address, false), Is.EqualTo(1));
            Assert.That(CtcTestRig.Status(y.Csw()), Is.EqualTo(Attention));
            Assert.That(y.Channels.TestIo(y.Address, false), Is.EqualTo(1), "any subsequent test I/O");
            Assert.That(rig.NoInterruption(y, 50), Is.True, "not an interruption condition");
            Assert.That(y.Start(0x02, 0x400, CtcTestRig.SLI, 2), Is.EqualTo(0));
            rig.WaitInterruption(y);
            rig.WaitInterruption(x);
            Assert.That(y.Channels.TestIo(y.Address, false), Is.EqualTo(0), "matched: the adapter is idle");
        }

        [Test]
        public void Y_is_not_operational_when_the_x_machine_is_gone()
        {
            // Page 5: "When channel X power is off, the adapter is disabled".
            using CtcTestRig rig = new CtcTestRig();
            CtcTestRig.Machine y = rig.Y;
            rig.X.Adapter.Dispose();
            rig.TickUntil(() => !y.Adapter.LinkUp, "Y did not see the link go");
            Assert.That(y.Start(0x03, 0x200, 0, 1), Is.EqualTo(3));
            Assert.That(y.Channels.TestIo(y.Address, false), Is.EqualTo(3));
        }

        [Test]
        public void Compatibility_mode_a_matching_command_proceeds_while_the_attention_is_held()
        {
            // Page 11 item 1; page 12 "A Read-Write Match is Always Performed". Y is driven as its
            // channel would drive it while the attention is still at the device.
            using CtcTestRig rig = new CtcTestRig(false, false);
            CtcTestRig.Machine x = rig.X;
            S370CtcAdapter y = rig.Y.Adapter;
            FakeSignals signals = new FakeSignals();
            y.Connect(signals);
            x.Bytes(0x200, 0x11, 0x22);
            Assert.That(x.Start(0x01, 0x200, 0, 2), Is.EqualTo(0));
            rig.TickUntil(() => y.PendingStatus == S370UnitStatus.Attention, "no attention at Y");
            Assert.That(y.SelectsWithPendingStatus(0x14), Is.False, "sense: busy and attention from the channel");
            Assert.That(y.SelectsWithPendingStatus(0x02), Is.True);
            Assert.That(y.Select(0x02), Is.EqualTo(S370UnitStatus.None), "match: zero initial status");
            CollectPath path = new CollectPath(2);
            y.Execute(0x02, path, out _);
            rig.TickUntil(() => signals.Ended, "Y's read did not end");
            Assert.That(path.Got, Is.EqualTo("11 22 "));
            Assert.That(y.PendingStatus, Is.EqualTo(S370UnitStatus.None), "the attention was reset by the match");
            Assert.That(CtcTestRig.Status(rig.WaitInterruption(x)), Is.EqualTo(ChannelEnd | DeviceEnd));
        }

        [Test]
        public void Extended_mode_a_matching_command_gets_the_held_attention_first()
        {
            // Page 11 item 2.
            using CtcTestRig rig = new CtcTestRig(false, false);
            CtcTestRig.Machine x = rig.X;
            S370CtcAdapter y = rig.Y.Adapter;
            y.Connect(new FakeSignals());
            Assert.That(x.Start(0xC3, 0x200, 0, 1), Is.EqualTo(1), "disable compatibility");
            Assert.That(x.Start(0x01, 0x200, 0, 2), Is.EqualTo(0));
            rig.TickUntil(() => y.PendingStatus == S370UnitStatus.Attention, "no attention at Y");
            Assert.That(y.SelectsWithPendingStatus(0x02), Is.True);
            Assert.That(y.Select(0x02), Is.EqualTo(S370UnitStatus.Busy | S370UnitStatus.Attention));
            Assert.That(y.PendingStatus, Is.EqualTo(S370UnitStatus.None), "given to the program with this answer");
        }

        [Test]
        public void The_indicator_waits_while_command_chaining_is_indicated()
        {
            // Page 11 condition 2 with GA22-6974-4 page 22: chaining indicated when status is taken.
            using CtcTestRig rig = new CtcTestRig();
            S370CtcAdapter x = rig.X.Adapter;
            x.SetInterfaceSwitch(false);
            rig.TickUntil(() => x.InterfaceDisabledIndicator, "the indicator did not light while idle");
            x.SetInterfaceSwitch(true);
            rig.Tick();
            Assert.That(x.Select(0x03), Is.EqualTo(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd));
            x.StatusTaken(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd, true);
            x.SetInterfaceSwitch(false);
            rig.TickFor(100);
            Assert.That(x.InterfaceDisabledIndicator, Is.False, "X is chaining commands");
            x.StatusTaken(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd, false);
            rig.TickUntil(() => x.InterfaceDisabledIndicator, "the indicator did not light after the chain");
        }

        [Test]
        public void High_speed_data_mode_needs_block_multiplexer_channels()
        {
            // Page 6.
            byte[] memory = new byte[4096];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, 4095, memory, "main storage").Build();
            S370ChannelSubsystem channels = new S370ChannelSubsystem(bus, new S370Cpu(bus, S370Model.System370, 4096));
            channels.InstallChannel(6);
            using S370CtcAdapter x = new S370CtcAdapter(new CtcSettings { Side = CtcSide.X, ListenPort = 0, HighSpeedDataMode = true });
            Assert.Throws<InvalidOperationException>(() => channels.Attach(0x610, x));

            CtcTestRig.Machine xm = new CtcTestRig.Machine(0x610, new CtcSettings { Side = CtcSide.X, ListenPort = 0, HighSpeedDataMode = true }, S370ChannelType.BlockMultiplexer);
            string? problem = null;
            xm.Adapter.Problem += m => problem = m;
            xm.Adapter.Start();
            CtcTestRig.Machine ym = new CtcTestRig.Machine(0x611, new CtcSettings { Side = CtcSide.Y, ConnectHost = "127.0.0.1", ConnectPort = xm.Adapter.ListenPort, ConnectRetryMilliseconds = 20 }, S370ChannelType.ByteMultiplexer);
            ym.Adapter.Start();
            try
            {
                Stopwatch wait = Stopwatch.StartNew();
                while (problem == null && wait.ElapsedMilliseconds < 5000)
                {
                    ym.Adapter.Clock(new RetroCore.Abstractions.Scheduling.SchedulerTick(0, 0));
                    Thread.Sleep(1);
                }

                Assert.That(problem, Does.Contain("block multiplexer"));
            }
            finally
            {
                ym.Adapter.Dispose();
                xm.Adapter.Dispose();
            }
        }

        /// <summary>Signals as the channel would give them, recorded.</summary>
        private sealed class FakeSignals : IS370DeviceSignals
        {
            public bool Ended { get; private set; }

            public void EndOperation(S370UnitStatus ending) => Ended = true;

            public void StatusPending()
            {
            }
        }

        /// <summary>A read data path taking a fixed number of bytes.</summary>
        private sealed class CollectPath : IS370DataPath
        {
            private int _left;

            public CollectPath(int count) => _left = count;

            public string Got { get; private set; } = "";

            public bool TryTakeByte(out byte value)
            {
                value = 0;
                return false;
            }

            public bool TryPutByte(byte value)
            {
                if (_left == 0) return false;
                _left--;
                Got += value.ToString("X2") + " ";
                return true;
            }
        }
    }
}
