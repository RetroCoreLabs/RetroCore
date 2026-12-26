//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Ctc.Tests
{
    /// <summary>
    /// Two machines, each with main storage, a CPU and the real channel subsystem, joined by one
    /// channel-to-channel adapter over a loopback TCP link: X at 0x610 listens on a free port,
    /// Y at 0x611 connects to it.
    /// </summary>
    internal sealed class CtcTestRig : IDisposable
    {
        public const byte CC = 0x40;
        public const byte SLI = 0x20;

        public CtcTestRig()
            : this(false)
        {
        }

        /// <summary>
        /// The rig; with <paramref name="highSpeed"/> the adapter is plugwired for high-speed data
        /// mode and both machines have block multiplexer channels with block multiplexing on
        /// (control register 0 bit 0), as GA22-6983-0 page 6 requires for that mode.
        /// </summary>
        public CtcTestRig(bool highSpeed)
            : this(highSpeed, true)
        {
        }

        /// <summary>
        /// The rig; with <paramref name="attachY"/> false the Y adapter is not attached to Y's
        /// channel, so a test can drive it as the channel would, step by step.
        /// </summary>
        public CtcTestRig(bool highSpeed, bool attachY)
        {
            S370ChannelType type = highSpeed ? S370ChannelType.BlockMultiplexer : S370ChannelType.ByteMultiplexer;
            X = new Machine(0x610, new CtcSettings { Side = CtcSide.X, ListenPort = 0, HighSpeedDataMode = highSpeed }, type);
            X.Adapter.Start();
            Y = new Machine(0x611, new CtcSettings { Side = CtcSide.Y, ConnectHost = "127.0.0.1", ConnectPort = X.Adapter.ListenPort, ConnectRetryMilliseconds = 20 }, type, attachY);
            Y.Adapter.Start();
            Stopwatch wait = Stopwatch.StartNew();
            while (!(X.Adapter.LinkUp && Y.Adapter.LinkUp))
            {
                if (wait.ElapsedMilliseconds > 5000) throw new TimeoutException("the CTC link did not come up");
                Thread.Sleep(1);
            }
        }

        public Machine X { get; }

        public Machine Y { get; }

        public long Now { get; private set; }

        public void Dispose()
        {
            Y.Adapter.Dispose();
            X.Adapter.Dispose();
        }

        /// <summary>Tick both machines until <paramref name="m"/> has an interruption; return its CSW.</summary>
        public ulong WaitInterruption(Machine m, int timeoutMs = 5000)
        {
            Stopwatch wait = Stopwatch.StartNew();
            while (true)
            {
                Tick();
                if (m.Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    if (addr != m.Address) throw new InvalidOperationException("interruption from " + addr.ToString("X3"));
                    return csw;
                }

                if (wait.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("no interruption at " + m.Address.ToString("X3"));

                // The other machine's messages come over TCP in real time.
                Thread.Sleep(0);
            }
        }

        /// <summary>Tick both machines for a while; true when <paramref name="m"/> got no interruption.</summary>
        public bool NoInterruption(Machine m, int forMs = 100)
        {
            Stopwatch wait = Stopwatch.StartNew();
            while (wait.ElapsedMilliseconds < forMs)
            {
                Tick();
                if (m.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _)) return false;
                Thread.Sleep(1);
            }

            return true;
        }

        /// <summary>Tick both machines until <paramref name="condition"/> holds.</summary>
        public void TickUntil(Func<bool> condition, string what, int timeoutMs = 5000)
        {
            Stopwatch wait = Stopwatch.StartNew();
            while (!condition())
            {
                if (wait.ElapsedMilliseconds > timeoutMs) throw new TimeoutException(what);
                Tick();
                Thread.Sleep(1);
            }
        }

        /// <summary>Tick both machines for a while without taking any interruption.</summary>
        public void TickFor(int ms)
        {
            Stopwatch wait = Stopwatch.StartNew();
            while (wait.ElapsedMilliseconds < ms)
            {
                Tick();
                Thread.Sleep(1);
            }
        }

        public void Tick()
        {
            Now += 10_000;
            SchedulerTick tick = new SchedulerTick(Now, 0);
            X.Adapter.Clock(tick);
            X.Channels.Clock(tick);
            Y.Adapter.Clock(tick);
            Y.Channels.Clock(tick);
        }

        public static byte Status(ulong csw) => (byte)(csw >> 24);

        public static byte ChannelStatus(ulong csw) => (byte)(csw >> 16);

        public static ushort Count(ulong csw) => (ushort)csw;

        /// <summary>One machine: storage, CPU, channel subsystem, one adapter side.</summary>
        internal sealed class Machine
        {
            private const uint StorageSize = 64 * 1024;

            public Machine(ushort address, CtcSettings settings, S370ChannelType type, bool attach = true)
            {
                Address = address;
                Memory = new byte[StorageSize];
                SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageSize - 1, Memory, "main storage").Build();
                S370Cpu cpu = new S370Cpu(bus, S370Model.System370, StorageSize);
                if (type == S370ChannelType.BlockMultiplexer)
                {
                    // Block multiplexing on (GA22-7000-4 page 188, control register 0 bit 0).
                    cpu.Registers.SetControl(0, cpu.Registers.GetControl(0) | 0x80000000u);
                }

                Channels = new S370ChannelSubsystem(bus, cpu);
                Channels.InstallChannel(address >> 8, type);
                Adapter = new S370CtcAdapter(settings);
                if (attach) Channels.Attach(address, Adapter);
            }

            public ushort Address { get; }

            public byte[] Memory { get; }

            public S370ChannelSubsystem Channels { get; }

            public S370CtcAdapter Adapter { get; }

            /// <summary>One CCW at 0x100, START I/O; returns the condition code.</summary>
            public int Start(byte command, uint data, byte flags, ushort count)
            {
                Put32(0x100, ((uint)command << 24) | data);
                Put32(0x104, ((uint)flags << 24) | count);
                Put32(72, 0x100);
                return Channels.StartIo(Address, false);
            }

            public void Bytes(uint a, params byte[] v) => Array.Copy(v, 0, Memory, a, v.Length);

            public byte[] Slice(uint a, int n)
            {
                byte[] r = new byte[n];
                Array.Copy(Memory, a, r, 0, n);
                return r;
            }

            public ulong Csw()
            {
                ulong v = 0;
                for (int i = 0; i < 8; i++) v = (v << 8) | Memory[64 + i];
                return v;
            }

            private void Put32(uint a, uint v)
            {
                Memory[a] = (byte)(v >> 24);
                Memory[a + 1] = (byte)(v >> 16);
                Memory[a + 2] = (byte)(v >> 8);
                Memory[a + 3] = (byte)v;
            }
        }
    }
}
