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
    /// Instructions with one operand under the ALT prefix. Only the last access, to the data
    /// itself, goes to the alternative domain; an indirect address and a descriptor come from the current one
    /// (ND-05.009.4, 8.14).
    /// </summary>
    /// <remarks>
    /// Each logical page is in one domain only, so an access in the wrong domain misses. There are no page tables
    /// behind the translation buffer here, and the instruction then never ends.
    /// </remarks>
    [TestFixture]
    public sealed class AltOperandTests
    {
        private const uint Current = 0x2000;                // logical page of the current domain, at 0x8000
        private const uint Other = 0x2800;                  // logical page of the alternative domain, at 0xA000
        private const uint CurrentPhysical = 0x8000;
        private const uint OtherPhysical = 0xA000;
        private const int JumpGeneral = 0xB4;
        private const byte Alt = 0xC8;

        private static void Map(CpuND500UC cpu)
        {
            MmsChannel dmm = cpu.Regs.Dmm;
            dmm.Con1Write(0xF8);          // 370B, as 000645B at the start
            dmm.Procc = MmsChannel.ProccPon;
            dmm.Domr = 0;
            dmm.Adom = 3;
            dmm.Cseg = 0;
            Assert.That(dmm.Translate(Current, false, false, out _), Is.EqualTo(MmsResult.Fault));
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(CurrentPhysical >> 11);
            Assert.That(dmm.Translate(Other, false, true, out _), Is.EqualTo(MmsResult.Fault));
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(OtherPhysical >> 11);
        }

        // B points at the current page: B.8 holds 3 and the address of the array, B.16 the address of the array.
        private static OracleState Run(byte[] code, OracleState seed, out uint[] array, int budget = 0)
        {
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(CurrentPhysical + 8, 4, 3),
                new OracleRunner.MemCell(CurrentPhysical + 12, 4, Other + 0x40),
                new OracleRunner.MemCell(CurrentPhysical + 16, 4, Other + 0x44),
                new OracleRunner.MemCell(OtherPhysical + 0x40, 4, 0x11223344),
                new OracleRunner.MemCell(OtherPhysical + 0x44, 4, 0x40800000),
                // For GETB: a heap at B.100H with one element, B.200H, in the list for 2**11H words, the first byte of the array.
                new OracleRunner.MemCell(CurrentPhysical + 0x100, 4, 20),
                new OracleRunner.MemCell(CurrentPhysical + 0x100 + 12 + (0x11 * 4), 4, Current + 0x200),
            ];
            OracleRunner.MemCell[] check =
                [new OracleRunner.MemCell(OtherPhysical + 0x40, 4, 0), new OracleRunner.MemCell(OtherPhysical + 0x44, 4, 0)];
            long taken = 0;
            long misses = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, check, out array,
                microSetup: Map, budgetOverride: budget, privileged: true, microInspect: cpu =>
                {
                    taken = cpu.Prefetch.Board.OperandInstructionsTaken;
                    misses = cpu.Regs.Dmm.TsbMisses;
                });
            if (taken != 1)
            {
                throw new System.InvalidOperationException($"{taken} instructions with an operand on the prefetch board");
            }

            if (misses != 2)                            // the two of Map; a write can miss in the last word
            {
                throw new System.InvalidOperationException($"{misses - 2} requests in the wrong domain");
            }

            return after;
        }

        private static OracleState Seed(uint b = Current)
        {
            OracleState seed = new OracleState { B = b, Tos = Current + 0x100 };
            seed.X[0] = 0x0BAD0001;
            seed.X[2] = 1;
            return seed;
        }

        /// <summary>W1 := ALT(operand): direct, through an indirect address and through a descriptor.</summary>
        /// <param name="b">The B register.</param>
        /// <param name="code">The instruction.</param>
        /// <param name="expected">The value expected in R1.</param>
        /// <param name="index">R3 after the instruction.</param>
        [TestCase(Other + 0x3C, new byte[] { 0x0C, Alt, 0xC1, 0x04 }, 0x11223344u, 1u, Description = "B.4")]
        [TestCase(Current, new byte[] { 0x0C, Alt, 0xC5, 0x10 }, 0x40800000u, 1u, Description = "IND(B.16)")]
        [TestCase(Current, new byte[] { 0x0C, Alt, 0xF2, 0x42 }, 0x40800000u, 2u, Description = "DESC(B.8)(R3)")]
        public void LoadWord(uint b, byte[] code, uint expected, uint index)
        {
            OracleState after = Run(code, Seed(b), out _);
            Assert.That((after.X[0], after.X[2]), Is.EqualTo((expected, index)));
        }

        /// <summary>W1 =: ALT(operand).</summary>
        /// <param name="b">The B register.</param>
        /// <param name="code">The instruction.</param>
        /// <param name="first">True when the first word of the array is written.</param>
        [TestCase(Other + 0x3C, new byte[] { 0x20, Alt, 0xC1, 0x04 }, true, Description = "B.4")]
        [TestCase(Current, new byte[] { 0x20, Alt, 0xC5, 0x10 }, false, Description = "IND(B.16)")]
        [TestCase(Current, new byte[] { 0x20, Alt, 0xF2, 0x42 }, false, Description = "DESC(B.8)(R3)")]
        public void StoreWord(uint b, byte[] code, bool first)
        {
            Run(code, Seed(b), out uint[] array);
            Assert.That(array, Is.EqualTo(first
                ? new uint[] { 0x0BAD0001, 0x40800000 } : new uint[] { 0x11223344, 0x0BAD0001 }));
        }

        /// <summary>Read and written: W INCR.</summary>
        [Test]
        public void ReadAndWrite()
        {
            Run([0x4F, Alt, 0xC5, 0x10], Seed(), out uint[] array);
            Assert.That(array[1], Is.EqualTo(0x40800001u), "increment");
        }

        /// <summary>
        /// BI1 =: ALT(IND(B.16)). 001116B writes the byte without ORMEM, like the words of
        /// <see cref="DoubleOperand"/>.
        /// </summary>
        [Test]
        public void StoreBit()
        {
            Run([0xFC, 0x0C, Alt, 0xC5, 0x10], Seed(), out uint[] array);
            Assert.That(array[1], Is.EqualTo(0x41800000u), "bit 0 of the first byte");
        }

        /// <summary>Without the prefix the same operand is looked for in the current domain and is not there.</summary>
        [Test]
        public void WithoutThePrefix_TheOperandIsNotFound()
        {
            Assert.That(() => Run([0x0C, 0xC5, 0x10], Seed(), out _), Throws.InvalidOperationException);
        }

        /// <summary>The load address instruction gives the address and asks for no memory.</summary>
        [Test]
        public void LoadAddress()
        {
            OracleState after = Run([0xFD, 0x3C, Alt, 0xC5, 0x10], Seed(), out _);
            Assert.That(after.X[0], Is.EqualTo(Other + 0x44));
        }

        /// <summary>
        /// D1 := ALT(IND(B.12)): both halves are in the alternative domain (8.14). The words that move the halves
        /// have no ORMEM. The prefetch has kept the prefix for them (12A and 10A, 5018 sheet 5).
        /// </summary>
        [Test]
        public void DoubleOperand()
        {
            OracleState after = Run([0x14, Alt, 0xC5, 0x0C], Seed(), out _);
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((0x11223344u, 0x40800000u)));
        }

        /// <summary>
        /// BY1 SFILL ALT(B.8): the descriptor is in the current domain and the string in the alternative one
        /// (14.1). As with <see cref="DoubleOperand"/>, no word that moves a string has ORMEM.
        /// </summary>
        [Test]
        public void String()
        {
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(CurrentPhysical + 8, 4, 4), new OracleRunner.MemCell(CurrentPhysical + 12, 4, Other + 0x40),
                new OracleRunner.MemCell(OtherPhysical + 0x40, 4, 0x11223344),
            ];
            OracleState seed = Seed();
            seed.X[0] = 0x55;
            seed.X[1] = 1;                              // I2, the element where the filling begins (14.8)
            OracleRunner.RunMicroOnly([0xFD, 0x80, Alt, 0x42], seed, memory, [new OracleRunner.MemCell(OtherPhysical + 0x40, 4, 0)],
                out uint[] cells, microSetup: Map);
            Assert.That(cells[0], Is.EqualTo(0x11555555u));
        }

        /// <summary>
        /// D1 := ALT(DESC(B.8)(R3)): 571B reads the address of the array without ORMEM and has to find it in the current domain, and
        /// 000003B reads the second half without ORMEM in the alternative one.
        /// </summary>
        [Test]
        public void DoubleOperand_ThroughADescriptor()
        {
            OracleState seed = Seed();
            seed.X[2] = 0;
            OracleState after = Run([0x14, Alt, 0xF2, 0x42], seed, out _);
            Assert.That((after.A[0], after.E[0], after.X[2]), Is.EqualTo((0x11223344u, 0x40800000u, 1u)));
        }

        /// <summary>
        /// Every instruction with one operand: each word that touches the operand goes to the alternative domain, or
        /// the engine stops and says that it does not know how. It stops for the instructions whose words give the
        /// size of the request themselves, without ORMEM, in the step that brings the operand. There the descriptor words read the
        /// address of an array without ORMEM too, from the current domain. They are listed so that no other one joins them.
        /// </summary>
        [Test]
        public void EveryInstructionWithOneOperand()
        {
            System.Text.StringBuilder wrong = new System.Text.StringBuilder();
            System.Text.StringBuilder stopped = new System.Text.StringBuilder();
            int right = 0;
            for (int code = 0; code < InstructionFormat.CodeCount; code++)
            {
                InstructionFormat format = InstructionFormat.Find(code);
                // The entry points need a call before them, and "may not be prefixed by the operand specifier prefix ALT" (13.10).
                // JUMPG may not have it either (13.2), and jumps out of this small memory to what it finds there.
                // The codes that are free for the user's own microprogram (ND-05.012.01, 16.1.2 and 16.1.3) are illegal instructions in this one.
                bool free = code is (>= 0x6C0 and <= 0x6FF) or (>= 0x720 and <= 0x757);
                if (!format.Known || free || format.Operands.Length != 1 || format.Arguments != ArgumentPlace.None || code == JumpGeneral)
                {
                    continue;
                }

                // A displacement of 8, or the end of the program.
                byte first = (byte)(format.DisplacementBytes == 1 ? 8 : 0);
                byte second = (byte)(format.DisplacementBytes == 2 ? 8 : 0);
                // The descriptor of a string is the operand itself: B.8.
                byte[] program = format.Operands[0].ImplicitDescriptor
                    ? [(byte)(0xFC | ((code >> 8) & 3)), (byte)code, Alt, 0xC1, 0x08, first, second]
                    : code < 0x400
                    ? [(byte)code, Alt, 0xC5, 0x0C, first, second]
                    : [(byte)(0xFC | ((code >> 8) & 3)), (byte)code, Alt, 0xC5, 0x0C, first, second];
                try
                {
                    Run(program, Seed(), out _, 2000);
                    right++;
                }
                catch (System.NotImplementedException e) when (e.Message.Contains("without ORMEM"))
                {
                    if (!format.HasRegister || (code & 3) == 0)
                    {
                        stopped.Append((code < 0x400 ? code : 0xF800 | code).ToString("X")).Append(' ');
                    }
                }
                catch (System.Exception e) when (e is System.InvalidOperationException or System.NotImplementedException)
                {
                    wrong.Append(System.Convert.ToString(code, 8)).Append("B: ").AppendLine(e.Message);
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
            Assert.That(stopped.ToString(), Is.EqualTo("FC85 FC86 FD40 FD70 FD71 FDC5 FDC6 FE50 FE51 FE52 FE53 FEA0 FEBC "));
            Assert.That(right, Is.EqualTo(476));
        }
    }
}
