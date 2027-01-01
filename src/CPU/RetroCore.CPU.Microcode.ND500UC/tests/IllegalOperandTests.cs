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

        private void Run(byte[] code, int instructions = 1)
        {
            _trapped = false;
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 0x0BAD0001;
            CpuND500UC? engine = null;
            try
            {
                OracleRunner.RunMicroOnly(code, seed, [new OracleRunner.MemCell(Local + 8, 4, 0x11223344)], null, out _,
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
