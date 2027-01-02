//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// What <see cref="CpuZ80.WatchLogicalAccesses"/> tells of: the data an instruction is there for, and not the
    /// instruction's own bytes.
    /// </summary>
    [TestFixture]
    public sealed class CpuZ80LogicalAccessWatchTests : CpuZ80TestFixture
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
        [TestCase("3E44", "")]   // LD A,n
        [TestCase("3A0003", "R0300=77")]   // LD A,(nn)
        [TestCase("320004", "W0400=33")]   // LD (nn),A
        [TestCase("2A1000", "R0010=F0 R0011=04")]   // LD HL,(nn)
        [TestCase("220004", "W0400=00 W0401=03")]   // LD (nn),HL
        [TestCase("34", "R0300=77 W0300=78")]   // INC (HL)
        [TestCase("E5", "WFEFF=03 WFEFE=00")]   // PUSH HL
        [TestCase("CD0003", "WFEFF=02 WFEFE=03")]   // CALL nn
        [TestCase("C30003", "")]   // JP nn
        [TestCase("DD360144", "W0301=44")]   // LD (IX+d),n
        [TestCase("DD7701", "W0301=33")]   // LD (IX+d),A
        [TestCase("DDCB00C6", "R0300=77 W0300=77")]   // SET 0,(IX+d)
        [TestCase("EDA0", "R0300=77 W0400=77")]   // LDI
        [TestCase("ED4B1000", "R0010=F0 R0011=04")]   // LD BC,(nn)
        public void OneInstruction(string code, string accesses)
        {
            Convert.FromHexString(code).CopyTo(Bus.Memory, Program);
            Bus.Memory[0x0010] = 0xF0;
            Bus.Memory[0x0011] = 0x04;
            Bus.Memory[0x0300] = 0x77;
            Cpu.Registers.A = 0x33;
            Cpu.Registers.HL = 0x0300;
            Cpu.Registers.DE = 0x0400;
            Cpu.Registers.BC = 0x0002;
            Cpu.Registers.IX = 0x0300;
            Cpu.Registers.PC = Program;
            LogicalAccessNotes notes = new LogicalAccessNotes();
            Cpu.WatchLogicalAccesses(notes.Note);

            Cpu.ExecuteOne();

            Assert.That(notes.Take(), Is.EqualTo(accesses));

            Cpu.WatchLogicalAccesses(null);
            Cpu.Registers.PC = Program;
            Cpu.ExecuteOne();
            Assert.That(notes.Take(), Is.Empty, "nothing is told after the end");
        }

        /// <summary>
        /// An interrupt in mode 2 reads its vector from a table in memory, after it has pushed the program counter:
        /// "seven to fetch the lower eight bits from the interrupting device, six to save the program counter, and six
        /// to obtain the jump address" (Zilog, "Z80 CPU User Manual", UM008011-0816, p. 20).
        /// </summary>
        [Test]
        public void AnInterruptInMode2_ReadsItsTable()
        {
            Bus.Memory[0x4010] = 0x00;
            Bus.Memory[0x4011] = 0x50;
            Cpu.Registers.PC = Program;
            Cpu.Registers.I = 0x40;
            Cpu.Registers.InterruptMode = InterruptMode.Mode2;
            Cpu.Registers.IFF1 = true;
            LogicalAccessNotes notes = new LogicalAccessNotes();
            Cpu.WatchLogicalAccesses(notes.Note);

            Cpu.SetINT(0x10);
            Cpu.ExecuteOne();

            Assert.That(notes.Take(), Is.EqualTo("WFEFF=02 WFEFE=00 R4010=00 R4011=50"));
        }
    }
}
