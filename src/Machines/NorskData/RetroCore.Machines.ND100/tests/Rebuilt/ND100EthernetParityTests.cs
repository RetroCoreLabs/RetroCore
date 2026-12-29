//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100EthernetParityTests.cs
// PURPOSE: The Ethernet II card's parity bits and error registers. Sources: the card's drawing
//          ND-324534 print G, sheets 2 and 4, and the manual ND-12.055.1, sections 2.2 and 2.4.3.
// ============================================================================

using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Common;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    [TestFixture]
    public sealed class ND100EthernetParityTests
    {
        private const uint Cell = 0x1_5A00; // A16 set, A17 and A18 clear
        private const uint ParityDisable = 0xEF_0023;
        private const uint ErrorStatus = 0xEF_0040;
        private const uint ErrorAddress = 0xEF_0060;
        private const ushort ControlHalt = 0x20;
        private const ushort ControlCheckBitOff = 0x100;

        private NDBusEthernetII _card = null!;
        private int _busErrors;

        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _card = new NDBusEthernetII(0);
            _card.Write(3, ControlHalt);
            _card.cpu.Core.State.FunctionCode = 5;
            _busErrors = 0;
            _card.MemoryMap.BusParityError += CountBusError;
        }

        [TearDown]
        public void TearDown() => _card.Dispose();

        private void CountBusError(uint localAddress) => _busErrors++;

        [Test]
        public void TheDebuggerLooksAtABadByte_NoErrorIsCaught()
        {
            _card.Write(3, ControlHalt | ControlCheckBitOff);
            WriteWord(Cell, 0x0301);
            _card.Write(3, ControlHalt);

            Assert.That(_card.MemoryMap.Bus.PeekMemory(Cell + 1), Is.EqualTo((byte)0x01));
            Assert.That(_card.MemoryMap.Bus.PeekMemory(0xF8_0000 + Cell), Is.EqualTo((byte)0x03), "the ND-100's window");
            Assert.That(ReadWord(ErrorStatus), Is.Zero);
        }

        [Test]
        public void TheDebuggerLooksWhereNothingIs_NoBusError()
        {
            int busErrors = 0;
            _card.MemoryMap.OnBusError += (uint address, bool isRead) => busErrors++;

            Assert.That(_card.MemoryMap.Bus.PeekMemory(0xC0_0000), Is.EqualTo((byte)0xFF));
            Assert.That(busErrors, Is.Zero);
        }

        // 0x0301 has an even number of ones in the high byte and an odd number in the low byte;
        // the word before it, 0x0000, has none. So only the low byte's stored bit is wrong.
        // Status: PARITY1 (bit 14), PARITYDIS0 (10), NGACK0 and BGACK0 (7, 6), PERRL (2).
        [Test]
        public void ParityWriteOffByTheNd100_The68000Reads_StatusAndAddress()
        {
            _card.Write(3, ControlHalt | ControlCheckBitOff);
            WriteWord(Cell, 0x0301);
            _card.Write(3, ControlHalt);
            ReadWord(Cell);

            Assert.That(ReadWord(ErrorStatus), Is.EqualTo(0x44C4), "MERRSTAT");
            Assert.That(ReadWord(ErrorAddress), Is.EqualTo(Cell >> 1), "EAREN, A1 to A16");
            Assert.That(_busErrors, Is.Zero, "the 68000's error is not put on the ND-100 bus");
        }

        [Test]
        public void ParityWriteOffByThe68000_PutsWriteToParityInTheStatus()
        {
            _card.MemoryMap.WriteMemory(ParityDisable, 1);
            WriteWord(Cell, 0x0100); // the high byte is wrong
            ReadWord(Cell);

            // PARITYDIS0 is low now, PERRH (3) is set.
            Assert.That(ReadWord(ErrorStatus), Is.EqualTo(0x40C8), "MERRSTAT");
        }

        [Test]
        public void ParityWritten_NoError()
        {
            WriteWord(Cell, 0x0301);
            ReadWord(Cell);

            Assert.That(ReadWord(ErrorStatus), Is.Zero);
        }

        [Test]
        public void WrittenAgainWithParity_TheErrorIsGone()
        {
            _card.Write(3, ControlHalt | ControlCheckBitOff);
            WriteWord(Cell, 0x0301);
            _card.Write(3, ControlHalt);
            WriteWord(Cell, 0x0301);
            ReadWord(Cell);

            Assert.That(ReadWord(ErrorStatus), Is.Zero);
        }

        [Test]
        public void SecondError_DoesNotChangeTheRegisters()
        {
            _card.Write(3, ControlHalt | ControlCheckBitOff);
            WriteWord(Cell, 0x0301);
            WriteWord(Cell + 2, 0x0100);
            _card.Write(3, ControlHalt);
            ReadWord(Cell);
            ReadWord(Cell + 2);

            Assert.That(ReadWord(ErrorStatus), Is.EqualTo(0x44C4));
            Assert.That(ReadWord(ErrorAddress), Is.EqualTo(Cell >> 1));
        }

        [TestCase(false, 0x4404, 1)]
        [TestCase(true, 0x4004, 0)]
        public void TheNd100Reads_ErrorOnItsBusUnlessParityIsOff(bool parityDisabled, int status, int busErrors)
        {
            _card.Write(3, ControlHalt | ControlCheckBitOff);
            WriteWord(Cell, 0x0301);
            _card.Write(3, ControlHalt);
            _card.MemoryMap.WriteMemory(ParityDisable, parityDisabled ? (byte)1 : (byte)0);
            _card.DeviceRAM.ReadZ(Cell);
            _card.DeviceRAM.ReadZ(Cell + 1);

            // NGACK0 and BGACK0 both low: the ND-100 (manual, MERRSTAT table).
            Assert.That(ReadWord(ErrorStatus), Is.EqualTo(status));
            Assert.That(_busErrors, Is.EqualTo(busErrors));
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
