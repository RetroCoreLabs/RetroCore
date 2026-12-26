//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Buses.S370Channel.Tests
{
    /// <summary>
    /// Prefixing of the channels' own references (GA22-7000-4 pages 95-96): the CAW (72), the
    /// CSW (64) and the channel ID (168) are real addresses and go through the CPU's prefix;
    /// I/O data, CCWs and IDAWs stay absolute.
    /// </summary>
    [TestFixture]
    public sealed class S370ChannelPrefixTests
    {
        private const uint Storage = 64 * 1024;

        /// <summary>A nonzero prefix inside storage: absolute block 0x8000-0x8FFF.</summary>
        private const uint Prefix = 0x8000;

        private byte[] _mem = null!;
        private S370Cpu _cpu = null!;
        private S370ChannelSubsystem _channels = null!;
        private StandInDevice _device = null!;
        private long _now;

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
            _cpu.Channels = _channels;
        }

        [Test]
        public void The_CPU_sees_the_channels_take_part_in_prefixing()
        {
            Assert.That(_cpu.Channels, Is.InstanceOf<IS370ChannelPrefixing>(),
                "SET PREFIX to a nonzero value stops the CPU unless the channels implement it");
        }

        [Test]
        public void SIO_reads_the_CAW_through_the_prefix_and_moves_data_at_absolute_addresses()
        {
            _channels.PrefixChanged(Prefix);
            Put32(72, 0x01000000);              // absolute 72: an invalid CAW (bits 4-7 set)
            Put32(Prefix + 72, 0x00000100);     // real 72 = absolute P+72: CCW at 0x100
            Put32(0x100, 0x02000300);           // CCW at absolute 0x100: read 2 to 0x300
            Put32(0x104, 0x00000002);
            _device.ReadData = new byte[] { 0xAB, 0xCD };
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(0), "the CAW at P+72 was used");
            Settle();
            Assert.That(_mem[0x300], Is.EqualTo(0xAB), "I/O data is absolute (page 96)");
            Assert.That(_mem[0x301], Is.EqualTo(0xCD));
            Assert.That(_mem[Prefix + 0x300], Is.EqualTo(0), "nothing went to the prefixed copy");
        }

        [Test]
        public void TIO_stores_the_CSW_through_the_prefix()
        {
            _channels.PrefixChanged(Prefix);
            Put32(Prefix + 72, 0x00000100);
            Put32(0x100, 0x03000200);           // no-op, SLI, count 1
            Put32(0x104, 0x20000001);
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(0));
            Settle();
            Assert.That(_channels.TestIo(0x00C, false), Is.EqualTo(1));
            Assert.That(ReadCsw(Prefix + 64), Is.EqualTo(0x00000108_0C000001ul), "CSW at absolute P+64");
            Assert.That(ReadCsw(64), Is.EqualTo(0ul), "absolute 64 untouched");
        }

        [Test]
        public void SIO_status_only_store_goes_through_the_prefix()
        {
            _channels.PrefixChanged(Prefix);
            Put32(Prefix + 72, 0x01000100);     // invalid CAW at real 72
            Assert.That(_channels.StartIo(0x00C, false), Is.EqualTo(1));
            Assert.That(_mem[Prefix + 69], Is.EqualTo((byte)S370ChannelStatus.ProgramCheck), "bytes 68-69 at P+68 (page 204)");
            Assert.That(_mem[69], Is.EqualTo(0), "absolute 69 untouched");
        }

        [Test]
        public void STIDC_stores_the_channel_ID_through_the_prefix()
        {
            _channels.PrefixChanged(Prefix);
            Assert.That(_channels.StoreChannelId(0), Is.EqualTo(0));
            Assert.That(Read32(Prefix + 168), Is.EqualTo(0x10000000u), "byte multiplexer ID at P+168");
            Assert.That(Read32(168), Is.EqualTo(0u), "absolute 168 untouched");
        }

        [Test]
        public void Prefix_zero_uses_the_locations_as_they_are()
        {
            _channels.PrefixChanged(Prefix);
            _cpu.InitialCpuReset();             // sets the prefix to 0 and tells the channels
            Assert.That(_channels.StoreChannelId(0), Is.EqualTo(0));
            Assert.That(Read32(168), Is.EqualTo(0x10000000u));
            Assert.That(Read32(Prefix + 168), Is.EqualTo(0u));
        }

        /// <summary>Move machine time on and give the channels one scheduler tick each.</summary>
        private void Settle()
        {
            for (int n = 0; n < 16; n++)
            {
                _now += 1000;
                _channels.Clock(new SchedulerTick(_now, 0));
            }
        }

        private void Put32(uint a, uint v)
        {
            _mem[a] = (byte)(v >> 24);
            _mem[a + 1] = (byte)(v >> 16);
            _mem[a + 2] = (byte)(v >> 8);
            _mem[a + 3] = (byte)v;
        }

        private uint Read32(uint a) =>
            ((uint)_mem[a] << 24) | ((uint)_mem[a + 1] << 16) | ((uint)_mem[a + 2] << 8) | _mem[a + 3];

        private ulong ReadCsw(uint a) => ((ulong)Read32(a) << 32) | Read32(a + 4);
    }
}
