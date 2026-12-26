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

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// Main storage, a CPU, the real channel subsystem with one tape unit at 0x480, and a tape
    /// image in a temporary folder under %TEMP% that is deleted afterwards.
    /// </summary>
    internal sealed class TapeTestRig : IDisposable
    {
        public const ushort Address = 0x480;
        public const byte CD = 0x80;
        public const byte CC = 0x40;
        public const byte SLI = 0x20;
        public const byte CeDe = 0x0C;
        public const byte UnitCheck = 0x02;
        public const byte UnitException = 0x01;
        public const byte Busy = 0x10;
        public const byte ChannelEnd = 0x08;

        private const uint StorageSize = 256 * 1024;
        private readonly string _folder;
        private S370TapeDrive? _extra;

        public TapeTestRig(S370TapeProfile profile)
            : this(profile, null)
        {
        }

        /// <summary>A rig whose unit at 0x480 hangs on <paramref name="control"/> (null: the drive's default control).</summary>
        public TapeTestRig(S370TapeProfile profile, S370TapeControl? control)
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-tape-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            Memory = new byte[StorageSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageSize - 1, Memory, "main storage").Build();
            Cpu = new S370Cpu(bus, S370Model.System370, StorageSize);
            Channels = new S370ChannelSubsystem(bus, Cpu);
            Channels.InstallChannel(4);
            Drive = control == null ? new S370TapeDrive(profile, ReadClock) : new S370TapeDrive(profile, ReadClock, control);
            Channels.Attach(Address, Drive);
            ImagePath = Path.Combine(_folder, "tape.aws");
            Image = AwsTapeImage.Create(ImagePath);
            Drive.Load(Image);
        }

        public byte[] Memory { get; }

        public S370Cpu Cpu { get; }

        public S370ChannelSubsystem Channels { get; }

        public S370TapeDrive Drive { get; }

        public AwsTapeImage Image { get; private set; }

        public string ImagePath { get; }

        public string Folder => _folder;

        public long Now { get; private set; }

        public void Dispose()
        {
            Image.Dispose();
            _extra?.Image?.Dispose();
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still open by a failed test; NUnit reports the failure itself.
            }
        }

        /// <summary>A second tape unit on the same 3803, at <paramref name="address"/>, loaded with a new image.</summary>
        public S370TapeDrive AddDrive(ushort address, S370TapeProfile profile)
        {
            S370TapeDrive d = new S370TapeDrive(profile, ReadClock, Drive.Control);
            Channels.Attach(address, d);
            d.Load(AwsTapeImage.Create(Path.Combine(_folder, "tape" + address.ToString("X3") + ".aws")));
            _extra = d;
            return d;
        }

        /// <summary>START I/O at <paramref name="address"/>; returns the condition code.</summary>
        public int StartAt(ushort address, uint program)
        {
            Put32(72, program);
            return Channels.StartIo(address, false);
        }

        /// <summary>Ticks until an interruption from any address; returns its address and CSW.</summary>
        public ushort WaitAny(out ulong csw, long limitNs = 200_000_000_000, long tickNs = 10_000)
        {
            long end = Now + limitNs;
            while (Now < end)
            {
                Tick(tickNs);
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out csw)) return addr;
            }

            throw new TimeoutException("no interruption within " + limitNs + " ns");
        }

        /// <summary>Close the image and open it again, read-only or writable, and load it.</summary>
        public void Reload(bool writable)
        {
            Image.Dispose();
            Image = AwsTapeImage.Open(ImagePath, writable);
            Drive.Load(Image);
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

        public void Bytes(uint a, byte[] v) => Array.Copy(v, 0, Memory, a, v.Length);

        public byte[] Slice(uint a, int n)
        {
            byte[] r = new byte[n];
            Array.Copy(Memory, a, r, 0, n);
            return r;
        }

        /// <summary>
        /// START I/O on the program at <paramref name="program"/>, then scheduler ticks of
        /// <paramref name="tickNs"/> until the ending interruption, at most <paramref name="limitNs"/>.
        /// Returns the CSW (from storage when START I/O gave CC 1).
        /// </summary>
        public ulong Run(uint program, long limitNs = 200_000_000_000, long tickNs = 10_000)
        {
            Put32(72, program);
            int cc = Channels.StartIo(Address, false);
            if (cc == 1) return ReadCsw();
            if (cc != 0) throw new InvalidOperationException("START I/O gave condition code " + cc);
            return WaitInterruption(limitNs, tickNs);
        }

        public ulong WaitInterruption(long limitNs = 200_000_000_000, long tickNs = 10_000)
        {
            long end = Now + limitNs;
            while (Now < end)
            {
                Tick(tickNs);
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    if (addr != Address) throw new InvalidOperationException("interruption from " + addr.ToString("X3"));
                    return csw;
                }
            }

            throw new TimeoutException("no interruption within " + limitNs + " ns");
        }

        public void Tick(long ns)
        {
            Now += ns;
            SchedulerTick tick = new SchedulerTick(Now, 0);
            Drive.Clock(tick);
            _extra?.Clock(tick);
            Channels.Clock(tick);
        }

        public ulong ReadCsw()
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | Memory[64 + i];
            return v;
        }

        public static byte UnitStatus(ulong csw) => (byte)(csw >> 24);

        public static byte ChannelStatus(ulong csw) => (byte)(csw >> 16);

        public static int Residual(ulong csw) => (int)(csw & 0xFFFF);

        /// <summary>Run a Sense into 0x7000 and return the bytes (24 for a 3420, 6 for a 2401).</summary>
        public byte[] Sense()
        {
            int length = Drive.Profile.Family == S370TapeFamily.Ibm2401 ? S370TapeDrive.SenseLength2401 : S370TapeDrive.SenseLength;
            Ccw(0x7F00, S370TapeCommand.Sense, 0x7000, 0, (ushort)length);
            ulong csw = Run(0x7F00);
            if (UnitStatus(csw) != CeDe) throw new InvalidOperationException("Sense ended with unit status " + UnitStatus(csw).ToString("X2"));
            return Slice(0x7000, length);
        }

        /// <summary>START I/O at the rig's unit and return the interval to its ending interruption, ticking by <paramref name="tickNs"/>.</summary>
        public long Timed(uint program, out ulong csw, long tickNs = 10_000)
        {
            long start = Now;
            csw = Run(program, tickNs: tickNs);
            return Now - start;
        }

        public static byte[] Fill(byte seed, int n)
        {
            byte[] r = new byte[n];
            for (int i = 0; i < n; i++) r[i] = (byte)(seed + i);
            return r;
        }

        private long ReadClock() => Now;
    }
}
