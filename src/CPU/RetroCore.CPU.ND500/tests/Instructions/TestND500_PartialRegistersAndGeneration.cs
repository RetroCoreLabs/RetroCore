//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Bytes and halfwords in registers whose upper part is not zero, and the status bits that differ between the ND-500 and the ND-5000.
    /// </summary>
    [TestFixture]
    public class TestND500_PartialRegistersAndGeneration
    {
        /// <summary>
        /// Subtract compares only the byte or halfword. The upper parts of the two registers differ on purpose: a comparison of the whole registers gives the opposite carry.
        /// </summary>
        /// <param name="code">
        /// The bytes of the instruction: R1 minus R2 to R1.
        /// </param>
        /// <param name="first">
        /// The contents of R1.
        /// </param>
        /// <param name="second">
        /// The contents of R2.
        /// </param>
        /// <param name="result">
        /// The result in R1.
        /// </param>
        /// <param name="carry">
        /// True when nothing is borrowed.
        /// </param>
        [TestCase(new byte[] { 0xFC, 0x3C, 0xD1 }, 0x11223305u, 0xAABBCC03u, 0x02u, true)]
        [TestCase(new byte[] { 0xFC, 0x3C, 0xD1 }, 0xAABBCC03u, 0x11223305u, 0xFEu, false)]
        [TestCase(new byte[] { 0xFC, 0x40, 0xD1 }, 0x11220005u, 0xAABB0003u, 0x0002u, true)]
        [TestCase(new byte[] { 0xFC, 0x40, 0xD1 }, 0xAABB0003u, 0x11220005u, 0xFFFEu, false)]
        public void Subtract_UsesOnlyItsOwnBits(byte[] code, uint first, uint second, uint result, bool carry)
        {
            CpuND500 cpu = Run(code, first, second, Nd500Generation.ND500);

            Assert.That(cpu.regs.I1, Is.EqualTo(result), "result");
            Assert.That(cpu.regs.ST.C, Is.EqualTo(carry), "carry");
        }

        /// <summary>
        /// The bit test sets the carry on both machines (manual 10.11, and the tables of Norsk Data's test program, N500-VERIFY, module SIARITH).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void BitTest_SetsTheCarry(Nd500Generation generation)
        {
            CpuND500 cpu = Run(new byte[] { 0x41, 0xD1 }, 0, 1, generation);

            Assert.That(cpu.regs.ST.C, Is.True);
        }

        /// <summary>
        /// Word GETBF of an 8-bit field with its leftmost bit set gives S in both machines (manual 10.31; ND-500 001550B to 001552B, ND-5000 003430B to 003436B).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void GetBitField_SignIsTheLeftmostBitOfTheField(Nd500Generation generation)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0xE8, 0xD1, 0x0B, 0x08 }, 0xFFFFFFFF, 0x7F800, generation);

            Assert.That(cpu.regs.I1, Is.EqualTo(0xFFu), "the field");
            Assert.That(cpu.regs.ST.S, Is.True, "sign");
        }

        /// <summary>
        /// Word GETBF of all 32 bits is legal in both machines (manual chapter 7; the limit of the ND-5000 is the 32 of 003365B).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void GetBitField_TakesAWholeWord(Nd500Generation generation)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0xE8, 0xD1, 0x00, 0xCD, 0x20 }, 0, 0x87654321, generation);

            Assert.That(cpu.regs.I1, Is.EqualTo(0x87654321u), "the field");
            Assert.That(cpu.regs.ST.S, Is.True, "sign");
            Assert.That(cpu.regs.ST.IOV, Is.False, "no illegal operand value");
        }

        /// <summary>
        /// Word PUTBF of an 8-bit field with its leftmost bit set, put at bit 11, gives S in both machines (manual 10.32; ND-500 001550B to 001552B, ND-5000 003545B to 003547B).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void PutBitField_SignIsTheLeftmostBitOfTheField(Nd500Generation generation)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0xF4, 0xD1, 0x0B, 0x08 }, 0x80, 0, generation);

            Assert.That(cpu.regs.I2, Is.EqualTo(0x40000u), "the word with the field in it");
            Assert.That(cpu.regs.ST.S, Is.True, "sign");
        }

        /// <summary>
        /// W HCONV of a word that does not fit: the lower half is stored and the overflow is reported (manual 15.2) in both machines (ND-5000: 003224B-003226B).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void WordToHalfword_ThatDoesNotFit_GivesOverflow(Nd500Generation generation)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0x55, 0xD1, 0xD0 }, 0xFFFFFFFF, 0x12345678, generation);

            Assert.That(cpu.regs.I1, Is.EqualTo(0x5678u), "the halfword");
            Assert.That(cpu.regs.ST.O, Is.True, "overflow");
        }

        /// <summary>
        /// F BICONV of 1.0 gives the bit 1 and S off on both machines, as the tables of Norsk Data's test program have it (N500-VERIFY, module FLOAT-CONV-F).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void FloatToBit_HasNoSign(Nd500Generation generation)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0x58, 0xD1, 0xD0 }, 0, 0, generation, 0x40400000);

            Assert.That(cpu.regs.I1, Is.EqualTo(1u), "the bit");
            Assert.That(cpu.regs.ST.S, Is.False, "sign");
        }

        /// <summary>
        /// D FCONV cuts the lower half off. The ND-500 adds 1 to the last bit first (microcode 002756B), unless the upper half is zero.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="upper">
        /// The upper half of the double.
        /// </param>
        /// <param name="lower">
        /// The lower half of the double.
        /// </param>
        /// <param name="result">
        /// The float.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x40400000u, 0xFFFFFFFFu, 0x40400001u)]
        [TestCase(Nd500Generation.ND500, 0x40400000u, 0xFFFFFFFEu, 0x40400000u)]
        [TestCase(Nd500Generation.ND500, 0u, 0xFFFFFFFFu, 0u)]
        [TestCase(Nd500Generation.ND5000, 0x40400000u, 0xFFFFFFFFu, 0x40400000u)]
        public void DoubleToFloat_LastBitFollowsTheMachine(Nd500Generation generation, uint upper, uint lower, uint result)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0x61, 0xD1, 0xD0 }, 0, 0, generation, upper, lower);

            Assert.That(cpu.regs.A1, Is.EqualTo(result));
        }

        /// <summary>
        /// W LOOP I1 with the step 0. The ND-500 takes Z and S from the index (002332B), in the ND-5000 both are off (003703B).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="index">
        /// The index, which stays.
        /// </param>
        /// <param name="zero">
        /// The zero bit afterwards.
        /// </param>
        /// <param name="sign">
        /// The sign bit afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0u, true, false)]
        [TestCase(Nd500Generation.ND500, 0x80000000u, false, true)]
        [TestCase(Nd500Generation.ND5000, 0u, false, false)]
        [TestCase(Nd500Generation.ND5000, 0x80000000u, false, false)]
        public void LoopWithStepZero_StatusFollowsTheMachine(Nd500Generation generation, uint index, bool zero, bool sign)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0x2F, 0xD0, 0x00, 0x05, 0xF0 }, index, 0, generation);

            Assert.That(cpu.regs.I1, Is.EqualTo(index), "the index");
            Assert.That(cpu.regs.ST.IOV, Is.True, "illegal operand value");
            Assert.That(cpu.regs.ST.Z, Is.EqualTo(zero), "zero");
            Assert.That(cpu.regs.ST.S, Is.EqualTo(sign), "sign");
        }

        /// <summary>
        /// W1 PWCONV of -2147483648. The ND-500 tests the positive sum for overflow before it turns the sign (007253B, 007255B): the word is
        /// right, with O and K. On the ND-5000 the number fits.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="overflow">
        /// O and K afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, true)]
        [TestCase(Nd500Generation.ND5000, false)]
        public void PackedToWord_SmallestNumber_FollowsTheMachine(Nd500Generation generation, bool overflow)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(1024 * 1024);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = generation;
            // W1 PWCONV B.100. The descriptor at B+100 says 11 digits, no scale, at 0x2190; the packed number there is 02147483648 with the sign D.
            byte[] code = { 0xFE, 0xBC, 0x59 };
            for (int i = 0; i < code.Length; i++)
            {
                memory.WriteMemory(0x1000 + (uint)i, code[i]);
            }
            byte[] descriptor = { 0x00, 0x00, 0x00, 0x0B, 0x00, 0x00, 0x21, 0x90 };
            for (int i = 0; i < descriptor.Length; i++)
            {
                memory.WriteMemory(0x2064 + (uint)i, descriptor[i]);
            }
            byte[] number = { 0x02, 0x14, 0x74, 0x83, 0x64, 0x8D };
            for (int i = 0; i < number.Length; i++)
            {
                memory.WriteMemory(0x2190 + (uint)i, number[i]);
            }
            cpu.regs.B = 0x2000;
            cpu.regs.PC = 0x1000;
            cpu.ExecuteOne();

            Assert.That(cpu.regs.I1, Is.EqualTo(0x80000000u), "the word");
            Assert.That(cpu.regs.ST.S, Is.True, "sign");
            Assert.That(cpu.regs.ST.O, Is.EqualTo(overflow), "overflow");
            Assert.That(cpu.regs.ST.K, Is.EqualTo(overflow), "K");
        }

        /// <summary>
        /// A number exactly halfway made whole by F WCONR goes away from zero on both machines. 0.5 and 1.5 are in the tables of Norsk Data's test program for the
        /// ND-500 and the ND-5000 (N500-VERIFY, module FLOAT-CONR).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="number">
        /// The float: 0.5, 2.5, -2.5, 1.5.
        /// </param>
        /// <param name="whole">
        /// The whole number afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x40000000u, 1)]
        [TestCase(Nd500Generation.ND500, 0x40900000u, 3)]
        [TestCase(Nd500Generation.ND500, 0xC0900000u, -3)]
        [TestCase(Nd500Generation.ND500, 0x40600000u, 2)]
        [TestCase(Nd500Generation.ND5000, 0x40000000u, 1)]
        [TestCase(Nd500Generation.ND5000, 0x40900000u, 3)]
        [TestCase(Nd500Generation.ND5000, 0xC0900000u, -3)]
        [TestCase(Nd500Generation.ND5000, 0x40600000u, 2)]
        public void HalfwayMadeWhole_GoesAwayFromZero(Nd500Generation generation, uint number, int whole)
        {
            // F WCONR F2 to W1
            CpuND500 cpu = Run(new byte[] { 0xFE, 0x74, 0xD1, 0xD0 }, 0x55555555, 0, generation, number);
            Assert.That((int)cpu.regs.I1, Is.EqualTo(whole), "WCONR");
        }

        /// <summary>
        /// F1 INTR of a number exactly halfway goes away from zero on both machines. 12.5 is the value in the table of Norsk Data's test program (N500-VERIFY,
        /// module FLOAT-FUNC).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="number">
        /// The float: 0.5, 2.5, -2.5, 1.5, 12.5.
        /// </param>
        /// <param name="whole">
        /// The whole number afterwards, in float format.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x40000000u, 1)]
        [TestCase(Nd500Generation.ND500, 0x40900000u, 3)]
        [TestCase(Nd500Generation.ND500, 0xC0900000u, -3)]
        [TestCase(Nd500Generation.ND500, 0x40600000u, 2)]
        [TestCase(Nd500Generation.ND500, 0x41240000u, 13)]
        [TestCase(Nd500Generation.ND5000, 0x40000000u, 1)]
        [TestCase(Nd500Generation.ND5000, 0x40900000u, 3)]
        [TestCase(Nd500Generation.ND5000, 0xC0900000u, -3)]
        [TestCase(Nd500Generation.ND5000, 0x40600000u, 2)]
        [TestCase(Nd500Generation.ND5000, 0x41240000u, 13)]
        public void HalfwayByIntr_GoesAwayFromZero(Nd500Generation generation, uint number, int whole)
        {
            CpuND500 cpu = Run(new byte[] { 0xFE, 0x68, 0xD1 }, 0, 0, generation, number);
            uint inFloat = (uint)ND500ExactFloat.FromExact(whole < 0, System.Math.Abs(whole), 0, false);
            Assert.That(cpu.regs.A1, Is.EqualTo(inFloat), "INTR");
        }

        /// <summary>
        /// ST1 := all ones but the top bit, then ST1 =: to a register. The ND-500 keeps ATR, ATW and AZ (bits 22 to 24) until the next read or write of data; in the
        /// ND-5000 they are off. The values are those of N500-VERIFY, module LOADWORD.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="stored">
        /// The status stored.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x3FC1FFE0u)]
        [TestCase(Nd500Generation.ND5000, 0x3E01FFE0u)]
        public void StatusLoaded_AddressTrapBitsFollowTheMachine(Nd500Generation generation, uint stored)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0xB9, 0xD1, 0xFD, 0xC3, 0xD0 }, 0, 0x7FFFFFFF, generation);
            cpu.ExecuteOne();
            Assert.That(cpu.regs.I1, Is.EqualTo(stored));
        }

        private static CpuND500 Run(byte[] code, uint first, uint second, Nd500Generation generation, uint floating = 0, uint extension = 0)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(1024 * 1024);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = generation;
            for (int i = 0; i < code.Length; i++)
            {
                memory.WriteMemory(0x1000 + (uint)i, code[i]);
            }
            cpu.regs.I1 = first;
            cpu.regs.I2 = second;
            cpu.regs.A2 = floating;
            cpu.regs.E2 = extension;
            cpu.regs.PC = 0x1000;
            cpu.ExecuteOne();
            return cpu;
        }
    }
}
