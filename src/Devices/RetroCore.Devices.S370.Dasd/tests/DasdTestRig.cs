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
using RetroIO.Storage.Ckd;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Dasd.Tests
{
    /// <summary>
    /// Main storage, a CPU, the real channel subsystem with one disk at 0x190, and a small image
    /// made in a temporary folder that is deleted afterwards.
    /// </summary>
    internal sealed class DasdTestRig : IDisposable
    {
        public const ushort Address = 0x190;
        public const byte CC = 0x40;
        public const byte SLI = 0x20;
        public const byte TIC = 0x08;

        private const uint StorageSize = 64 * 1024;
        private readonly string _folder;

        public DasdTestRig(S370DasdProfile profile, string model, int cylinders, CkdImageFormat format = CkdImageFormat.Plain)
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-dasd-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            Memory = new byte[StorageSize];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageSize - 1, Memory, "main storage").Build();
            Cpu = new S370Cpu(bus, S370Model.System370, StorageSize);
            Channels = new S370ChannelSubsystem(bus, Cpu);
            Channels.InstallChannel(1);
            Disk = new S370Dasd(profile, ReadClock);
            Channels.Attach(Address, Disk);
            Image = CkdImage.Create(Path.Combine(_folder, "vol." + model), CkdDeviceTable.FindByName(model), format, cylinders, CkdCompression.None, "TEST");
            Disk.Mount(Image);
            MountStatus = TakeMountInterruption();
        }

        public byte[] Memory { get; }

        public S370Cpu Cpu { get; }

        public S370ChannelSubsystem Channels { get; }

        public S370Dasd Disk { get; }

        public CkdImage Image { get; private set; }

        public long Now { get; private set; }

        /// <summary>Gets the unit status of the interruption the first mount raised (not ready to ready).</summary>
        public int MountStatus { get; }

        public string Folder => _folder;

        public void Dispose()
        {
            Image.Dispose();
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still open by a failed test; NUnit reports the failure itself.
            }
        }

        /// <summary>Write a track: R0 standard, then records (key, data) numbered from 1.</summary>
        public void WriteTrack(int cylinder, int head, params (byte[] Key, byte[] Data)[] records)
        {
            var b = new CkdTrackBuilder(cylinder, head, Image.TrackSize);
            b.AddRecord0();
            for (int i = 0; i < records.Length; i++) b.AddRecord((byte)(i + 1), records[i].Key, records[i].Data);
            Image.WriteTrack(cylinder, head, b.Finish().Span);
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

        /// <summary>
        /// START I/O on the program at <paramref name="program"/>, then scheduler ticks of 10 us
        /// until the ending interruption, at most <paramref name="limitNs"/> of machine time.
        /// </summary>
        public ulong Run(uint program, long limitNs = 2_000_000_000)
        {
            Put32(72, program);
            int cc = Channels.StartIo(Address, false);
            if (cc == 1) return ReadCsw();
            if (cc != 0) throw new InvalidOperationException("START I/O gave condition code " + cc);
            long end = Now + limitNs;
            while (Now < end)
            {
                Tick(10_000);
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    if (addr != Address) throw new InvalidOperationException("interruption from " + addr.ToString("X3"));
                    return csw;
                }
            }

            throw new TimeoutException("no ending interruption within " + limitNs + " ns");
        }

        public void Tick(long ns)
        {
            Now += ns;
            Disk.Clock(new SchedulerTick(Now, 0));
            Channels.Clock(new SchedulerTick(Now, 0));
        }

        /// <summary>
        /// Scheduler ticks of 10 us until the next interruption from the disk, at most
        /// <paramref name="limitNs"/>; returns its CSW.
        /// </summary>
        public ulong WaitInterruption(long limitNs = 2_000_000_000)
        {
            long end = Now + limitNs;
            while (Now < end)
            {
                if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw))
                {
                    if (addr != Address) throw new InvalidOperationException("interruption from " + addr.ToString("X3"));
                    return csw;
                }

                Tick(10_000);
            }

            throw new TimeoutException("no interruption within " + limitNs + " ns");
        }

        /// <summary>The CSW status byte of the interruption a mount raised, taken so START I/O finds the subchannel free.</summary>
        public int TakeMountInterruption()
        {
            if (!Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort addr, out ulong csw) || addr != Address)
            {
                return -1;
            }

            return (int)((csw >> 24) & 0xFF);
        }

        public ulong ReadCsw()
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | Memory[64 + i];
            return v;
        }

        public byte[] Slice(uint a, int n)
        {
            byte[] r = new byte[n];
            Array.Copy(Memory, a, r, 0, n);
            return r;
        }

        /// <summary>Reopen the image file (to check what reached the file).</summary>
        public CkdImage Reopen()
        {
            string path = Image.Path;
            Image.Dispose();
            Image = CkdImage.Open(path, true);
            Disk.Mount(Image);
            TakeMountInterruption();
            return Image;
        }

        private long ReadClock() => Now;
    }
}
