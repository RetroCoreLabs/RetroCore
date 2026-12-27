//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// ZPGU and ZWIP take a PAGE NUMBER, not a bit read out of memory.
    ///
    /// THE BUG THIS PINS. These instructions read their operand with
    /// <c>ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth)</c> and they decode as
    /// <c>DataType.BI</c>. ReadOperandValue has a special case for BI: it returns a single BIT
    /// READ FROM MEMORY - 0 or 1 - rather than the operand's value. So the page number was
    /// discarded before it ever arrived, and every call cleared page 0 or page 1.
    ///
    /// It was not theoretical. SINTRAN drives these from a page-aging sweep - a 4-byte loop
    /// counter at B+28 written 0,1,2,... with ZPGU and ZWIP reading it immediately after - so
    /// 256 iterations all collapsed onto page 0 and PGU/WIP were never aged for any real page.
    /// Those two bits are exactly what the swapper uses to choose an eviction victim and to
    /// decide whether it must be written back first. With them frozen it evicted a page the NC
    /// compiler was actively writing, without saving it, and NC-A06 died with "divide by zero"
    /// on a divisor that had been correct four instructions earlier.
    ///
    /// The instruction encoding here is the one the machine actually executed, not an invented
    /// one: opcode FE90 (ZPGU) / FE9C (ZWIP) followed by a LOCAL_SHORT operand with base B and
    /// displacement 28, which is the single byte 0x47 (LOCAL_SHORT scales by 4, so 7*4 = 28).
    /// Three bytes total - matching the measured 3-byte gap between the ZPGU at P=0x0800713B
    /// and the ZWIP at P=0x0800713E.
    /// </summary>
    [TestFixture]
    public class TestND500_PguWipOperandIsPageNumber : ND500InstructionTestBase
    {
        /// <summary>Where the operand cell lives: B + 28, mirroring SINTRAN's own frame slot.</summary>
        private const uint OperandCell = TEST_DATA_ADDRESS + 28;

        /// <summary>
        /// A real page number from the measured sweep. Deliberately GREATER THAN 255 so the test
        /// also fails if the value is ever truncated to a byte, and greater than 1 so it cannot
        /// be confused with the 0/1 a BI read produces.
        /// </summary>
        private const uint TargetPage = 428;

        /// <summary>
        /// The page the OLD behaviour would have cleared instead. Its bit must survive untouched -
        /// that is the negative half, and without it a "clear everything" implementation would
        /// pass the positive half on its own.
        /// </summary>
        private const uint CollateralPage = 0;

        /// <summary>Set B, point the operand cell at a page number, and enter privileged mode.</summary>
        private void ArrangeOperand(uint pageNumber)
        {
            regs.B = TEST_DATA_ADDRESS;

            // A 4-byte page number, big-endian, exactly as SINTRAN's loop counter is stored.
            mem.WriteMemory(OperandCell, (byte)(pageNumber >> 24));
            mem.WriteMemory(OperandCell + 1, (byte)(pageNumber >> 16));
            mem.WriteMemory(OperandCell + 2, (byte)(pageNumber >> 8));
            mem.WriteMemory(OperandCell + 3, (byte)pageNumber);

            // Both instructions are privileged and trap out without this.
            regs.ST.PIA = true;
        }

        [Test]
        public void Zpgu_ClearsThePageNamedByTheOperand_NotBitZero()
        {
            ArrangeOperand(TargetPage);

            cpu.SetPGUBit(TargetPage);
            cpu.SetPGUBit(CollateralPage);

            // ZPGU (FE90) with a LOCAL_SHORT B+28 operand (0x47).
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFE, 0x90, 0x47 });
            ExecuteInstruction();

            Assert.That(cpu.GetPGUBit(TargetPage), Is.False,
                "ZPGU must clear the PGU bit for the page its operand names");
            Assert.That(cpu.GetPGUBit(CollateralPage), Is.True,
                "ZPGU must NOT clear page 0 - reading the operand as a BI bit is what made every "
                + "call land there, and that is the defect this test exists for");
        }

        [Test]
        public void Zwip_ClearsThePageNamedByTheOperand_NotBitZero()
        {
            ArrangeOperand(TargetPage);

            cpu.SetWIPBit(TargetPage);
            cpu.SetWIPBit(CollateralPage);

            // ZWIP (FE9C) with the same operand.
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFE, 0x9C, 0x47 });
            ExecuteInstruction();

            Assert.That(cpu.GetWIPBit(TargetPage), Is.False,
                "ZWIP must clear the WIP bit for the page its operand names");
            Assert.That(cpu.GetWIPBit(CollateralPage), Is.True,
                "ZWIP must NOT clear page 0");
        }

        /// <summary>
        /// The sweep as SINTRAN actually runs it: the same instruction, executed repeatedly with
        /// a changing counter, must clear a DIFFERENT page each time.
        ///
        /// This is the shape that matters. Clearing one page correctly proves the operand is read;
        /// clearing a RANGE proves the operand is read EVERY TIME rather than latched once - and a
        /// latched-first-value bug would pass both tests above.
        /// </summary>
        [Test]
        public void RepeatedZpgu_FollowsTheCounter_ClearingEachPageInTurn()
        {
            const uint First = 400;
            const uint Count = 8;

            for (uint page = First; page < First + Count; page++)
                cpu.SetPGUBit(page);

            regs.ST.PIA = true;
            regs.B = TEST_DATA_ADDRESS;
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFE, 0x90, 0x47 });

            for (uint page = First; page < First + Count; page++)
            {
                ArrangeOperand(page);
                ExecuteInstruction();
            }

            for (uint page = First; page < First + Count; page++)
            {
                Assert.That(cpu.GetPGUBit(page), Is.False,
                    "page " + page + " should have been cleared by its own iteration of the sweep");
            }
        }
    }
}
