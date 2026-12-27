//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// A NEGATIVE post-index on a BIT operand must divide by 8 with an ARITHMETIC shift.
    ///
    /// THE BUG THIS PINS. `CpuND500.Fetch.cs` kept the index register in a `uint`, so the
    /// divide-by-8 for BIT addressing was a LOGICAL shift:
    ///
    ///     address = (uint)((int)address + (int)(idx >> 3));   // WRONG for a negative index
    ///
    /// A small negative bit index then becomes a huge positive byte offset - -8 (0xFFFFFFF8)
    /// shifts to 0x1FFFFFFF instead of -1. On the ND500 the segment is address >> 27,
    /// so adding 0x1FFFFFFF carries the reference FOUR SEGMENTS up and out of the program's
    /// own data. Every other data type already cast to int before scaling (`scale * (int)idx`),
    /// so BIT was the only path getting this wrong.
    ///
    /// WHERE IT CAME FROM - measured, not invented. Running the real vendor program
    /// CONVERT-DOM-A03 on the Gate5R lane, `bi test $0x800A0C0+` at P=0x080069ED faulted on
    /// 0x2800A0BF: the instruction names SEGMENT 1 and the reference landed in SEGMENT 5,
    /// reported as "PROTECT VIOLATION / DATA segment READ access". Segment 5 was mapped
    /// perfectly well (capability 0xA001, psn=1, WRITE SHARED) - the address was simply
    /// manufactured. The delta 0x2800A0BF - 0x0800A0C0 is exactly 0x1FFFFFFF, which forces
    /// the index into 0xFFFFFFF8..0xFFFFFFFF, i.e. -8..-1 read as signed. Signed, the same
    /// operand resolves to 0x0800A0BF - one byte back, inside the program's own data.
    ///
    /// THE ENCODING IS THE ONE THE MACHINE EXECUTED: opcode 0x41 (BIT TEST) followed by
    /// operand byte 0xE0 (absolute, post-indexed) and a 4-byte big-endian address.
    ///
    /// WHY THESE ASSERT ON THE ADDRESS AND NOT ON THE DATA READ. A first version of this
    /// fixture checked the Z flag after the read, and it PASSED WITH THE BUG STILL IN.
    /// The test memory is a flat 16 MB and 0x20000000 is an exact multiple of it, so the
    /// bad offset +0x1FFFFFFF wraps to precisely -1 and lands on the SAME BYTE as the
    /// correct answer. In flat memory the fault is invisible; only the segment field -
    /// which the MMU reads, and which is address >> 27 - ever differs. So the assertion
    /// has to be on the RESOLVED ADDRESS itself.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("AddressingModes")]
    public class TestND500_BitPostIndexIsSigned : ND500InstructionTestBase
    {
        /// <summary>The literal address in the instruction - what the operand NAMES.</summary>
        private const uint BASE = 0xA0C0;

        /// <summary>Lay down `bi test BASE+` at CODE, exactly as the real program encodes it.</summary>
        private void WriteBitTestAtCode(uint literalAddress)
        {
            byte[] code =
            {
                0x41,                                   // BIT TEST
                0xE0,                                   // absolute, post-indexed
                (byte)(literalAddress >> 24),           // big-endian address
                (byte)(literalAddress >> 16),
                (byte)(literalAddress >> 8),
                (byte)literalAddress
            };
            WriteInstruction(TEST_CODE_ADDRESS, code);
        }

        /// <summary>
        /// Bit index -8 must read the byte ONE BEFORE the literal, not one 0x1FFFFFFF away.
        ///
        /// The byte at BASE-1 is 0xFF and the byte AT BASE is 0x00, so a correct read finds a
        /// set bit (Z clear) while both the old behaviour and any read of the literal itself
        /// find zero. That makes the assertion fail for the bug AND for a "just drop the
        /// index" implementation, which a single-address test would not.
        /// </summary>
        [Test]
        public void BitTest_NegativeEightIndex_ReadsOneByteBack_NotFourSegmentsUp()
        {
            mem.WriteMemory(BASE - 1, 0xFF);   // the byte the instruction should reach
            mem.WriteMemory(BASE, 0x00);       // the literal itself - must NOT be what is read

            WriteBitTestAtCode(BASE);
            regs.I1 = 0xFFFFFFF8;              // -8 as the hardware holds it

            ExecuteInstruction(TEST_CODE_ADDRESS);

            uint ea = regs.fetchedInstruction.Operands[0].EffectiveAddress;
            Assert.That(ea, Is.EqualTo(BASE - 1),
                "A -8 bit index must resolve to BASE-1. The buggy logical shift gives BASE+0x1FFFFFFF, which is four segments up. Got 0x" + ea.ToString("X8") + ".");
        }

        /// <summary>
        /// POSITIVE CONTROL. A positive index must keep working, so the fix cannot be
        /// "treat every index as negative" and still pass.
        /// </summary>
        [Test]
        public void BitTest_PositiveEightIndex_ReadsOneByteForward()
        {
            mem.WriteMemory(BASE, 0x00);       // literal - not what should be read
            mem.WriteMemory(BASE + 1, 0xFF);   // one byte forward

            WriteBitTestAtCode(BASE);
            regs.I1 = 8;                       // +8 bits = +1 byte

            ExecuteInstruction(TEST_CODE_ADDRESS);

            uint ea = regs.fetchedInstruction.Operands[0].EffectiveAddress;
            Assert.That(ea, Is.EqualTo(BASE + 1),
                "A +8 bit index must resolve to BASE+1, so the fix cannot be 'treat every index as negative'. Got 0x" + ea.ToString("X8") + ".");
        }

        /// <summary>
        /// A zero index reads the literal itself. This is the anchor: if this one ever fails,
        /// the encoding above is wrong and the other two tests prove nothing.
        /// </summary>
        [Test]
        public void BitTest_ZeroIndex_ReadsTheLiteralItself()
        {
            mem.WriteMemory(BASE, 0xFF);
            mem.WriteMemory(BASE - 1, 0x00);
            mem.WriteMemory(BASE + 1, 0x00);

            WriteBitTestAtCode(BASE);
            regs.I1 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            uint ea = regs.fetchedInstruction.Operands[0].EffectiveAddress;
            Assert.That(ea, Is.EqualTo(BASE),
                "A zero index must resolve to the literal. If this fails the encoding is wrong and the other cases prove nothing. Got 0x" + ea.ToString("X8") + ".");
        }
    }
}
