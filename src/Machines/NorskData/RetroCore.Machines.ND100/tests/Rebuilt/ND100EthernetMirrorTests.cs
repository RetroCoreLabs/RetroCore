//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100EthernetMirrorTests.cs
// PURPOSE: EF0100 to EF01FF on the Ethernet II card is a second copy of EF0000 to EF00FF. The card
//          does not decode address line A08, and there is no other chip there. Source: the card's
//          drawing ND-324534 print G, and the register list in the manual ND-12.055.1, page 37.
// ============================================================================

using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Common;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    [TestFixture]
    public sealed class ND100EthernetMirrorTests
    {
        private const uint Copy = 0x100;
        private const uint ParityDisable = 0xEF_0023;
        private const uint LanceData = 0xEF_00A0;
        private const uint LanceAddress = 0xEF_00A2;
        private const ushort ControlHalt = 0x20;

        private NDBusEthernetII _card = null!;
        private int _level5;

        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _card = new NDBusEthernetII(0);
            _card.Write(3, ControlHalt);
            _card.cpu.Core.State.FunctionCode = 5;
            _level5 = 0;
            _card.MemoryMap.OnTriggerInterrupt += (byte level, bool on) => { if (level == 5 && on) _level5++; };
        }

        [TearDown]
        public void TearDown() => _card.Dispose();

        [TestCase(0u, Copy)]
        [TestCase(Copy, 0u)]
        [TestCase(Copy, Copy)]
        public void TheModeBit_IsTheSameInBothCopies(uint writeIn, uint readIn)
        {
            _card.MemoryMap.WriteMemory(ParityDisable + writeIn, 1);

            Assert.That(_card.MemoryMap.ReadMemory(ParityDisable + readIn), Is.EqualTo((byte)1));
            Assert.That(_card.MemoryMap.Bus.PeekMemory(ParityDisable + readIn), Is.EqualTo((byte)1), "the debugger");
        }

        [Test]
        public void TheNetworkChip_AnswersInTheSecondCopy()
        {
            // Register 1 holds the low half of the address of the chip's start block; bit 0 is not kept.
            WriteWord(LanceAddress + Copy, 1);
            WriteWord(LanceData + Copy, 0x1234);

            Assert.That(ReadWord(LanceData), Is.EqualTo(0x1234));
        }

        [Test]
        public void NoTimerInterruptsTheProcessor()
        {
            WriteWord(LanceData + Copy, 0);
            // What set the timer going before: "load counter 1", the count 10, "arm counter 1".
            WriteWord(0xEF_0102, 0xFF01);
            WriteWord(0xEF_0100, 10);
            WriteWord(0xEF_0102, 0xFF09);

            for (int i = 0; i < 5000; i++) _card.MemoryMap.Clock(new RetroCore.Abstractions.Chips.InterruptInfo());

            Assert.That(_level5, Is.Zero);
        }

        // Every other address the timer took, against the first copy.
        [TestCase(0xEF_0000u)]
        [TestCase(0xEF_0001u)]
        [TestCase(0xEF_0002u)]
        [TestCase(0xEF_0003u)]
        public void TheFirstRegisters_ReadTheSameInBothCopies(uint address)
        {
            _card.MemoryMap.WriteMemory(address + Copy, 0x35);
            byte second = _card.MemoryMap.ReadMemory(address + Copy);
            _card.MemoryMap.WriteMemory(address, 0x35);

            Assert.That(second, Is.EqualTo(_card.MemoryMap.ReadMemory(address)));
        }

        private void WriteWord(uint address, ushort value)
        {
            _card.MemoryMap.WriteMemory(address, (byte)(value >> 8));
            _card.MemoryMap.WriteMemory(address + 1, (byte)value);
        }

        private ushort ReadWord(uint address) =>
            (ushort)((_card.MemoryMap.ReadMemory(address) << 8) | _card.MemoryMap.ReadMemory(address + 1));
    }
}
