//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// Main storage, a CPU, the real channel subsystem on channel 0 with a 2540 reader at 00C, the
    /// 2540 punch at 00D, a 1403-N1 at 00E, a 3211 at 00F, a 3505-B1 at 01C and a 3525-P3 at 01D, and a temporary folder under %TEMP%
    /// that is deleted afterwards.
    /// </summary>
    internal sealed class UnitRecordTestRig : IDisposable
    {
        public const ushort ReaderAddress = 0x00C;
        public const ushort PunchAddress = 0x00D;
        public const ushort Printer1403Address = 0x00E;
        public const ushort Printer3211Address = 0x00F;
        public const ushort Reader3505Address = 0x01C;
        public const ushort Punch3525Address = 0x01D;
        public const byte CC = 0x40;
        public const byte SLI = 0x20;

        public const byte ChannelEnd = 0x08;
        public const byte DeviceEnd = 0x04;
        public const byte UnitCheck = 0x02;
        public const byte UnitException = 0x01;

        private const uint StorageSize = 64 * 1024;

        public UnitRecordTestRig()
        {
            Folder = Path.Combine(Path.GetTempPath(), "retrocore-unitrecord-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            Memory = new byte[StorageSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageSize - 1, Memory, "main storage").Build();
            Cpu = new S370Cpu(bus, S370Model.System370, StorageSize);
            Channels = new S370ChannelSubsystem(bus, Cpu);
            Channels.InstallChannel(0);
            Reader = new S370CardReader2540(ReadClock);
            Punch = new S370CardPunch2540(ReadClock);
            Printer = new S370Printer1403(S370Printer1403Model.ModelN1, ReadClock);
            Printer3211 = new S370Printer3211(ReadClock);
            Reader3505 = new S370CardReader3505(S370CardReader3505Model.B1, ReadClock);
            Punch3525 = new S370CardPunch3525(S370CardPunch3525Model.P3, ReadClock);
            Printer.Output.KeepText = true;
            Printer3211.Output.KeepText = true;
            Channels.Attach(ReaderAddress, Reader);
            Channels.Attach(PunchAddress, Punch);
            Channels.Attach(Printer1403Address, Printer);
            Channels.Attach(Printer3211Address, Printer3211);
            Channels.Attach(Reader3505Address, Reader3505);
            Channels.Attach(Punch3525Address, Punch3525);
        }

        public byte[] Memory { get; }

        public S370Cpu Cpu { get; }

        public S370ChannelSubsystem Channels { get; }

        public S370CardReader2540 Reader { get; }

        public S370CardPunch2540 Punch { get; }

        public S370Printer1403 Printer { get; }

        public S370Printer3211 Printer3211 { get; }

        public S370CardReader3505 Reader3505 { get; }

        public S370CardPunch3525 Punch3525 { get; }

        public string Folder { get; }

        public long Now { get; private set; }

        public void Dispose()
        {
            Punch.Dispose();
            Printer.Dispose();
            Printer3211.Dispose();
            Punch3525.Dispose();
            Directory.Delete(Folder, true);
        }

        public void Ccw(uint at, byte command, uint data, byte flags, ushort count)
        {
            Put32(at, ((uint)command << 24) | (data & 0xFFFFFF));
            Put32(at + 4, ((uint)flags << 24) | count);
        }

        public void Put32(uint a, uint v)
        {
            Memory[a] = (byte)(v >> 24);
            Memory[a + 1] = (byte)(v >> 16);
            Memory[a + 2] = (byte)(v >> 8);
            Memory[a + 3] = (byte)v;
        }

        public void Bytes(uint a, params byte[] v) => Array.Copy(v, 0, Memory, a, v.Length);

        public byte[] Slice(uint a, int n)
        {
            byte[] r = new byte[n];
            Array.Copy(Memory, a, r, 0, n);
            return r;
        }

        /// <summary>
        /// START I/O on the program at <paramref name="program"/>; returns the CSW stored by
        /// START I/O (condition code 1) or the first interruption's CSW.
        /// </summary>
        public ulong Run(ushort address, uint program, long limitNs = 5_000_000_000)
        {
            Put32(72, program);
            int cc = Channels.StartIo(address, false);
            if (cc == 1)
            {
                return ReadCsw();
            }

            if (cc != 0)
            {
                throw new InvalidOperationException("START I/O gave condition code " + cc);
            }

            return WaitInterruption(address, limitNs);
        }

        /// <summary>
        /// Scheduler ticks of 10 us until an interruption from <paramref name="address"/>.
        /// </summary>
        public ulong WaitInterruption(ushort address, long limitNs = 5_000_000_000)
        {
            long end = Now + limitNs;
            while (Now < end)
            {
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    if (addr != address)
                    {
                        throw new InvalidOperationException("interruption from " + addr.ToString("X3"));
                    }

                    return csw;
                }

                Tick(10_000);
            }

            throw new TimeoutException("no interruption from " + address.ToString("X3") + " within " + limitNs + " ns");
        }

        public void Tick(long ns)
        {
            Now += ns;
            var tick = new SchedulerTick(Now, 0);
            Reader.Clock(tick);
            Punch.Clock(tick);
            Printer.Clock(tick);
            Printer3211.Clock(tick);
            Reader3505.Clock(tick);
            Punch3525.Clock(tick);
            Channels.Clock(tick);
        }

        public ulong ReadCsw()
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++)
            {
                v = (v << 8) | Memory[64 + i];
            }

            return v;
        }

        public static byte UnitStatus(ulong csw) => (byte)(csw >> 24);

        public static byte ChannelStatus(ulong csw) => (byte)(csw >> 16);

        /// <summary>
        /// One sense command to <paramref name="address"/>, <paramref name="count"/> bytes to 0x900.
        /// </summary>
        public byte[] Sense(ushort address, int count)
        {
            Ccw(0x880, 0x04, 0x900, SLI, (ushort)count);
            ulong csw = Run(address, 0x880);
            if ((UnitStatus(csw) & (ChannelEnd | DeviceEnd)) != (ChannelEnd | DeviceEnd))
            {
                throw new InvalidOperationException("sense ended with status " + UnitStatus(csw).ToString("X2"));
            }

            return Slice(0x900, count);
        }

        private long ReadClock() => Now;
    }
}
