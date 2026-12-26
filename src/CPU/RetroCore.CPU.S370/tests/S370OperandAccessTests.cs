//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The instructions that take a whole operand at once (MVC, CLC, XC, NC, OC, LM, STM, MVCL):
    /// access exceptions (GA22-7000-4 "Recognition of Access Exceptions", pages 80-82), overlap
    /// (pages 119, 133 and 146), program events and the interruption points of MVCL (pages 73-74
    /// and 133-135).
    /// </summary>
    /// <remarks>
    /// 4K pages, the segment table at real 0x1000, segment 0's page table at 0x1100. Pages 0-3 map
    /// to themselves, pages 5 and 8 both to real page 7, page 4 to real page 9, page 6 is invalid.
    /// </remarks>
    [TestFixture]
    public sealed class S370OperandAccessTests
    {
        /// <summary>EC PSW with translation on, instruction address 0x100.</summary>
        private const ulong TranslatedPsw = 0x0408000000000100ul;

        /// <summary>EC PSW without translation, instruction address 0x100.</summary>
        private const ulong RealPsw = 0x0008000000000100ul;

        /// <summary>Register 2 is the operand under test, register 3 a good one.</summary>
        private static readonly object[] s_instructions =
        {
            new object[] { "MVC second", new byte[] { 0xD2, 0x0F, 0x30, 0x00, 0x20, 0x00 } },
            new object[] { "MVC first", new byte[] { 0xD2, 0x0F, 0x20, 0x00, 0x30, 0x00 } },
            new object[] { "XC second", new byte[] { 0xD7, 0x0F, 0x30, 0x00, 0x20, 0x00 } },
            new object[] { "XC first", new byte[] { 0xD7, 0x0F, 0x20, 0x00, 0x30, 0x00 } },
            new object[] { "NC second", new byte[] { 0xD4, 0x0F, 0x30, 0x00, 0x20, 0x00 } },
            new object[] { "NC first", new byte[] { 0xD4, 0x0F, 0x20, 0x00, 0x30, 0x00 } },
            new object[] { "OC second", new byte[] { 0xD6, 0x0F, 0x30, 0x00, 0x20, 0x00 } },
            new object[] { "OC first", new byte[] { 0xD6, 0x0F, 0x20, 0x00, 0x30, 0x00 } },
            new object[] { "CLC second", new byte[] { 0xD5, 0x0F, 0x30, 0x00, 0x20, 0x00 } },
            new object[] { "CLC first", new byte[] { 0xD5, 0x0F, 0x20, 0x00, 0x30, 0x00 } },
            new object[] { "LM", new byte[] { 0x98, 0x8B, 0x20, 0x00 } },
            new object[] { "STM", new byte[] { 0x90, 0x8B, 0x20, 0x00 } },
        };

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        /// <summary>The address of the byte a TRT or TRTR scan stops on.</summary>
        private uint _stop;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            SetUpStorage();
        }

        /// <summary>The page tables, storage and registers of every test, on the CPU made before.</summary>
        private void SetUpStorage()
        {
            // With a clock attached the CPU looks around between instructions only when there is cause.
            _cpu.TodClock = new S370TodClock(new S370MachineTimeSource(() => 0, () => 0, () => 1_000_000.0));
            _cpu.NoteTick(0);
            R.SetControl(0, 0x00800000);
            R.SetControl(1, 0x00001000);
            Put32(0x1000, 0xF0001100);
            for (uint p = 0; p < 16; p++) Put16(0x1100 + (p * 2), 0x0008);
            for (uint p = 0; p < 4; p++) Put16(0x1100 + (p * 2), (ushort)(p << 4));
            Put16(0x1108, 0x0090);
            Put16(0x110A, 0x0070);
            Put16(0x1110, 0x0070);
            for (uint a = 0x2000; a < 0x10000; a++) _mem[a] = (byte)((a * 7) ^ (a >> 8));
            for (uint n = 8; n < 12; n++) R.SetGeneral((int)n, 0x08080808u * n);
            R.SetGeneral(3, 0x5100);
            R.Psw = TranslatedPsw;
        }

        [TestCaseSource(nameof(s_instructions))]
        public void An_operand_that_runs_into_an_invalid_page_nullifies_the_instruction(string name, byte[] code)
        {
            R.SetGeneral(2, 0x5FF8);
            byte[] before = Run(code);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation), name);
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x100u), "nullified");
            Assert.That(S370TestFixture.ReadPsw(_mem, 144) >> 32, Is.EqualTo(0x6000ul), "the failing page");
            AssertNothingChanged(before);
        }

        [TestCaseSource(nameof(s_instructions))]
        public void An_operand_in_a_block_with_another_key_is_protected(string name, byte[] code)
        {
            Protect(0x7800);
            R.SetGeneral(2, 0x5900);
            byte[] before = Run(code);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection), name);
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x100u + (uint)code.Length));
            AssertNothingChanged(before);
        }

        [TestCaseSource(nameof(s_instructions))]
        public void An_operand_that_runs_into_a_block_with_another_key_is_protected(string name, byte[] code)
        {
            Protect(0x7800);
            R.SetGeneral(2, 0x57F8);
            byte[] before = Run(code);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection), name);
            AssertNothingChanged(before);
        }

        [TestCaseSource(nameof(s_instructions))]
        public void An_operand_that_ends_at_a_block_does_not_touch_the_next_one(string name, byte[] code)
        {
            Protect(0x7800);
            R.SetGeneral(2, 0x57F0);
            Run(code);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None), name);
            Assert.That(_cpu.StorageKeys.Get(0x7800 >> 11), Is.EqualTo(0x14), "no reference, no change");

            // Register 3's operand lies in the same block, so every instruction but the fetch-only
            // ones stores there.
            bool fetchOnly = name == "LM" || name.StartsWith("CLC", StringComparison.Ordinal);
            Assert.That(_cpu.StorageKeys.Get(0x7000 >> 11) & 0x03, Is.EqualTo(fetchOnly ? 0x02 : 0x03), "reference and change of the operand's block");
        }

        [Test]
        public void Overlapping_operands_are_worked_one_byte_at_a_time(
            [Values(0xD2, 0xD4, 0xD6, 0xD7)] int op, [Values(-17, -3, -1, 0, 1, 2, 3, 8, 15, 200)] int ahead, [Values(0x5200, 0x57C0)] int source)
        {
            // Frame 7 holds both operands; the byte model is the manual's own words.
            byte[] expected = (byte[])_mem.Clone();
            for (int n = 0; n < 120; n++)
            {
                int to = source + ahead + n + 0x2000;
                int from = source + n + 0x2000;
                expected[to] = op switch
                {
                    0xD2 => expected[from],
                    0xD4 => (byte)(expected[to] & expected[from]),
                    0xD6 => (byte)(expected[to] | expected[from]),
                    _ => (byte)(expected[to] ^ expected[from]),
                };
            }

            R.SetGeneral(2, (uint)(source + ahead));
            R.SetGeneral(3, (uint)source);
            Run((byte)op, 119, 0x20, 0x00, 0x30, 0x00);
            Assert.That(_mem.AsSpan(0x7000, 0x1000).SequenceEqual(expected.AsSpan(0x7000, 0x1000)), Is.True);
        }

        [Test]
        public void Two_logical_pages_on_one_frame_overlap_too()
        {
            // Logical 0x8101 is the byte after logical 0x5100.
            R.SetGeneral(2, 0x8101);
            Run(0xD2, 0x3F, 0x20, 0x00, 0x30, 0x00);
            for (int n = 0; n < 65; n++) Assert.That(_mem[0x7100 + n], Is.EqualTo(_mem[0x7100]), n.ToString());
        }

        [Test]
        public void CLC_stops_at_the_first_unequal_byte_and_compares_unsigned()
        {
            R.SetGeneral(2, 0x5200);
            for (int n = 0; n < 16; n++) _mem[0x7100 + n] = _mem[0x7200 + n] = 0x40;
            _mem[0x7105] = 0x7F;
            _mem[0x7205] = 0x80;
            _mem[0x7206] = 0x00;
            Run(0xD5, 0x0F, 0x30, 0x00, 0x20, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "first low at byte 5");
            _mem[0x7205] = 0x7E;
            Run(0xD5, 0x0F, 0x30, 0x00, 0x20, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0xD5, 0x04, 0x30, 0x00, 0x20, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void LM_and_STM_off_a_word_boundary()
        {
            R.SetGeneral(2, 0x5201);
            Run(0x90, 0x8B, 0x20, 0x00);
            for (uint n = 0; n < 16; n++) Assert.That(_mem[0x7201 + n], Is.EqualTo((byte)(0x08 * (8 + (n / 4)))), n.ToString());
            Run(0x98, 0x47, 0x20, 0x00);
            for (int n = 0; n < 4; n++) Assert.That(R.GetGeneral(4 + n), Is.EqualTo(0x08080808u * (uint)(8 + n)));

            Off360(0x90);
            Off360(0x98);

            void Off360(byte op)
            {
                (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System360);
                cpu.Registers.SetGeneral(2, 0x5201);
                cpu.Registers.Psw = 0x100;
                S370TestFixture.Load(mem, 0x100, op, 0x8B, 0x20, 0x00);
                cpu.ExecuteOne();
                Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            }
        }

        [Test]
        public void LM_and_STM_go_round_from_register_15_to_0()
        {
            R.SetGeneral(2, 0x5200);
            R.SetGeneral(15, 0x15151515);
            R.SetGeneral(0, 0x10101010);
            R.SetGeneral(1, 0x11111111);
            Run(0x90, 0xF1, 0x20, 0x00);
            Assert.That(S370TestFixture.ReadPsw(_mem, 0x7200), Is.EqualTo(0x1515151510101010ul));
            Assert.That(S370TestFixture.ReadPsw(_mem, 0x7204) & 0xFFFFFFFF, Is.EqualTo(0x11111111ul));
            R.SetGeneral(0, 0);
            R.SetGeneral(1, 0);
            R.SetGeneral(15, 0);
            Run(0x98, 0xF1, 0x20, 0x00);
            Assert.That((R.GetGeneral(15), R.GetGeneral(0), R.GetGeneral(1)), Is.EqualTo((0x15151515u, 0x10101010u, 0x11111111u)));
        }

        [TestCase("MVC", new byte[] { 0xD2, 0x0F, 0x20, 0x00, 0x30, 0x00 })]
        [TestCase("XC", new byte[] { 0xD7, 0x0F, 0x20, 0x00, 0x30, 0x00 })]
        [TestCase("NC", new byte[] { 0xD4, 0x0F, 0x20, 0x00, 0x30, 0x00 })]
        [TestCase("STM", new byte[] { 0x90, 0x8B, 0x20, 0x00 })]
        [TestCase("MVCL", new byte[] { 0x0E, 0x46 })]
        public void A_store_into_the_monitored_area_is_a_program_event(string name, byte[] code)
        {
            // Storage alteration, CR9 bit 2 (page 41); the area is logical 0x5208-0x520B.
            R.SetControl(9, 0x20000000);
            R.SetControl(10, 0x5208);
            R.SetControl(11, 0x520B);
            R.SetGeneral(2, 0x5200);
            R.SetGeneral(4, 0x5200);
            R.SetGeneral(5, 16);
            R.SetGeneral(6, 0x5100);
            R.SetGeneral(7, 16);
            R.Psw = TranslatedPsw | 0x4000000000000000ul;
            _cpu.RecomputePer();
            Run(code);
            Assert.That((_mem[142] << 8) | _mem[143], Is.EqualTo(0x80), name);
            Assert.That(_mem[150] & 0xF0, Is.EqualTo(0x20), name);
        }

        [Test]
        public void MVCL_stops_between_units_for_an_interruption_and_goes_on_after_it()
        {
            OneInterruption channels = new OneInterruption(R);
            _cpu.Channels = channels;
            R.Psw = RealPsw | 0x0200000000000000ul;        // EC, I/O enabled
            R.SetControl(2, 0xFFFFFFFF);
            Put32(120, 0x00080000);
            Put32(124, 0x00000400);
            R.SetGeneral(4, 0xFF004000);
            R.SetGeneral(5, 0x11000000 | 5000);
            R.SetGeneral(6, 0xFF008000);
            R.SetGeneral(7, 0x5C000000 | 4500);
            byte[] before = Run(0x0E, 0x46);
            Assert.That(channels.Given, Is.True);
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, 56), Is.EqualTo(0x100u), "the interrupted MVCL");
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x4800u));
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x11000000u | (5000 - 2048)));
            Assert.That(R.GetGeneral(6), Is.EqualTo(0x8800u));
            Assert.That(R.GetGeneral(7), Is.EqualTo(0x5C000000u | (4500 - 2048)));
            Assert.That(_mem.AsSpan(0x4000, 2048).SequenceEqual(before.AsSpan(0x8000, 2048)), Is.True, "the unit done");
            Assert.That(_mem.AsSpan(0x4800, 2952).SequenceEqual(before.AsSpan(0x4800, 2952)), Is.True, "nothing of the next one");

            R.Psw = S370TestFixture.ReadPsw(_mem, 56);
            _cpu.ExecuteOne();
            Assert.That(_mem.AsSpan(0x4000, 4500).SequenceEqual(before.AsSpan(0x8000, 4500)), Is.True);
            for (int n = 4500; n < 5000; n++) Assert.That(_mem[0x4000 + n], Is.EqualTo(0x5C), n.ToString());
            Assert.That((R.GetGeneral(5), R.GetGeneral(7), R.ConditionCode), Is.EqualTo((0x11000000u, 0x5C000000u, 2)));
        }

        [Test]
        public void MVCL_keeps_the_units_done_when_the_next_page_is_invalid()
        {
            R.SetGeneral(4, 0x5000);
            R.SetGeneral(5, 0x1800);
            R.SetGeneral(6, 0x2000);
            R.SetGeneral(7, 0x1800);
            byte[] before = Run(0x0E, 0x46);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x100u), "nullified");
            Assert.That((R.GetGeneral(4), R.GetGeneral(5), R.GetGeneral(6), R.GetGeneral(7)), Is.EqualTo((0x6000u, 0x800u, 0x3000u, 0x800u)));
            Assert.That(_mem.AsSpan(0x7000, 4096).SequenceEqual(before.AsSpan(0x2000, 4096)), Is.True);
        }

        [Test]
        public void MVCL_checks_the_key_of_both_operands_in_every_unit([Values(0x7000, 0x7800, 0x2800)] int block)
        {
            Protect((uint)block);
            R.SetGeneral(4, 0x5000);
            R.SetGeneral(5, 0x1000);
            R.SetGeneral(6, 0x2000);
            R.SetGeneral(7, 0x1000);
            byte[] before = Run(0x0E, 0x46);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection));
            uint done = block == 0x7000 ? 0u : 0x800u;
            Assert.That((R.GetGeneral(4), R.GetGeneral(6)), Is.EqualTo((0x5000 + done, 0x2000 + done)));
            Assert.That(_mem.AsSpan(0x7800, 2048).SequenceEqual(before.AsSpan(0x7800, 2048)), Is.True, "the failing unit stored nothing");
        }

        [Test]
        public void MVCL_onto_a_lower_overlapping_place_moves_the_field()
        {
            R.SetGeneral(4, 0x5100);
            R.SetGeneral(5, 700);
            R.SetGeneral(6, 0x5109);
            R.SetGeneral(7, 700);
            byte[] before = Run(0x0E, 0x46);
            Assert.That(_mem.AsSpan(0x7100, 700).SequenceEqual(before.AsSpan(0x7109, 700)), Is.True);
        }

        [Test]
        public void A_masked_external_request_is_taken_when_the_mask_is_opened_inside_a_batch()
        {
            R.SetControl(0, 0x00800040);                  // interrupt-key submask on
            Put32(88, 0x00080000);
            Put32(92, 0x00000400);
            _cpu.PressInterruptKey();
            S370TestFixture.Load(_mem, 0x100, 0x41, 0x10, 0x00, 0x01, 0x41, 0x10, 0x00, 0x02, 0xAD, 0x01, 0x03, 0x00, 0x41, 0x10, 0x00, 0x03);
            R.PC = 0x100;
            _cpu.ExecuteBatch(2);
            Assert.That((R.GetGeneral(1), _cpu.ExternalInterruptionsPending), Is.EqualTo((2u, 0x40)), "masked: it stays pending");
            _cpu.ExecuteBatch(2);                         // STOSM, then the interruption
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, 24), Is.EqualTo(0x10Cu), "before the next instruction");
            Assert.That((R.GetGeneral(1), _cpu.ExternalInterruptionsPending), Is.EqualTo((2u, 0)));
        }

        [Test]
        public void A_request_with_its_submask_off_is_taken_when_LCTL_sets_it()
        {
            R.Psw = TranslatedPsw | 0x0100000000000000ul;  // external mask on, submasks off
            Put32(88, 0x00080000);
            Put32(92, 0x00000400);
            Put32(0x300, 0x00800040);
            _cpu.PressInterruptKey();
            S370TestFixture.Load(_mem, 0x100, 0x41, 0x10, 0x00, 0x01, 0xB7, 0x00, 0x03, 0x00, 0x41, 0x10, 0x00, 0x03);
            _cpu.ExecuteBatch(3);
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, 24), Is.EqualTo(0x108u));
            Assert.That((R.GetGeneral(1), _cpu.ExternalInterruptionsPending), Is.EqualTo((1u, 0)));
        }

        /// <summary>
        /// TRT of 256 bytes whose stopping byte lies before a page that may not be read completes:
        /// "Access exceptions are not indicated for that part of the first operand (argument) of
        /// TRANSLATE AND TEST (TRT) which is not used" (GA22-7000-4 page 81, point 2).
        /// </summary>
        /// <param name="op">DD TRT or D0 TRTR (the same, right to left).</param>
        /// <param name="invalid">True: the next page is invalid; false: the next block has another key.</param>
        [Test]
        public void TRT_is_not_stopped_by_a_byte_it_never_reads([Values(0xDD, 0xD0)] int op, [Values] bool invalid)
        {
            ScanSetUp(op, invalid, 6);
            Run((byte)op, 0xFF, 0x20, 0x00, 0x30, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(1) & 0xFFFFFF, Is.EqualTo(_stop));
            Assert.That(R.GetGeneral(2) & 0xFF, Is.EqualTo(0x55), "the function byte");
        }

        /// <summary>A scan that goes past the good block takes the exception, and no register changes.</summary>
        /// <param name="op">DD TRT or D0 TRTR.</param>
        /// <param name="invalid">True: the next page is invalid; false: the next block has another key.</param>
        [Test]
        public void TRT_that_scans_into_a_bad_block_takes_the_exception([Values(0xDD, 0xD0)] int op, [Values] bool invalid)
        {
            ScanSetUp(op, invalid, -1);
            uint r1 = R.GetGeneral(1);
            uint r2 = R.GetGeneral(2);
            byte[] before = Run((byte)op, 0xFF, 0x20, 0x00, 0x30, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(invalid ? S370ProgramInterruption.PageTranslation : S370ProgramInterruption.Protection));
            Assert.That(R.GetGeneral(1), Is.EqualTo(r1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(r2));
            AssertNothingChanged(before);
        }

        /// <summary>
        /// TR, ED and EDMK store nothing when a second-operand byte they use is on an invalid page:
        /// the start of execution waits for the absence of those exceptions (GA22-7000-4 page 82).
        /// </summary>
        /// <param name="op">DC TR, DE ED, DF EDMK.</param>
        [TestCase(0xDC)]
        [TestCase(0xDE)]
        [TestCase(0xDF)]
        public void A_page_fault_in_the_second_operand_leaves_the_first_as_it_was(int op)
        {
            // The first operand, at logical 2000: TR uses entry 0 (page 5) and then entry 8 (page 6);
            // ED prints X's, then takes two digits from page 5 and two from page 6.
            byte[] first = op == 0xDC ? new byte[] { 0, 1, 2, 8 } : new byte[] { 0x40, 0x7B, 0x21, 0x20, 0x20, 0x20 };
            for (int n = 0; n < first.Length; n++) _mem[0x2000 + n] = first[n];
            for (int n = 0; n < 16; n++) _mem[0x7FF0 + n] = 0x12;
            R.SetGeneral(2, 0x2000);
            R.SetGeneral(3, op == 0xDC ? 0x5FF8u : 0x5FFFu);
            R.SetGeneral(1, 0x01020304);
            byte[] before = Run((byte)op, (byte)(first.Length - 1), 0x20, 0x00, 0x30, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PageTranslation));
            Assert.That((uint)S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x100u), "nullified");
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x01020304u), "register 1 (EDMK)");
            AssertNothingChanged(before);
        }

        /// <summary>ED whose digits all lie before an invalid page is not stopped by the page it does not use (page 81, point 4).</summary>
        [Test]
        public void ED_is_not_stopped_by_a_source_byte_it_never_reads()
        {
            byte[] pattern = { 0x40, 0x20, 0x20, 0x7B, 0x7B, 0x7B };
            for (int n = 0; n < pattern.Length; n++) _mem[0x2000 + n] = pattern[n];
            _mem[0x7FFF] = 0x12;
            R.SetGeneral(2, 0x2000);
            R.SetGeneral(3, 0x5FFF);
            Run(0xDE, 0x05, 0x20, 0x00, 0x30, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(_mem[0x2001], Is.EqualTo(0xF1));
            Assert.That(_mem[0x2002], Is.EqualTo(0xF2));
        }

        /// <summary>
        /// Register 2 = the operand, at the edge of page 5 next to an invalid page (TRT: 6 above) or
        /// of a block with another key; register 3 = a table in page 2 that stops on 7E with 55.
        /// </summary>
        /// <param name="op">DD or D0.</param>
        /// <param name="invalid">Invalid page or another key.</param>
        /// <param name="stopAt">Bytes before the stopping byte; -1 for none.</param>
        private void ScanSetUp(int op, bool invalid, int stopAt)
        {
            bool up = op == 0xDD;
            if (!up)
            {
                // TRTR is in the instruction-extension group, off by default.
                (_cpu, _mem) = S370InstructionExtensionTests.Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.InstructionExtension));
                SetUpStorage();
            }

            // TRT: eight good bytes before the edge. TRTR: from eight bytes after it, downwards, with
            // logical page 8 (frame 7) above page 7, which is made invalid here.
            uint start;
            if (up) start = invalid ? 0x5FF8u : 0x57F8u;
            else start = invalid ? 0x8007u : 0x5807u;
            uint frame = up ? (invalid ? 0x7FF8u : 0x77F8u) : (invalid ? 0x7007u : 0x7807u);
            for (uint n = 0; n < 256; n++) _mem[0x2200 + n] = 0;
            _mem[0x2200 + 0x7E] = 0x55;
            for (uint n = 0; n < 8; n++) _mem[up ? frame + n : frame - n] = 0x01;
            if (stopAt >= 0) _mem[up ? frame + (uint)stopAt : frame - (uint)stopAt] = 0x7E;
            if (!invalid) Protect(up ? 0x7800u : 0x7000u);
            _stop = up ? start + (uint)stopAt : start - (uint)stopAt;
            R.SetGeneral(1, 0);
            R.SetGeneral(2, start);
            R.SetGeneral(3, 0x2200);
        }

        /// <summary>Key 1 for the PSW and every block, key 2 with fetch protection for one.</summary>
        /// <param name="block">The absolute address of the protected block.</param>
        private void Protect(uint block)
        {
            R.Psw = TranslatedPsw | 0x0010000000000000ul;
            for (uint a = 0; a < 0x10000; a += 2048) _cpu.StorageKeys.Set((int)(a >> 11), 0x08);
            _cpu.StorageKeys.Set((int)(block >> 11), 0x14);
        }

        /// <summary>Run one instruction at 0x100.</summary>
        /// <param name="code">The instruction.</param>
        /// <returns>Main storage before it.</returns>
        private byte[] Run(params byte[] code)
        {
            R.PC = 0x100;
            S370TestFixture.Load(_mem, 0x100, code);
            byte[] before = (byte[])_mem.Clone();
            _cpu.ExecuteOne();
            return before;
        }

        /// <summary>No operand byte and no register changed; the interruption wrote only below 0x100.</summary>
        /// <param name="before">Main storage before the instruction.</param>
        private void AssertNothingChanged(byte[] before)
        {
            Assert.That(_mem.AsSpan(0x100).SequenceEqual(before.AsSpan(0x100)), Is.True, "storage");
            for (uint n = 8; n < 12; n++) Assert.That(R.GetGeneral((int)n), Is.EqualTo(0x08080808u * n), "register " + n);
        }

        private void Put32(uint a, uint v)
        {
            Put16(a, (ushort)(v >> 16));
            Put16(a + 2, (ushort)v);
        }

        private void Put16(uint a, ushort v)
        {
            _mem[a] = (byte)(v >> 8);
            _mem[a + 1] = (byte)v;
        }

        /// <summary>Channels that give one I/O interruption once the first unit of an MVCL is done.</summary>
        private sealed class OneInterruption : IS370Channels, IS370InterruptionSignal
        {
            private readonly S370Registers _registers;
            private readonly uint _count;

            public OneInterruption(S370Registers registers)
            {
                _registers = registers;
                _count = 0x11000000 | 5000;
            }

            /// <summary>Gets a value indicating whether the interruption was given.</summary>
            public bool Given { get; private set; }

            /// <inheritdoc/>
            public S370InterruptionSignal InterruptionSignal { get; } = new S370InterruptionSignal();

            /// <inheritdoc/>
            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                ioAddress = 0x190;
                csw = 0;
                if (Given || _registers.GetGeneral(5) == _count) return false;
                Given = true;
                return true;
            }

            /// <inheritdoc/>
            public int StartIo(ushort ioAddress, bool fastRelease) => 3;

            /// <inheritdoc/>
            public int TestIo(ushort ioAddress, bool clear) => 3;

            /// <inheritdoc/>
            public int HaltIo(ushort ioAddress, bool deviceOnly) => 3;

            /// <inheritdoc/>
            public int TestChannel(int channel) => 3;

            /// <inheritdoc/>
            public int StoreChannelId(int channel) => 3;
        }
    }
}
