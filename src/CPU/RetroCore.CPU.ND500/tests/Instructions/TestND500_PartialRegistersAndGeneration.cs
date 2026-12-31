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
        /// The bit test sets the carry in the ND-500 (manual 10.11) and not in the ND-5000 (microcode B30, 003243).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="carry">
        /// The carry afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, true)]
        [TestCase(Nd500Generation.ND5000, false)]
        public void BitTest_CarryFollowsTheMachine(Nd500Generation generation, bool carry)
        {
            CpuND500 cpu = Run(new byte[] { 0x41, 0xD1 }, 0, 1, generation);

            Assert.That(cpu.regs.ST.C, Is.EqualTo(carry));
        }

        /// <summary>
        /// Word GETBF of an 8-bit field with its leftmost bit set: S in the ND-500 (manual 10.31), while the ND-5000 leaves the old status (microcode B30, 003364 to 003436).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="sign">
        /// The sign bit afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, true)]
        [TestCase(Nd500Generation.ND5000, false)]
        public void GetBitField_SignFollowsTheMachine(Nd500Generation generation, bool sign)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0xE8, 0xD1, 0x0B, 0x08 }, 0xFFFFFFFF, 0x7F800, generation);

            Assert.That(cpu.regs.I1, Is.EqualTo(0xFFu), "the field");
            Assert.That(cpu.regs.ST.S, Is.EqualTo(sign), "sign");
        }

        /// <summary>
        /// Word PUTBF of an 8-bit field with its leftmost bit set, put at bit 11: S in the ND-500 (manual 10.32), not in the ND-5000, which takes bit 31 of the word (microcode B30, 003503).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="sign">
        /// The sign bit afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, true)]
        [TestCase(Nd500Generation.ND5000, false)]
        public void PutBitField_SignFollowsTheMachine(Nd500Generation generation, bool sign)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0xF4, 0xD1, 0x0B, 0x08 }, 0x80, 0, generation);

            Assert.That(cpu.regs.I2, Is.EqualTo(0x40000u), "the word with the field in it");
            Assert.That(cpu.regs.ST.S, Is.EqualTo(sign), "sign");
        }

        /// <summary>
        /// W HCONV of a word that does not fit: the lower half is stored in both machines. The ND-500 reports the overflow (manual 15.2), the ND-5000 does not.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="overflow">
        /// The overflow bit afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, true)]
        [TestCase(Nd500Generation.ND5000, false)]
        public void WordToHalfword_OverflowFollowsTheMachine(Nd500Generation generation, bool overflow)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0x55, 0xD1, 0xD0 }, 0xFFFFFFFF, 0x12345678, generation);

            Assert.That(cpu.regs.I1, Is.EqualTo(0x5678u), "the halfword");
            Assert.That(cpu.regs.ST.O, Is.EqualTo(overflow), "overflow");
        }

        /// <summary>
        /// F BICONV of 1.0 gives the bit 1. The ND-500 leaves S off; the ND-5000 saves the status at the width of one bit, so S is on.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="sign">
        /// The sign bit afterwards.
        /// </param>
        [TestCase(Nd500Generation.ND500, false)]
        [TestCase(Nd500Generation.ND5000, true)]
        public void FloatToBit_SignFollowsTheMachine(Nd500Generation generation, bool sign)
        {
            CpuND500 cpu = Run(new byte[] { 0xFD, 0x58, 0xD1, 0xD0 }, 0, 0, generation, 0x40400000);

            Assert.That(cpu.regs.I1, Is.EqualTo(1u), "the bit");
            Assert.That(cpu.regs.ST.S, Is.EqualTo(sign), "sign");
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
