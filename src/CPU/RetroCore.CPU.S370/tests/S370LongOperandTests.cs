//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>TRT, MVCL, CLCL, CS and CDS (GA22-7000-4 pages 123-127, 133-135, 146).</summary>
    [TestFixture]
    public class S370LongOperandTests
    {
        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

        /// <summary>Run the bytes at 0x100.</summary>
        /// <param name="code">The instruction.</param>
        private void Run(params byte[] code)
        {
            S370TestFixture.Load(_mem, 0x100, code);
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        [Test]
        public void TRT_finds_the_first_nonzero_function_byte()
        {
            S370TestFixture.Load(_mem, 0x400, (byte)'a', (byte)'b', (byte)',', (byte)'c');
            _mem[0x500 + ','] = 0x08;
            R.SetGeneral(1, 0xAB000000);
            R.SetGeneral(2, 0x12345600);
            Run(0xDD, 0x03, 0x04, 0x00, 0x05, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xAB000402u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x12345608u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void TRT_last_byte_gives_CC2_and_none_gives_CC0()
        {
            S370TestFixture.Load(_mem, 0x400, 1, 2, 3);
            _mem[0x503] = 0xFF;
            Run(0xDD, 0x02, 0x04, 0x00, 0x05, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            _mem[0x503] = 0;
            R.SetGeneral(1, 7);
            Run(0xDD, 0x02, 0x04, 0x00, 0x05, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(1), Is.EqualTo(7u), "registers unchanged");
        }

        [Test]
        public void MVCL_moves_and_pads()
        {
            S370TestFixture.Load(_mem, 0x500, 1, 2, 3);
            R.SetGeneral(2, 0xFF000400);
            R.SetGeneral(3, 0x77000006);
            R.SetGeneral(4, 0x00000500);
            R.SetGeneral(5, 0x40000003);
            Run(0x0E, 0x24);
            Assert.That(_mem[0x400], Is.EqualTo(1));
            Assert.That(_mem[0x402], Is.EqualTo(3));
            Assert.That(_mem[0x403], Is.EqualTo(0x40));
            Assert.That(_mem[0x405], Is.EqualTo(0x40));
            Assert.That(_mem[0x406], Is.EqualTo(0));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x406u), "high byte zeroed, address + count");
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x77000000u), "count zero, high byte kept");
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x503u));
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x40000000u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void MVCL_destructive_overlap_moves_nothing()
        {
            // Destination starts inside the source, to the right of its first byte.
            S370TestFixture.Load(_mem, 0x500, 1, 2, 3, 4);
            R.SetGeneral(2, 0x502);
            R.SetGeneral(3, 4);
            R.SetGeneral(4, 0x500);
            R.SetGeneral(5, 4);
            Run(0x0E, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(_mem[0x502], Is.EqualTo(3));
            Assert.That(R.GetGeneral(3), Is.EqualTo(4u));
        }

        [Test]
        public void MVCL_odd_register_is_a_specification_exception()
        {
            Run(0x0E, 0x34);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void CLCL_mismatch_in_padding_sets_short_count_to_zero()
        {
            S370TestFixture.Load(_mem, 0x400, 0x41, 0x42, 0x40, 0x39);
            S370TestFixture.Load(_mem, 0x500, 0x41, 0x42);
            R.SetGeneral(2, 0x400);
            R.SetGeneral(3, 4);
            R.SetGeneral(4, 0x500);
            R.SetGeneral(5, 0x40000002);
            Run(0x0F, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "0x39 below pad 0x40 at byte 3");
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x403u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(1u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x502u));
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x40000000u));
        }

        [Test]
        public void CLCL_equal_and_both_empty()
        {
            R.SetGeneral(2, 0xFF000400);
            R.SetGeneral(3, 0);
            R.SetGeneral(4, 0xEE000500);
            R.SetGeneral(5, 0);
            Run(0x0F, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x400u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x500u));
        }

        [Test]
        public void CS_swaps_when_equal_and_loads_when_not()
        {
            S370TestFixture.Load(_mem, 0x400, 0, 0, 0, 5);
            R.SetGeneral(2, 5);
            R.SetGeneral(3, 9);
            Run(0xBA, 0x23, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x403], Is.EqualTo(9));
            Run(0xBA, 0x23, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(9u));
        }

        [Test]
        public void CS_needs_a_word_boundary_even_on_System370()
        {
            Run(0xBA, 0x23, 0x04, 0x02);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void CDS_swaps_a_doubleword()
        {
            S370TestFixture.Load(_mem, 0x400, 0, 0, 0, 1, 0, 0, 0, 2);
            R.SetGeneral(2, 1);
            R.SetGeneral(3, 2);
            R.SetGeneral(4, 7);
            R.SetGeneral(5, 8);
            Run(0xBB, 0x24, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x403], Is.EqualTo(7));
            Assert.That(_mem[0x407], Is.EqualTo(8));
        }
    }
}
