//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// A 6502 that reports its clocks before each access to data (<see cref="CpuMOS6502.AttachAccessClock"/>).
    /// The clock of each access is checked against appendix A of the "MCS6500 Family Hardware Manual".
    /// </summary>
    [TestFixture]
    public class Cpu6502AccessClockTests : Cpu6502TestFixture
    {
        // What the CPU reported, as "clock of the instruction, counted from 0: R or W address".
        private sealed class Notes : ICpuAccessClock
        {
            public readonly List<string> Accesses = new List<string>();
            public int Clocks;
            public int Wait;

            public int BeforeAccess(int clocks, uint address, bool isWrite)
            {
                Clocks += clocks;
                Accesses.Add($"{Clocks}:{(isWrite ? 'W' : 'R')}{address:X4}");
                Clocks += Wait;
                return Wait;
            }

            public void AfterInstruction(int clocks) => Clocks += clocks;
        }

        private Notes Run(params byte[] code)
        {
            Notes notes = new Notes();
            Bus.Load(0x1000, code);
            Bus.Load(0x0020, 0xF0, 0xC0);   // the pointer $C0F0 in page zero
            Cpu.Registers.State.PC = 0x1000;
            Cpu.Registers.State.X = 0x60;
            Cpu.Registers.State.Y = 0x05;
            Cpu.AttachAccessClock(notes);
            int cycles = Cpu.ExecuteOne();
            Assert.That(notes.Clocks, Is.EqualTo(cycles), "every clock is reported once");
            return notes;
        }

        [TestCase(new byte[] { 0xAD, 0xEC, 0xC0 }, 4, "3:RC0EC", TestName = "LDA abs")]
        [TestCase(new byte[] { 0xBD, 0x8C, 0xC0 }, 4, "3:RC0EC", TestName = "LDA abs,X in the page")]
        [TestCase(new byte[] { 0xBD, 0xC0, 0xC0 }, 5, "3:RC020 4:RC120", TestName = "LDA abs,X to the next page")]
        [TestCase(new byte[] { 0x8D, 0x30, 0xC0 }, 4, "3:WC030", TestName = "STA abs")]
        [TestCase(new byte[] { 0x9D, 0x8D, 0xC0 }, 5, "3:RC0ED 4:WC0ED", TestName = "STA abs,X")]
        [TestCase(new byte[] { 0xEE, 0x30, 0xC0 }, 6, "3:RC030 4:WC030 5:WC030", TestName = "INC abs")]
        [TestCase(new byte[] { 0xFE, 0x20, 0xC0 }, 7, "3:RC080 4:RC080 5:WC080 6:WC080", TestName = "INC abs,X")]
        [TestCase(new byte[] { 0xB1, 0x20 }, 5, "4:RC0F5", TestName = "LDA (zp),Y")]
        [TestCase(new byte[] { 0x91, 0x20 }, 6, "5:WC0F5", TestName = "STA (zp),Y")]
        [TestCase(new byte[] { 0xEA }, 2, "", TestName = "NOP")]
        public void AnAccess_IsReportedInItsOwnClock(byte[] code, int clocks, string accesses)
        {
            Notes notes = Run(code);

            Assert.That(string.Join(' ', notes.Accesses), Is.EqualTo(accesses));
            Assert.That(notes.Clocks, Is.EqualTo(clocks));
        }

        [Test]
        public void ClocksItHasToWait_MakeTheInstructionLonger()
        {
            Bus.Load(0x1000, 0xAD, 0xEC, 0xC0);
            Cpu.Registers.State.PC = 0x1000;
            Cpu.AttachAccessClock(new Notes { Wait = 7 });

            Assert.That(Cpu.ExecuteOne(), Is.EqualTo(11));
        }

        [Test]
        public void BothClocksAtOnce_AreRefused()
        {
            Cpu.AttachAccessClock(new Notes());

            Assert.That(() => Cpu.AttachBusClock(new TestBusClock()), Throws.TypeOf<InvalidOperationException>());
        }

        /// <summary>
        /// The IRQ pin is a level: while a part holds it, the interrupt comes again after each RTI.
        /// </summary>
        [Test]
        public void AnIrqThatIsHeld_ComesAgain()
        {
            Bus.Load(0x1000, 0xEA, 0xEA);
            Bus.Load(0x2000, 0xE6, 0x30, 0x40);     // INC $30, RTI
            Bus.Load(0xFFFE, 0x00, 0x20);
            Cpu.Registers.State.PC = 0x1000;
            Cpu.Registers.State.I = false;
            Cpu.AttachAccessClock(new Notes());

            Cpu.RaiseInterrupt(IrqType.IRQ);
            for (int i = 0; i < 9; i++) Cpu.ExecuteOne();   // three times: entry, INC, RTI
            Cpu.ClearInterrupt(IrqType.IRQ);
            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x30], Is.EqualTo(3));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(0x1001));
        }
    }
}
