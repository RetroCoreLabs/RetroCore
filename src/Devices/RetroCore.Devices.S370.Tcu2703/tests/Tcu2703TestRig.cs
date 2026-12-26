//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.CommLines;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Tcu2703.Tests
{
    /// <summary>The person at a test terminal: switched on or not, keys to press, what was printed.</summary>
    internal sealed class TestTerminalHost : ITerminalHost
    {
        private readonly Queue<int> _keys = new Queue<int>();

        public bool Connected { get; set; }

        public StringBuilder Printed { get; } = new StringBuilder();

        public int HangUps { get; private set; }

        public void Type(string text)
        {
            for (int i = 0; i < text.Length; i++) _keys.Enqueue(text[i]);
        }

        public void Press(int input) => _keys.Enqueue(input);

        public bool TryTake(out int input) => _keys.TryDequeue(out input);

        public void Print(ReadOnlySpan<byte> text) => Printed.Append(Encoding.UTF8.GetString(text));

        public void HangUp()
        {
            HangUps++;
            Connected = false;
        }
    }

    /// <summary>A host with the real channel subsystem on a byte multiplexer channel and one 2703 line set at 020.</summary>
    internal sealed class Tcu2703TestRig
    {
        public const ushort Address = 0x020;
        public const byte CE = 0x08;
        public const byte DE = 0x04;
        public const byte UC = 0x02;
        public const byte UE = 0x01;
        public const byte SM = 0x40;
        public const byte Sli = 0x20;

        /// <summary>One tick of the test's clock: 1 ms, shorter than a bit time at 110 (9.1 ms) and 134.5 bits a second (7.4 ms).</summary>
        public const long TickNanoseconds = 1_000_000;

        private const uint HostSize = 64 * 1024;

        public Tcu2703TestRig(Tcu2703LineKind kind, int lines = 1, bool switched = true, bool break2741 = true)
        {
            Memory = new byte[HostSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, HostSize - 1, Memory, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, HostSize);
            Channels = new S370ChannelSubsystem(bus, cpu);
            Channels.InstallChannel(0, S370ChannelType.ByteMultiplexer);
            Hosts = new TestTerminalHost[lines];
            Stations = new StartStopTerminalStation[lines];
            for (int i = 0; i < lines; i++)
            {
                Hosts[i] = new TestTerminalHost();
                IStartStopTerminal terminal = kind switch
                {
                    Tcu2703LineKind.Teletype => new Teletype33Terminal(Hosts[i]),
                    Tcu2703LineKind.Ibm2741Ebcd => new Ibm2741Terminal(Ibm2741CodeKind.Ebcd, Hosts[i]),
                    _ => new Ibm2741Terminal(Ibm2741CodeKind.Correspondence, Hosts[i]),
                };
                Stations[i] = new StartStopTerminalStation(terminal, Hosts[i]);
            }

            Tcu = new Ibm2703(new Tcu2703Group { Kind = kind, Lines = lines, Switched = switched, Break2741 = break2741 }, Stations);
            for (int i = 0; i < lines; i++) Channels.Attach((ushort)(Address + i), Tcu.Line(i));
        }

        /// <summary>A rig with a 2703 line set of the given settings and far ends of the caller's (a binary synchronous set).</summary>
        public Tcu2703TestRig(Tcu2703Group group, ILineStation?[] stations)
        {
            Memory = new byte[HostSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, HostSize - 1, Memory, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, HostSize);
            Channels = new S370ChannelSubsystem(bus, cpu);
            Channels.InstallChannel(0, S370ChannelType.ByteMultiplexer);
            Hosts = Array.Empty<TestTerminalHost>();
            Stations = Array.Empty<StartStopTerminalStation>();
            Tcu = new Ibm2703(group, stations);
            for (int i = 0; i < group.Lines; i++) Channels.Attach((ushort)(Address + i), Tcu.Line(i));
        }

        public byte[] Memory { get; }

        public S370ChannelSubsystem Channels { get; }

        public Ibm2703 Tcu { get; }

        public TestTerminalHost[] Hosts { get; }

        public StartStopTerminalStation[] Stations { get; }

        public TestTerminalHost Host => Hosts[0];

        public long Now { get; private set; }

        public static byte Unit(ulong csw) => (byte)(csw >> 24);

        public static int Residual(ulong csw) => (int)(csw & 0xFFFF);

        public void Tick(long nanoseconds = TickNanoseconds)
        {
            Now += nanoseconds;
            SchedulerTick tick = new SchedulerTick(Now, 0);
            Tcu.Clock(tick);
            Channels.Clock(tick);
        }

        /// <summary>Run machine time on.</summary>
        public void Run(long nanoseconds)
        {
            long end = Now + nanoseconds;
            while (Now < end) Tick();
        }

        public void Ccw(uint at, byte command, uint data, byte flags, ushort count)
        {
            Put32(at, ((uint)command << 24) | data);
            Put32(at + 4, ((uint)flags << 24) | count);
        }

        /// <summary>One CCW at 100, START I/O; the condition code.</summary>
        public int Start(byte command, uint data = 0x400, byte flags = Sli, ushort count = 1, int line = 0)
        {
            Ccw(0x100, command, data, flags, count);
            Put32(72, 0x100);
            return Channels.StartIo((ushort)(Address + line), false);
        }

        /// <summary>Put bytes at an address.</summary>
        public void Data(uint at, params byte[] bytes) => Array.Copy(bytes, 0, Memory, at, bytes.Length);

        /// <summary>The unit status in the stored CSW.</summary>
        public byte CswUnit => Memory[68];

        /// <summary>Run until an interruption, at most a time; its CSW, and the machine time it came.</summary>
        public ulong Interruption(long within = 60_000_000_000)
        {
            long end = Now + within;
            while (Now < end)
            {
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out ulong csw)) return csw;
                Tick();
            }

            throw new TimeoutException("no interruption");
        }

        /// <summary>No interruption for a time.</summary>
        public bool Quiet(long nanoseconds)
        {
            long end = Now + nanoseconds;
            while (Now < end)
            {
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _)) return false;
                Tick();
            }

            return true;
        }

        /// <summary>Sense: the sense byte.</summary>
        public byte Sense(int line = 0)
        {
            Memory[0x500] = 0xEE;
            if (Start(Tcu2703Commands.Sense, 0x500, Sli, 1, line) != 0) throw new InvalidOperationException("sense not started");
            ulong csw = Interruption();
            if (Unit(csw) != (CE | DE)) throw new InvalidOperationException("sense ended " + Unit(csw).ToString("X2"));
            return Memory[0x500];
        }

        /// <summary>Enable, the caller connected: ends at once.</summary>
        public void EnableConnected(int line = 0)
        {
            Hosts[line].Connected = true;
            Run(200_000_000);
            if (Start(Tcu2703Commands.Enable, line: line) != 0) throw new InvalidOperationException("enable not started");
            ulong csw = Interruption();
            if (Unit(csw) != (CE | DE)) throw new InvalidOperationException("enable ended " + Unit(csw).ToString("X2"));
        }

        private void Put32(uint at, uint value)
        {
            Memory[at] = (byte)(value >> 24);
            Memory[at + 1] = (byte)(value >> 16);
            Memory[at + 2] = (byte)(value >> 8);
            Memory[at + 3] = (byte)value;
        }
    }
}
