//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// What <see cref="S370Cpu.WatchLogicalAccesses"/> tells of: the operands in storage, by logical address, and not
    /// the instruction's own bytes.
    /// </summary>
    /// <remarks>
    /// Translation is on, with the tables of <see cref="S370TranslationTests"/>: 4K pages, segment table at 1000, page
    /// table at 1100, logical pages 0 to 3 at the same real address, logical pages 5 and 6 both at real page 7.
    /// </remarks>
    [TestFixture]
    public sealed class S370LogicalAccessWatchTests
    {
        private const uint Program = 0x100;
        private const uint Subject = 0x200;
        private const ulong TranslatedPsw = 0x0408000000000100ul;

        private S370Cpu _cpu = null!;
        private byte[] _memory = null!;
        private LogicalAccessNotes _notes = null!;

        /// <summary>
        /// A System/370 with translation on, and general registers 2 and 3 at two logical pages of the same storage.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            (_cpu, _memory) = S370TestFixture.Create(S370Model.System370);
            _cpu.Registers.SetControl(0, 0x00800000);
            _cpu.Registers.SetControl(1, 0x00001000);
            Convert.FromHexString("F0001100").CopyTo(_memory, 0x1000);
            for (int page = 0; page < 16; page++) _memory[0x1101 + (page * 2)] = 0x08;
            for (int page = 0; page < 4; page++) _memory[0x1101 + (page * 2)] = (byte)(page << 4);
            _memory[0x110B] = 0x70;
            _memory[0x110D] = 0x70;
            Convert.FromHexString("A0A1A2A3A4A5A6A7").CopyTo(_memory, 0x7000);
            _memory[0x7FFF] = 0xC7;
            _notes = new LogicalAccessNotes();
        }

        private string RunOne(string code)
        {
            Convert.FromHexString(code).CopyTo(_memory, Program);
            _cpu.Registers.SetGeneral(1, 0x11223344);
            _cpu.Registers.SetGeneral(2, 0x5000);
            _cpu.Registers.SetGeneral(3, 0x6000);
            _cpu.Registers.Psw = TranslatedPsw;
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            return _notes.Take();
        }

        /// <summary>
        /// One instruction, watched and then no longer watched.
        /// </summary>
        /// <param name="code">
        /// The instruction in hexadecimal digits.
        /// </param>
        /// <param name="accesses">
        /// What is told, in order.
        /// </param>
        [TestCase("41102004", "")]   // LA 1,4(2)
        [TestCase("58102004", "R5004=A4 R5005=A5 R5006=A6 R5007=A7")]   // L 1,4(2)
        [TestCase("48103002", "R6002=A2 R6003=A3")]   // LH 1,2(3)
        [TestCase("43102000", "R5000=A0")]   // IC 1,0(2)
        [TestCase("50103000", "W6000=11 W6001=22 W6002=33 W6003=44")]   // ST 1,0(3)
        [TestCase("40102000", "W5000=33 W5001=44")]   // STH 1,0(2)
        [TestCase("92333000", "W6000=33")]   // MVI 0(3),X'33'
        [TestCase("58102FFF", "R5FFF=C7 R6000=A0 R6001=A1 R6002=A2")]   // L 1,4095(2): across two pages
        [TestCase("D20120043000", "R6000=A0 W5004=A0 R6001=A1 W5005=A1")]   // MVC 4(2,2),0(3)
        [TestCase("47F00100", "")]   // B X'100'
        public void OneInstruction(string code, string accesses)
        {
            Assert.That(_cpu.WatchLogicalAccesses(_notes.Note), Is.True);

            Assert.That(RunOne(code), Is.EqualTo(accesses));

            _cpu.WatchLogicalAccesses(null);
            Assert.That(RunOne(code), Is.Empty, "nothing is told after the end");
        }

        /// <summary>
        /// The instruction EXECUTE runs is fetched, not read; its operands are read.
        /// </summary>
        [Test]
        public void Execute_TellsOnlyTheOperandsOfItsSubject()
        {
            Convert.FromHexString("43002003").CopyTo(_memory, Subject);   // IC 0,3(2)
            _cpu.WatchLogicalAccesses(_notes.Note);

            Assert.That(RunOne("44000200"), Is.EqualTo("R5003=A3"));
        }
    }
}
