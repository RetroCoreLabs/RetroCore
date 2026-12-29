//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// What <see cref="Cpu8080.WatchLogicalAccesses"/> tells of: the data an instruction is there for, and not the
    /// instruction's own bytes.
    /// </summary>
    [TestFixture]
    public sealed class Cpu8080LogicalAccessWatchTests : Cpu8080TestFixture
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
        [TestCase("3E44", "")]   // MVI A,n
        [TestCase("3A0003", "R0300=77")]   // LDA nn
        [TestCase("320004", "W0400=33")]   // STA nn
        [TestCase("2A1000", "R0010=F0 R0011=04")]   // LHLD nn
        [TestCase("220004", "W0400=00 W0401=03")]   // SHLD nn
        [TestCase("34", "R0300=77 W0300=78")]   // INR M
        [TestCase("3644", "W0300=44")]   // MVI M,n
        [TestCase("E5", "WFEFF=03 WFEFE=00")]   // PUSH H
        [TestCase("CD0003", "WFEFF=02 WFEFE=03")]   // CALL nn
        [TestCase("C9", "RFF00=34 RFF01=12")]   // RET
        [TestCase("C30003", "")]   // JMP nn
        [TestCase("E3", "RFF00=34 WFF00=00 RFF01=12 WFF01=03")]   // XTHL
        public void OneInstruction(string code, string accesses)
        {
            Convert.FromHexString(code).CopyTo(bus.Memory, Program);
            bus.Memory[0x0010] = 0xF0;
            bus.Memory[0x0011] = 0x04;
            bus.Memory[0x0300] = 0x77;
            bus.Memory[0xFF00] = 0x34;
            bus.Memory[0xFF01] = 0x12;
            cpu.Registers.A = 0x33;
            cpu.Registers.H = 0x03;
            cpu.Registers.L = 0x00;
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
    }
}
