//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The illegal operand specifier trap (ND-05.009.4, 6.5.5, table 13, 8.13 and 8.14; the terms are the
    /// gates 17B and 16B on sheet 4 of the trap board 5109).
    /// </summary>
    [TestFixture]
    public sealed class IllegalOperandTests
    {
        private const uint Local = 0x2000;
        private const uint IllegalOperandSpecifier = 1u << 2;
        private const uint IllegalValue = (uint)S1Status.IllegalOperandValue;
        private const int TrapEntry = 0x197;                // 000627B

        private bool _trapped;
        private uint _status;
        private uint _status2;
        private uint _p;
        private uint _register;
        private uint _cell;
        private bool _endOfOperation;

        private void Run(byte[] code, int instructions = 1, OracleRunner.MemCell[]? cells = null)
        {
            _trapped = false;
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 0x0BAD0001;
            CpuND500UC? engine = null;
            try
            {
                OracleRunner.MemCell[] all = new OracleRunner.MemCell[1 + (cells?.Length ?? 0)];
                all[0] = new OracleRunner.MemCell(Local + 8, 4, 0x11223344);
                cells?.CopyTo(all, 1);
                OracleRunner.RunMicroOnly(code, seed, all, null, out _,
                    microCompletions: instructions,
                    microSetup: cpu => engine = cpu,
                    microPerTick: cpu =>
                    {
                        if (!_trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            _trapped = true;
                            _status = cpu.Regs.S1;
                            _status2 = cpu.Regs.S2;
                            _p = cpu.Regs.P;
                            _register = cpu.Regs.X[0];
                            _endOfOperation = cpu.Regs.TrappedAtEop;
                            _cell = cpu.Memory!.Read(Local + 8, 4);
                        }
                    });
            }
            catch (Exception) when (_trapped)
            {
                // The trap has no handler in this set-up: the instruction never ends, or the trap routine
                // reports to the ND-100, which is not there.
            }

            Assert.That(engine!.Prefetch.Board.InstructionsTaken, Is.GreaterThan(0), "instructions on the prefetch board");
        }

        /// <summary>The specifier is illegal: the trap comes before anything is stored.</summary>
        /// <param name="code">The instruction.</param>
        [TestCase(new byte[] { 0x04, 0xCE, 0x12, 0x34 }, Description = "BY1 := a halfword constant")]
        [TestCase(new byte[] { 0x04, 0xCF, 1, 2, 3, 4 }, Description = "BY1 := a word constant")]
        [TestCase(new byte[] { 0x08, 0xCF, 1, 2, 3, 4 }, Description = "H1 := a word constant")]
        [TestCase(new byte[] { 0x0C, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8 }, Description = "W1 := a double constant")]
        [TestCase(new byte[] { 0x10, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8 }, Description = "F1 := a double constant")]
        [TestCase(new byte[] { 0xFC, 0x04, 0xCD, 1 }, Description = "BI1 := a byte constant")]
        [TestCase(new byte[] { 0x20, 0x05 }, Description = "W1 =: a constant")]
        [TestCase(new byte[] { 0x4A, 0x05 }, Description = "store zero in a constant")]
        [TestCase(new byte[] { 0x4F, 0x05 }, Description = "increment a constant")]
        [TestCase(new byte[] { 0xFD, 0x3C, 0x05 }, Description = "address of a constant")]
        [TestCase(new byte[] { 0xFD, 0x3C, 0xD1 }, Description = "address of a register")]
        [TestCase(new byte[] { 0x0C, 0xF2, 0xD1 }, Description = "DESC of a register")]
        [TestCase(new byte[] { 0x0C, 0xF2, 0x05 }, Description = "DESC of a constant")]
        [TestCase(new byte[] { 0x0C, 0xF2, 0xF2, 0x42 }, Description = "DESC of DESC")]
        [TestCase(new byte[] { 0x0C, 0xC8, 0xD1 }, Description = "ALT of a register")]
        [TestCase(new byte[] { 0x0C, 0xC8, 0x05 }, Description = "ALT of a constant")]
        [TestCase(new byte[] { 0x0C, 0xC0 }, Description = "address code 300B, not used")]
        [TestCase(new byte[] { 0x53, 0x05, 0x42 }, Description = "add to a constant")]
        [TestCase(new byte[] { 0x53, 0x42, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8 }, Description = "add a double constant to a word")]
        [TestCase(new byte[] { 0x53, 0xD0, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8 }, Description = "the same, to R1")]
        [TestCase(new byte[] { 0x1A, 0x42, 0x05 }, Description = "move to a constant")]
        [TestCase(new byte[] { 0xFC, 0x69, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8, 0x42, 0x42 }, Description = "ADD3, the first operand")]
        [TestCase(new byte[] { 0xFC, 0x69, 0x42, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8, 0x42 }, Description = "ADD3, the second operand")]
        [TestCase(new byte[] { 0xFC, 0x69, 0x42, 0x42, 0x05 }, Description = "ADD3, the third operand")]
        [TestCase(new byte[] { 0xFC, 0x69, 0x42, 0x42, 0xF2, 0xD1 }, Description = "ADD3 to DESC of a register")]
        [TestCase(new byte[] { 0xFD, 0x67, 0xF2, 0x44, 0x44 }, Description = "DESC of a string, 14.1")]
        [TestCase(new byte[] { 0xFD, 0x67, 0x44, 0xF2, 0x44 }, Description = "DESC of the second string")]
        [TestCase(new byte[] { 0xFD, 0x67, 0xD1, 0x44 }, Description = "a register is not a descriptor")]
        [TestCase(new byte[] { 0xFD, 0x67, 0x05, 0x44 }, Description = "a constant is not a descriptor")]
        [TestCase(new byte[] { 0xFE, 0x79, 0x42, 0x05, 0x01 }, Description = "block move to a constant")]
        [TestCase(new byte[] { 0xFE, 0x79, 0x42, 0xD1, 0x01 }, Description = "block move of words to a register: the microprogram finds it (003023B)")]
        [TestCase(new byte[] { 0xFD, 0x20, 0x42, 0xD1, 0x01 }, Description = "block move of bytes to a register")]
        [TestCase(new byte[] { 0xFC, 0xE0, 0x42, 0x42, 0x42 }, Description = "POLY, the degree is not a constant, 12.3")]
        public void Traps_AndNothingIsStored(byte[] code)
        {
            Run(code);
            Assert.That((_trapped, _status2 & IllegalOperandSpecifier, _p), Is.EqualTo((true, IllegalOperandSpecifier, OracleRunner.Program)));
            Assert.That((_register, _cell), Is.EqualTo((0x0BAD0001u, 0x11223344u)));
        }

        /// <summary>
        /// The instruction has done its work when it finds that it cannot store: the bit for an illegal value is in the status that the trap saves (Norsk Data's test program DESMODUR, module TRAP-N-4, table for
        /// the ND-500/I).
        /// </summary>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="expected">
        /// The bit for an illegal operand value of ST1.
        /// </param>
        [TestCase(new byte[] { 0xFC, 0xAC, 0x02, 0x14 }, IllegalValue, Description = "H SHA 2,24B")]
        [TestCase(new byte[] { 0xFC, 0xB0, 0x00, 0xCD, 0x28 }, IllegalValue, Description = "W SHR 0,50B")]
        [TestCase(new byte[] { 0xFC, 0xA8, 0x00, 0x00 }, 0u, Description = "BY SHL 0,0")]
        [TestCase(new byte[] { 0xFD, 0x31, 0x00, 0x00, 0x00, 0x06 }, IllegalValue, Description = "D LOOP 0,0,0")]
        [TestCase(new byte[] { 0xFD, 0x25, 0x00, 0x00, 0x05 }, 0u, Description = "D LOOPD 0,0")]
        public void StatusOfTheWorkBeforeTheStore(byte[] code, uint expected)
        {
            Run(code);
            Assert.That((_trapped, _status2 & IllegalOperandSpecifier, _status & IllegalValue), Is.EqualTo((true, IllegalOperandSpecifier, expected)));
        }

        /// <summary>
        /// 65 of the 71 instructions with an illegal operand specifier of Norsk Data's test program DESMODUR, module TRAP-N-4, table for the ND-500/I (data
        /// 5600H): each gives the trap, the program counter at the trap is that of the instruction, and the status is the one the table has.
        /// </summary>
        /// <remarks>
        /// The bytes are the program's own, with the instructions it runs first (CLR R1 to R3, W STZ). The program has its data and the two called
        /// routines in segment 1; here they are at the same addresses without the segment number. The program does not compare bits 5 to 7 of the status
        /// (the mask FFFFFF1F at 2596H), and case 34 of the table is marked as not run. The six cases left out (40 to 42, 45 to 47) are calls with an
        /// illegal argument: the trap comes in the routine, and the program counters the program compares are the ones in the trap frame, so they are
        /// tested where a trap frame is written (<c>TrapOfAProcessTests.IllegalArgumentOfACall</c>).
        /// </remarks>
        /// <param name="index">
        /// The number of the case in the table.
        /// </param>
        /// <param name="before">
        /// The instructions the program runs first.
        /// </param>
        /// <param name="count">
        /// How many instructions that is.
        /// </param>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="expected">
        /// The status the table has for it.
        /// </param>
        [TestCase(0, new byte[0], 0, new byte[] { 0xFC, 0x11, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "h2 =: 0")]
        [TestCase(1, new byte[0], 0, new byte[] { 0xFC, 0x0A, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 0x0u, Description = "b=: 1")]
        [TestCase(2, new byte[0], 0, new byte[] { 0xFC, 0x09, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "r=: 0")]
        [TestCase(3, new byte[0], 0, new byte[] { 0x19, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "by move 80065C8,0")]
        [TestCase(4, new byte[0], 0, new byte[] { 0x52, 0xCF, 0x00, 0x00, 0x00, 0x00, 0xC4, 0x08, 0x00, 0x65, 0xCC }, 0x0u, Description = "w swap 0,80065CC")]
        [TestCase(5, new byte[0], 0, new byte[] { 0x52, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 0x0u, Description = "w swap 80065C8,1")]
        [TestCase(6, new byte[0], 0, new byte[] { 0xFC, 0x56, 0xCF, 0x40, 0x80, 0x00, 0x00, 0xC4, 0x08, 0x00, 0x65, 0xD8 }, 0x0u, Description = "f add2 40800000,80065D8")]
        [TestCase(7, new byte[0], 0, new byte[] { 0xFC, 0x5C, 0xCC, 0x40, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC4, 0x08, 0x00, 0x65, 0xE4 }, 0x0u, Description = "d sub2 <double>,80065E4")]
        [TestCase(8, new byte[0], 0, new byte[] { 0xFC, 0x5E, 0xCF, 0x00, 0x00, 0x00, 0x01, 0xC4, 0x08, 0x00, 0x65, 0xCC }, 0x0u, Description = "h mul2 1,80065CC")]
        [TestCase(9, new byte[0], 0, new byte[] { 0xFC, 0x62, 0x01, 0xC4, 0x08, 0x00, 0x65, 0xCC }, 0x0u, Description = "by div2 1,80065CC")]
        [TestCase(10, new byte[0], 0, new byte[] { 0xFC, 0x67, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x14 }, 0x0u, Description = "by add3 80065C8,80065CC,14")]
        [TestCase(11, new byte[0], 0, new byte[] { 0xFC, 0x6D, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x14 }, 0x0u, Description = "h sub3 80065C8,80065CC,14")]
        [TestCase(12, new byte[0], 0, new byte[] { 0xFC, 0x73, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x14 }, 0x0u, Description = "w mul3 80065C8,80065CC,14")]
        [TestCase(13, new byte[0], 0, new byte[] { 0xFC, 0x7A, 0xC4, 0x08, 0x00, 0x65, 0xE0, 0xC4, 0x08, 0x00, 0x65, 0xE4, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "d div3 80065E0,80065E4,<double>")]
        [TestCase(14, new byte[0], 0, new byte[] { 0xFC, 0x20, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x00 }, 0x0u, Description = "by1 mul4 80065C8,80065CC,0")]
        [TestCase(15, new byte[0], 0, new byte[] { 0xFC, 0x31, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x00 }, 0x0u, Description = "h2 div4 80065C8,80065CC,0")]
        [TestCase(16, new byte[0], 0, new byte[] { 0xFC, 0x82, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x00 }, 0x0u, Description = "w3 umul 80065C8,80065CC,0")]
        [TestCase(17, new byte[0], 0, new byte[] { 0xFE, 0x4B, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x65, 0xCC, 0x00 }, 0x0u, Description = "w4 udiv 80065C8,80065CC,0")]
        [TestCase(18, new byte[0], 0, new byte[] { 0xFC, 0x85, 0x00 }, 0x0u, Description = "bi stz 0")]
        [TestCase(19, new byte[0], 0, new byte[] { 0xFC, 0x89, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "d set1 <double>")]
        [TestCase(20, new byte[0], 0, new byte[] { 0x4F, 0x00 }, 0x0u, Description = "w incr 0")]
        [TestCase(21, new byte[0], 0, new byte[] { 0xFC, 0x8E, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "f decr 0")]
        [TestCase(22, new byte[0], 0, new byte[] { 0xFC, 0xA8, 0x00, 0x00 }, 0x0u, Description = "by shl 0,0")]
        [TestCase(23, new byte[0], 0, new byte[] { 0xFC, 0xAC, 0x02, 0x14 }, 0x10000u, Description = "h sha 2,14")]
        [TestCase(24, new byte[0], 0, new byte[] { 0xFC, 0xB0, 0x00, 0xCD, 0x28 }, 0x10000u, Description = "w shr 0,28")]
        [TestCase(25, new byte[] { 0x84 }, 1, new byte[] { 0xFD, 0xD4, 0x00, 0x00 }, 0x0u, Description = "by1 putbi 0,0")]
        [TestCase(26, new byte[0], 0, new byte[] { 0xFE, 0x7E, 0x01, 0x00 }, 0x0u, Description = "h clebi 1,0")]
        [TestCase(27, new byte[0], 0, new byte[] { 0xFE, 0x82, 0x00, 0x00 }, 0x0u, Description = "w setbi 0,0")]
        [TestCase(28, new byte[0], 0, new byte[] { 0xFD, 0xF0, 0x00, 0x00, 0x00 }, 0x0u, Description = "h1 putbf 0,0,0")]
        [TestCase(29, new byte[] { 0x85 }, 1, new byte[] { 0xFC, 0xE0, 0xCF, 0x40, 0x40, 0x00, 0x00, 0xD1, 0xCF, 0x40, 0x40, 0x00, 0x00 }, 0x0u, Description = "f1 poly 40400000,r2")]
        [TestCase(30, new byte[0], 0, new byte[] { 0xFC, 0xE4, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC4, 0x08, 0x00, 0x65, 0xE0, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "d1 poly <double>,80065E0")]
        [TestCase(31, new byte[0], 0, new byte[] { 0xFC, 0xE1, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xCD, 0x01, 0xCF, 0x40, 0x40, 0x00, 0x00, 0xCF, 0x40, 0x40, 0x00, 0x00 }, 0x0u, Description = "f2 poly <double>,1,40400000")]
        [TestCase(32, new byte[0], 0, new byte[] { 0xFC, 0xE2, 0xCF, 0x40, 0x40, 0x00, 0x00, 0xCD, 0x01, 0xCF, 0x40, 0x40, 0x00, 0x00, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "f3 poly 40400000,1,40400000")]
        [TestCase(33, new byte[0], 0, new byte[] { 0xFE, 0x5C, 0xC4, 0x08, 0x00, 0x65, 0xE0, 0xC4, 0x08, 0x00, 0x65, 0xE4, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "d1 rem 80065E0,80065E4,<double>")]
        [TestCase(35, new byte[0], 0, new byte[] { 0xFC, 0xDF, 0x00, 0x00, 0x05 }, 0x0u, Description = "w loopi 0,0,503FDC3")]
        [TestCase(36, new byte[0], 0, new byte[] { 0xFD, 0x25, 0x00, 0x00, 0x05 }, 0x0u, Description = "d loopd 0,0,5")]
        [TestCase(37, new byte[0], 0, new byte[] { 0xFD, 0x31, 0x00, 0x00, 0x00, 0x06 }, 0x10000u, Description = "loop 0,0,0,6")]
        [TestCase(38, new byte[] { 0x84 }, 1, new byte[] { 0xB5, 0xC4, 0x08, 0x00, 0x6C, 0x3C, 0xD0 }, 0x0u, Description = "callg 8006C3C,r1")]
        [TestCase(39, new byte[] { 0x4A, 0xC4, 0x08, 0x00, 0x65, 0xC8 }, 1, new byte[] { 0xB5, 0xC4, 0x08, 0x00, 0x6C, 0x3C, 0xC4, 0x08, 0x00, 0x65, 0xC8 }, 0x0u, Description = "callg 8006C3C,80065C8")]
        [TestCase(43, new byte[] { 0x85 }, 1, new byte[] { 0xC3, 0x08, 0x00, 0x50, 0xC6, 0xD1 }, 0x0u, Description = "call 80050C6,r2")]
        [TestCase(44, new byte[] { 0x4A, 0xC4, 0x08, 0x00, 0x65, 0xC8 }, 1, new byte[] { 0xC3, 0x08, 0x00, 0x50, 0xC6, 0xC4, 0x08, 0x00, 0x65, 0xC8 }, 0x0u, Description = "call 80050C6,80065C8")]
        [TestCase(48, new byte[0], 0, new byte[] { 0xDC, 0x08, 0x00, 0x69, 0x1C, 0xCC, 0x41, 0x50, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xCC, 0x41, 0x90, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "init 800691C,<double>,<double>")]
        [TestCase(49, new byte[] { 0x84, 0x85, 0x86 }, 3, new byte[] { 0xFD, 0x66, 0xF2, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xC4, 0x08, 0x00, 0x67, 0x84 }, 0x0u, Description = "bi smove DESC(r3) 80065EC,8006784")]
        [TestCase(50, new byte[] { 0x84, 0x85 }, 2, new byte[] { 0xFD, 0x67, 0xCF, 0x00, 0x00, 0x00, 0x01, 0xC4, 0x08, 0x00, 0x67, 0x84 }, 0x0u, Description = "by smove 1,8006784")]
        [TestCase(51, new byte[] { 0x84, 0x85, 0x86 }, 3, new byte[] { 0xFD, 0x68, 0xD2, 0xC4, 0x08, 0x00, 0x67, 0x84 }, 0x0u, Description = "h smove r3,8006784")]
        [TestCase(52, new byte[] { 0x84, 0x85, 0x86 }, 3, new byte[] { 0xFD, 0x69, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xF2, 0xC4, 0x08, 0x00, 0x67, 0x84 }, 0x0u, Description = "w smove 80065EC,DESC(r3) 8006784")]
        [TestCase(53, new byte[] { 0x84, 0x85 }, 2, new byte[] { 0xFD, 0x6A, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 0x0u, Description = "f smove 80065EC,1")]
        [TestCase(54, new byte[] { 0x84, 0x85, 0x86 }, 3, new byte[] { 0xFD, 0x6B, 0xC4, 0x08, 0x00, 0x67, 0x84, 0xD2 }, 0x0u, Description = "d smove 8006784,r3")]
        [TestCase(55, new byte[] { 0x84, 0x85 }, 2, new byte[] { 0xFD, 0x74, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xC4, 0x08, 0x00, 0x67, 0x84, 0x00 }, 0x0u, Description = "by smvtr 80065EC,8006784,0")]
        [TestCase(56, new byte[] { 0x84, 0x85, 0x86 }, 3, new byte[] { 0xFD, 0x74, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xC4, 0x08, 0x00, 0x67, 0x84, 0xD2 }, 0x0u, Description = "by smvtr 80065EC,8006784,r3")]
        [TestCase(57, new byte[] { 0x84, 0x85 }, 2, new byte[] { 0xFD, 0xB2, 0xF1, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xC4, 0x08, 0x00, 0x69, 0x1C }, 0x0u, Description = "by sspan DESC(r2) 80065EC,80065C8,800691C")]
        [TestCase(58, new byte[] { 0x84 }, 1, new byte[] { 0xFD, 0xB2, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0x00 }, 0x0u, Description = "by sspan 80065EC,80065C8,0")]
        [TestCase(59, new byte[] { 0x84, 0x86 }, 2, new byte[] { 0xFD, 0xB2, 0xC4, 0x08, 0x00, 0x65, 0xEC, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xD2 }, 0x0u, Description = "by sspan 80065EC,80065C8,r3")]
        [TestCase(60, new byte[0], 0, new byte[] { 0xFE, 0x79, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xCF, 0x00, 0x00, 0x00, 0x00, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "w bmove 80065C8,0,0")]
        [TestCase(61, new byte[0], 0, new byte[] { 0xFE, 0x7B, 0xC4, 0x08, 0x00, 0x65, 0xE0, 0xD0, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "d bmove 80065E0,r1,0")]
        [TestCase(62, new byte[0], 0, new byte[] { 0xFD, 0x50, 0xC4, 0x08, 0x00, 0x65, 0xC8, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "h wconv 80065C8,0")]
        [TestCase(63, new byte[0], 0, new byte[] { 0xFE, 0x20, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 0x0u, Description = "bi1 laddr 1")]
        [TestCase(64, new byte[0], 0, new byte[] { 0xFE, 0x2D, 0xD0 }, 0x0u, Description = "d2 laddr r1")]
        [TestCase(65, new byte[0], 0, new byte[] { 0xBE, 0xCF, 0x00, 0x00, 0x00, 0x02 }, 0x0u, Description = "w rladdr 2")]
        [TestCase(66, new byte[0], 0, new byte[] { 0xFC, 0x5A, 0xD0 }, 0x0u, Description = "by rladdr r1")]
        [TestCase(67, new byte[0], 0, new byte[] { 0xFD, 0x37, 0xCE, 0x00, 0x02 }, 0x0u, Description = "h bladdr 2")]
        [TestCase(68, new byte[0], 0, new byte[] { 0xFD, 0x63, 0xD1 }, 0x0u, Description = "w bladdr r2")]
        [TestCase(69, new byte[0], 0, new byte[] { 0xFD, 0x40, 0x00 }, 0x0u, Description = "by tset 0")]
        [TestCase(70, new byte[0], 0, new byte[] { 0xFD, 0x40, 0xD0 }, 0x0u, Description = "by tset r1")]
        [TestCase(71, new byte[0], 0, new byte[] { 0xFE, 0x38, 0xCF, 0x00, 0x00, 0x00, 0x00 }, 0x0u, Description = "a1=: 0")]
        public void TableOfTheTestProgram(int index, byte[] before, int count, byte[] code, uint expected)
        {
            byte[] all = new byte[before.Length + code.Length];
            before.CopyTo(all, 0);
            code.CopyTo(all, before.Length);
            for (int i = 0; i + 2 < all.Length; i++)
            {
                // An address in segment 1 (data, CALL and INIT).
                if ((all[i] == 0xC4 || all[i] == 0xC3 || all[i] == 0xDC) && all[i + 1] == 0x08 && all[i + 2] == 0x00)
                {
                    all[i + 1] = 0;
                }
            }

            // The two string descriptors, the addresses of the two routines for CALLG, and the routines: ENTD, NOOP, RETD and ENTS 28H, NOOP, RET.
            Run(all, count + 1, [new OracleRunner.MemCell(0x65EC, 4, 2), new OracleRunner.MemCell(0x65F0, 4, 0x65F4), new OracleRunner.MemCell(0x6784, 4, 2), new OracleRunner.MemCell(0x6788, 4, 0x678C),
                new OracleRunner.MemCell(0x6C3C, 4, 0x50C6), new OracleRunner.MemCell(0x6C40, 4, 0x50C9), new OracleRunner.MemCell(0x50C6, 4, 0x9C0382B8), new OracleRunner.MemCell(0x50CA, 4, 0xCF000000),
                new OracleRunner.MemCell(0x50CE, 4, 0x28038000)]);
            Assert.That((_trapped, _status2 & IllegalOperandSpecifier, _p.ToString("X"), (_status & 0xFFFFFF1F).ToString("X")),
                Is.EqualTo((true, IllegalOperandSpecifier, (OracleRunner.Program + (uint)before.Length).ToString("X"), expected.ToString("X"))), $"case {index}");
        }

        /// <summary>
        /// W MOVE to a constant: the zero and sign bits that the trap saves are those of the first operand, not the ones from before the instruction.
        /// </summary>
        /// <remarks>
        /// 000020B takes the first operand and saves the status (<c>ST,SAVA</c>) before 001121B comes to the second operand, which cannot be stored to.
        /// </remarks>
        /// <param name="value">
        /// The first operand, the word at B.8.
        /// </param>
        /// <param name="zero">
        /// The zero bit before the instruction.
        /// </param>
        /// <param name="negative">
        /// The sign bit before the instruction.
        /// </param>
        /// <param name="expected">
        /// Zero (20) and sign (80) at the trap, hexadecimal.
        /// </param>
        [TestCase(0x80001234u, 1, 0, 0x80u)]
        [TestCase(0u, 0, 1, 0x20u)]
        [TestCase(0x1234u, 1, 1, 0u)]
        public void Move_StatusIsThatOfTheFirstOperand(uint value, int zero, int negative, uint expected)
        {
            bool trapped = false;
            uint status = 0;
            uint status2 = 0;
            try
            {
                OracleRunner.RunMicroOnly([0x1A, 0x42, 0x07], new OracleState { B = Local, Zro = zero, Sgn = negative }, [new OracleRunner.MemCell(Local + 8, 4, value)], null, out _,
                    microPerTick: cpu =>
                    {
                        if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            trapped = true;
                            status = cpu.Regs.S1;
                            status2 = cpu.Regs.S2;
                        }
                    });
            }
            catch (Exception) when (trapped)
            {
                // The trap routine has nobody to report to here.
            }

            Assert.That((trapped, status2 & IllegalOperandSpecifier, (status & 0xA0).ToString("X")), Is.EqualTo((true, IllegalOperandSpecifier, expected.ToString("X"))));
        }

        /// <summary>The widest constant of each type, and registers where they are legal.</summary>
        /// <param name="code">The instruction.</param>
        [TestCase(new byte[] { 0x04, 0xCD, 0x12 })]
        [TestCase(new byte[] { 0x08, 0xCE, 0x12, 0x34 })]
        [TestCase(new byte[] { 0x0C, 0xCF, 1, 2, 3, 4 })]
        [TestCase(new byte[] { 0x10, 0xCF, 1, 2, 3, 4 })]
        [TestCase(new byte[] { 0xFC, 0x04, 0x01 })]
        [TestCase(new byte[] { 0x20, 0xD1 })]
        [TestCase(new byte[] { 0x4F, 0xD1 })]
        public void LegalOnes_DoNotTrap(byte[] code)
        {
            Run(code);
            Assert.That(_trapped, Is.False);
        }

        /// <summary>
        /// The instruction before is finished; P is the one with the illegal operand. The word that is
        /// stopped is the first of the load, 000002B, which has EOP (trap information, bit 0).
        /// </summary>
        [Test]
        public void TheInstructionBefore_IsFinished()
        {
            Run([0x0C, 0x05, 0x0C, 0xCC, 1, 2, 3, 4, 5, 6, 7, 8], 2);
            Assert.That((_trapped, _register, _p, _endOfOperation), Is.EqualTo((true, 5u, OracleRunner.Program + 2, true)));
        }
    }
}
