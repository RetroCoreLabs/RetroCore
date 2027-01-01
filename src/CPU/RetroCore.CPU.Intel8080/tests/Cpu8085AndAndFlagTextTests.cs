//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// The auxiliary carry of the AND instructions, which the 8080 and the 8085 set differently, and the
    /// flags as letters, where the 8085 has two flags more than the 8080.
    /// </summary>
    /// <remarks>
    /// Sources:
    ///  - Intel, MCS-80/85 Family User's Manual, January 1983, pages 5-9 (ANA r) and 5-10 (ANA M, ANI): "The CY flag is cleared and AC is set (8085). The CY flag is cleared and AC is set to the OR'ing of bits 3 of the operands (8080)."
    ///  - Newbridge Microsystems, CA80C85B data sheet, 1989, figure 8 on page 9-14: the flags V (bit 1) and UI (bit 5) of the 8085.
    /// </remarks>
    [TestFixture]
    public class Cpu8085AndAndFlagTextTests
    {
        private const ushort ProgramStart = 0x1000;
        private const ushort Operand = 0x3000;

        private const byte S = 0x80;
        private const byte Z = 0x40;
        private const byte UI = 0x20;
        private const byte AC = 0x10;
        private const byte P = 0x04;
        private const byte V = 0x02;
        private const byte CY = 0x01;

        private Cpu8080TestFixture.TestBus _bus = null!;
        private Cpu8080 _cpu = null!;

        // ---- AC of ANA r, ANA M and ANI (pages 5-9 and 5-10) ----

        /// <summary>
        /// On the 8085 AC is set whatever the operands are, also when bit 3 is 0 in both.
        /// </summary>
        [TestCase(Cpu8080.CpuType.CPU8085, 0xF0, 0x0F, 0x00)]
        [TestCase(Cpu8080.CpuType.CPU8085, 0x00, 0x00, 0x00)]
        [TestCase(Cpu8080.CpuType.CPU8085, 0x37, 0x25, 0x25)]
        [TestCase(Cpu8080.CpuType.CPU8085, 0xFF, 0xFF, 0xFF)]
        [TestCase(Cpu8080.CpuType.CPU80C85B, 0x37, 0x25, 0x25)]
        [TestCase(Cpu8080.CpuType.CPU80C85B, 0x08, 0x08, 0x08)]
        public void On8085_EveryAnd_SetsAc(Cpu8080.CpuType cpuType, int a, int operand, int result)
        {
            for (int form = 0; form < 3; form++)
            {
                Build(cpuType);
                // Starting with AC clear and CY set shows that the instruction itself sets and clears them.
                _cpu.Registers.FLAGS = CY;

                RunAnd(form, a, operand);

                Assert.That(_cpu.Registers.A, Is.EqualTo(result), FormName(form));
                Assert.That(_cpu.Registers.AC, Is.True, FormName(form) + ": AC is set (8085)");
                Assert.That(_cpu.Registers.CF, Is.False, FormName(form) + ": CY is cleared");
            }
        }

        /// <summary>
        /// On the 8080 AC is the OR of bit 3 of the two operands.
        /// </summary>
        [TestCase(0xF0, 0x0F, 0x00, true)]
        [TestCase(0x08, 0x00, 0x00, true)]
        [TestCase(0x08, 0x08, 0x08, true)]
        [TestCase(0xFF, 0xFF, 0xFF, true)]
        [TestCase(0x00, 0x00, 0x00, false)]
        [TestCase(0x37, 0x25, 0x25, false)]
        [TestCase(0xF7, 0xF7, 0xF7, false)]
        public void On8080_EveryAnd_SetsAcToTheOrOfBit3(int a, int operand, int result, bool auxiliaryCarry)
        {
            for (int form = 0; form < 3; form++)
            {
                Build(Cpu8080.CpuType.Cpu8080);
                // Starting from the opposite shows that AC is cleared as well as set.
                _cpu.Registers.AC = !auxiliaryCarry;
                _cpu.Registers.CF = true;

                RunAnd(form, a, operand);

                Assert.That(_cpu.Registers.A, Is.EqualTo(result), FormName(form));
                Assert.That(_cpu.Registers.AC, Is.EqualTo(auxiliaryCarry), FormName(form) + ": AC is the OR of bits 3 (8080)");
                Assert.That(_cpu.Registers.CF, Is.False, FormName(form) + ": CY is cleared");
            }
        }

        /// <summary>
        /// The other flags of an AND are the same on both: Z, S and P from the result.
        /// </summary>
        [TestCase(Cpu8080.CpuType.Cpu8080, V)]
        [TestCase(Cpu8080.CpuType.CPU8085, AC)]
        public void Ani_WholeFlagByte(Cpu8080.CpuType cpuType, int besides)
        {
            Build(cpuType);
            _cpu.Registers.FLAGS = 0;

            RunAnd(2, 0xF0, 0x81);

            Assert.That(_cpu.Registers.A, Is.EqualTo(0x80));
            // Bit 1 reads as 1 on the 8080; bits 3 of 0xF0 and 0x81 are both 0, so its AC is clear.
            Assert.That((int)_cpu.Registers.FLAGS, Is.EqualTo(S | besides));
        }

        // ---- The flags as letters ----

        [TestCase(0, "szuapvc")]
        [TestCase(S | Z | UI | AC | P | V | CY, "SZUAPVC")]
        [TestCase(V, "szuapVc")]
        [TestCase(UI, "szUapvc")]
        [TestCase(S | AC | CY, "SzuApvC")]
        public void On8085_FlagText_HasSevenLetters(int flags, string text)
        {
            Build(Cpu8080.CpuType.CPU8085);
            _cpu.Registers.FLAGS = (uint)flags;

            Assert.That(_cpu.Registers.GetFlagsAsString(), Is.EqualTo(text));
            Assert.That(_cpu.Registers.Flags, Is.EqualTo(text), "the register \"Flags\" of the debugger");
            Assert.That(_cpu.Registers.GetRegisterInfo().Flags, Is.EqualTo(text), "the register list of the debugger");
        }

        [TestCase("szuapvc", 0)]
        [TestCase("SZUAPVC", S | Z | UI | AC | P | V | CY)]
        [TestCase("szuapVc", V)]
        [TestCase("szUapvc", UI)]
        [TestCase("VU", V | UI)]
        [TestCase("SzAPc", S | AC | P)]
        public void On8085_FlagText_SetsVAndUi(string text, int flags)
        {
            Build(Cpu8080.CpuType.CPU8085);
            // Starting from the opposite shows that the flags are cleared as well as set.
            _cpu.Registers.FLAGS = (uint)(~flags & (S | Z | UI | AC | P | V | CY));

            _cpu.Registers.SetFlagsFromString(text);

            Assert.That((int)_cpu.Registers.FLAGS, Is.EqualTo(flags));
        }

        [Test]
        public void On8085_FlagText_GoesRoundForEveryFlagByte()
        {
            Build(Cpu8080.CpuType.CPU8085);
            Intel8080Registers other = new Intel8080Registers(Cpu8080.CpuType.CPU8085);

            for (int flags = 0; flags < 0x100; flags++)
            {
                _cpu.Registers.FLAGS = (uint)flags;
                // The register "Flags" is what the debugger writes when the text is edited.
                other.Flags = _cpu.Registers.Flags;

                // Bit 3 is no flag and reads as 0.
                Assert.That((int)other.FLAGS, Is.EqualTo(flags & ~0x08), "flag byte " + flags);
            }
        }

        [Test]
        public void On80C85B_FlagText_IsThatOfThe8085()
        {
            Build(Cpu8080.CpuType.CPU80C85B);

            _cpu.Registers.SetFlagsFromString("sZUapVc");

            Assert.That((int)_cpu.Registers.FLAGS, Is.EqualTo(Z | UI | V));
            Assert.That(_cpu.Registers.GetFlagsAsString(), Is.EqualTo("sZUapVc"));
        }

        /// <summary>
        /// On the 8080 bit 1 and bit 5 are no flags, so the text has five letters whatever the two
        /// fields hold.
        /// </summary>
        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void On8080_FlagText_HasFiveLetters(bool v, bool ui)
        {
            Build(Cpu8080.CpuType.Cpu8080);
            _cpu.Registers.SF = true;
            _cpu.Registers.ZF = false;
            _cpu.Registers.AC = true;
            _cpu.Registers.PF = true;
            _cpu.Registers.CF = false;
            _cpu.Registers.VF = v;
            _cpu.Registers.UIF = ui;

            Assert.That(_cpu.Registers.GetFlagsAsString(), Is.EqualTo("SzAPc"));
            Assert.That(_cpu.Registers.Flags, Is.EqualTo("SzAPc"), "the register \"Flags\" of the debugger");
            Assert.That(_cpu.Registers.GetRegisterInfo().Flags, Is.EqualTo("SzAPc"), "the register list of the debugger");
        }

        [TestCase("SZUAPVC", S | Z | AC | P | CY)]
        [TestCase("szuapvc", 0)]
        [TestCase("VU", 0)]
        [TestCase("sZaPc", Z | P)]
        public void On8080_FlagText_DoesNotTakeVAndUi(string text, int flags)
        {
            Build(Cpu8080.CpuType.Cpu8080);

            _cpu.Registers.SetFlagsFromString(text);

            Assert.That(_cpu.Registers.VF, Is.True, "bit 1 is always 1 on the 8080");
            Assert.That(_cpu.Registers.UIF, Is.False, "bit 5 is always 0 on the 8080");
            Assert.That((int)_cpu.Registers.FLAGS, Is.EqualTo(flags | V), "bit 1 reads as 1");
        }

        [Test]
        public void EmptyFlagText_ChangesNothing()
        {
            Build(Cpu8080.CpuType.CPU8085);
            _cpu.Registers.FLAGS = S | UI | V;

            _cpu.Registers.SetFlagsFromString(string.Empty);

            Assert.That((int)_cpu.Registers.FLAGS, Is.EqualTo(S | UI | V));
        }

        private static string FormName(int form) => form switch
        {
            0 => "ANA B",
            1 => "ANA M",
            _ => "ANI",
        };

        private void Build(Cpu8080.CpuType cpuType)
        {
            _bus = new Cpu8080TestFixture.TestBus();
            _cpu = new Cpu8080(_bus, cpuType);
            _cpu.Reset();
        }

        /// <summary>
        /// Runs one AND of A with an operand.
        /// </summary>
        /// <param name="form">
        /// 0 is ANA B, 1 is ANA M, 2 is ANI.
        /// </param>
        /// <param name="a">
        /// The accumulator before.
        /// </param>
        /// <param name="operand">
        /// The other operand: in B, in memory at HL, or in the second byte.
        /// </param>
        private void RunAnd(int form, int a, int operand)
        {
            Intel8080Registers r = _cpu.Registers;
            r.A = (byte)a;
            switch (form)
            {
                case 0:
                    r.B = (byte)operand;
                    _bus.Memory[ProgramStart] = 0xA0;
                    break;
                case 1:
                    r.H = Operand >> 8;
                    r.L = Operand & 0xFF;
                    _bus.Memory[Operand] = (byte)operand;
                    _bus.Memory[ProgramStart] = 0xA6;
                    break;
                default:
                    _bus.Memory[ProgramStart] = 0xE6;
                    _bus.Memory[ProgramStart + 1] = (byte)operand;
                    break;
            }

            r.PC = ProgramStart;
            _cpu.ExecuteOne();
        }
    }
}
