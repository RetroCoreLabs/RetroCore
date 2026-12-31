//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The A2065 network card, used through the addresses of the bus as a driver uses it: amiga-internals,
    /// expansion/cards/a2065.md, "Starting the card, step by step".
    /// </summary>
    [TestFixture]
    public class A2065CardTests
    {
        private const uint Slot = 0xE80000;
        private const uint Card = 0xE90000;
        private const uint Data = Card + 0x4000;
        private const uint Select = Card + 0x4002;
        private const uint Memory = Card + 0x8000;

        // INTREQR of Paula; bit 3 is INT2.
        private const uint Requests = 0xDFF01E;

        // Places in the shared memory: set-up block, the two rings with one entry each, and their buffers.
        private const uint ReceiveRing = Memory + 0x40;
        private const uint SendRing = Memory + 0x80;
        private const uint ReceiveBuffer = Memory + 0x1000;
        private const uint SendBuffer = Memory + 0x2000;

        private static readonly byte[] s_address = { 0x00, 0x80, 0x10, 0x12, 0x34, 0x56 };

        private Amiga4000Machine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new Amiga4000Machine(TestRom.With(0x60FE));
            _machine.ConfigureFromArgs(new[] { "--a2065=on" });
        }

        [Test]
        public void Card_TellsWhatItIs()
        {
            Assert.That(Register(0x00), Is.EqualTo(0xC1), "Zorro II, 64 KB");
            Assert.That(Register(0x04), Is.EqualTo(0x70), "product");
            Assert.That(Register(0x10) << 8 | Register(0x14), Is.EqualTo(514), "Commodore");
            Assert.That(Register(0x18), Is.EqualTo(0x10), "the serial number starts with byte 2 of the address");
        }

        [Test]
        public void SerialNumber_IsTheEndOfTheAddress_AndStaysTheSameOverAReset()
        {
            int first = Register(0x1C) << 16 | Register(0x20) << 8 | Register(0x24);
            _machine.Reset();
            Assert.That(Register(0x1C) << 16 | Register(0x20) << 8 | Register(0x24), Is.EqualTo(first).And.Not.EqualTo(0));
        }

        // Commodore's Unix driver takes the end of the Ethernet address from here ($1C to $27).
        [Test]
        public void AfterPlacing_TheCardStillShowsItsSerialNumber()
        {
            int number = Register(0x1C) << 16 | Register(0x20) << 8 | Register(0x24);
            Place();
            Assert.That(Register(0x1C, Card) << 16 | Register(0x20, Card) << 8 | Register(0x24, Card), Is.EqualTo(number));
        }

        [Test]
        public void Off_NothingAnswers()
        {
            _machine.ConfigureFromArgs(new[] { "--a2065=off" });
            Assert.That(_machine.NetworkCard, Is.Null);
            Assert.That(_machine.Ethernet.Controllers, Is.Empty);
            Assert.That(string.Join("\n", _machine.GetSchedulerInfo()), Does.Not.Contain("A2065"));
        }

        [Test]
        public void AfterPlacing_TheChipIsStopped_AndTheMemoryKeepsWhatIsWritten()
        {
            Place();
            Put(Select, 0);
            Assert.That(Get(Data), Is.EqualTo(0x0004));
            Put(Card + 0xFFFE, 0x1234);
            Assert.That(Get(Card + 0xFFFE), Is.EqualTo(0x1234));
            Assert.That(_machine.Bus.ReadMemory(Card + 0xFFFF), Is.EqualTo(0x34));
        }

        [Test]
        public void SentFrame_ReachesTheCable_InTheOrderItHasInMemory()
        {
            byte[]? sent = null;
            Start();
            _machine.Ethernet.Controllers[0].FrameTransmitted += (frame, offset, length) => sent = frame.AsSpan(offset, length).ToArray();
            for (uint i = 0; i < 64; i++) _machine.Bus.WriteMemory(SendBuffer + i, (byte)(i + 1));

            Put(SendRing + 4, unchecked((ushort)-64));
            Put(SendRing + 2, (ushort)(0x8300 | High(SendBuffer)));
            Put(Data, 0x0048);
            LetTheChipWork();

            Assert.That(sent, Has.Length.EqualTo(64));
            Assert.That(sent![0], Is.EqualTo(1));
            Assert.That(sent[63], Is.EqualTo(64));
            Assert.That(Get(SendRing + 2) & 0x8000, Is.Zero, "the entry is the processor's again");
        }

        [Test]
        public void ReceivedFrame_IsInMemory_AndPullsInt2_UntilItIsAcknowledged()
        {
            Start();
            byte[] frame = new byte[60];
            s_address.CopyTo(frame, 0);
            for (int i = 6; i < 60; i++) frame[i] = (byte)(i * 3);
            Assert.That(Get(Requests) & 0x0008, Is.Zero, "INT2 before");

            _machine.Ethernet.Controllers[0].DeliverFrame(frame, 0, frame.Length);
            LetTheChipWork();

            for (uint i = 0; i < 60; i++) Assert.That(_machine.Bus.ReadMemory(ReceiveBuffer + i), Is.EqualTo(frame[i]), "byte " + i);
            Assert.That(Get(ReceiveRing + 6), Is.EqualTo(64), "length with the check sum");
            Assert.That(Get(Requests) & 0x0008, Is.Not.Zero, "INT2");
            Assert.That(Get(Data) & 0x0480, Is.EqualTo(0x0480), "RINT and INTR");
            Put(Data, 0x0440);
            Assert.That(Get(Data) & 0x0480, Is.Zero);
        }

        // Steps 1 to 5 of the page.
        private void Start()
        {
            Place();
            Put(Select, 0);
            Put(Data, 0x0004);
            for (uint i = 0; i < 6; i += 2) Put(Memory + 2 + i, (ushort)(s_address[i + 1] << 8 | s_address[i]));
            Put(Memory + 16, Low(ReceiveRing));
            Put(Memory + 18, High(ReceiveRing));
            Put(Memory + 20, Low(SendRing));
            Put(Memory + 22, High(SendRing));
            Put(ReceiveRing, Low(ReceiveBuffer));
            Put(ReceiveRing + 4, unchecked((ushort)-1536));
            Put(ReceiveRing + 2, (ushort)(0x8000 | High(ReceiveBuffer)));
            Put(SendRing, Low(SendBuffer));
            Put(Select, 1);
            Put(Data, Low(Memory));
            Put(Select, 2);
            Put(Data, High(Memory));
            Put(Select, 3);
            Put(Data, 0x0004);
            Put(Select, 0);
            Put(Data, 0x0001);
            LetTheChipWork();
            Assert.That(Get(Data) & 0x0100, Is.Not.Zero, "IDON");
            Put(Data, 0x0100);
            Put(Data, 0x0042);
            LetTheChipWork();
        }

        // 2 ms: longer than the 1.6 ms between two looks at the send ring.
        private void LetTheChipWork() => TestRom.RunClocks(_machine, (long)(_machine.CpuClockHz / 500));

        private void Place()
        {
            _machine.Bus.WriteMemory(Slot + 0x4A, (byte)(Low(Card) >> 12));
            _machine.Bus.WriteMemory(Slot + 0x48, (byte)High(Card));
        }

        private int Register(uint number, uint at = Slot)
        {
            int value = (_machine.Bus.ReadMemory(at + number) & 0xF0) | (_machine.Bus.ReadMemory(at + number + 2) >> 4);
            return number == 0 ? value : value ^ 0xFF;
        }

        private static ushort Low(uint address) => (ushort)(address & 0xFFFF);

        private static ushort High(uint address) => (ushort)(address >> 16 & 0xFF);

        private ushort Get(uint address) => _machine.Bus.ReadMemory16(address);

        private void Put(uint address, ushort value) => _machine.Bus.WriteMemory16(address, value);
    }
}
