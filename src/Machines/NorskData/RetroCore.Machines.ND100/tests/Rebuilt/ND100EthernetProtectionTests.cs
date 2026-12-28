//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100EthernetProtectionTests.cs
// PURPOSE: The Ethernet II card's RESET line and protect table, seen by a small 68000
//          program that runs on the card. Sources: the card's drawing ND-324534 print G
//          (sheet 1: gate 25G, table 11D, buffer 2B; sheet 3: the 68901; sheet 5: the LANCE)
//          and the manual ND-12.055.1, section 2.2.
// ============================================================================

using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Common;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    [TestFixture]
    public sealed class ND100EthernetProtectionTests
    {
        private const uint Program = 0x400;        // the 68000 program; 512-byte part 2
        private const uint BusErrorHandler = 0x700;
        private const uint BusErrorCount = 0x800;
        private const uint Target = 0x2000;        // 512-byte part 16
        private const uint TargetBit = 0xF0_2000;  // its bit in the protect table
        private const uint ProgramBit = 0xF0_0400; // the program's own bit

        private const uint MfpEnableA = 0xEF_00C7;
        private const uint MfpPendingA = 0xEF_00CB;
        private const uint MfpMaskB = 0xEF_00D5;
        private const byte WriteViolation = 0x80;  // 68901 input 7

        private const int MaxClocks = 2000;

        private NDBusEthernetII _card = null!;
        private uint _at;

        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _card = new NDBusEthernetII(0);
            _card.Write(3, 0x30); // reset and halt, as the ND-100 does before it loads a program
            Long(0, 0x3000);      // stack
            Long(4, Program);     // start address
            Long(8, BusErrorHandler);
            _at = BusErrorHandler;
            Emit(0x5279); EmitLong(BusErrorCount); // addq.w #1,count
            Emit(0x60FE);                          // stay here
            _at = Program;
        }

        [TearDown]
        public void TearDown() => _card.Dispose();

        [Test]
        public void ResetInstruction_ClearsTheMultifunctionChip()
        {
            MoveByte(0xFF, MfpMaskB);
            Emit(0x4E70); // reset
            Finish();

            Assert.That(Byte(MfpMaskB), Is.Zero, "interrupt mask B after the RESET instruction");
        }

        [Test]
        public void MaskWithoutReset_Stays()
        {
            MoveByte(0xFF, MfpMaskB);
            Finish();

            Assert.That(Byte(MfpMaskB), Is.EqualTo(0xFF));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void UserProgram_ProtectedPart_BusErrorAndWriteViolation(bool write)
        {
            MoveByte(WriteViolation, MfpEnableA);
            MoveWord(1, ProgramBit);
            MoveWord(0, TargetBit);
            ToUserMode();
            Access(write);
            Finish();

            Assert.That(Word(BusErrorCount), Is.EqualTo(1), "bus errors");
            Assert.That(Word(Target), Is.Zero, "the protected word");
            Assert.That(Byte(MfpPendingA) & WriteViolation, Is.Not.Zero, "write violation at the 68901");
        }

        [Test]
        public void UserProgram_OpenPart_Writes()
        {
            MoveByte(WriteViolation, MfpEnableA);
            MoveWord(1, ProgramBit);
            MoveWord(1, TargetBit);
            ToUserMode();
            Access(true);
            Finish();

            AssertWrittenWithoutFault();
        }

        [Test]
        public void UserProgram_ProtectionOff_Writes()
        {
            MoveByte(WriteViolation, MfpEnableA);
            MoveWord(0, TargetBit);
            MoveWord(1, 0xEF_0010);
            ToUserMode();
            Access(true);
            Finish();

            AssertWrittenWithoutFault();
        }

        [Test]
        public void PrivilegedProgram_ProtectedPart_Writes()
        {
            MoveByte(WriteViolation, MfpEnableA);
            MoveWord(0, TargetBit);
            Access(true);
            Finish();

            AssertWrittenWithoutFault();
        }

        private void AssertWrittenWithoutFault()
        {
            Assert.That(Word(BusErrorCount), Is.Zero, "bus errors");
            Assert.That(Word(Target), Is.EqualTo(0x1234), "the written word");
            Assert.That(Byte(MfpPendingA) & WriteViolation, Is.Zero, "write violation at the 68901");
        }

        private void Access(bool write)
        {
            if (write)
                MoveWord(0x1234, Target);
            else
            {
                Emit(0x3039); // move.w target,d0
                EmitLong(Target);
            }
        }

        private void ToUserMode()
        {
            Emit(0x46FC); // move #0,sr
            Emit(0x0000);
        }

        /// <summary>Ends the program with a jump to itself and runs until the 68000 stands on one.</summary>
        private void Finish()
        {
            uint end = _at;
            Emit(0x60FE);
            _card.Write(3, 0); // the ND-100 lets the 68000 go
            for (int i = 0; i < MaxClocks; i++)
            {
                _card.Clock();
                uint pc = _card.cpu.Core.State.PC;
                if (pc == end || pc == BusErrorHandler + 6)
                    return;
            }

            Assert.Fail("the 68000 did not reach the end of the program, PC " + _card.cpu.Core.State.PC.ToString("X"));
        }

        private void MoveByte(byte value, uint address)
        {
            Emit(0x13FC);
            Emit(value);
            EmitLong(address);
        }

        private void MoveWord(ushort value, uint address)
        {
            Emit(0x33FC);
            Emit(value);
            EmitLong(address);
        }

        private void Emit(ushort word)
        {
            _card.MemoryMap.WriteMemory(_at, (byte)(word >> 8));
            _card.MemoryMap.WriteMemory(_at + 1, (byte)word);
            _at += 2;
        }

        private void EmitLong(uint value)
        {
            Emit((ushort)(value >> 16));
            Emit((ushort)value);
        }

        private void Long(uint address, uint value)
        {
            _at = address;
            EmitLong(value);
        }

        private byte Byte(uint address)
        {
            _card.cpu.Core.State.FunctionCode = 5; // looked at from outside, as a privileged read
            return _card.MemoryMap.ReadMemory(address);
        }

        private ushort Word(uint address) => (ushort)((Byte(address) << 8) | Byte(address + 1));
    }
}
