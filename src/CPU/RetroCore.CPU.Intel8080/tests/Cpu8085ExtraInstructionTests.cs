//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// The ten instructions and the two flags (V and UI) Intel leaves out of its 8085 manual, and the
    /// codes that do something else on the 8080.
    /// </summary>
    /// <remarks>
    /// Sources:
    ///  - Newbridge Microsystems, CA80C85B data sheet, 1989: the instructions in table 9 on page 9-15, the flags in figure 8 on page 9-14.
    ///  - Tundra, 8000 Series Components Manual, 1996: the same in table 2-10 on page 2-16 and figure 2-9 on page 2-15, with some lines cut short.
    ///  - Intel, MCS-80/85 Family User's Manual, January 1983, page 5-3: when Z, S, P, CY and AC are set.
    /// What those pages leave open is marked "worked out" at the test.
    /// </remarks>
    [TestFixture]
    public class Cpu8085ExtraInstructionTests
    {
        private const ushort ProgramStart = 0x1000;
        private const ushort StackTop = 0xFF00;
        private const ushort Target = 0x2345;

        private const byte S = 0x80;
        private const byte Z = 0x40;
        private const byte UI = 0x20;
        private const byte AC = 0x10;
        private const byte P = 0x04;
        private const byte V = 0x02;
        private const byte CY = 0x01;
        private const byte AllFlags = S | Z | UI | AC | P | V | CY;

        private Cpu8080TestFixture.TestBus _bus = null!;
        private Cpu8080 _cpu = null!;

        /// <summary>
        /// Every test starts on a fresh 8085 with the flags clear.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Build(Cpu8080.CpuType.CPU8085);
        }

        // ---- The instructions (page 9-15) ----

        [TestCase(0x8003, 0xC001, CY, TestName = "ARHL_KeepsTheSignAndShiftsL0IntoCarry")]
        [TestCase(0x7FFE, 0x3FFF, 0, TestName = "ARHL_ShiftsH0IntoL7")]
        public void Arhl_ShiftsHlRight(int before, int after, int carry)
        {
            SetHl(before);

            Run(0x10);

            Assert.That(Hl(), Is.EqualTo(after));
            Assert.That(Flags(), Is.EqualTo(carry));
        }

        [Test]
        public void Arhl_ChangesNoFlagButCarry()
        {
            SetHl(0x0002);
            _cpu.Registers.FLAGS = AllFlags;

            Run(0x10);

            Assert.That(Flags(), Is.EqualTo(AllFlags & ~CY));
        }

        /// <summary>
        /// Flags: Z, S, P, CY, AC, UI, V. Z and P over all 16 bits and AC out of bit 3 follow Intel's
        /// wording for any result; that they are so for DSUB is worked out.
        /// </summary>
        [TestCase(0x1234, 0x0234, 0x1000, AC, TestName = "DSUB_Plain")]
        [TestCase(0x1234, 0x1234, 0x0000, Z | P | AC, TestName = "DSUB_Zero")]
        [TestCase(0x0100, 0x0080, 0x0080, AC, TestName = "DSUB_LowByteAloneDoesNotSetSign")]
        [TestCase(0x0200, 0x0100, 0x0100, AC, TestName = "DSUB_LowByteZeroIsNotZero")]
        [TestCase(0x0000, 0x0001, 0xFFFF, S | P | CY | UI, TestName = "DSUB_Borrow")]
        [TestCase(0x8000, 0x0001, 0x7FFF, V | UI, TestName = "DSUB_OverflowFromMinus")]
        [TestCase(0x7FFF, 0xFFFF, 0x8000, S | AC | CY | V, TestName = "DSUB_OverflowFromPlus")]
        public void Dsub_SubtractsBcFromHl(int hl, int bc, int result, int flags)
        {
            SetHl(hl);
            _cpu.Registers.B = (byte)(bc >> 8);
            _cpu.Registers.C = (byte)bc;

            Run(0x08);

            Assert.That(Hl(), Is.EqualTo(result));
            Assert.That(Flags(), Is.EqualTo(flags), "flags");
        }

        /// <summary>
        /// Flags: CY, V. The page does not say when V is set; two's complement overflow of doubling DE
        /// (the sign changes) is worked out.
        /// </summary>
        [TestCase(0x0001, 0, 0x0002, 0, TestName = "RDEL_Plain")]
        [TestCase(0x0080, CY, 0x0101, 0, TestName = "RDEL_CarryGoesIntoE0")]
        [TestCase(0xC000, 0, 0x8000, CY, TestName = "RDEL_D7GoesIntoCarry")]
        [TestCase(0x4000, 0, 0x8000, V, TestName = "RDEL_OverflowFromPlus")]
        [TestCase(0x8000, 0, 0x0000, CY | V, TestName = "RDEL_OverflowFromMinus")]
        public void Rdel_RotatesDeLeftThroughCarry(int before, int carryIn, int after, int flags)
        {
            SetDe(before);
            _cpu.Registers.FLAGS = (uint)carryIn;

            Run(0x18);

            Assert.That(De(), Is.EqualTo(after));
            Assert.That(Flags(), Is.EqualTo(flags), "flags");
        }

        [TestCase(0x12F0, 0xFF, 0x13EF)]
        [TestCase(0xFFFF, 0x02, 0x0001)]
        public void Ldhi_LoadsDeWithHlPlusTheByte(int hl, int data, int de)
        {
            SetHl(hl);
            _cpu.Registers.FLAGS = AllFlags;

            Run(0x28, (byte)data);

            Assert.That(De(), Is.EqualTo(de));
            Assert.That(Hl(), Is.EqualTo(hl));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(ProgramStart + 2u));
            Assert.That(Flags(), Is.EqualTo(AllFlags), "flags: none");
        }

        [Test]
        public void Ldsi_LoadsDeWithSpPlusTheByte()
        {
            _cpu.Registers.FLAGS = AllFlags;

            Run(0x38, 0xFF);

            Assert.That(De(), Is.EqualTo(StackTop + 0xFF));
            Assert.That(_cpu.Registers.SP, Is.EqualTo(StackTop));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(ProgramStart + 2u));
            Assert.That(Flags(), Is.EqualTo(AllFlags), "flags: none");
        }

        [Test]
        public void Shlx_StoresHlWhereDePoints()
        {
            SetHl(0xABCD);
            SetDe(0x3000);

            Run(0xD9);

            Assert.That(_bus.Memory[0x3000], Is.EqualTo(0xCD));
            Assert.That(_bus.Memory[0x3001], Is.EqualTo(0xAB));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(ProgramStart + 1u));
            Assert.That(_cpu.Registers.SP, Is.EqualTo(StackTop));
        }

        [Test]
        public void Lhlx_LoadsHlFromWhereDePoints()
        {
            SetDe(0x3000);
            _bus.Memory[0x3000] = 0xCD;
            _bus.Memory[0x3001] = 0xAB;

            Run(0xED);

            Assert.That(Hl(), Is.EqualTo(0xABCD));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(ProgramStart + 1u), "it has no data byte");
            Assert.That(_cpu.Registers.SP, Is.EqualTo(StackTop));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Rstv_CallsAddress40OnlyWithVSet(bool overflow)
        {
            _cpu.Registers.VF = overflow;

            Run(0xCB);

            Assert.That(_cpu.Registers.PC, Is.EqualTo(overflow ? 0x40u : ProgramStart + 1u));
            Assert.That(_cpu.Registers.SP, Is.EqualTo(overflow ? StackTop - 2 : StackTop));
            if (overflow)
            {
                Assert.That(_cpu.StackPullWord(), Is.EqualTo(ProgramStart + 1), "return address");
            }
        }

        [TestCase(0xDD, false, true, TestName = "JNUI_JumpsWithUiClear")]
        [TestCase(0xDD, true, false, TestName = "JNUI_GoesOnWithUiSet")]
        [TestCase(0xFD, true, true, TestName = "JUI_JumpsWithUiSet")]
        [TestCase(0xFD, false, false, TestName = "JUI_GoesOnWithUiClear")]
        public void JumpOnUi_TakesItsAddress(int opcode, bool indicator, bool jumps)
        {
            _cpu.Registers.UIF = indicator;

            Run((byte)opcode, 0x45, 0x23);

            Assert.That(_cpu.Registers.PC, Is.EqualTo(jumps ? Target : ProgramStart + 3u));
            Assert.That(_cpu.Registers.SP, Is.EqualTo(StackTop));
        }

        // ---- V and UI of Intel's own instructions (page 9-14) ----

        /// <summary>
        /// V is two's complement overflow. UI is 01*02 + 01*R + 02*R of the signs of the operands and
        /// the result, with 02 turned round for subtraction and comparison.
        /// </summary>
        [TestCase(0xC6, 0x01, 0x01, 0, 0, TestName = "ADI_Plain")]
        [TestCase(0xC6, 0x7F, 0x01, 0, V, TestName = "ADI_OverflowFromPlus")]
        [TestCase(0xC6, 0x80, 0x80, 0, V | UI, TestName = "ADI_OverflowFromMinus")]
        [TestCase(0xC6, 0xFF, 0xFF, 0, UI, TestName = "ADI_TwoMinus")]
        [TestCase(0xC6, 0xFF, 0x01, 0, 0, TestName = "ADI_MixedToPlus")]
        [TestCase(0xC6, 0x80, 0x01, 0, UI, TestName = "ADI_MixedToMinus")]
        [TestCase(0xCE, 0x7F, 0x00, CY, V, TestName = "ACI_CarryMakesTheOverflow")]
        [TestCase(0xD6, 0x80, 0x01, 0, V | UI, TestName = "SUI_MinusLessPlus")]
        [TestCase(0xD6, 0x7F, 0xFF, 0, V, TestName = "SUI_PlusLessMinus")]
        [TestCase(0xD6, 0x01, 0x02, 0, UI, TestName = "SUI_SmallerThanPlus")]
        [TestCase(0xD6, 0x02, 0x01, 0, 0, TestName = "SUI_GreaterThanPlus")]
        [TestCase(0xDE, 0x80, 0x00, CY, V | UI, TestName = "SBI_BorrowMakesTheOverflow")]
        [TestCase(0xFE, 0x80, 0x01, 0, V | UI, TestName = "CPI_MinusLessPlus")]
        [TestCase(0xFE, 0x01, 0x02, 0, UI, TestName = "CPI_SmallerThanPlus")]
        public void Arithmetic_SetsVAndUi(int opcode, int a, int data, int carryIn, int expected)
        {
            _cpu.Registers.A = (byte)a;
            // Starting from the opposite shows that the flags are cleared as well as set.
            _cpu.Registers.FLAGS = (uint)(((V | UI) & ~expected) | carryIn);

            Run((byte)opcode, (byte)data);

            Assert.That(Flags() & (V | UI), Is.EqualTo(expected));
        }

        /// <summary>
        /// INR and DCR are (r) + 1 and (r) - 1 (Intel, page 5-8), so the same rules are used with 1 as
        /// the second operand.
        /// </summary>
        [TestCase(0x3C, 0x7F, V)]
        [TestCase(0x3C, 0x80, UI)]
        [TestCase(0x3C, 0xFF, 0)]
        [TestCase(0x3D, 0x80, V | UI)]
        [TestCase(0x3D, 0x00, UI)]
        [TestCase(0x3D, 0x02, 0)]
        public void CountingARegister_SetsVAndUi(int opcode, int a, int expected)
        {
            _cpu.Registers.A = (byte)a;
            _cpu.Registers.FLAGS = (uint)((V | UI) & ~expected);

            Run((byte)opcode);

            Assert.That(Flags() & (V | UI), Is.EqualTo(expected));
        }

        /// <summary>
        /// V is given for 16-bit arithmetic too. What DAD does to UI is unknown, and it is left alone.
        /// </summary>
        [TestCase(0x7FFF, 0x0001, V)]
        [TestCase(0x8000, 0x8000, V)]
        [TestCase(0xFFFF, 0x0001, 0)]
        public void Dad_SetsV(int hl, int de, int expected)
        {
            SetHl(hl);
            SetDe(de);
            _cpu.Registers.FLAGS = (uint)(UI | (V & ~expected));

            Run(0x19);

            Assert.That(Flags() & (V | UI), Is.EqualTo(expected | UI));
        }

        /// <summary>
        /// UI is the overflow indicator of INX and the underflow indicator of DCX: the pair wraps round.
        /// </summary>
        [TestCase(0xFFFF, true, 0x0000, true)]
        [TestCase(0x7FFF, true, 0x8000, false)]
        [TestCase(0x0000, false, 0xFFFF, true)]
        [TestCase(0x8000, false, 0x7FFF, false)]
        public void CountingAPair_SetsUiWhenItWraps(int before, bool up, int after, bool indicator)
        {
            for (int pair = 0; pair < 4; pair++)
            {
                SetPair(pair, before);
                _cpu.Registers.FLAGS = (uint)(indicator ? 0 : UI);

                Run((byte)((pair << 4) | (up ? 0x03 : 0x0B)));

                Assert.That(Pair(pair), Is.EqualTo(after), "pair " + pair);
                Assert.That(Flags(), Is.EqualTo(indicator ? UI : 0), "flags, pair " + pair);
            }
        }

        [TestCase(0x03)]
        [TestCase(0x0B)]
        [TestCase(0x09)]
        [TestCase(0x3C)]
        [TestCase(0x3D)]
        [TestCase(0xC6)]
        [TestCase(0xD6)]
        public void On8080_TheTwoFlagsStayAsTheyAre(int opcode)
        {
            Build(Cpu8080.CpuType.Cpu8080);

            Run((byte)opcode, 0x80);

            Assert.That(_cpu.Registers.VF, Is.True, "bit 1 is always 1 on the 8080");
            Assert.That(_cpu.Registers.UIF, Is.False, "bit 5 is always 0 on the 8080");
        }

        // ---- The same codes on the 8080 ----

        [Test]
        public void On8080_Cb_JumpsToItsAddress()
        {
            Build(Cpu8080.CpuType.Cpu8080);

            Run(0xCB, 0x45, 0x23);

            Assert.That(_cpu.Registers.PC, Is.EqualTo(Target));
            Assert.That(_cpu.Registers.SP, Is.EqualTo(StackTop));
        }

        [TestCase(0xDD)]
        [TestCase(0xED)]
        [TestCase(0xFD)]
        public void On8080_TheThreeCalls_CallTheirAddress(int opcode)
        {
            Build(Cpu8080.CpuType.Cpu8080);

            Run((byte)opcode, 0x45, 0x23);

            Assert.That(_cpu.Registers.PC, Is.EqualTo(Target));
            Assert.That(_cpu.StackPullWord(), Is.EqualTo(ProgramStart + 3), "return address");
        }

        [TestCase(0x08)]
        [TestCase(0x10)]
        [TestCase(0x18)]
        [TestCase(0x20)]
        [TestCase(0x28)]
        [TestCase(0x30)]
        [TestCase(0x38)]
        public void On8080_TheNops_DoNothingAndAreOneByte(int opcode)
        {
            Build(Cpu8080.CpuType.Cpu8080);
            SetHl(0x1234);
            SetDe(0x5678);
            _cpu.Registers.A = 0x9A;

            Run((byte)opcode, 0x01);

            Assert.That(_cpu.Registers.PC, Is.EqualTo(ProgramStart + 1u));
            Assert.That(Hl(), Is.EqualTo(0x1234));
            Assert.That(De(), Is.EqualTo(0x5678));
            Assert.That(_cpu.Registers.A, Is.EqualTo(0x9A));
        }

        // ---- Listing ----

        [TestCase(Cpu8080.CpuType.CPU8085, 0x08, 1, "[DSUB]")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0x10, 1, "[ARHL]")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0x18, 1, "[RDEL]")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0x28, 2, "[LDHI] #$45")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0x38, 2, "[LDSI] #$45")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0xCB, 1, "[RSTV]")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0xD9, 1, "[SHLX]")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0xDD, 3, "[JNUI] $2345")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0xED, 1, "[LHLX]")]
        [TestCase(Cpu8080.CpuType.CPU8085, 0xFD, 3, "[JUI] $2345")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0x08, 1, "[NOP]")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0x28, 1, "[NOP]")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0x38, 1, "[NOP]")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0xCB, 3, "[JMP] $2345")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0xD9, 1, "[RET]")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0xDD, 3, "[CALL] $2345")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0xED, 3, "[CALL] $2345")]
        [TestCase(Cpu8080.CpuType.Cpu8080, 0xFD, 3, "[CALL] $2345")]
        public void Listing_ShowsTheInstructionWithItsLength(
            Cpu8080.CpuType cpuType, int opcode, int length, string text)
        {
            Build(cpuType);
            _bus.Memory[ProgramStart] = (byte)opcode;
            _bus.Memory[ProgramStart + 1] = 0x45;
            _bus.Memory[ProgramStart + 2] = 0x23;

            Dictionary<uint, string> lines = _cpu.DebuggerDisassembler.Disassemble(ProgramStart, ProgramStart + 4);

            Assert.That(lines[ProgramStart], Is.EqualTo(text));
            Assert.That(lines.ContainsKey((uint)(ProgramStart + length)), Is.True, "the next instruction starts here");
            for (int inside = 1; inside < length; inside++)
            {
                Assert.That(lines.ContainsKey((uint)(ProgramStart + inside)), Is.False, "operand byte " + inside);
            }
        }

        private void Build(Cpu8080.CpuType cpuType)
        {
            _bus = new Cpu8080TestFixture.TestBus();
            _cpu = new Cpu8080(_bus, cpuType);
            _cpu.Reset();
            _cpu.Registers.SP = StackTop;
            if (cpuType != Cpu8080.CpuType.Cpu8080)
            {
                _cpu.Registers.FLAGS = 0;
            }
        }

        private void Run(params byte[] program)
        {
            program.CopyTo(_bus.Memory, ProgramStart);
            _cpu.Registers.PC = ProgramStart;
            _cpu.ExecuteOne();
        }

        private int Flags() => (int)_cpu.Registers.FLAGS;

        private int Hl() => Pair(2);

        private int De() => Pair(1);

        private void SetHl(int value) => SetPair(2, value);

        private void SetDe(int value) => SetPair(1, value);

        /// <summary>
        /// Reads a register pair by the number the opcode has for it: BC, DE, HL, SP.
        /// </summary>
        /// <param name="pair">
        /// The number, 0 to 3.
        /// </param>
        /// <returns>
        /// The 16-bit value.
        /// </returns>
        private int Pair(int pair)
        {
            Intel8080Registers r = _cpu.Registers;
            return pair switch
            {
                0 => (r.B << 8) | r.C,
                1 => (r.D << 8) | r.E,
                2 => (r.H << 8) | r.L,
                _ => r.SP,
            };
        }

        private void SetPair(int pair, int value)
        {
            Intel8080Registers r = _cpu.Registers;
            byte high = (byte)(value >> 8);
            byte low = (byte)value;
            switch (pair)
            {
                case 0: r.B = high; r.C = low; break;
                case 1: r.D = high; r.E = low; break;
                case 2: r.H = high; r.L = low; break;
                default: r.SP = (ushort)value; break;
            }
        }
    }
}
