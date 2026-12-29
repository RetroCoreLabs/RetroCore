//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// What <see cref="CpuMC6809.WatchLogicalAccesses"/> tells of: the data an instruction is there for, and not the
    /// instruction's own bytes.
    /// </summary>
    [TestFixture]
    public sealed class CpuMC6809LogicalAccessWatchTests : CpuMC6809TestFixture
    {
        private const ushort Program = 0x0200;

        /// <summary>
        /// One instruction, watched and then no longer watched.
        /// </summary>
        /// <param name="code">
        /// The instruction in hexadecimal digits.
        /// </param>
        /// <param name="accesses">
        /// What is told, in order.
        /// </param>
        [TestCase("8644", "")]   // LDA #n
        [TestCase("B60300", "R0300=77")]   // LDA nn
        [TestCase("DC10", "R0010=F0 R0011=04")]   // LDD <n
        [TestCase("B70400", "W0400=33")]   // STA nn
        [TestCase("BF0400", "W0400=03 W0401=00")]   // STX nn
        [TestCase("7C0300", "R0300=77 W0300=78")]   // INC nn
        [TestCase("A601", "R0301=66")]   // LDA 1,X
        [TestCase("A69810", "R0310=03 R0311=00 R0300=77")]   // LDA [n,X]
        [TestCase("3410", "WFEFF=00 WFEFE=03")]   // PSHS X
        [TestCase("3510", "RFF00=34 RFF01=12")]   // PULS X
        [TestCase("BD0300", "WFEFF=03 WFEFE=02")]   // JSR nn
        [TestCase("7E0300", "")]   // JMP nn
        [TestCase("3001", "")]   // LEAX 1,X
        [TestCase("160003", "")]   // LBRA
        public void OneInstruction(string code, string accesses)
        {
            Convert.FromHexString(code).CopyTo(bus.Memory, Program);
            bus.Memory[0x0010] = 0xF0;
            bus.Memory[0x0011] = 0x04;
            bus.Memory[0x0300] = 0x77;
            bus.Memory[0x0301] = 0x66;
            bus.Memory[0x0310] = 0x03;
            bus.Memory[0x0311] = 0x00;
            bus.Memory[0xFF00] = 0x34;
            bus.Memory[0xFF01] = 0x12;
            cpu.Registers.A = 0x33;
            cpu.Registers.X = 0x0300;
            cpu.Registers.PC = Program;
            LogicalAccessNotes notes = new LogicalAccessNotes();
            cpu.WatchLogicalAccesses(notes.Note);

            cpu.ExecuteOne();

            Assert.That(notes.Take(), Is.EqualTo(accesses));

            cpu.WatchLogicalAccesses(null);
            cpu.Registers.PC = Program;
            cpu.ExecuteOne();
            Assert.That(notes.Take(), Is.Empty, "nothing is told after the end");
        }

        /// <summary>
        /// An interrupt writes the registers to the stack and reads its vector.
        /// </summary>
        [Test]
        public void AFastInterrupt_IsData()
        {
            bus.Memory[Program] = 0x12;    // NOP: the interrupt comes after one instruction more
            bus.Memory[0xFFF6] = 0x50;
            bus.Memory[0xFFF7] = 0x00;
            cpu.Registers.PC = Program;
            cpu.Registers.CC_F = false;
            cpu.RaiseInterrupt(IrqType.FIRQ);
            LogicalAccessNotes notes = new LogicalAccessNotes();
            cpu.WatchLogicalAccesses(notes.Note);

            for (int i = 0; i < 4 && cpu.Registers.PC != 0x5000; i++) cpu.ExecuteOne();

            Assert.That(notes.Take(), Does.StartWith("WFEFF=01 WFEFE=02 WFEFD=").And.EndsWith("RFFF6=50 RFFF7=00"));
        }
    }
}
