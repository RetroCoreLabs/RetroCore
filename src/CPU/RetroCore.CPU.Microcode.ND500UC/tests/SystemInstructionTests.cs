//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The system instructions on the new fetch unit: CHAIN (ND-05.009.4, 15.7), SOLO and TUTTI, the tables of used and written pages (16.17 to
    /// 16.22), RIOM (16.23), TSET (16.3), RDUS (16.25), and the codes that are free for microprograms of the user (ND-05.012.01, chapter 16).
    /// </summary>
    [TestFixture]
    public sealed class SystemInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint IllegalInstruction = 1u << 1;
        private const uint IllegalOperandSpecifier = 1u << 2;
        private const int TrapEntry = 0x197;                // 000627B
        private const byte M8 = 0x42;
        private const byte R2 = 0xD1;

        private long _taken;
        private uint _status1;

        // The ND-100 side of RIOM: it takes an address and gives the halfwords from there.
        private sealed class Nd100Memory : ITagOutSink
        {
            public uint Address;
            private uint _next;

            public void Unlock()
            {
            }

            public bool TagStrobe(int tag, ushort dataOut, out ushort dataIn)
            {
                dataIn = 0;
                switch (tag & 7)
                {
                    case 1:
                        Address = (tag & 0x80) != 0 ? (Address & 0xFFFF) | ((uint)dataOut << 16) : (Address & 0xFFFF0000) | dataOut;
                        _next = 0;
                        return false;
                    case 6:
                        dataIn = (ushort)(0x1100 + _next++);
                        return true;
                    default:
                        return false;
                }
            }
        }

        /// <summary>
        /// W2 CHAIN B.8, 4, n: the link is at offset 4 of each frame, 2100H, 2200H, 2300H and then 0. With no levels it is the address.
        /// </summary>
        /// <param name="levels">The last operand.</param>
        /// <param name="expected">R2 afterwards.</param>
        /// <param name="k">K afterwards.</param>
        [TestCase(new byte[] { 0x00 }, 0x2008u, 0)]
        [TestCase(new byte[] { 0x01 }, 0x2100u, 0)]
        [TestCase(new byte[] { 0x03 }, 0x2300u, 0)]
        [TestCase(new byte[] { 0xD2 }, 0x2200u, 0, Description = "2 in R3")]
        [TestCase(new byte[] { 0x44 }, 0x2200u, 0, Description = "2 in B.16")]
        public void Chain(byte[] levels, uint expected, int k)
        {
            byte[] code = [0xFD, 0x6D, M8, 0x04, .. levels];
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 12, 4, 0x2100), new OracleRunner.MemCell(Local + 16, 4, 2),
                new OracleRunner.MemCell(0x2104, 4, 0x2200), new OracleRunner.MemCell(0x2204, 4, 0x2300), new OracleRunner.MemCell(0x2304, 4, 0),
            ];
            OracleState seed = new OracleState { B = Local };
            seed.X[2] = 2;
            OracleState after = Run(code, seed, memory);
            Assert.That((after.X[1], (int)after.K, after.P, _taken), Is.EqualTo((expected, k, OracleRunner.Program + (uint)code.Length, 1L)));
        }

        /// <summary>RDUS loads as := does. B.8 holds 87654321H.</summary>
        /// <param name="second">The second byte of the code.</param>
        /// <param name="expected">R2 afterwards.</param>
        [TestCase((byte)0xA1, 1u, Description = "BI2, bit 0 of 87H")]
        [TestCase((byte)0xA5, 0x87u, Description = "BY2")]
        [TestCase((byte)0xA9, 0x8765u, Description = "H2")]
        [TestCase((byte)0xAD, 0x87654321u, Description = "W2")]
        public void LoadPastTheCache(byte second, uint expected)
        {
            byte operand = second == 0xAD ? M8 : (byte)0xC1;
            byte[] code = operand == M8 ? [0xFE, second, M8] : [0xFE, second, operand, 0x08];
            OracleState after = Run(code, new OracleState { B = Local }, [new OracleRunner.MemCell(Local + 8, 4, 0x87654321)]);
            Assert.That((after.X[1], after.P, _taken), Is.EqualTo((expected, OracleRunner.Program + (uint)code.Length, 1L)));
        }

        /// <summary>"Register and constant operands are illegal" for RDUS (16.25); the microprogram tests it (COND,DATOP, 005402B, 005410B).</summary>
        /// <param name="second">The second byte of the code.</param>
        /// <param name="operand">The operand.</param>
        [TestCase((byte)0xAC, R2)]
        [TestCase((byte)0xAC, (byte)0x05)]
        [TestCase((byte)0xA4, R2)]
        public void LoadPastTheCache_NotFromMemory_Traps(byte second, byte operand)
        {
            Assert.That(Trap([0xFE, second, operand]), Is.EqualTo((IllegalOperandSpecifier, OracleRunner.Program, true)));
        }

        /// <summary>
        /// BY TSET (16.3): the flags from the old byte, then all ones in it; the other bytes stay. Entry 000373B: 005361B reads the halfword the
        /// byte is in, 005372B writes it back with the ones in the right half, and 005365B has "lock" and "no cache" on in MMOD (NEC-01, 3.17.5).
        /// </summary>
        /// <param name="address">Where the byte is.</param>
        /// <param name="old">The byte before.</param>
        /// <param name="expected">The word at the address / 4 * 4 afterwards.</param>
        /// <param name="zero">Z afterwards.</param>
        /// <param name="sign">S afterwards.</param>
        [TestCase(0u, (byte)0x00, 0xFF223344u, 1, 0)]
        [TestCase(1u, (byte)0x00, 0x11FF3344u, 1, 0)]
        [TestCase(2u, (byte)0x01, 0x1122FF44u, 0, 0)]
        [TestCase(3u, (byte)0x7F, 0x112233FFu, 0, 0)]
        [TestCase(0u, (byte)0x80, 0xFF223344u, 0, 1)]
        [TestCase(1u, (byte)0xFE, 0x11FF3344u, 0, 1)]
        [TestCase(3u, (byte)0xFF, 0x112233FFu, 0, 1)]
        public void TestAndSet(uint address, byte old, uint expected, int zero, int sign)
        {
            int shift = 24 - (8 * (int)address);
            uint before = (0x11223344u & ~(0xFFu << shift)) | ((uint)old << shift);
            byte[] code = [0xFD, 0x40, 0xC1, (byte)(8 + address)];
            OracleState after = Run(code, new OracleState { B = Local }, [new OracleRunner.MemCell(Local + 8, 4, before)], null, 1,
                [new OracleRunner.MemCell(Local + 8, 4, 0)], out uint[] cells);
            Assert.That((cells[0], (int)after.Zro, (int)after.Sgn, after.P, _taken),
                Is.EqualTo((expected, zero, sign, OracleRunner.Program + (uint)code.Length, 1L)));
        }

        /// <summary>"Register and constant operands are illegal" for TSET (16.3); 005357B tests it.</summary>
        /// <param name="operand">The operand.</param>
        [TestCase(R2)]
        [TestCase((byte)0x05)]
        public void TestAndSet_NotInMemory_Traps(byte operand)
        {
            Assert.That(Trap([0xFD, 0x40, operand]), Is.EqualTo((IllegalOperandSpecifier, OracleRunner.Program, true)));
        }

        /// <summary>SOLO and TUTTI switch bit 4 of S1 on and off, and go on with the next instruction.</summary>
        [Test]
        public void SoloAndTutti()
        {
            OracleState after = Run([0xFE, 0x00], new OracleState(), [], instructions: 1);
            Assert.That((_status1 & 0x10, after.P, _taken), Is.EqualTo((0x10u, OracleRunner.Program + 2, 1L)));
            after = Run([0xFE, 0x00, 0xFE, 0x01], new OracleState(), [], instructions: 2);
            Assert.That((_status1 & 0x10, after.P, _taken), Is.EqualTo((0u, OracleRunner.Program + 4, 2L)));
        }

        /// <summary>
        /// The page tables, with the page number or the number of the group in a constant and in R2. 010564B takes P to the next instruction, and
        /// 010613B starts the prefetch there.
        /// </summary>
        /// <param name="second">The second byte of the code.</param>
        /// <param name="number">The operand.</param>
        /// <param name="register">R1 afterwards.</param>
        /// <param name="used">Group 1 of the table of used pages afterwards.</param>
        /// <param name="written">Group 1 of the table of written pages afterwards.</param>
        [TestCase((byte)0x88, 0x14u, 1u, 0xFFF0, 0x0FFF, Description = "BI1 RPGU")]
        [TestCase((byte)0x88, 0x13u, 0u, 0xFFF0, 0x0FFF, Description = "BI1 RPGU")]
        [TestCase((byte)0x8C, 0x01u, 0xFFF0u, 0xFFF0, 0x0FFF, Description = "H1 RPGU")]
        [TestCase((byte)0x90, 0x14u, 0x0BADu, 0xFFE0, 0x0FFF, Description = "BI ZPGU")]
        [TestCase((byte)0x94, 0x13u, 1u, 0xFFF0, 0x0FFF, Description = "BI1 RWIP")]
        [TestCase((byte)0x98, 0x01u, 0x0FFFu, 0xFFF0, 0x0FFF, Description = "H1 RWIP")]
        [TestCase((byte)0x9C, 0x13u, 0x0BADu, 0xFFF0, 0x0FF7, Description = "BI ZWIP")]
        public void PageTables(byte second, uint number, uint register, int used, int written)
        {
            for (int i = 0; i < 2; i++)
            {
                OracleState seed = new OracleState();
                seed.X[0] = 0x0BAD;
                seed.X[1] = number;
                CpuND500UC? engine = null;
                OracleState after = Run([0xFE, second, i == 0 ? (byte)number : R2], seed, [], cpu =>
                {
                    engine = cpu;
                    cpu.Regs.Dmm.PguTable[1] = 0xFFF0;
                    cpu.Regs.Dmm.WipTable[1] = 0x0FFF;
                });
                Assert.That((after.X[0], (int)engine!.Regs.Dmm.PguTable[1], (int)engine.Regs.Dmm.WipTable[1], after.P, _taken),
                    Is.EqualTo((register, used, written, OracleRunner.Program + 3, 1L)));
            }
        }

        /// <summary>H RIOM: three halfwords from address 12345H of the ND-100 to B.16.</summary>
        /// <param name="count">The number of halfwords: a constant, and in R2.</param>
        [TestCase((byte)0x03)]
        [TestCase(R2)]
        public void ReadNd100Memory(byte count)
        {
            Nd100Memory nd100 = new Nd100Memory();
            OracleState seed = new OracleState { B = Local };
            seed.X[1] = 3;
            byte[] code = [0xFE, 0x76, 0xCF, 0x00, 0x01, 0x23, 0x45, 0xC1, 0x10, count];
            OracleRunner.MemCell[] check =
                [new OracleRunner.MemCell(Local + 16, 2, 0), new OracleRunner.MemCell(Local + 18, 2, 0), new OracleRunner.MemCell(Local + 20, 4, 0)];
            Run(code, seed, [new OracleRunner.MemCell(Local + 20, 4, 0xAAAABBBB)], cpu => cpu.IoSink = nd100, 1, check, out uint[] cells);
            Assert.That((nd100.Address, cells[0], cells[1], cells[2], _taken), Is.EqualTo((0x12345u, 0x1100u, 0x1101u, 0x1102BBBBu, 1L)));
        }

        /// <summary>
        /// One code of each kind that is free for the user. This microprogram has 000453B for all of them: an illegal instruction, with P at it.
        /// </summary>
        /// <param name="code">The instruction with its operand.</param>
        [TestCase(new byte[] { 0x9E }, Description = "236B, no operand")]
        [TestCase(new byte[] { 0xFE, 0x04 }, Description = "177004B, no operand")]
        [TestCase(new byte[] { 0xFF, 0x30, 0xC1, 0x08 }, Description = "177460B, BY from memory")]
        [TestCase(new byte[] { 0xFF, 0x50, M8 }, Description = "177520B, D from memory")]
        [TestCase(new byte[] { 0xFE, 0xD1, 0x05 }, Description = "177321B, Hn and a constant")]
        [TestCase(new byte[] { 0xFF, 0x21, 0xC1, 0x08 }, Description = "177441B, Dn from memory")]
        public void FreeCode_IsIllegal(byte[] code)
        {
            Assert.That(Trap(code), Is.EqualTo((IllegalInstruction, OracleRunner.Program, true)));
        }

        /// <summary>
        /// Every code that is not defined: "all the illegal macro instructions jump to a common entry point" (ND-30.013.02, 9.4.6, TST08). That is
        /// 000453B, an illegal instruction with P at it. Also with bytes after it that would be illegal as an operand.
        /// </summary>
        [Test]
        public void UndefinedCodes_AreIllegal()
        {
            int undefined = 0;
            for (int ep = 0; ep < InstructionFormat.CodeCount; ep++)
            {
                int code = ep < 0x400 ? ep : 0xFC00 | (ep & 0x3FF);

                // 177270B to 177277B are WPCONV and PWCONV, which have no entry in the table yet.
                if (ep is >= 0xFC and < 0x400 || code is >= 0xFEB8 and <= 0xFEBF || DispatchMap500.Lookup(code).Grade != MapGrade.Unmapped)
                {
                    continue;
                }

                undefined++;
                byte[] bytes = code < 0x100 ? [(byte)code, 0xC0] : [(byte)(code >> 8), (byte)code, 0xC0];
                Assert.That(Trap(bytes), Is.EqualTo((IllegalInstruction, OracleRunner.Program, true)), code.ToString("X"));
            }

            Assert.That(undefined, Is.GreaterThan(100));
        }

        /// <summary>The tables of chapter 16.1 of the guide.</summary>
        /// <param name="first">The first code.</param>
        /// <param name="last">The last code.</param>
        /// <param name="type">The type.</param>
        /// <param name="operands">General operands.</param>
        /// <param name="register">The code names a register.</param>
        [TestCase(0x9E, 0x9F, OperandType.Word, 0, false)]
        [TestCase(0xFE04, 0xFE07, OperandType.Word, 0, false)]
        [TestCase(0xFE1E, 0xFE1F, OperandType.Word, 0, false)]
        [TestCase(0xFF1E, 0xFF1F, OperandType.Word, 0, false)]
        [TestCase(0xFF30, 0xFF37, OperandType.Byte, 1, false)]
        [TestCase(0xFF38, 0xFF3F, OperandType.Halfword, 1, false)]
        [TestCase(0xFF40, 0xFF47, OperandType.Word, 1, false)]
        [TestCase(0xFF48, 0xFF4F, OperandType.Float, 1, false)]
        [TestCase(0xFF50, 0xFF57, OperandType.Double, 1, false)]
        [TestCase(0xFEC0, 0xFECF, OperandType.Byte, 1, true)]
        [TestCase(0xFED0, 0xFEDF, OperandType.Halfword, 1, true)]
        [TestCase(0xFEE0, 0xFEEF, OperandType.Word, 1, true)]
        [TestCase(0xFEF0, 0xFEFF, OperandType.Float, 1, true)]
        [TestCase(0xFF20, 0xFF2F, OperandType.Double, 1, true)]
        public void FreeCode_Format(int first, int last, OperandType type, int operands, bool register)
        {
            for (int code = first; code <= last; code++)
            {
                InstructionFormat format = InstructionFormat.Find(InstructionFormat.OperationCode(code));
                Assert.That((format.Known, format.Type, format.Operands.Length, format.HasRegister), Is.EqualTo((true, type, operands, register)),
                    code.ToString("X"));
                if (operands != 0)
                {
                    Assert.That((format.Operands[0].Access, format.Operands[0].Type, format.Steps.Length),
                        Is.EqualTo((OperandAccess.Read, type, type == OperandType.Double ? 2 : 1)), code.ToString("X"));
                }
            }
        }

        // The trap word: its status 2, P, and true when the new unit has the instruction.
        private static (uint Status, uint P, bool OnNewUnit) Trap(byte[] code)
        {
            bool trapped = false;
            (uint, uint, bool) result = default;
            try
            {
                OracleRunner.RunMicroOnly(code, new OracleState { B = Local }, [new OracleRunner.MemCell(Local + 8, 4, 0)], null, out _,
                    microPerTick: cpu =>
                    {
                        if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                        {
                            trapped = true;
                            result = (cpu.Regs.S2 & 0xFF, cpu.Regs.P, cpu.Prefetch.Board.InstructionsTaken != 0);
                        }
                    });
            }
            catch (System.Exception) when (trapped)
            {
                // The trap has no handler in this set-up.
            }

            return result;
        }

        private OracleState Run(byte[] code, OracleState seed, OracleRunner.MemCell[] memory, System.Action<CpuND500UC>? setup = null, int instructions = 1)
        {
            return Run(code, seed, memory, setup, instructions, null, out _);
        }

        private OracleState Run(byte[] code, OracleState seed, OracleRunner.MemCell[] memory, System.Action<CpuND500UC>? setup, int instructions,
            OracleRunner.MemCell[]? check, out uint[] cells)
        {
            return OracleRunner.RunMicroOnly(code, seed, memory, check, out cells, instructions, privileged: true, microSetup: setup, budgetOverride: 400,
                microInspect: cpu =>
                {
                    // Without the no-operation after the last one, which its end takes.
                    _taken = cpu.Prefetch.Board.InstructionsTaken - 1;
                    _status1 = cpu.Regs.S1;
                });
        }
    }
}
