//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.IBM3705;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.CommLines;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>
    /// A host with the real channel subsystem and a 3705 at 0E0. The read-only storage holds small
    /// programs written for the tests from GC30-3004-6; it is not IBM's bootstrap.
    /// </summary>
    internal sealed class Comm3705TestRig
    {
        public const ushort Address = 0x0E0;
        public const byte CE = 0x08;
        public const byte DE = 0x04;
        public const byte UC = 0x02;
        public const byte UE = 0x01;
        public const byte ChainData = 0x80;
        public const byte ChainCommand = 0x40;
        public const byte Sli = 0x20;

        private const uint HostSize = 256 * 1024;

        public Comm3705TestRig(byte[]? readOnlyStorage, Ibm3705Model model = Ibm3705Model.Ibm3705IIModelsEToH, uint storage = 128 * 1024, CommLineFile? lines = null)
        {
            Memory = new byte[HostSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, HostSize - 1, Memory, "main storage").Build();
            S370Cpu cpu = new S370Cpu(bus, S370Model.System370, HostSize);
            Channels = new S370ChannelSubsystem(bus, cpu);
            Channels.InstallChannel(0, S370ChannelType.ByteMultiplexer);
            Controller = new Ibm3705Controller(model, storage, readOnlyStorage, lines);
            Channels.Attach(Address, Controller.Adapter);
        }

        public byte[] Memory { get; }

        public S370ChannelSubsystem Channels { get; }

        public Ibm3705Controller Controller { get; }

        public Type2ChannelAdapter Adapter => Controller.Adapter;

        public long Now { get; private set; }

        /// <summary>A controller whose program ended its load and waits with every level masked; the test then plays the program.</summary>
        public static Comm3705TestRig Parked(Ibm3705Model model = Ibm3705Model.Ibm3705IIModelsEToH, uint storage = 128 * 1024, CommLineFile? lines = null)
        {
            // Level 1: the store it must begin with, LA 1,X'8000', OUT 1,X'77' (end the load), EXIT.
            byte[] ros = Image(0x10, 0x0082, 0xB920, 0x8000, Out(0x77), 0xB840);
            Comm3705TestRig rig = new Comm3705TestRig(ros, model, storage, lines);
            rig.Tick(1_000_000);
            rig.Output(0x57, 0x0008);
            return rig;
        }

        /// <summary>A 512-byte image with halfwords from an address on.</summary>
        public static byte[] Image(int address, params int[] halfwords)
        {
            byte[] image = new byte[Ibm3705Cpu.BootstrapSize];
            Put(image, address, halfwords);
            return image;
        }

        /// <summary>Put halfwords into bytes.</summary>
        public static void Put(byte[] bytes, int address, params int[] halfwords)
        {
            for (int i = 0; i < halfwords.Length; i++)
            {
                bytes[address + (2 * i)] = (byte)(halfwords[i] >> 8);
                bytes[address + (2 * i) + 1] = (byte)halfwords[i];
            }
        }

        /// <summary>OUT 1,external.</summary>
        public static int Out(int external) => 0x0104 | ((external & 0x70) << 8) | ((external & 0xF) << 4);

        /// <summary>IN 3,external.</summary>
        public static int In(int external) => 0x030C | ((external & 0x70) << 8) | ((external & 0xF) << 4);

        public void Tick(long nanoseconds = 10_000)
        {
            Now += nanoseconds;
            SchedulerTick tick = new SchedulerTick(Now, 0);
            Controller.Clock(tick);
            Channels.Clock(tick);
        }

        /// <summary>The machine's time begins again, as at a system reset.</summary>
        public void RestartTime() => Now = 0;

        public void Ticks(int count)
        {
            for (int i = 0; i < count; i++) Tick();
        }

        /// <summary>Put a CCW.</summary>
        public void Ccw(uint at, byte command, uint data, byte flags, ushort count)
        {
            Put32(at, ((uint)command << 24) | data);
            Put32(at + 4, ((uint)flags << 24) | count);
        }

        /// <summary>START I/O at 100.</summary>
        public int Sio()
        {
            Put32(72, 0x100);
            return Channels.StartIo(Address, false);
        }

        /// <summary>One CCW, START I/O.</summary>
        public int Start(byte command, uint data = 0x400, byte flags = Sli, ushort count = 1)
        {
            Ccw(0x100, command, data, flags, count);
            return Sio();
        }

        /// <summary>The unit status in the stored CSW.</summary>
        public byte CswUnit => Memory[68];

        /// <summary>Tick until an interruption; its CSW.</summary>
        public ulong Interruption()
        {
            for (int i = 0; i < 2000; i++)
            {
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort address, out ulong csw))
                {
                    if (address != Address) throw new InvalidOperationException("interruption from " + address.ToString("X3"));
                    return csw;
                }

                Tick();
            }

            throw new TimeoutException("no interruption");
        }

        public bool NoInterruption()
        {
            for (int i = 0; i < 50; i++)
            {
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _)) return false;
                Tick();
            }

            return true;
        }

        public static byte Unit(ulong csw) => (byte)(csw >> 24);

        public static int Residual(ulong csw) => (int)(csw & 0xFFFF);

        /// <summary>The 3705's program as the test plays it.</summary>
        public void Output(int register, int value)
        {
            if (!Adapter.TryOutput(register, (ushort)value)) throw new InvalidOperationException("output not recognized");
        }

        public int Input(int register)
        {
            if (!Adapter.TryInput(register, out ushort value)) throw new InvalidOperationException("input not recognized");
            return value;
        }

        public bool Level3 => Controller.Cpu.Registers.State.Requests77 == 0x0008;

        public bool Level1 => Controller.Cpu.Registers.State.Requests76 == 0x0400;

        /// <summary>Reset level 3, CA-1 selected.</summary>
        public void ResetLevel3(int more = 0) => Output(0x57, 0x0018 | more);

        /// <summary>Ask for level 3 as a program does to get at the registers, and take the request.</summary>
        public void Request()
        {
            Output(0x57, 0x0088);
            if (!Level3) throw new InvalidOperationException("no level 3 request");
        }

        /// <summary>Put control words of models A to H at 800 in the 3705 and make the register valid.</summary>
        public void SetControlWords(bool inbound, params uint[] words)
        {
            for (int i = 0; i < words.Length; i++) Put(Controller.Storage, 0x800 + (4 * i), (int)(words[i] >> 16), (int)(words[i] & 0xFFFF));
            if (!Level3 && !Level1) Request();
            Output(inbound ? 0x50 : 0x51, 0x800);
            Output(0x55, inbound ? 0x2000 : 0x1000);
            ResetLevel3();
        }

        /// <summary>A control word of models A to H.</summary>
        public static uint Word(int kind, bool zeroCountOverride, bool chain, int count, uint address)
            => ((uint)kind << 30) | (zeroCountOverride ? 0x20000000u : 0) | (chain ? 0x10000000u : 0) | ((uint)count << 18) | address;

        private void Put32(uint a, uint v) => Put(Memory, (int)a, (int)(v >> 16), (int)(v & 0xFFFF));
    }
}
