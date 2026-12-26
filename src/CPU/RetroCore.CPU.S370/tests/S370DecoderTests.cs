//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The operation-code tables per model, the instruction length, field extraction, the
    /// disassembler, and the fetch-time program exceptions.
    /// </summary>
    [TestFixture]
    public class S370DecoderTests
    {
        /// <summary>
        /// Disassemble <paramref name="bytes"/> placed at 0x100.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        /// <param name="bytes">
        /// The instruction bytes.
        /// </param>
        /// <returns>
        /// The assembler text.
        /// </returns>
        private static string Dis(S370Model model, params byte[] bytes)
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(model);
            S370TestFixture.Load(mem, 0x100, bytes);
            return cpu.Disassembler.DisassembleSingleInstruction(0x100);
        }

        [TestCase(new byte[] { 0x1A, 0x12 }, "AR 1,2")]
        [TestCase(new byte[] { 0x58, 0x13, 0xC0, 0x20 }, "L 1,32(3,12)")]
        [TestCase(new byte[] { 0x92, 0x40, 0xC0, 0x08 }, "MVI 8(12),X'40'")]
        [TestCase(new byte[] { 0xD2, 0x0F, 0xC0, 0x00, 0xD0, 0x20 }, "MVC 0(16,12),32(13)")]
        [TestCase(new byte[] { 0xFA, 0x21, 0xC0, 0x00, 0xD0, 0x20 }, "AP 0(3,12),32(2,13)")]
        [TestCase(new byte[] { 0x07, 0xFE }, "BCR 15,14")]
        public void Research_note_decode_vectors(byte[] bytes, string expected)
        {
            Assert.That(Dis(S370Model.System370, bytes), Is.EqualTo(expected));
        }

        [TestCase(new byte[] { 0x0A, 0x23 }, "SVC 35")]
        [TestCase(new byte[] { 0x47, 0xF0, 0xC0, 0x10 }, "BC 15,16(,12)")]
        [TestCase(new byte[] { 0x41, 0x10, 0x00, 0x01 }, "LA 1,1")]
        [TestCase(new byte[] { 0x41, 0x13, 0x00, 0x01 }, "LA 1,1(3,0)")]
        [TestCase(new byte[] { 0x90, 0xEC, 0xD0, 0x0C }, "STM 14,12,12(13)")]
        [TestCase(new byte[] { 0x89, 0x10, 0x00, 0x04 }, "SLL 1,4")]
        [TestCase(new byte[] { 0x80, 0x00, 0x01, 0x00 }, "SSM 256")]
        [TestCase(new byte[] { 0xBF, 0x1F, 0x20, 0x00 }, "ICM 1,15,0(2)")]
        [TestCase(new byte[] { 0xB2, 0x05, 0x00, 0x48 }, "STCK 72")]
        [TestCase(new byte[] { 0x9C, 0x01, 0x00, 0x0C }, "SIOF 12")]
        [TestCase(new byte[] { 0x9C, 0x00, 0x00, 0x0C }, "SIO 12")]
        [TestCase(new byte[] { 0xF0, 0x32, 0x10, 0x00, 0x00, 0x03 }, "SRP 0(4,1),3,2")]
        public void Operand_forms(byte[] bytes, string expected)
        {
            Assert.That(Dis(S370Model.System370, bytes), Is.EqualTo(expected));
        }

        [TestCase(new byte[] { 0x0E, 0x24 })]
        [TestCase(new byte[] { 0xBF, 0x1F, 0x20, 0x00 })]
        [TestCase(new byte[] { 0xB2, 0x05, 0x00, 0x48 })]
        [TestCase(new byte[] { 0xF0, 0x32, 0x10, 0x00, 0x00, 0x03 })]
        public void System370_only_codes_are_constants_on_System360(byte[] bytes)
        {
            Assert.That(Dis(S370Model.System360, bytes), Does.StartWith("DC X'"));
        }

        [Test]
        public void SIOF_is_a_System370_name_only()
        {
            Assert.That(Dis(S370Model.System360, 0x9C, 0x01, 0x00, 0x0C), Is.EqualTo("SIO 12"));
        }

        [TestCase(0x00, 2)]
        [TestCase(0x3F, 2)]
        [TestCase(0x40, 4)]
        [TestCase(0x7F, 4)]
        [TestCase(0x80, 4)]
        [TestCase(0xBF, 4)]
        [TestCase(0xC0, 6)]
        [TestCase(0xFF, 6)]
        public void Length_comes_from_bits_0_and_1(int firstByte, int length)
        {
            Assert.That(S370Instruction.LengthFromOpcode((byte)firstByte), Is.EqualTo(length));
        }

        [Test]
        public void Fields_sit_at_the_manual_positions()
        {
            // D2 0F C0 00 D0 20 = MVC: L=0F, B1=C, D1=000, B2=D, D2=020.
            ulong ss = 0xD20FC000D020UL;
            Assert.That(S370Fields.Opcode(ss), Is.EqualTo(0xD2));
            Assert.That(S370Fields.Byte1(ss), Is.EqualTo(0x0F));
            Assert.That(S370Fields.B1(ss), Is.EqualTo(12));
            Assert.That(S370Fields.D1(ss), Is.EqualTo(0u));
            Assert.That(S370Fields.SsB2(ss), Is.EqualTo(13));
            Assert.That(S370Fields.SsD2(ss), Is.EqualTo(0x20u));

            // 58 13 C0 20 = L 1,32(3,12), first byte at bits 47-40.
            ulong rx = 0x5813C0200000UL;
            Assert.That(S370Fields.R1(rx), Is.EqualTo(1));
            Assert.That(S370Fields.R2(rx), Is.EqualTo(3));
            Assert.That(S370Fields.B1(rx), Is.EqualTo(12));
            Assert.That(S370Fields.D1(rx), Is.EqualTo(0x20u));
        }

        [Test]
        public void Each_table_entry_length_matches_bits_0_and_1()
        {
            S370OpcodeEntry[] rows = S370Opcodes.All();
            for (int i = 0; i < rows.Length; i++)
            {
                byte first = (byte)(rows[i].Code > 0xFF ? rows[i].Code >> 8 : rows[i].Code);
                S370Instruction inst = new S370Instruction(rows[i].Code, rows[i].Mnemonic, rows[i].Format, rows[i].Operands,
                    rows[i].Facility, rows[i].Privileged, rows[i].Flags, rows[i].Handler);
                Assert.That(inst.Length, Is.EqualTo(S370Instruction.LengthFromOpcode(first)), rows[i].Mnemonic);
            }
        }

        [Test]
        public void System360_has_the_143_codes_of_GA22_6821_8_page_154()
        {
            // Counted on the page itself: RR 49, RX 46, RS/SI 28, SS 20.
            S370Cpu cpu = S370TestFixture.Create(S370Model.System360).Cpu;
            Assert.That(cpu.Instructionset.InstructionCount, Is.EqualTo(143));
        }

        [Test]
        public void System370_has_every_code_of_GA22_7000_4_appendix_C()
        {
            S370Cpu cpu = S370TestFixture.Create(S370Model.System370).Cpu;
            Assert.That(cpu.Instructionset.InstructionCount, Is.EqualTo(S370Opcodes.All().Length));
            Assert.That(S370Opcodes.All().Length, Is.EqualTo(180));
        }

        [Test]
        public void Unassigned_code_takes_an_operation_exception_interruption_and_suppresses()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            S370TestFixture.Load(mem, 0x200, 0x00, 0x00);
            // Program new PSW at 104: key 3, condition code 1, address 0x300.
            S370TestFixture.Load(mem, 104, 0x00, 0x30, 0x00, 0x00, 0x10, 0x00, 0x03, 0x00);
            cpu.Registers.PC = 0x200;
            Assert.That(cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "the interruption is taken; the CPU runs on");
            ulong old = S370TestFixture.ReadPsw(mem, S370TestFixture.ProgramOldPsw);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(1));
            Assert.That(S370TestFixture.Ilc(old), Is.EqualTo(1), "one halfword");
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x202u), "old PSW points past the suppressed instruction");
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x300u), "new PSW loaded");
            Assert.That(cpu.Registers.State.ProtectionKey, Is.EqualTo(3));
            Assert.That(cpu.Registers.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void System370_code_on_System360_is_an_operation_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System360);
            S370TestFixture.Load(mem, 0x200, 0xBF, 0x1F, 0x20, 0x00);
            cpu.Registers.PC = 0x200;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            ulong old = S370TestFixture.ReadPsw(mem, S370TestFixture.ProgramOldPsw);
            Assert.That(S370TestFixture.Ilc(old), Is.EqualTo(2), "two halfwords");
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x204u));
        }

        [Test]
        public void Odd_instruction_address_is_a_specification_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            cpu.Registers.PC = 0x201;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(0x201u), "address unchanged");
        }

        [Test]
        public void Fetch_beyond_installed_storage_is_an_addressing_exception()
        {
            S370Cpu cpu = S370TestFixture.Create(S370Model.System370, 4096).Cpu;
            cpu.Registers.PC = 4096;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Addressing));
        }

        [Test]
        public void Second_halfword_beyond_storage_is_an_addressing_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370, 4096);
            S370TestFixture.Load(mem, 4094, 0x58, 0x10);
            cpu.Registers.PC = 4094;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Addressing));
        }

        [Test]
        public void Privileged_instruction_in_problem_state_is_a_privileged_operation_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            // ISK (09): installed on System/370 (storage protection), no handler yet.
            S370TestFixture.Load(mem, 0x200, 0x09, 0x12);
            cpu.Registers.PC = 0x200;
            cpu.Registers.ProblemState = true;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PrivilegedOperation));
        }

        [Test]
        public void DIAGNOSE_with_no_known_code_is_a_specification_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            // DIAGNOSE (83): installed, model dependent; no code is built without the host extras.
            S370TestFixture.Load(mem, 0x200, 0x83, 0x00, 0x00, 0x00);
            cpu.Registers.PC = 0x200;
            cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }
    }
}
