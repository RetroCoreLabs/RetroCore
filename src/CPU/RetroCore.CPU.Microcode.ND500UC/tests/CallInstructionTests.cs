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
    /// CALL, CALLG and the entry point instructions (ND-05.009.4, 13.7 to 13.10). The entry point
    /// instruction fetches the arguments of the caller: 002435B points the prefetch at them, and each comes with PRF,FADC or, the last, PRF,PCONT.
    /// </summary>
    [TestFixture]
    public sealed class CallInstructionTests
    {
        private const uint Program = OracleRunner.Program;
        private const uint Target = 0x5100;
        private const uint OldB = 0x6000;
        private const uint NewB = 0x7000;
        private const uint TopOfStack = 0xF000;
        private const uint IllegalOperandSpecifier = 1u << 2;
        private const int TrapEntry = 0x197;                // 000627B

        // Operand specifiers.
        private const byte Demand = 0xCE;                   // a halfword constant follows
        private static readonly byte[] Call = [0xC3, 0x00, 0x00, 0x51, 0x00];
        private static readonly byte[] EntsBig = [0xB8, Demand, 0x01, 0x00];

        private long _taken;
        private uint _saved;

        private static byte[] Build(byte[] call, byte count, byte[] arguments, byte[] entry, out uint after)
        {
            byte[] code = new byte[Target - Program + entry.Length + 2];
            Array.Fill(code, (byte)0x03);
            call.CopyTo(code, 0);
            code[call.Length] = count;
            arguments.CopyTo(code, call.Length + 1);
            after = Program + (uint)(call.Length + 1 + arguments.Length);
            entry.CopyTo(code, (int)(Target - Program));
            code[^2] = 0x0C;                                // W1 := 7, the first instruction of the subroutine
            code[^1] = 0x07;
            return code;
        }

        private uint[] Run(byte[] code, uint[] cells, int instructions = 2)
        {
            OracleState seed = new OracleState { B = OldB, Tos = TopOfStack };
            seed.X[2] = 5;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(OldB + 8, 4, NewB), new OracleRunner.MemCell(OldB + 0x20, 4, 0x8800),
                new OracleRunner.MemCell(OldB + 0x24, 4, 9), new OracleRunner.MemCell(OldB + 0x28, 4, 0x9000),
                new OracleRunner.MemCell(OldB + 0x2C, 4, Target),
                new OracleRunner.MemCell(OldB + 0x30, 4, 8), new OracleRunner.MemCell(OldB + 0x34, 4, 0x9100),
                new OracleRunner.MemCell(0x9114, 4, 0x200),
            ];
            OracleRunner.MemCell[] check = new OracleRunner.MemCell[cells.Length];
            for (int i = 0; i < check.Length; i++)
            {
                check[i] = new OracleRunner.MemCell(cells[i], 4, 0);
            }

            OracleState state = OracleRunner.RunMicroOnly(code, seed, memory, check, out uint[] values, instructions, microInspect: cpu =>
            {
                _taken = cpu.Prefetch.Board.InstructionsTaken;
                _saved = cpu.Regs.Am[30];
            });
            Assert.That(state.X[0], Is.EqualTo(7u), "the first instruction of the subroutine");
            return values;
        }

        /// <summary>
        /// Twenty arguments: the instruction allows up to 255. The return address is after the last one, and the call, the entry point,
        /// the instruction after it and the one that is fetched ahead are on the prefetch board.
        /// </summary>
        [Test]
        public void TwentyArguments()
        {
            byte[] arguments = new byte[20];
            uint[] cells = new uint[23];
            for (int i = 0; i < arguments.Length; i++)
            {
                arguments[i] = (byte)(0x40 + i);            // B + 4 * i
                cells[i + 3] = NewB + 20 + (4 * (uint)i);
            }

            cells[0] = NewB;
            cells[1] = NewB + 4;
            cells[2] = NewB + 16;
            uint[] frame = Run(Build(Call, 20, arguments, EntsBig, out uint after), cells);
            Assert.That((frame[0], frame[1], frame[2]), Is.EqualTo((OldB, after, 20u)), "PREVB, RETA and N");
            for (int i = 0; i < arguments.Length; i++)
            {
                Assert.That(frame[i + 3], Is.EqualTo(OldB + (4 * (uint)i)), $"argument {i + 1}");
            }

            Assert.That(_taken, Is.EqualTo(4L));
        }

        /// <summary>
        /// 002341B saves P, the address of the CALL itself. The trap routine starts the prefetch there again (012337B), and 010506B
        /// then looks at the operation code to know whether it was CALL or CALLG.
        /// </summary>
        [Test]
        public void SavedAddress_IsThatOfTheCall()
        {
            Run(Build(Call, 1, [0x44], EntsBig, out _), []);
            Assert.That(_saved, Is.EqualTo(Program));
        }

        /// <summary>
        /// The kinds of argument that have an address; a word is the type of all of them. The descriptor is red, see BUGS.md: its two
        /// words select a condition of their own, and 002455B then tests that instead of COND,DATOP from 002440B.
        /// </summary>
        /// <param name="argument">The operand specifier.</param>
        /// <param name="expected">The address.</param>
        [TestCase(new byte[] { 0xC4, 0x00, 0x00, 0x80, 0x00 }, 0x8000u, Description = "absolute")]
        [TestCase(new byte[] { 0xC1, 0x30 }, OldB + 0x30, Description = "local")]
        [TestCase(new byte[] { 0xC5, 0x20 }, 0x8800u, Description = "IND(B.40B)")]
        [TestCase(new byte[] { 0xD6, 0x20 }, OldB + 0x20 + 20, Description = "B.40B(R3), 5 words further")]
        [TestCase(new byte[] { 0xF2, 0xC1, 0x24 }, 0x9000u + 20, Description = "DESC(B.44B)(R3)")]
        public void ArgumentAddress(byte[] argument, uint expected)
        {
            byte[] two = new byte[argument.Length + 1];
            argument.CopyTo(two, 0);
            two[^1] = 0x44;
            uint[] frame = Run(Build(Call, 2, two, EntsBig, out uint after), [NewB + 4, NewB + 16, NewB + 20, NewB + 24]);
            Assert.That((frame[0], frame[1], frame[2], frame[3]), Is.EqualTo((after, 2u, expected, OldB + 16)));
        }

        /// <summary>CALLG takes the address of the subroutine from its first operand.</summary>
        /// <param name="call">CALLG and that operand.</param>
        [TestCase(new byte[] { 0xB5, 0xCF, 0x00, 0x00, 0x51, 0x00 }, Description = "a constant")]
        [TestCase(new byte[] { 0xB5, 0xC1, 0x2C }, Description = "memory")]
        public void CallGeneral(byte[] call)
        {
            uint[] frame = Run(Build(call, 2, [0x44, 0x45], EntsBig, out uint after), [NewB + 4, NewB + 16, NewB + 20, NewB + 24]);
            Assert.That((frame[0], frame[1], frame[2], frame[3]), Is.EqualTo((after, 2u, OldB + 16, OldB + 20)));
            Assert.That((_taken, _saved), Is.EqualTo((4L, Program)));
        }

        /// <summary>
        /// ENTSN and ENTFN store no more arguments than their last operand says. 002464B passes the rest, and the return address is
        /// still after all of them.
        /// </summary>
        /// <param name="entry">The entry point instruction.</param>
        /// <param name="stored">How many are stored.</param>
        [TestCase(new byte[] { 0xBA, Demand, 0x01, 0x00, 0x03 }, 3, Description = "ENTSN, 3")]
        [TestCase(new byte[] { 0xBA, Demand, 0x01, 0x00, 0x11 }, 17, Description = "ENTSN, one less than there are")]
        [TestCase(new byte[] { 0xBA, Demand, 0x01, 0x00, 0x12 }, 18, Description = "ENTSN, all")]
        [TestCase(new byte[] { 0xDE, 0x00, 0x00, 0x70, 0x00, 0x03 }, 3, Description = "ENTFN, 3")]
        [TestCase(new byte[] { 0xDE, 0x00, 0x00, 0x70, 0x00, 0x1F }, 18, Description = "ENTFN, all")]
        public void MaximumNumberOfArguments(byte[] entry, int stored)
        {
            byte[] arguments = new byte[18];
            Array.Fill(arguments, (byte)0x44);
            uint[] frame = Run(Build(Call, 18, arguments, entry, out uint after),
                [NewB + 4, NewB + 16, NewB + 16 + (4 * (uint)stored), NewB + 20 + (4 * (uint)stored)]);
            Assert.That((frame[0], frame[1]), Is.EqualTo((after, (uint)stored)), "RETA and N");
            Assert.That((frame[2], frame[3]), Is.EqualTo((OldB + 16, 0u)), "the last one stored, and the place after it");
            Assert.That(_taken, Is.EqualTo(4L));
        }

        /// <summary>The other entry points, with and without an argument.</summary>
        /// <param name="entry">The entry point instruction.</param>
        /// <param name="count">Number of arguments.</param>
        [TestCase(new byte[] { 0xDD, 0x00, 0x00, 0x70, 0x00 }, 0, Description = "ENTF")]
        [TestCase(new byte[] { 0xDD, 0x00, 0x00, 0x70, 0x00 }, 1, Description = "ENTF, 1 argument")]
        [TestCase(new byte[] { 0xDF, 0x00, 0x00, 0x70, 0x00, Demand, 0x01, 0x00, Demand, 0x10, 0x00 }, 0, Description = "ENTM")]
        [TestCase(new byte[] { 0xDF, 0x00, 0x00, 0x70, 0x00, Demand, 0x01, 0x00, Demand, 0x10, 0x00 }, 1, Description = "ENTM, 1 argument")]
        [TestCase(new byte[] { 0xB8, Demand, 0x01, 0x00 }, 0, Description = "ENTS")]
        public void OtherEntryPoints(byte[] entry, int count)
        {
            byte[] arguments = count == 0 ? [] : [0x44];
            uint[] frame = Run(Build(Call, (byte)count, arguments, entry, out uint after), [NewB, NewB + 4, NewB + 16, NewB + 20]);
            Assert.That((frame[0], frame[1], frame[2], frame[3]), Is.EqualTo((OldB, after, (uint)count, count == 0 ? 0u : OldB + 16)));
            Assert.That(_taken, Is.EqualTo(4L));
        }

        /// <summary>ENTD makes no frame.</summary>
        [Test]
        public void EnterDirectly()
        {
            Run(Build(Call, 0, [], [0x9C], out _), []);
            Assert.That(_taken, Is.EqualTo(4L));
        }

        /// <summary>INIT is not the target of a call.</summary>
        [Test]
        public void InitializeStack()
        {
            uint[] frame = Run([0xDC, 0x00, 0x00, 0x70, 0x00, Demand, 0x01, 0x00, Demand, 0x10, 0x00, 0x0C, 0x07],
                [NewB, NewB + 4, NewB + 8]);
            Assert.That((frame[0], frame[1], frame[2], _taken), Is.EqualTo((0u, 0u, NewB + 0x100, 3L)));
        }

        /// <summary>
        /// The stack demand out of an array: DESC(6030H)(R3). These instructions begin with steps without an operand, so the jump through the map is done when the
        /// descriptor comes, and the microprogram has to come back to the instruction (000565B), not jump through the map again (000571B).
        /// </summary>
        /// <param name="entry">
        /// The instruction.
        /// </param>
        /// <param name="call">
        /// True when it is the target of a call.
        /// </param>
        [TestCase(new byte[] { 0xDC, 0x00, 0x00, 0x70, 0x00, 0xF2, 0xC4, 0x00, 0x00, 0x60, 0x30, 0xF2, 0xC4, 0x00, 0x00, 0x60, 0x30 }, false, Description = "INIT")]
        [TestCase(new byte[] { 0xDF, 0x00, 0x00, 0x70, 0x00, 0xF2, 0xC4, 0x00, 0x00, 0x60, 0x30, 0xCE, 0x10, 0x00 }, true, Description = "ENTM")]
        public void DemandByDescriptor(byte[] entry, bool call)
        {
            byte[] code = call ? Build(Call, 0, [], entry, out _) : [.. entry, 0x0C, 0x07];
            uint[] frame = Run(code, [NewB + 8]);
            Assert.That((frame[0], _taken), Is.EqualTo((NewB + 0x200, call ? 4L : 3L)));
        }

        /// <summary>
        /// "Other data types which are not constants will cause an illegal operand specifier trap condition" (the number of arguments,
        /// 13.8), and so does an argument that is a register or a constant. The microprogram tests both itself, 002343B and 002455B.
        /// </summary>
        /// <param name="count">The number of arguments.</param>
        /// <param name="argument">The argument.</param>
        [TestCase((byte)0x44, (byte)0x44, Description = "the number is in memory")]
        [TestCase((byte)0xD1, (byte)0x44, Description = "the number is in a register")]
        [TestCase((byte)0x01, (byte)0xD1, Description = "an argument in a register")]
        [TestCase((byte)0x01, (byte)0x05, Description = "a constant argument")]
        public void IllegalOperand(byte count, byte argument)
        {
            ExpectIllegalOperand(Build(Call, count, [argument], EntsBig, out _), count == 1 ? 2 : 1);
        }

        /// <summary>
        /// ENTSN with a maximum of 0 and a call with one argument. The microprogram traps, whatever was meant: 002462B still has the
        /// condition "result is zero" from 002456B, and the word before it, 002457B, passes P.
        /// </summary>
        [Test]
        public void MaximumOfZero_Traps()
        {
            ExpectIllegalOperand(Build(Call, 1, [0x44], [0xBA, Demand, 0x01, 0x00, 0x00], out _), 2);
        }

        /// <summary>"The parameters to the subroutine entry point instructions may not be prefixed by the operand specifier prefix ALT" (13.10).</summary>
        /// <param name="entry">The entry point instruction, with ALT(B.8) as an operand.</param>
        [TestCase(new byte[] { 0xB8, 0xC8, 0x42 }, Description = "ENTS")]
        [TestCase(new byte[] { 0xBA, 0xC8, 0x42, 0x01 }, Description = "ENTSN, the stack demand")]
        [TestCase(new byte[] { 0xBA, 0x42, 0xC8, 0x44 }, Description = "ENTSN, the maximum")]
        [TestCase(new byte[] { 0xDF, 0x00, 0x00, 0x70, 0x00, 0xC8, 0x42, 0x42 }, Description = "ENTM, the first demand")]
        [TestCase(new byte[] { 0xDF, 0x00, 0x00, 0x70, 0x00, 0x42, 0xC8, 0x42 }, Description = "ENTM, the second demand")]
        [TestCase(new byte[] { 0xDE, 0x00, 0x00, 0x70, 0x00, 0xC8, 0x44 }, Description = "ENTFN, the maximum")]
        public void AlternativeParameterOfAnEntryPoint_Traps(byte[] entry)
        {
            ExpectIllegalOperand(Build(Call, 0, [], entry, out _), 2);
        }

        /// <summary>"The arguments may not be prefixed by the operand specifier prefix ALT" (13.7); the entry point fetches them.</summary>
        /// <param name="count">The number of arguments.</param>
        /// <param name="arguments">The arguments, one of them ALT(B.16).</param>
        [TestCase((byte)1, new byte[] { 0xC8, 0x44 })]
        [TestCase((byte)2, new byte[] { 0x42, 0xC8, 0x44 })]
        public void AlternativeArgument_Traps(byte count, byte[] arguments)
        {
            ExpectIllegalOperand(Build(Call, count, arguments, EntsBig, out _), 2);
        }

        /// <summary>"The address operand may not be prefixed by the operand specifier prefix ALT" (13.2).</summary>
        [Test]
        public void AlternativeAddressOfJumpGeneral_Traps()
        {
            ExpectIllegalOperand([0xB4, 0xC8, 0x42], 1);
        }

        /// <summary>
        /// The call writes L before it knows what is at the subroutine address: the address after the number of arguments. The entry point instruction moves L
        /// past the arguments. With no entry point instruction there, the instruction sequence error comes with L at the first argument, and the saved address is that of the call.
        /// </summary>
        /// <remarks>
        /// 002345B is <c>A,P D,L SET COND,ENTER PRF,START</c>: L is loaded from P, which stands after the number of arguments, in the same word that starts the
        /// fetch at the subroutine. 002346B tests whether an entry point instruction came; if not, 002350B, 002351B and 002353B set bit 3 of S2 and go to the
        /// trap entry 000627B.
        /// </remarks>
        /// <param name="call">
        /// The call with its number of arguments and the arguments.
        /// </param>
        /// <param name="entry">
        /// Whether ENTS is at the subroutine address.
        /// </param>
        /// <param name="link">
        /// L afterwards, as a distance from the call.
        /// </param>
        [TestCase(new byte[] { 0xB5, 0xCF, 0x00, 0x00, 0x51, 0x00, 0x00 }, false, 7u, Description = "CALLG, no argument, no entry point")]
        [TestCase(new byte[] { 0xB5, 0xCF, 0x00, 0x00, 0x51, 0x00, 0x02, 0x44, 0x45 }, false, 7u, Description = "CALLG, 2 arguments, no entry point")]
        [TestCase(new byte[] { 0xC3, 0x00, 0x00, 0x51, 0x00, 0x02, 0x44, 0x45 }, false, 6u, Description = "CALL, 2 arguments, no entry point")]
        [TestCase(new byte[] { 0xB5, 0xCF, 0x00, 0x00, 0x51, 0x00, 0x00 }, true, 7u, Description = "CALLG, no argument, ENTS")]
        [TestCase(new byte[] { 0xB5, 0xCF, 0x00, 0x00, 0x51, 0x00, 0x02, 0x44, 0x45 }, true, 9u, Description = "CALLG, 2 arguments, ENTS")]
        public void LinkRegister(byte[] call, bool entry, uint link)
        {
            const uint InstructionSequenceError = 1u << 3;
            byte[] code = new byte[Target - Program + 6];
            Array.Fill(code, (byte)0x03);
            call.CopyTo(code, 0);
            (entry ? new byte[] { 0xB8, Demand, 0x01, 0x00, 0x0C, 0x07 } : [0x0C, 0x07, 0x0D, 0x07, 0x03, 0x03]).CopyTo(code, (int)(Target - Program));
            bool trapped = false;
            uint status = 0;
            uint l = 0;
            uint p = 0;
            try
            {
                OracleState after = OracleRunner.RunMicroOnly(code, new OracleState { B = OldB, L = 0x1234, Tos = TopOfStack }, [new OracleRunner.MemCell(OldB + 8, 4, NewB)], null, out _, 2,
                    microPerTick: cpu =>
                    {
                        if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            trapped = true;
                            status = cpu.Regs.S2;
                            l = cpu.Regs.L;
                            p = cpu.Regs.Am[30];                // AM#36, the address the trap routine reports (002341B, 002342B)
                        }
                    });
                l = after.L;
                p = after.P;
            }
            catch (Exception) when (trapped)
            {
                // The trap routine has nobody to report to here.
            }

            Assert.That((trapped, status & InstructionSequenceError, l, p),
                Is.EqualTo((!entry, entry ? 0u : InstructionSequenceError, Program + link, entry ? Target + 6 : Program)));
        }

        private static void ExpectIllegalOperand(byte[] code, long instructions)
        {
            bool trapped = false;
            uint status = 0;
            long taken = 0;
            try
            {
                OracleRunner.RunMicroOnly(code, new OracleState { B = OldB, Tos = TopOfStack },
                    [new OracleRunner.MemCell(OldB + 8, 4, NewB), new OracleRunner.MemCell(OldB + 16, 4, 1)], null, out _, 2,
                    microPerTick: cpu =>
                    {
                        if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            trapped = true;
                            status = cpu.Regs.S2;
                            taken = cpu.Prefetch.Board.InstructionsTaken;
                        }
                    });
            }
            catch (Exception) when (trapped)
            {
                // There is no trap handler and no ND-100 in this set-up.
            }

            Assert.That((trapped, status & IllegalOperandSpecifier, taken),
                Is.EqualTo((true, IllegalOperandSpecifier, instructions)));
        }
    }
}
