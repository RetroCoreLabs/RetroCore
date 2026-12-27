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
    /// Tests for post-indexed addressing modes disassembly
    ///
    /// Validates that disassembly correctly shows the register used for post-indexing:
    /// - LOCAL_PI: B.disp(Rn) format
    /// - LOCAL_IND_PI: IND(B.disp)(Rn) format
    /// - ABSOLUTE_PI: addr(Rn) format
    ///
    /// Also validates uppercase format for all addressing modes.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("AddressingModes")]
    [Category("Disassembly")]
    public class TestND500_PostIndexedAddressing
    {
        private GenericMachineMemory mem;
        private SystemBusAdapter systemBus;
        private CpuND500 cpu;
        private Registers regs;

        private const uint TEST_CODE_ADDRESS = 0x1000;

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(16 * 1024 * 1024);
            systemBus = new SystemBusAdapter(mem);
            regs = new Registers();
            cpu = new CpuND500(regs, systemBus);
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        /// <summary>
        /// Write bytes to memory
        /// </summary>
        private void WriteBytes(uint address, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                mem.WriteMemory(address + (uint)i, bytes[i]);
            }
        }

        /// <summary>
        /// Get disassembly for instruction at address
        /// </summary>
        private string GetDisassembly(uint address)
        {
            var disasm = cpu.Disassemble(address, address + 20);
            if (disasm.TryGetValue(address, out string result))
            {
                return result;
            }
            return null;
        }

        // =====================================================================
        // LOCAL_PI Tests - B.disp(Rn) format
        // Address code: 0xD4-0xDF
        // Bits 1-0: Register (00=R1, 01=R2, 10=R3, 11=R4)
        // Bits 3-2: Size (00=double, 01=byte, 10=halfword, 11=word)
        // =====================================================================

        [Test]
        [TestCase(0xD4, 1, "R1", Description = "LOCAL_PI with R1, 8-byte size")]
        [TestCase(0xD5, 1, "R2", Description = "LOCAL_PI with R2, byte size")]
        [TestCase(0xD6, 1, "R3", Description = "LOCAL_PI with R3, halfword size")]
        [TestCase(0xD7, 1, "R4", Description = "LOCAL_PI with R4, word size")]
        [TestCase(0xD8, 1, "R1", Description = "LOCAL_PI with R1, 8-byte size (alt)")]
        [TestCase(0xD9, 1, "R2", Description = "LOCAL_PI with R2, byte size (alt)")]
        [TestCase(0xDA, 1, "R3", Description = "LOCAL_PI with R3, halfword size (alt)")]
        [TestCase(0xDB, 1, "R4", Description = "LOCAL_PI with R4, word size (alt)")]
        public void Test_LOCAL_PI_ShowsRegister(byte addressCode, int dispSize, string expectedReg)
        {
            // Build instruction: W := operand (opcode 0xFC04)
            // Opcode FC 04, then address code, then displacement
            byte[] instruction;
            if (dispSize == 1)
            {
                instruction = new byte[] { 0xFC, 0x04, addressCode, 0x10 }; // disp = 0x10
            }
            else
            {
                instruction = new byte[] { 0xFC, 0x04, addressCode, 0x00, 0x10 }; // disp = 0x0010
            }

            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null, "Disassembly should return result");
            Assert.That(disasm, Does.Contain($"({expectedReg})"),
                $"LOCAL_PI disassembly should contain ({expectedReg}). Got: {disasm}");
            Assert.That(disasm, Does.Contain("B."),
                $"LOCAL_PI disassembly should contain 'B.' (uppercase). Got: {disasm}");
        }

        // =====================================================================
        // LOCAL_IND_PI Tests - IND(B.disp)(Rn) format
        // Address code: 0xE4-0xEF
        // Same bit layout as LOCAL_PI
        // =====================================================================

        [Test]
        [TestCase(0xE5, "R2", Description = "LOCAL_IND_PI with R2")]
        [TestCase(0xE6, "R3", Description = "LOCAL_IND_PI with R3")]
        [TestCase(0xE7, "R4", Description = "LOCAL_IND_PI with R4")]
        public void Test_LOCAL_IND_PI_ShowsRegister(byte addressCode, string expectedReg)
        {
            // Build instruction: W := operand (opcode 0xFC04)
            byte[] instruction = new byte[] { 0xFC, 0x04, addressCode, 0x10 }; // disp = 0x10

            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null, "Disassembly should return result");
            Assert.That(disasm, Does.Contain($"({expectedReg})"),
                $"LOCAL_IND_PI disassembly should contain ({expectedReg}). Got: {disasm}");
            Assert.That(disasm, Does.Contain("IND(B."),
                $"LOCAL_IND_PI disassembly should contain 'IND(B.' format. Got: {disasm}");
        }

        // =====================================================================
        // ABSOLUTE_PI Tests - addr(Rn) format
        // Address code: 0xE0-0xE3
        // Bits 1-0: Register (00=R1, 01=R2, 10=R3, 11=R4)
        // Always followed by 4-byte address
        // =====================================================================

        [Test]
        [TestCase(0xE0, "R1", Description = "ABSOLUTE_PI with R1")]
        [TestCase(0xE1, "R2", Description = "ABSOLUTE_PI with R2")]
        [TestCase(0xE2, "R3", Description = "ABSOLUTE_PI with R3")]
        [TestCase(0xE3, "R4", Description = "ABSOLUTE_PI with R4")]
        public void Test_ABSOLUTE_PI_ShowsRegister(byte addressCode, string expectedReg)
        {
            // Build instruction: W := operand (opcode 0xFC04)
            // Address code + 4-byte absolute address (big-endian)
            byte[] instruction = new byte[]
            {
                0xFC, 0x04,           // opcode
                addressCode,          // ABSOLUTE_PI address code
                0x00, 0x00, 0x20, 0x00  // address = 0x00002000
            };

            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null, "Disassembly should return result");
            Assert.That(disasm, Does.Contain($"({expectedReg})"),
                $"ABSOLUTE_PI disassembly should contain ({expectedReg}). Got: {disasm}");
        }

        // =====================================================================
        // Uppercase Tests - Verify all modes use uppercase B., R.
        // =====================================================================

        [Test]
        public void Test_LOCAL_UsesUppercase()
        {
            // LOCAL mode (0xC1 = 1-byte displacement)
            byte[] instruction = new byte[] { 0xFC, 0x04, 0xC1, 0x10 };
            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null);
            Assert.That(disasm, Does.Contain("B."),
                $"LOCAL disassembly should contain 'B.' (uppercase). Got: {disasm}");
            Assert.That(disasm, Does.Not.Contain("b."),
                $"LOCAL disassembly should NOT contain 'b.' (lowercase). Got: {disasm}");
        }

        [Test]
        public void Test_RECORD_UsesUppercase()
        {
            // RECORD mode (0xC9 = 1-byte displacement)
            byte[] instruction = new byte[] { 0xFC, 0x04, 0xC9, 0x10 };
            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null);
            Assert.That(disasm, Does.Contain("R."),
                $"RECORD disassembly should contain 'R.' (uppercase). Got: {disasm}");
        }

        [Test]
        public void Test_REGISTER_UsesUppercase()
        {
            // REGISTER mode (0xD0 = W1, 0xD1 = W2, etc.) - ND-500 uses Wn for word registers
            byte[] instruction = new byte[] { 0xFC, 0x04, 0xD1 }; // W2
            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null);
            Assert.That(disasm, Does.Contain("W2"),
                $"REGISTER disassembly should contain 'W2' (uppercase). Got: {disasm}");
            Assert.That(disasm, Does.Not.Contain("w2"),
                $"REGISTER disassembly should NOT contain 'w2' (lowercase). Got: {disasm}");
        }

        [Test]
        public void Test_PREINDEXED_UsesUppercase()
        {
            // PREINDEXED mode (0xF5 = R2 + byte displacement)
            byte[] instruction = new byte[] { 0xFC, 0x04, 0xF5, 0x10 };
            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null);
            Assert.That(disasm, Does.Contain("R2"),
                $"PREINDEXED disassembly should contain 'R2' (uppercase). Got: {disasm}");
        }

        [Test]
        public void Test_LOCAL_SHORT_UsesUppercase()
        {
            // LOCAL_SHORT mode (0x40-0x7F)
            // 0x44 = B + (4 * 4) = B + 16
            byte[] instruction = new byte[] { 0xFC, 0x04, 0x44 };
            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null);
            Assert.That(disasm, Does.Contain("B."),
                $"LOCAL_SHORT disassembly should contain 'B.' (uppercase). Got: {disasm}");
        }

        [Test]
        public void Test_RECORD_SHORT_UsesUppercase()
        {
            // RECORD_SHORT mode (0x80-0xBF)
            // 0x84 = R + (4 * 4) = R + 16
            byte[] instruction = new byte[] { 0xFC, 0x04, 0x84 };
            WriteBytes(TEST_CODE_ADDRESS, instruction);

            string disasm = GetDisassembly(TEST_CODE_ADDRESS);

            Assert.That(disasm, Is.Not.Null);
            Assert.That(disasm, Does.Contain("R."),
                $"RECORD_SHORT disassembly should contain 'R.' (uppercase). Got: {disasm}");
        }
    }
}
