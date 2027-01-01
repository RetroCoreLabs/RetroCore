//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Load and store of the special registers, the trap enable bits, and the two heap instructions
    /// (ND-05.009.4, 15.13, 15.14 and 16.5 to 16.8).
    /// </summary>
    /// <remarks>
    /// A register or a constant as operand stops all memory requests (REGCON, 5109 sheet 2). So the instructions that also read the table of
    /// the process take a step without an operand first, or after it. The cases with a register and a constant are here for that.
    /// </remarks>
    [TestFixture]
    public sealed class SpecialRegisterInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint Value = 0x00012340;
        private const uint Heap = 0x6000;
        private const uint Element = 0x7000;

        // The table of process 0 is at address 0 in this set-up: the control store holds 0 as its base (007773B).
        private const uint Ote1 = 0x74;                     // 164B
        private const uint Ote2 = 0x78;                     // 170B
        private const uint Cte1 = 0x7C;                     // 174B
        private const uint Cte2 = 0x80;                     // 200B
        private const uint Mte1 = 0x84;                     // 204B
        private const uint Mte2 = 0x88;                     // 210B
        private const uint Temm1 = 0x8C;                    // 214B
        private const uint Temm2 = 0x90;                    // 220B

        private static readonly byte[] Memory = [0x42];
        private static readonly byte[] Register = [0xD1];
        private static readonly byte[] Constant = [0xCF, 0x00, 0x01, 0x23, 0x40];

        private long _taken;
        private uint _l;
        private uint _hl;
        private uint _ll;
        private uint _tha;
        private uint _s1;

        /// <summary>16.7, from memory, from R2 and a constant.</summary>
        /// <param name="code">The code.</param>
        /// <param name="name">The register.</param>
        [TestCase(0xFD3B, "L")]
        [TestCase(0xFDB7, "HL")]
        [TestCase(0xFDB8, "LL")]
        [TestCase(0xFDBD, "TOS")]
        [TestCase(0xFDCA, "THA")]
        public void Load(int code, string name)
        {
            for (int i = 0; i < 3; i++)
            {
                byte[] operand = i == 0 ? Memory : i == 1 ? Register : Constant;
                OracleState after = Run(code, operand, [], out _);
                uint value = name switch { "L" => _l, "HL" => _hl, "LL" => _ll, "TOS" => after.Tos, _ => _tha };
                Assert.That((value, after.P, _taken), Is.EqualTo((Value, After(operand), 1L)), name + ", operand " + i);
            }
        }

        /// <summary>ST1:= loads the data status bits; the bits of the system are not changed.</summary>
        [Test]
        public void LoadStatus()
        {
            Run(0xFDB9, [0xCF, 0x00, 0x00, 0x00, 0xC0], [], out _);
            Assert.That((_s1 & 0xE0, _taken), Is.EqualTo((0xC0u, 1L)));
        }

        /// <summary>
        /// ST1:= with each bit of the operand alone. Bits 5 to 18 and 21 to 29 are taken (002651B). Bits 0 to 4, 19, 20, 30 and 31 are not:
        /// 1, 4, 30 and 31 keep their old value (002652B), the others become zero. No trap comes from it, because none is enabled.
        /// The trace bits 17, 18 and 21 are gone after it: their register takes what the instruction itself did at its end
        /// ("they will be cleared before the next instruction", ND-05.009.4, 16.7).
        /// </summary>
        [Test]
        public void LoadStatus_EachBit()
        {
            const uint TraceBits = (1u << 17) | (1u << 18) | (1u << 21);
            Run(0xFDB9, [0xCF, 0x00, 0x00, 0x00, 0x00], [], out _);
            uint kept = _s1;
            Assert.That(kept & 0x3FFFFFED, Is.Zero, "a zero clears all but the bits that are kept");
            for (int bit = 0; bit < 32; bit++)
            {
                uint value = 1u << bit;
                Run(0xFDB9, [0xCF, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value], [], out _);
                uint taken = value & 0x3FE7FFE0 & ~TraceBits;
                Assert.That((_s1, _taken), Is.EqualTo((kept | taken, 1L)), "bit " + bit);
            }
        }

        /// <summary>OTE1:= and OTE2:= change only the bits that are one in TEMM.</summary>
        /// <param name="code">The code.</param>
        /// <param name="ote">The own trap enable register in the table.</param>
        /// <param name="temm">Its modify mask.</param>
        [TestCase(0xFDBB, Ote1, Temm1)]
        [TestCase(0xFDBC, Ote2, Temm2)]
        public void LoadTrapEnable(int code, uint ote, uint temm)
        {
            for (int i = 0; i < 3; i++)
            {
                byte[] operand = i == 0 ? Memory : i == 1 ? Register : Constant;
                Run(code, operand, [new OracleRunner.MemCell(temm, 4, 0xFFFFFFFF)], out uint[] cells, ote);
                Assert.That((cells[0], _taken), Is.EqualTo((Value, 1L)), "operand " + i);
            }
        }

        /// <summary>SETE and CLTE with a constant, 9 and 41: one bit of the 64 is set or cleared.</summary>
        /// <param name="code">The code.</param>
        /// <param name="bit">The bit number.</param>
        /// <param name="ote">The half that holds it.</param>
        /// <param name="temm">Its modify mask.</param>
        /// <param name="before">That half before.</param>
        /// <param name="after">That half after.</param>
        [TestCase(0xFD39, (byte)9, Ote1, Temm1, 0x800u, 0xA00u)]
        [TestCase(0xFD39, (byte)41, Ote2, Temm2, 0x800u, 0xA00u)]
        [TestCase(0xFD3A, (byte)9, Ote1, Temm1, 0xA00u, 0x800u)]
        [TestCase(0xFD3A, (byte)41, Ote2, Temm2, 0xA00u, 0x800u)]
        public void TrapEnableBit(int code, byte bit, uint ote, uint temm, uint before, uint after)
        {
            OracleRunner.MemCell[] table = [new OracleRunner.MemCell(temm, 4, 0xFFFFFFFF), new OracleRunner.MemCell(ote, 4, before)];
            Run(code, [0xCD, bit], table, out uint[] cells, ote);
            Assert.That((cells[0], _taken), Is.EqualTo((after, 1L)), "constant");
            Run(code, [0xD2], table, out cells, ote, bit);
            Assert.That((cells[0], _taken), Is.EqualTo((after, 1L)), "register");
        }

        /// <summary>
        /// SETE and CLTE of a bit that the modify mask does not allow: the register keeps its value and the illegal operand value bit of the status goes on.
        /// </summary>
        /// <remarks>
        /// 012533B and 012534B compare the new value with the old one under the mask, and 012537B sends every difference outside the mask to 005224B, which sets
        /// bit 16 of the status. The reference manual says the same (ND-05.009.4, SETE: "will cause an illegal operand value trap condition").
        /// </remarks>
        /// <param name="second">
        /// The second byte of the code: SETE or CLTE.
        /// </param>
        /// <param name="before">
        /// OTE1 before and after.
        /// </param>
        [TestCase((byte)0x39, 0x800u)]
        [TestCase((byte)0x3A, 0xA00u)]
        public void TrapEnableBit_NotInTheModifyMask(byte second, uint before)
        {
            uint status = 0;
            StringBuilder path = new StringBuilder();
            OracleRunner.RunMicroOnly([0xFD, second, 0xCD, 9], new OracleState { B = Local }, [new OracleRunner.MemCell(Temm1, 4, 0), new OracleRunner.MemCell(Ote1, 4, before)],
                [new OracleRunner.MemCell(Ote1, 4, 0)], out uint[] cells, microInspect: cpu => status = cpu.Regs.S1,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Does.EndWith(" 12533 12534 12535 12536 12544 7773 12545 7604 7605 7606 7767 12546 12547 12550 12551 12552 12553 12554 12555 7766 12556 12557 12537 5224 266 "));
            Assert.That((cells[0], status & (uint)S1Status.IllegalOperandValue), Is.EqualTo((before, (uint)S1Status.IllegalOperandValue)));
        }

        /// <summary>
        /// <c>OTE1 :=</c> is all or nothing: when the new value differs from the old one in a bit that the modify mask does not allow, nothing is written, the
        /// illegal operand value bit goes on, and zero and sign are those of the old value.
        /// </summary>
        /// <remarks>
        /// 012507B saves the status of the old value (<c>ST,SAVA</c>). 012533B and 012534B test the bits that differ against the mask. Only when none is outside it
        /// does 012511B save the status of the new value and 012516B write it; otherwise 012537B goes to 005224B, which sets bit 16 of the status.
        /// </remarks>
        /// <param name="mask">
        /// The modify mask TEMM1.
        /// </param>
        /// <param name="before">
        /// OTE1 before.
        /// </param>
        /// <param name="value">
        /// The operand.
        /// </param>
        /// <param name="after">
        /// OTE1 after.
        /// </param>
        /// <param name="status">
        /// Zero (20), sign (80) and illegal operand value (10000) afterwards, hexadecimal.
        /// </param>
        [TestCase(0u, 0u, 0xDEADBEEFu, 0u, 0x10020u)]
        [TestCase(0u, 0x800u, 0xDEADBEEFu, 0x800u, 0x10000u)]
        [TestCase(0x0000FFFFu, 0x80000000u, 0x7FFF0000u, 0x80000000u, 0x10080u)]
        [TestCase(0x0000FFFFu, 0x800u, 0x7FFF0800u, 0x800u, 0x10000u)]
        [TestCase(0xFFFFFFFFu, 0x800u, 0xDEADBEEFu, 0xDEADBEEFu, 0x80u)]
        [TestCase(0xFFFFFFFFu, 0x800u, 0u, 0u, 0x20u)]
        [TestCase(0x0000FFFFu, 0x80000800u, 0x80000200u, 0x80000200u, 0x80u)]
        public void LoadOfTheTrapEnableRegister(uint mask, uint before, uint value, uint after, uint status)
        {
            uint s1 = 0;
            OracleRunner.RunMicroOnly([0xFD, 0xBB, 0x42], new OracleState { B = Local },
                [new OracleRunner.MemCell(Temm1, 4, mask), new OracleRunner.MemCell(Ote1, 4, before), new OracleRunner.MemCell(Local + 8, 4, value)],
                [new OracleRunner.MemCell(Ote1, 4, 0)], out uint[] cells, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 400);
            Assert.That((cells[0].ToString("X"), (s1 & 0x100A0).ToString("X")), Is.EqualTo((after.ToString("X"), status.ToString("X"))));
        }

        /// <summary>16.8, to memory and to R2. The registers that are in the table come from there.</summary>
        /// <param name="code">The code.</param>
        /// <param name="expected">The value.</param>
        /// <param name="cell">Where the value is in the table, or 0.</param>
        [TestCase(0xFDC0, 0x5678u, 0u, Description = "L")]
        [TestCase(0xFDC1, 0x100u, 0u, Description = "HL")]
        [TestCase(0xFDC2, 0x200u, 0u, Description = "LL")]
        [TestCase(0xFDC9, Heap, 0u, Description = "TOS")]
        [TestCase(0xFDCB, 0x300u, 0u, Description = "THA")]
        [TestCase(0xFD62, 0x5000u, 0u, Description = "P: the address of the instruction itself")]
        [TestCase(0xFE54, 0x400u, 0u, Description = "CED")]
        [TestCase(0xFE55, 0x500u, 0u, Description = "CAD")]
        [TestCase(0xFE56, 0u, 0u, Description = "CES: the program is in segment 0")]
        [TestCase(0xFE57, 0u, 0u, Description = "CAS")]
        [TestCase(0xFE7C, 0x600u, 0u, Description = "PS")]
        [TestCase(0xFDC5, Value, Ote1, Description = "OTE1")]
        [TestCase(0xFDC6, Value, Ote2, Description = "OTE2")]
        [TestCase(0xFE50, Value, Cte1, Description = "CTE1")]
        [TestCase(0xFE51, Value, Cte2, Description = "CTE2")]
        [TestCase(0xFD70, Value, Mte1, Description = "MTE1")]
        [TestCase(0xFD71, Value, Mte2, Description = "MTE2")]
        [TestCase(0xFE52, Value, Temm1, Description = "TEMM1")]
        [TestCase(0xFE53, Value, Temm2, Description = "TEMM2")]
        public void Store(int code, uint expected, uint cell)
        {
            OracleRunner.MemCell[] table = cell == 0 ? [] : [new OracleRunner.MemCell(cell, 4, Value)];
            OracleState after = Run(code, [0x43], table, out uint[] cells, Local + 12);
            Assert.That((cells[0], after.P, _taken), Is.EqualTo((expected, OracleRunner.Program + 3, 1L)), "memory");
            after = Run(code, Register, table, out _);
            Assert.That((after.X[1], after.P, _taken), Is.EqualTo((expected, OracleRunner.Program + 3, 1L)), "register");
        }

        /// <summary>W3 GETB: the first element of the list for 2**3 words is taken; also with the size in a register.</summary>
        /// <param name="size">The operand.</param>
        [TestCase((byte)0x03, Description = "constant")]
        [TestCase((byte)0xD2, Description = "R3")]
        public void GetBuddy(byte size)
        {
            OracleRunner.MemCell[] heap =
            [
                new OracleRunner.MemCell(Heap, 4, 6), new OracleRunner.MemCell(Heap + 24, 4, Element), new OracleRunner.MemCell(Element, 4, 0x7100),
            ];
            OracleState after = Run(0xFE4E, [size], heap, out uint[] cells, Heap + 24, 3);
            Assert.That((after.X[2], cells[0], _taken), Is.EqualTo((Element, 0x7100u, 1L)));
        }

        /// <summary>FREEB: the element comes first in the list, and points at the one that was first.</summary>
        /// <param name="size">The first operand.</param>
        [TestCase((byte)0x03, Description = "constant")]
        [TestCase((byte)0xD2, Description = "R3")]
        public void FreeBuddy(byte size)
        {
            OracleRunner.MemCell[] heap = [new OracleRunner.MemCell(Heap + 24, 4, 0x7100)];
            byte[] operands = [size, 0xC4, 0x00, 0x00, 0x70, 0x00];
            Run(0xFDB6, operands, heap, out uint[] cells, Heap + 24, 3);
            Assert.That((cells[0], _taken), Is.EqualTo((Element, 1L)), "the list");
            Run(0xFDB6, operands, heap, out cells, Element, 3);
            Assert.That(cells[0], Is.EqualTo(0x7100u), "the element");
        }

        private static uint After(byte[] operand)
        {
            return OracleRunner.Program + 2 + (uint)operand.Length;
        }

        // B.8 and R2 hold the value.
        private OracleState Run(int code, byte[] operand, OracleRunner.MemCell[] table, out uint[] cells, uint check = Local, uint r3 = 0)
        {
            byte[] program = new byte[2 + operand.Length];
            program[0] = (byte)(code >> 8);
            program[1] = (byte)code;
            operand.CopyTo(program, 2);
            OracleState seed = new OracleState { B = Local, L = 0x5678, Tos = Heap };
            seed.X[1] = Value;
            seed.X[2] = r3;
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[table.Length + 1];
            memory[0] = new OracleRunner.MemCell(Local + 8, 4, Value);
            table.CopyTo(memory, 1);
            CpuND500UC? engine = null;
            OracleState after = OracleRunner.RunMicroOnly(program, seed, memory, [new OracleRunner.MemCell(check, 4, 0)], out cells,
                microSetup: cpu =>
                {
                    engine = cpu;
                    cpu.Regs.Hl = 0x100;
                    cpu.Regs.Ll = 0x200;
                    cpu.Regs.Al[7] = 0x300;                 // THA
                    cpu.Regs.Am[13] = 0x400;                // CED, AM#15
                    cpu.Regs.Am[12] = 0x500;                // CAD, AM#14
                    cpu.Regs.Al[15] = 0x600;                // PS, AL#17
                },
                microInspect: cpu =>
                {
                    _l = cpu.Regs.L;
                    _hl = cpu.Regs.Hl;
                    _ll = cpu.Regs.Ll;
                    _tha = cpu.Regs.Al[7];
                    _s1 = cpu.Regs.S1;
                }, budgetOverride: 200);

            // Without the no-operation after it, which the end of the instruction takes.
            _taken = engine!.Prefetch.Board.InstructionsTaken - 1;
            return after;
        }
    }
}
