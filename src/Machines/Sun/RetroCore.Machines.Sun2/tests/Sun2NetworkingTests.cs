//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.ThreeCom;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Sun2.Mmu;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// The 3Com Ethernet board of the Multibus Sun-2: "ec0 at mbmem ? csr 0xe0000 priority 3"
    /// (SunOS 4.0 manual, ec(4S)).
    /// </summary>
    [TestFixture]
    public class Sun2NetworkingTests
    {
        private const uint Board = 0xE0000;

        [SetUp]
        public void Reset() => EthernetBackends.Clear();

        [TearDown]
        public void Cleanup() => EthernetBackends.Clear();

        [Test]
        public void TheBoardIsInMultibusMemory()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            Write(machine, Board + 0x600, 0x5A);
            Assert.That(Read(machine, Board + 0x600), Is.EqualTo(0x5A), "station address RAM");
            Assert.That(machine.EthernetBoard!.MacAddressRAM[0], Is.EqualTo(0x5A));
        }

        [Test]
        public void TheBoardInterruptsOnLevel3()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.SystemEnable.WriteByte(0x0F, Sun2SystemEnableRegister.FlagNotBoot | Sun2SystemEnableRegister.FlagEnableInterrupts);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.Zero);
            // The interrupt for a free transmit buffer comes at once when none is in use (manual p. 4-9).
            Write(machine, Board + 1, (byte)E3C400CsrBits.TransmitInterruptEnable);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(3));
            Write(machine, Board + 1, 0);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.Zero);
        }

        [Test]
        public void FramesGoToTheHostAndComeBack()
        {
            FakeBackend backend = new FakeBackend();
            EthernetBackends.Register(spec => spec == "tap:rc0" ? backend : null);
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.ConfigureFromArgs(new[] { "--net=tap:rc0" });

            byte[] frame = new byte[60];
            for (int i = 0; i < frame.Length; i++)
                frame[i] = (byte)(i + 1);
            int first = 0x800 - frame.Length;
            Write(machine, Board + 0x800, (byte)(first >> 8));
            Write(machine, Board + 0x801, (byte)first);
            for (int i = 0; i < frame.Length; i++)
                Write(machine, Board + 0x800 + (uint)(first + i), frame[i]);
            Write(machine, Board, (byte)((ushort)E3C400CsrBits.TransmitBufferInUse >> 8));
            Assert.That(backend.Sent.Count, Is.EqualTo(1));
            Assert.That(backend.Sent[0], Is.EqualTo(frame));

            // The host's answer waits until the machine looks for it.
            Write(machine, Board, (byte)((ushort)E3C400CsrBits.BufferAInUse >> 8));
            backend.Waiting = frame;
            machine.Ethernet.Poll();
            Assert.That(Read(machine, Board + 0x1002), Is.EqualTo(1), "first byte in receive buffer A");
            Assert.That(Read(machine, Board) & ((ushort)E3C400CsrBits.BufferAInUse >> 8), Is.Zero, "the buffer belongs to the software");
        }

        [Test]
        public void TheSun2_50HasNoBoard()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("50");
            Assert.That(machine.EthernetBoard, Is.Null);
            Assert.That(machine.Ethernet.Controllers.Count, Is.Zero);
        }

        [Test]
        public void WithoutTheBoard_ItsAddressTimesOut()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.ConfigureFromArgs(new[] { "--ethernet=none" });
            Assert.That(machine.EthernetBoard, Is.Null);
            Assert.That(machine.Ethernet.Controllers.Count, Is.Zero);
            Assert.Throws<BusErrorException>(() => machine.Cpu68010.State.PhysicalBus!.ReadPhysical(Board, Sun2Machine.SpaceMbmem));

            machine.ConfigureFromArgs(new[] { "--ethernet=3com" });
            Assert.That(machine.EthernetBoard, Is.Not.Null);
            Assert.DoesNotThrow(() => machine.Cpu68010.State.PhysicalBus!.ReadPhysical(Board, Sun2Machine.SpaceMbmem));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ethernet=yes" }));
        }

        /// <summary>
        /// Boot PROM 1.0F finds the board and, without a disk, asks the network for its address.
        /// </summary>
        [Test]
        public void TheBootPromAsksForItsAddressOnTheNetwork()
        {
            FakeBackend backend = new FakeBackend();
            EthernetBackends.Register(spec => spec == "tap:rc0" ? backend : null);
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.ConfigureFromArgs(new[] { "--net=tap:rc0" });
            machine.Reset();
            for (int i = 0; i < 1000 && backend.Sent.Count == 0; i++)
            {
                machine.Run(100_000);
            }

            Assert.That(backend.Sent.Count, Is.Not.Zero);
            byte[] frame = backend.Sent[0];
            Assert.That(frame.AsSpan(0, 6).ToArray(), Is.All.EqualTo(0xFF), "to everyone");
            Assert.That(frame.AsSpan(6, 6).ToArray(), Is.EqualTo(new byte[] { 0x08, 0x00, 0x20, 0xDE, 0xAD, 0x01 }), "from the address in the ID PROM");
            Assert.That(frame.AsSpan(12, 2).ToArray(), Is.EqualTo(new byte[] { 0x80, 0x35 }), "RARP");
        }

        private static byte Read(Sun2Machine machine, uint address)
        {
            return machine.Cpu68010.State.PhysicalBus!.GetSpaceMapper(Sun2Machine.SpaceMbmem).Read(address);
        }

        private static void Write(Sun2Machine machine, uint address, byte value)
        {
            machine.Cpu68010.State.PhysicalBus!.GetSpaceMapper(Sun2Machine.SpaceMbmem).Write(address, value);
        }

        // Keeps what the machine sends, and hands over one waiting frame at the next Poll.
        private sealed class FakeBackend : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived;

            public List<byte[]> Sent { get; } = new List<byte[]>();

            public byte[]? Waiting { get; set; }

            public bool IsRunning { get; private set; }

            public void Send(byte[] frame, int offset, int length) => Sent.Add(frame.AsSpan(offset, length).ToArray());

            public void Poll()
            {
                byte[]? frame = Waiting;
                Waiting = null;
                if (frame != null) OnFrameReceived?.Invoke(frame, 0, frame.Length);
            }

            public void Start() => IsRunning = true;

            public void Stop() => IsRunning = false;
        }
    }
}
