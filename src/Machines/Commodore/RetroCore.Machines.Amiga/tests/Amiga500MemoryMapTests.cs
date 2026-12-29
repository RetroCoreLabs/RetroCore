//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// What answers at each address: Amiga Hardware Reference Manual, appendices D and F.
    /// </summary>
    [TestFixture]
    public class Amiga500MemoryMapTests
    {
        private static Amiga500Machine Machine(int slowRam = 0) => new Amiga500Machine(slowRam, TestRom.With(0x60FE));

        [Test]
        public void AfterReset_TheRomLiesAtZero_UntilOvlGoesLow()
        {
            Amiga500Machine machine = Machine();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code));
            Assert.That(machine.Bus.ReadMemory32(0x180004), Is.EqualTo(TestRom.Code), "repeated up to $1FFFFF");
            Assert.That(machine.Bus.ReadMemory32(0xF80004), Is.EqualTo(TestRom.Code));

            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            machine.Bus.WriteMemory32(4, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(0x12345678u));
            Assert.That(machine.Bus.ReadMemory32(0x80004), Is.EqualTo(0x12345678u), "512 KB repeats");

            machine.Reset();
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code), "a reset puts the ROM back");
        }

        [Test]
        public void Writes_WhileTheRomLiesAtZero_DoNotReachTheMemoryBelow()
        {
            Amiga500Machine machine = Machine();
            machine.Bus.WriteMemory(0x1000, 0x11);
            machine.Bus.WriteMemory16(0x81002, 0x2222);
            machine.Bus.WriteMemory32(0x1004, 0x33333333);
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            Assert.That(machine.Bus.ReadMemory32(0x1000), Is.Zero);
            Assert.That(machine.Bus.ReadMemory32(0x1004), Is.Zero);

            machine.Bus.WriteMemory32(0x1000, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(0x1000), Is.EqualTo(0x12345678u), "the memory is there once the ROM is gone");
        }

        // The value is not in the Commodore manuals.
        [TestCase(0x200000)]
        [TestCase(0x9FFFF0)]
        [TestCase(0xD80000)]
        [TestCase(0xE80000)]
        [TestCase(0xF00000)]
        public void ReadWhereNothingAnswers_GivesTheWordAfterTheInstruction(int address)
        {
            // MOVE.W, MOVE.L and MOVE.B (address).L,D0
            Assert.That(Read(address, 0x3039, 0xFFFFFFFF), Is.EqualTo(0xFFFF4E75u), "word");
            Assert.That(Read(address, 0x2039, 0), Is.EqualTo(0x4E754E75u), "long");
            Assert.That(Read(address, 0x1039, 0), Is.EqualTo(0x4Eu), "even byte");
            Assert.That(Read(address + 1, 0x1039, 0), Is.EqualTo(0x75u), "odd byte");
        }

        // One instruction in chip memory reads the address; an RTS follows it.
        private static uint Read(int address, int instruction, uint before)
        {
            Amiga500Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            return RunRead(machine, address, instruction, before);
        }

        private static uint RunRead(Amiga500Machine machine, int address, int instruction, uint before)
        {
            int[] program = { instruction, address >> 16, address & 0xFFFF, 0x4E75 };
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory16(0x1000 + (uint)(i * 2), (ushort)program[i]);
            machine.Processor.State.PC = 0x1000;
            machine.Processor.State.D0 = before;
            machine.Run(1);
            return machine.Processor.State.D0;
        }

        // Not in the Commodore manuals.
        [Test]
        public void ReadOfAWriteOnlyRegister_WritesTheWordAfterTheInstructionInIt()
        {
            // MOVE.W INTENA,D0. The last fetched word is the RTS, $4E75; as a write to INTENA it clears those bits.
            Amiga500Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            machine.Bus.WriteMemory16(0xDFF09A, 0xFFFF);
            Assert.That(RunRead(machine, 0xDFF09A, 0x3039, 0), Is.EqualTo(0xFFFFu));
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(0x7FFF & ~0x4E75));
        }

        [Test]
        public void ReadWhereNothingAnswers_ByAProgramInRom_GivesZero()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x70FF, 0x3039, 0x0020, 0x0000));
            machine.Run(2);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(0xFFFF0000u));
        }

        [Test]
        public void AProgramThatRunsWhereNothingAnswers_DoesNotStopTheMachine()
        {
            Amiga500Machine machine = Machine();
            machine.Processor.State.PC = 0x200000;
            Assert.That(machine.Run(100), Is.EqualTo(100));
        }

        [Test]
        public void WriteWhereNothingAnswers_DoesNothing()
        {
            Amiga500Machine machine = Machine();
            machine.Bus.WriteMemory16(0x200000, 0x1234);
            Assert.That(machine.Bus.ReadMemory16(0x200000), Is.Zero, "the processor stands in the ROM");
        }

        [Test]
        public void SmallRom_IsSeenTwice()
        {
            byte[] rom = new byte[0x40000];
            rom[0x1234] = 0x5A;
            Amiga500Machine machine = new Amiga500Machine(0, rom);
            Assert.That(machine.Bus.ReadMemory(0xF81234), Is.EqualTo(0x5A));
            Assert.That(machine.Bus.ReadMemory(0xFC1234), Is.EqualTo(0x5A));
        }

        [Test]
        public void Cias_AnswerOnTheirOwnHalfOfTheBus()
        {
            Amiga500Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE301, 0xA5);
            machine.Bus.WriteMemory(0xBFD300, 0x5A);
            Assert.That(machine.Bus.ReadMemory(0xBFE301), Is.EqualTo(0xA5));
            Assert.That(machine.Bus.ReadMemory(0xBFD300), Is.EqualTo(0x5A));
            Assert.That(machine.Bus.ReadMemory16(0xBFC300), Is.EqualTo(0x5AA5), "both address lines low select both");
        }

        [TestCase(0, 0xC00000u)]
        [TestCase(512, 0xC80000u)]
        [TestCase(1536, 0xDE0000u)]
        public void RegistersAnswer_WhereNoSlowMemoryIs(int slowRam, uint firstRegisters)
        {
            Amiga500Machine machine = Machine(slowRam);
            machine.Bus.WriteMemory16(firstRegisters + 0x9A, 0x8004);
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(4));
            if (slowRam == 0) return;
            uint lastWord = 0xC00000 + ((uint)slowRam * 1024) - 2;
            machine.Bus.WriteMemory16(lastWord, 0x1234);
            Assert.That(machine.Bus.ReadMemory16(lastWord), Is.EqualTo(0x1234), "the last word of the memory");
            machine.Bus.WriteMemory16(0xC0009A, 0x7FFF);
            Assert.That(machine.Bus.ReadMemory16(0xC0009A), Is.EqualTo(0x7FFF));
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(4), "memory in front of the registers");
        }

        [Test]
        public void ResetInstruction_ResetsTheChipsButNotTheProcessor()
        {
            // Clear OVL, enable an interrupt bit, RESET, then stay in a loop.
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(
                0x13FC, 0x0003, 0x00BF, 0xE201,
                0x13FC, 0x0002, 0x00BF, 0xE001,
                0x33FC, 0x8004, 0x00DF, 0xF09A,
                0x4E70,
                0x60FE));
            machine.Run(3);
            Assert.That(machine.Bus.ReadMemory32(4), Is.Not.EqualTo(TestRom.Code));
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.EqualTo(4));
            machine.Run(3);
            Assert.That(machine.Bus.ReadMemory32(4), Is.EqualTo(TestRom.Code));
            Assert.That(machine.Bus.ReadMemory16(0xDFF01C), Is.Zero);
            Assert.That(machine.Processor.State.PC, Is.EqualTo(TestRom.Code + 26));
        }

        [Test]
        public void WrongRomSize_IsRefused()
        {
            Assert.That(() => new Amiga500Machine(0, new byte[1000]), Throws.ArgumentException.With.Message.Contains("256 KB or 512 KB"));
        }

        [Test]
        public void MissingRomVersion_IsSaidInTheReport()
        {
            Amiga500Machine machine = Machine();
            machine.ConfigureFromArgs(new[] { "--rom=no-such-version" });
            Assert.That(machine.RomReport.Count, Is.EqualTo(1));
            Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(machine.RomReport[0].IsCritical, Is.True);
        }
    }
}
