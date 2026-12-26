//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Dynamic address translation (GA22-7000-4 pages 57-62, exceptions pages 78-79). Each
    /// test builds its own segment and page tables in storage from the manual's formats.
    /// </summary>
    /// <remarks>
    /// Layout: 4K pages, 64K segments (CR0 bits 8-9 = 10, bits 11-12 = 00). Segment table at
    /// real 0x1000 with one 64-byte unit (CR1 length 0). Segment 0's page table at real 0x1100,
    /// 16 entries. Pages 0-3 map to themselves (code, low storage and the tables); logical page
    /// 5 maps to real page 7; page 6 is invalid.
    /// </remarks>
    [TestFixture]
    public sealed class S370TranslationTests
    {
        /// <summary>EC PSW with translation on (system mask bit 5), instruction address 0x100.</summary>
        private const ulong TranslatedPsw = 0x0408000000000100ul;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            R.SetControl(0, 0x00800000);          // 4K pages, 64K segments
            R.SetControl(1, 0x00001000);          // length 0, segment table at 0x1000
            Put32(0x1000, 0xF0001100);            // segment 0: 16 sixteenths, page table 0x1100
            for (uint p = 0; p < 16; p++) Put16(0x1100 + (p * 2), 0x0008);   // all invalid
            for (uint p = 0; p < 4; p++) Put16(0x1100 + (p * 2), (ushort)(p << 4));
            Put16(0x1100 + (5 * 2), 0x0070);      // logical page 5 -> real page 7
            Put32(0x1004, 0x00000001);            // segment 1 invalid
            R.Psw = TranslatedPsw;
        }

        [Test]
        public void Operand_is_read_from_the_translated_real_address()
        {
            // L 1,4(2) with R2 = 0x5000: logical 0x5004 is real 0x7004.
            Put32(0x7004, 0xCAFEF00D);
            Put32(0x5004, 0x11111111);
            R.SetGeneral(2, 0x5000);
            Run(0x58, 0x10, 0x20, 0x04);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xCAFEF00Du));
        }

        [Test]
        public void Invalid_page_is_a_page_translation_exception_that_nullifies()
        {
            // L 1,8(2) with R2 = 0x6000: page 6 is invalid. Old PSW points AT the instruction;
            // 144 = 0, 145-147 = the logical address (page 78).
            R.SetGeneral(2, 0x6000);
            Run(0x58, 0x10, 0x20, 0x08);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(0x100u));
            Assert.That(Get32(144), Is.EqualTo(0x006008u));
        }

        [Test]
        public void Invalid_segment_is_a_segment_translation_exception()
        {
            R.SetGeneral(2, 0x10000);
            Run(0x58, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.SegmentTranslation));
            Assert.That(Get32(144), Is.EqualTo(0x010000u));
        }

        [Test]
        public void Segment_index_beyond_the_table_length_is_a_segment_translation_exception()
        {
            // Logical 0x100000: segment index 0x10, bits 8-11 = 1 > length 0 (page 61).
            R.SetGeneral(2, 0x100000);
            Run(0x58, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.SegmentTranslation));
        }

        [Test]
        public void Bad_page_size_code_is_a_translation_specification_exception_that_suppresses()
        {
            // CR0 bits 8-9 = 11. The instruction fetch itself is translated, so it is the
            // fetch that fails; suppressed with the address updated by ILC 1 (page 79).
            R.SetControl(0, 0x00C00000);
            Run(0x58, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.TranslationSpecification));
            ulong old = S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw);
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x102u));
        }

        [Test]
        public void Store_across_a_page_boundary_into_an_invalid_page_stores_nothing()
        {
            // ST 1,0xFFE(2) with R2 = 0x5000: bytes 0x5FFE-0x6001, the second half in invalid
            // page 6. The whole operand is checked first, so real 0x7FFE stays zero.
            R.SetGeneral(1, 0xAABBCCDD);
            R.SetGeneral(2, 0x5000);
            Run(0x50, 0x10, 0x2F, 0xFE);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Assert.That(_mem[0x7FFE], Is.EqualTo(0));
            Assert.That(_mem[0x7FFF], Is.EqualTo(0));
        }

        [Test]
        public void Instructions_are_fetched_through_the_tables()
        {
            // BC at logical 0x100 branches to logical 0x5000, which is real 0x7000 and holds
            // LA 3,7: the LA must run.
            // BC 15,0(4) with R4 = 0x5000.
            S370TestFixture.Load(_mem, 0x100, 0x47, 0xF0, 0x40, 0x00);
            R.SetGeneral(4, 0x5000);
            S370TestFixture.Load(_mem, 0x7000, 0x41, 0x30, 0x00, 0x07);
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(3), Is.EqualTo(7u));
        }

        [TestCase(0x005004u, 0, 0x007004u)]   // translated
        [TestCase(0x010000u, 1, 0x001004u)]   // segment 1 invalid: its entry's address
        [TestCase(0x006000u, 2, 0x00110Cu)]   // page 6 invalid: its entry's address
        [TestCase(0x100000u, 3, 0x001040u)]   // segment index beyond the table length
        public void LRA_sets_the_condition_code_and_the_address(uint logical, int cc, uint result)
        {
            // GA22-7000-4 page 106. LRA 1,0(2).
            R.SetGeneral(1, 0xFFFFFFFF);
            R.SetGeneral(2, logical);
            Run(0xB1, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
            Assert.That(R.GetGeneral(1), Is.EqualTo(result));
        }

        [Test]
        public void LRA_translates_even_when_the_PSW_does_not()
        {
            R.Psw = 0x0000000000000100ul;          // BC mode, no translation
            R.SetGeneral(2, 0x5004);
            Run(0xB1, 0x10, 0x20, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x7004u));
        }

        [Test]
        public void LRA_with_a_bad_control_register_0_is_a_translation_specification_exception()
        {
            R.Psw = 0x0000000000000100ul;
            R.SetControl(0, 0x00200000 | 0x00800000);   // bit 10 on
            R.SetGeneral(1, 0x12345678);
            Run(0xB1, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.TranslationSpecification));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x12345678u), "suppressed");
        }

        [Test]
        public void A_word_that_crosses_a_2K_block_is_stored_and_fetched_whole()
        {
            R.SetGeneral(2, 0x57FE);
            R.SetGeneral(1, 0x12345678);
            Run(0x50, 0x10, 0x20, 0x00);           // ST 1,0(2)
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(Get32(0x77FE), Is.EqualTo(0x12345678u));
            R.Psw = TranslatedPsw;
            Run(0x58, 0x30, 0x20, 0x00);           // L 3,0(2)
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x12345678u));
        }

        [Test]
        public void A_word_that_crosses_into_an_invalid_page_stores_nothing()
        {
            Put32(0x7FFC, 0xAAAAAAAA);
            R.SetGeneral(2, 0x5FFE);
            R.SetGeneral(1, 0x12345678);
            Run(0x50, 0x10, 0x20, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Assert.That(Get32(0x7FFC), Is.EqualTo(0xAAAAAAAAu));
        }

        [Test]
        public void An_instruction_that_crosses_into_an_invalid_page_is_a_page_translation_exception()
        {
            S370TestFixture.Load(_mem, 0x7FFE, 0x41, 0x30);    // LA 3, its second half on page 6
            R.SetGeneral(3, 0x55);
            R.Psw = (TranslatedPsw & ~0xFFFFFFul) | 0x5FFEul;
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x55u));
        }

        [Test]
        public void PTLB_changes_nothing()
        {
            R.SetGeneral(1, 0x1234);
            Run(0xB2, 0x0D, 0x00, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(_cpu.StopMode, Is.EqualTo(RetroCore.CPU.Base.StopMode.NONE));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x1234u));
        }

        private void Run(params byte[] code)
        {
            S370TestFixture.Load(_mem, 0x100, code);
            _cpu.ExecuteOne();
        }

        private void Put32(uint a, uint v)
        {
            _mem[a] = (byte)(v >> 24);
            _mem[a + 1] = (byte)(v >> 16);
            _mem[a + 2] = (byte)(v >> 8);
            _mem[a + 3] = (byte)v;
        }

        private void Put16(uint a, ushort v)
        {
            _mem[a] = (byte)(v >> 8);
            _mem[a + 1] = (byte)v;
        }

        private uint Get32(uint a) => (uint)(_mem[a] << 24 | _mem[a + 1] << 16 | _mem[a + 2] << 8 | _mem[a + 3]);
    }
}
