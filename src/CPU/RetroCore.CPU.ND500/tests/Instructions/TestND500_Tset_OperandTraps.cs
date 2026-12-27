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
    /// Tests that TSET (test-and-set) raises the Illegal Operand Specifier (IOS) trap when
    /// its operand is a REGISTER or CONSTANT, and behaves correctly for the legal memory form.
    ///
    /// Reference: ND-05.009.4 EN ND-500 Reference Manual §16.3 "Test and set" (176500B / 0xFD40):
    ///   "Register and constant operands are illegal, and will cause an illegal operand
    ///   specifier trap condition." — the atomic read-modify-write only has meaning against a
    ///   main-memory cell (the bus lock protects memory, not a CPU register).
    ///
    /// The legal byte-in-memory form is exercised exhaustively by the differential golden-vector
    /// sweep (CONTROL_tset.json, "BY tset b.&lt;off&gt;"); that sweep has no trap-outcome model, so the
    /// illegal register/constant forms are locked HERE. [TSET IOS 2026-07-25]
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("CONTROL")]
    public class TestND500_Tset_OperandTraps : ND500InstructionTestBase
    {
        /// <summary>
        /// Assemble a single ND-500 statement and fail the test if the assembler rejects it.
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
        [Description("TSET: a REGISTER operand is illegal and must raise IOS (bit 34)")]
        public void Test_TSET_RegisterOperand_RaisesIOS()
        {
            // BY tset i1  -- I1 is a register, illegal for TSET (no data-memory address)
            byte[] instruction = Assemble("BY tset i1");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "TSET with a REGISTER operand must raise the IOS trap");

            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.IOS),
                "Trap condition must be IOS (Illegal Operand Specifier), not some other trap");
            Assert.That(regs.ST.IOS, Is.True, "ST.IOS status bit (bit 34) must be set");
        }

        [Test]
        [Description("TSET: a CONSTANT operand is illegal and must raise IOS (bit 34)")]
        public void Test_TSET_ConstantOperand_RaisesIOS()
        {
            // BY tset $5  -- $5 is a constant, illegal for TSET (no data-memory address)
            byte[] instruction = Assemble("BY tset $5");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(),
                "TSET with a CONSTANT operand must raise the IOS trap");

            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.IOS),
                "Trap condition must be IOS (Illegal Operand Specifier), not some other trap");
            Assert.That(regs.ST.IOS, Is.True, "ST.IOS status bit (bit 34) must be set");
        }

        [Test]
        [Description("TSET: legal memory operand reads the old byte (Z/S from old value) then stores 0xFF")]
        public void Test_TSET_MemoryOperand_SetsFlagsFromOldValueAndStoresFF()
        {
            // B-relative addressing: BY tset b.0 targets the byte at B+0.
            regs.B = TEST_DATA_ADDRESS;

            // Seed the lock byte as ALREADY HELD with a negative (bit7=1) non-zero value so the
            // test distinguishes flags-from-OLD-value (S=1, Z=0) from flags-from-new-value (0xFF).
            mem.WriteMemory(TEST_DATA_ADDRESS, 0x80);

            byte[] instruction = Assemble("BY tset b.0");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            Assert.DoesNotThrow(() => ExecuteInstruction(),
                "TSET with a legal memory operand must not trap");

            Assert.That(regs.ST.IOS, Is.False, "ST.IOS must not be set for a legal memory operand");
            // Flags reflect the OLD value (0x80): non-zero -> Z=0, sign bit set -> S=1.
            Assert.That(regs.ST.Z, Is.False, "Z must be clear: old lock value 0x80 was non-zero");
            Assert.That(regs.ST.S, Is.True, "S must be set: old lock value 0x80 has bit7 set");
            // The byte is unconditionally set to all-ones.
            Assert.That(mem.ReadMemory(TEST_DATA_ADDRESS), Is.EqualTo((byte)0xFF),
                "TSET must store 0xFF (all bits set) into the memory operand");
        }

        [Test]
        [Description("TSET: a free lock (0) sets Z=1 (lock acquired) and stores 0xFF")]
        public void Test_TSET_MemoryOperand_FreeLockSetsZero()
        {
            regs.B = TEST_DATA_ADDRESS;
            mem.WriteMemory(TEST_DATA_ADDRESS, 0x00);   // lock free

            byte[] instruction = Assemble("BY tset b.0");
            WriteInstruction(TEST_CODE_ADDRESS, instruction);

            Assert.DoesNotThrow(() => ExecuteInstruction());

            Assert.That(regs.ST.IOS, Is.False, "ST.IOS must not be set for a legal memory operand");
            Assert.That(regs.ST.Z, Is.True, "Z must be set: lock was free (old value 0)");
            Assert.That(regs.ST.S, Is.False, "S must be clear: old value 0 has bit7 clear");
            Assert.That(mem.ReadMemory(TEST_DATA_ADDRESS), Is.EqualTo((byte)0xFF),
                "TSET must store 0xFF into the memory operand");
        }
    }
}
