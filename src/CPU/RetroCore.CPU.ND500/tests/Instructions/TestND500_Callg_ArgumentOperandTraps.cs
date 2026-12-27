//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Tests that CALLG (and CALL) raise the Illegal Operand Specifier (IOS) trap
    /// when an argument operand is a REGISTER or CONSTANT/CONSTANT_SHORT, instead of
    /// fabricating a bogus argument address.
    ///
    /// Reference: ND-05.009.4 EN ND-500 Reference Manual
    ///   - Section 13.7 "Call subroutine general" (page 227, line 7690):
    ///     "<argn> operands of type register or constant will cause an illegal
    ///     operand specifier trap condition, as neither registers nor constants
    ///     have an address in data memory."
    ///   - Section 8.13 "Register addressing" (page 120, line 3708): "A register
    ///     operand is not legal in the argument list of a CALL or CALLG
    ///     instruction..."
    ///   - IOS is status bit 34 (page 71-72, line 2118), defined page 75 line 2215,
    ///     and is NON-IGNORABLE (line 2126), so RaiseTrap() throws immediately.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("CALL")]
    public class TestND500_Callg_ArgumentOperandTraps : ND500InstructionTestBase
    {
        // Subroutine target used by the trapping scenarios. The trap fires while
        // still decoding the argument list, BEFORE the subroutine address is ever
        // resolved/validated, so the target does not need to be a real entry point.
        private const uint TargetAddress = 0x1100;

        /// <summary>
        /// Assemble a single ND-500 statement and fail the test with a clear
        /// message if the assembler rejects it.
        /// </summary>
        private byte[] Assemble(string assembly)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);
            if (!result.Success)
            {
                Assert.Fail($"Failed to assemble '{assembly}': {string.Join("; ", result.Errors)}");
            }
            return result.Bytes;
        }

        [Test]
        [Description("CALLG: a CONSTANT argument operand has no data-memory address and must raise IOS (bit 34)")]
        public void Test_CALLG_ConstantArgument_RaisesIOS()
        {
            // callg <target>, <argcount=1>, $5  -- $5 is a constant, illegal as an argument
            byte[] instruction = Assemble($"callg ${TargetAddress}, $1, $5");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "CALLG with a CONSTANT argument must raise the IOS trap");

            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.IOS),
                "Trap condition must be IOS (Illegal Operand Specifier), not some other trap");
            Assert.That(regs.ST.IOS, Is.True, "ST.IOS status bit (bit 34) must be set");
        }

        [Test]
        [Description("CALLG: a REGISTER argument operand has no data-memory address and must raise IOS (bit 34)")]
        public void Test_CALLG_RegisterArgument_RaisesIOS()
        {
            // callg <target>, <argcount=1>, r1  -- r1 is a register, illegal as an argument
            byte[] instruction = Assemble($"callg ${TargetAddress}, $1, r1");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "CALLG with a REGISTER argument must raise the IOS trap");

            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.IOS),
                "Trap condition must be IOS (Illegal Operand Specifier), not some other trap");
            Assert.That(regs.ST.IOS, Is.True, "ST.IOS status bit (bit 34) must be set");
        }

        [Test]
        [Description("CALLG: a normal memory operand (LOCAL, b.N) argument still resolves to its effective address")]
        public void Test_CALLG_MemoryArgument_StillWorks()
        {
            // Place a valid entry-point instruction (ENTS $0) at the call target so
            // CALLG can complete successfully once the argument list is legal.
            byte[] ents = Assemble("ents $0");
            WriteInstruction(TargetAddress, ents);

            // B is the local base register used by "b.0" addressing.
            regs.B = TEST_DATA_ADDRESS;

            // callg <target>, <argcount=1>, b.0  -- b.0 is a legal memory operand
            byte[] instruction = Assemble($"callg ${TargetAddress}, $1, b.0");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            Assert.DoesNotThrow(() => ExecuteInstruction(),
                "CALLG with a legal memory-operand argument must not trap");

            // No trap should have been raised.
            Assert.That(regs.ST.IOS, Is.False, "ST.IOS must not be set for a legal memory argument");

            // The argument's effective address must be B + 0 = TEST_DATA_ADDRESS,
            // matching the pre-existing NeedsMemoryRead / ComputeEffectiveAddress path.
            Assert.That(cpu.PendingCallArgAddresses[0], Is.EqualTo(TEST_DATA_ADDRESS),
                "Argument effective address must be computed from the memory operand (B + displacement)");

            // CALLG must have jumped to the entry point at TargetAddress.
            Assert.That(regs.PC, Is.EqualTo(TargetAddress),
                "CALLG must jump to the resolved subroutine entry point");
        }

        /// <summary>
        /// ND-05.009.4 13.7: the subroutine address "*must* refer to an entry point instruction.
        /// Otherwise an instruction-sequence error-trap condition occurs." Address 0 is an
        /// ordinary address (segment 0, offset 0). The CPU used a resolved address of 0 as its
        /// "call failed" signal, so a CALLG through a zero pointer returned with no trap and no
        /// jump. Byte 0 holds 0 here, which is not an entry point.
        /// </summary>
        [Test]
        [Description("CALLG to address 0, which holds no entry point, raises ISE (13.7)")]
        public void Test_CALLG_ToAddressZero_NotEntryPoint_RaisesISE()
        {
            regs.B = TEST_DATA_ADDRESS;
            WriteWord(TEST_DATA_ADDRESS, 0u); // b.0 = 0: the subroutine address is 0
            byte[] instruction = Assemble("callg b.0, $0, b.4");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "CALLG to a non-entry-point at address 0 must raise ISE");
            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.ISE));
        }

        /// <summary>The same rule for CALL (13.8), whose address is a direct operand.</summary>
        [Test]
        [Description("CALL to address 0, which holds no entry point, raises ISE (13.8)")]
        public void Test_CALL_ToAddressZero_NotEntryPoint_RaisesISE()
        {
            byte[] instruction = Assemble("call 0x0, $0, b.4");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "CALL to a non-entry-point at address 0 must raise ISE");
            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.ISE));
        }
    }
}
