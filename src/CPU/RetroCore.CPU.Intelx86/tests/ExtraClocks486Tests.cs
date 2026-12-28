//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// The clocks a 486 instruction takes on top of the count in Intel's table: for an index register,
    /// a displacement with an immediate, a base register just written, a prefix, a misaligned operand
    /// and the size of a multiplier.
    /// </summary>
    /// <remarks>
    /// EPD is Intel's "Embedded Intel486 Processor Family Developer's Manual" (273021-001, 1997),
    /// section 12.3.1, page 12-15 and 12-16; PRM is the "i486 Processor Programmer's Reference Manual"
    /// (1990), Appendix G, pages G-8 and G-9.
    /// </remarks>
    [TestFixture]
    public class ExtraClocks486Tests
    {
        private const string Nop = "90";      // 1 clock
        private const string Cld = "FC";      // 2 clocks

        private TestBus _bus = null!;
        private Cpu8086 _cpu = null!;

        /// <summary>A new processor for each test.</summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new TestBus();
            _cpu = new Cpu8086(_bus, CpuLevel.Intel80486);
        }

        /// <summary>Clocks of an instruction that follows another one, on the 486.</summary>
        /// <param name="before">The instruction before it.</param>
        /// <param name="instruction">The instruction.</param>
        /// <param name="expected">Its clocks.</param>
        // EPD assumption 5: "when the effective address calculation uses an index register, one core clock may be added".
        [TestCase(Nop, "8B07", 1, TestName = "Base_alone")]
        [TestCase(Nop, "8B00", 2, TestName = "Index_BX_SI")]
        [TestCase(Nop, "8D00", 2, TestName = "Index_LEA")]
        [TestCase(Cld, "678B048B", 2, TestName = "Index_EBX_ECX4")]
        [TestCase(Cld, "678B048D00100000", 2, TestName = "Index_without_a_base")]
        [TestCase(Cld, "678B0423", 1, TestName = "SIB_byte_without_an_index")]
        // EPD assumption 8: "If displacement and immediate are used together, one core clock may be added".
        [TestCase(Nop, "C7073412", 1, TestName = "Immediate_alone")]
        [TestCase(Nop, "C747043412", 2, TestName = "Displacement_and_immediate")]
        [TestCase(Nop, "C70600203412", 2, TestName = "Direct_address_and_immediate")]
        [TestCase(Nop, "83470401", 4, TestName = "ADD_with_displacement_and_immediate")]
        // PRM G.10: "Having an index register and an immediate field with a memory offset field will only cost a one clock penalty".
        [TestCase(Nop, "C740043412", 2, TestName = "Index_displacement_and_immediate")]
        // PRM G.9: all prefix opcodes, 0F included, "require an additional clock to decode. This clock can be
        // overlapped with the execution of the previous instruction if it takes more than one clock to execute".
        [TestCase(Nop, "268B07", 2, TestName = "Prefix_after_one_clock")]
        [TestCase(Cld, "268B07", 1, TestName = "Prefix_after_two_clocks")]
        [TestCase(Nop, "26668B07", 3, TestName = "Two_prefixes_after_one_clock")]
        [TestCase(Cld, "26668B07", 2, TestName = "Two_prefixes_after_two_clocks")]
        [TestCase(Nop, "0FB6C3", 4, TestName = "MOVZX_after_one_clock")]       // "3 + 1 (0Fh prefix)", page G-6
        [TestCase(Cld, "0FB6C3", 3, TestName = "MOVZX_after_two_clocks")]
        // EPD assumption 4: "When the base register is the destination register of the preceding instruction, add 1".
        [TestCase("BB0020", "8B07", 2, TestName = "Base_just_written")]
        [TestCase("B80020", "8B07", 1, TestName = "Another_register_just_written")]
        [TestCase("83FB01", "8B07", 1, TestName = "Base_just_compared")]
        [TestCase("8B1F", "8B07", 2, TestName = "Base_just_loaded")]
        // PRM G.5, page G-5: "mov esp, ebp / pop ebp" costs "1 + 1 (esp. penalty)"; EPD: "Back-to-back PUSH and POP
        // instructions are not affected by this rule".
        [TestCase("BC0070", "58", 2, TestName = "POP_after_a_write_of_SP")]
        [TestCase("50", "58", 1, TestName = "POP_after_PUSH")]
        // PRM G.10: "Having a prefix opcode and using the result register of the previous instruction as a base will
        // only cost a one clock penalty".
        [TestCase("BB0020", "268B07", 2, TestName = "Prefix_and_base_just_written")]
        // EPD assumption 2: "Accesses are aligned. Add three core clocks to each misaligned access"; section 10.1.5:
        // an operand is unaligned when it is split between two physical 4-byte words.
        [TestCase(Nop, "A10120", 1, TestName = "Word_inside_a_dword")]
        [TestCase(Nop, "A10320", 4, TestName = "Word_across_two_dwords")]
        [TestCase(Cld, "66A10020", 1, TestName = "Dword_aligned")]
        [TestCase(Cld, "66A10220", 4, TestName = "Dword_misaligned")]
        [TestCase(Cld, "66A30220", 4, TestName = "Dword_write_misaligned")]
        public void An_instruction_takes_the_extra_clocks_Intel_prints(string before, string instruction, int expected)
        {
            Load(CpuLevel.Intel80486, before + instruction);
            _cpu.ExecuteOne();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(expected));
        }

        /// <summary>
        /// A multiplication takes 10 clocks and the bits of the multiplier, at least 3.
        /// </summary>
        /// <remarks>
        /// EPD Table 12-18 note 3: "Clocks = 10 + max(log2(|m|),n)", with the counts 13/18, 13/26 and
        /// 13/42 for the three sizes, so the logarithm is rounded up (the 1990 PRM writes "ceiling").
        /// </remarks>
        /// <param name="instruction">The instruction.</param>
        /// <param name="ebx">EBX, the multiplier of the forms without an immediate.</param>
        /// <param name="expected">Its clocks.</param>
        [TestCase("F7E3", 0u, 13)]
        [TestCase("F7E3", 1u, 13)]
        [TestCase("F7E3", 8u, 13)]
        [TestCase("F7E3", 9u, 14)]
        [TestCase("F7E3", 0xFFFFu, 26)]
        [TestCase("F7EB", 0xFFFFu, 13, Description = "IMUL by -1")]
        [TestCase("F7EB", 0x8000u, 25)]
        [TestCase("F6E3", 0xFFu, 18)]
        [TestCase("F6EB", 0x80u, 17)]
        [TestCase("66F7E3", 0xFFFFFFFFu, 42)]
        [TestCase("66F7EB", 0xFFFFFFFFu, 13)]
        [TestCase("0FAFC3", 100u, 17)]
        [TestCase("6BC111", 0xFFFFu, 15, Description = "The immediate 17 is the multiplier")]
        [TestCase("69C10001", 0xFFFFu, 18, Description = "The immediate 256 is the multiplier")]
        [TestCase("6669C100010000", 0xFFFFu, 18)]
        [TestCase("666BC1F0", 0xFFFFu, 14, Description = "The immediate -16 is the multiplier")]
        public void A_multiplication_takes_the_bits_of_the_multiplier(string instruction, uint ebx, int expected)
        {
            Load(CpuLevel.Intel80486, Cld + instruction);
            _cpu.Registers.State.EBX = ebx;
            _cpu.ExecuteOne();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(expected));
        }

        /// <summary>The rules are the 486's; the 386 keeps the counts of its own manual.</summary>
        /// <param name="instruction">The instruction.</param>
        /// <param name="plain">The same without what costs a clock on the 486.</param>
        [TestCase("8B00", "8B07")]
        [TestCase("268B07", "8B07")]
        [TestCase("A10320", "A10020")]
        [TestCase("C747043412", "C7073412")]
        public void The_386_has_none_of_them(string instruction, string plain)
        {
            Load(CpuLevel.Intel80386, "BB0020" + instruction);
            _cpu.ExecuteOne();
            int clocks = _cpu.ExecuteOne();
            Load(CpuLevel.Intel80386, "BB0020" + plain);
            _cpu.ExecuteOne();
            Assert.That(clocks, Is.EqualTo(_cpu.ExecuteOne()));
        }

        /// <summary>
        /// Every register an instruction changes is one the core knows it writes, in the register and the
        /// memory form of every opcode: the clock for a base register just written depends on it.
        /// </summary>
        [Test]
        public void Every_register_an_instruction_changes_is_known_as_written()
        {
            string wrong = "";
            for (int opcode = 0; opcode < 512; opcode++)
            {
                int first = opcode < 256 ? opcode : 0x0F;
                if (opcode == 0x0F || first is 0x26 or 0x2E or 0x36 or 0x3E or >= 0x64 and <= 0x67 or 0xF0 or 0xF2 or 0xF3) continue;
                for (int modRm = 0; modRm < 128; modRm++)
                {
                    // 00 rrr mmm and 11 rrr mmm
                    int second = modRm < 64 ? modRm : modRm + 128;
                    string code = opcode < 256
                        ? opcode.ToString("X2") + second.ToString("X2") + "02000000"
                        : "0F" + (opcode - 256).ToString("X2") + second.ToString("X2") + "02000000";
                    Load(CpuLevel.Intel80486, code);
                    ref CpuState8086 s = ref _cpu.Registers.State;
                    uint[] old = { s.EAX, s.ECX, s.EDX, s.EBX, s.ESP, s.EBP, s.ESI, s.EDI };
                    _cpu.ExecuteOne();
                    if (s.FaultRaisedThisInstruction) continue;
                    uint[] now = { s.EAX, s.ECX, s.EDX, s.EBX, s.ESP, s.EBP, s.ESI, s.EDI };
                    for (int r = 0; r < 8; r++)
                    {
                        // The stack pointer of PUSH, POP, CALL and so on is not counted as written.
                        if (now[r] != old[r] && (s.WrittenRegisters & (1 << r)) == 0 && r != 4) wrong += code + " register " + r + "\n";
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        // Puts the instructions at 1000:0000 of a machine in real mode, with an operand area at 2000:2000.
        private void Load(CpuLevel level, string code)
        {
            // Making a processor reads all cycle labels, which is slow, so it is made once for each test.
            if (_cpu.Level != level)
            {
                _bus = new TestBus();
                _cpu = new Cpu8086(_bus, level);
            }
            _cpu.Reset();
            Convert.FromHexString(code).CopyTo(_bus.Memory, 0x10000);
            _cpu.Registers.CS = 0x1000;
            _cpu.Registers.IP = 0;
            _cpu.Registers.DS = 0x2000;
            _cpu.Registers.ES = 0x2000;
            _cpu.Registers.SS = 0x3000;
            ref CpuState8086 s = ref _cpu.Registers.State;
            s.EAX = 0x1234;
            s.ECX = 0x0040;
            s.EDX = 0x0051;
            s.EBX = 0x2000;
            s.ESP = 0x7000;
            s.EBP = 0x2100;
            s.ESI = 0x0100;
            s.EDI = 0x0200;
        }
    }
}
