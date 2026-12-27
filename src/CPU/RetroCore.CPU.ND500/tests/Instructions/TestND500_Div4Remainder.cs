//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// DIV4 (divide-with-remainder) remainder-register WIDTH pin.
    ///
    /// The real B30 microcode (the differential-oracle authority) writes the remainder
    /// register at the instruction's DATATYPE WIDTH - the low datatype-width bits with the
    /// high bytes cleared - exactly like the quotient's own datatype-width operand write.
    /// The functional core previously wrote the remainder as a full-width SIGN-EXTENDED
    /// 32-bit value (`(uint)remainder`), so a negative byte/halfword remainder came out as
    /// 0xFFFFFFxx while the quotient in the same instruction was byte/halfword-width. That
    /// internal inconsistency is what the nd500x-conformance sweep surfaced as
    /// `Div4_0_3E8_A: I1=FFFFFFFC!=000000FC` (both functional cores carried the copied
    /// sign-extension bug; the microword produced 0x000000FC). Fixed in Div4.cs; this test
    /// pins the corrected width behaviour so it cannot silently regress. [#50 2026-08-22]
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Arithmetic")]
    public class TestND500_Div4Remainder : ND500InstructionTestBase
    {
        [Test]
        [Description("BYTE div4: remainder -4 -> I1=0x000000FC (masked), NOT 0xFFFFFFFC (sign-extended)")]
        public void Div4_Byte_NegativeRemainder_IsDatatypeWidth()
        {
            // Exact bytes of the conformance corpus case Div4_0_3E8_A: `by1 div4 I2,I3,I4`.
            // BY datatype: dividend low byte 0xE8 = -24, divisor 0x0A = 10 ->
            //   quotient  -2 -> I4 = 0x000000FE  (byte-width, high bytes cleared)
            //   remainder -4 -> I1 = 0x000000FC  (byte-width, high bytes cleared)
            regs.I1 = 0;
            regs.I2 = 1000;   // 0x3E8, low byte 0xE8 = -24
            regs.I3 = 10;
            regs.I4 = 0;
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFC, 0x2C, 0xD1, 0xD2, 0xD3 });

            ExecuteInstruction();

            Assert.That(regs.I4, Is.EqualTo(0x000000FEu),
                $"quotient -2 (byte) should be 0x000000FE. Got 0x{regs.I4:X8}");
            Assert.That(regs.I1, Is.EqualTo(0x000000FCu),
                $"remainder -4 (byte) must be datatype-width 0x000000FC (microword authority), "
                + $"NOT sign-extended 0xFFFFFFFC. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("HALFWORD div4: remainder -1 -> I1=0x0000FFFF (masked), NOT 0xFFFFFFFF")]
        public void Div4_Halfword_NegativeRemainder_IsDatatypeWidth()
        {
            // H1 div4 = opcode 0xFC30 (BYn 0xFC2C + 4); same register operands I2,I3,I4.
            // H datatype: dividend 0xFFF6 = -10, divisor 3 ->
            //   quotient  -3 -> I4 = 0x0000FFFD (halfword-width)
            //   remainder -1 -> I1 = 0x0000FFFF (halfword-width, high bytes cleared)
            regs.I1 = 0;
            regs.I2 = 0xFFF6;  // -10 as halfword
            regs.I3 = 3;
            regs.I4 = 0;
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFC, 0x30, 0xD1, 0xD2, 0xD3 });

            ExecuteInstruction();

            Assert.That(regs.I4, Is.EqualTo(0x0000FFFDu),
                $"quotient -3 (halfword) should be 0x0000FFFD. Got 0x{regs.I4:X8}");
            Assert.That(regs.I1, Is.EqualTo(0x0000FFFFu),
                $"remainder -1 (halfword) must be datatype-width 0x0000FFFF, "
                + $"NOT sign-extended 0xFFFFFFFF. Got 0x{regs.I1:X8}");
        }

        [Test]
        [Description("WORD div4: remainder -1 stays full 32-bit 0xFFFFFFFF (word IS the full width)")]
        public void Div4_Word_NegativeRemainder_IsFullWidth()
        {
            // W1 div4 = opcode 0xFC7C; same register operands I2,I3,I4.
            // W datatype: dividend -10, divisor 3 ->
            //   quotient  -3 -> I4 = 0xFFFFFFFD
            //   remainder -1 -> I1 = 0xFFFFFFFF  (word width already IS 32 bits, so unchanged)
            regs.I1 = 0;
            regs.I2 = 0xFFFFFFF6;  // -10 as word
            regs.I3 = 3;
            regs.I4 = 0;
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFC, 0x7C, 0xD1, 0xD2, 0xD3 });

            ExecuteInstruction();

            Assert.That(regs.I4, Is.EqualTo(0xFFFFFFFDu),
                $"quotient -3 (word) should be 0xFFFFFFFD. Got 0x{regs.I4:X8}");
            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFFFu),
                $"remainder -1 (word) is full-width 0xFFFFFFFF. Got 0x{regs.I1:X8}");
        }
    }
}
