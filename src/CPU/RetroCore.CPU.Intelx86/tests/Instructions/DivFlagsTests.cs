//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The flags a real Intel chip leaves after a successful unsigned DIV.
    /// Intel's manuals call CF/PF/AF/ZF/SF/OF "undefined" after DIV, but the
    /// chips set them in a fixed way, and software tells an Intel 486 from a
    /// Cyrix 486 by it (a Cyrix part leaves the flags alone).
    /// <para>
    /// Every case in <see cref="Div_RealChipCase_LeavesTheMeasuredFlags"/> is
    /// copied from the hardware-captured SingleStepTests sets for the 80286
    /// (<c>v1_real_mode</c>) and the 80386 (386EX, <c>v1_ex_real_mode</c>),
    /// files <c>F6.6</c> (DIV r/m8) and <c>F7.6</c> (DIV r/m16): initial AX,
    /// DX, BX and FLAGS, and the FLAGS the real chip left. The test names give
    /// the file and the test index in it.
    /// </para>
    /// </summary>
    [TestFixture]
    public class DivFlagsTests
    {
        private const int CodeBase = 0x10000;

        /// <summary>CF | PF | AF | ZF | SF | OF — the six flags DIV leaves "undefined".</summary>
        private const int ArithmeticFlags = 0x08D5;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(CpuLevel level, params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        [TestCase(CpuLevel.Intel80286, 8, 0x1150, 0x153B, 0x9D99, 0x00D7, 0x0893, TestName = "Div_80286_F6.6_test26")]
        [TestCase(CpuLevel.Intel80286, 8, 0x97A0, 0x6989, 0x7EB2, 0x0807, 0x0817, TestName = "Div_80286_F6.6_test83")]
        [TestCase(CpuLevel.Intel80286, 8, 0xA48F, 0x7AA5, 0x1CDA, 0x0096, 0x0817, TestName = "Div_80286_F6.6_test250")]
        [TestCase(CpuLevel.Intel80286, 8, 0x2CF1, 0xC665, 0xB5C3, 0x0457, 0x0456, TestName = "Div_80286_F6.6_test266")]
        [TestCase(CpuLevel.Intel80286, 16, 0x1150, 0x153B, 0x9D99, 0x00D7, 0x0813, TestName = "Div_80286_F7.6_test18")]
        [TestCase(CpuLevel.Intel80286, 16, 0xDE24, 0x48C9, 0xD61F, 0x0C82, 0x0C17, TestName = "Div_80286_F7.6_test32")]
        [TestCase(CpuLevel.Intel80286, 16, 0x97A0, 0x6989, 0x7EB2, 0x0807, 0x0016, TestName = "Div_80286_F7.6_test91")]
        [TestCase(CpuLevel.Intel80286, 16, 0xD671, 0x9136, 0xFFF0, 0x0857, 0x0893, TestName = "Div_80286_F7.6_test124")]
        [TestCase(CpuLevel.Intel80386, 8, 0x6033, 0x8BA6, 0xA691, 0x0C56, 0x0403, TestName = "Div_80386_F6.6_test49")]
        [TestCase(CpuLevel.Intel80386, 8, 0x7236, 0x38E6, 0x6B98, 0x0C92, 0x0C93, TestName = "Div_80386_F6.6_test62")]
        [TestCase(CpuLevel.Intel80386, 8, 0x7066, 0x4FA5, 0x3F7C, 0x0857, 0x0093, TestName = "Div_80386_F6.6_test116")]
        [TestCase(CpuLevel.Intel80386, 8, 0x0FAE, 0x5818, 0x5CD3, 0x0086, 0x0006, TestName = "Div_80386_F6.6_test142")]
        [TestCase(CpuLevel.Intel80386, 16, 0x4F74, 0x7C77, 0x7FFF, 0x0CC3, 0x0497, TestName = "Div_80386_F7.6_test38")]
        [TestCase(CpuLevel.Intel80386, 16, 0x7236, 0x38E6, 0x6B98, 0x0C92, 0x0493, TestName = "Div_80386_F7.6_test54")]
        [TestCase(CpuLevel.Intel80386, 16, 0x6033, 0x8BA6, 0xA691, 0x0C56, 0x0403, TestName = "Div_80386_F7.6_test57")]
        [TestCase(CpuLevel.Intel80386, 16, 0xBBA5, 0x729A, 0xE884, 0x0C16, 0x0487, TestName = "Div_80386_F7.6_test112")]
        public void Div_RealChipCase_LeavesTheMeasuredFlags(CpuLevel level, int width, int ax, int dx, int bx, int flagsBefore, int flagsAfter)
        {
            // DIV BL = F6 F3, DIV BX = F7 F3.
            var (cpu, _) = MakeCpu(level, width == 8 ? (byte)0xF6 : (byte)0xF7, 0xF3);
            cpu.Registers.AX = (ushort)ax;
            cpu.Registers.DX = (ushort)dx;
            cpu.Registers.BX = (ushort)bx;
            cpu.Registers.FLAGS16 = (ushort)(flagsBefore | 0x0002);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.FLAGS16 & ArithmeticFlags, Is.EqualTo(flagsAfter & ArithmeticFlags),
                $"flags after DIV: got 0x{cpu.Registers.FLAGS16 & ArithmeticFlags:X4}, the real chip left 0x{flagsAfter & ArithmeticFlags:X4}");
        }

        /// <summary>
        /// NetBSD 1.3.3 (locore.s, <c>is486</c>): with CF cleared, divide
        /// 0x5555 by 2 with <c>DIVL</c>. An Intel 486 sets CF; a Cyrix part
        /// leaves it clear and NetBSD goes on to its Cyrix checks. The quotient
        /// 0x2AAA is even, so the last trial subtraction of the divide loop
        /// borrowed, which is what sets CF.
        /// </summary>
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Divl_0x5555_By2_AfterClc_SetsCarry(CpuLevel level)
        {
            // CLC ; DIV ECX (66 F7 F1).
            var (cpu, _) = MakeCpu(level, 0xF8, 0x66, 0xF7, 0xF1);
            cpu.Registers.EAX = 0x5555;
            cpu.Registers.EDX = 0;
            cpu.Registers.ECX = 2;
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x2AAAu));
            Assert.That(cpu.Registers.EDX, Is.EqualTo(1u));
            Assert.That(cpu.Registers.CF, Is.True, "an Intel chip sets CF here; leaving it clear is what a Cyrix does");
        }

        /// <summary>
        /// NetBSD 1.3.3 (locore.s, <c>trycyrix486</c>): set the flags with
        /// <c>CMP EDX,EDX</c>, divide 0xFFFFFFFF by 4 with <c>DIVL</c>, and see
        /// whether any of CF/PF/AF/ZF/SF/OF changed. They must change on an
        /// Intel part.
        /// </summary>
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Divl_AllOnes_By4_ChangesTheFlags(CpuLevel level)
        {
            // CMP EDX,EDX (66 39 D2) ; DIV EBX (66 F7 F3).
            var (cpu, _) = MakeCpu(level, 0x66, 0x39, 0xD2, 0x66, 0xF7, 0xF3);
            cpu.Registers.EAX = 0xFFFFFFFF;
            cpu.Registers.EDX = 0;
            cpu.Registers.EBX = 4;
            cpu.ExecuteOne();
            int before = cpu.Registers.FLAGS16 & ArithmeticFlags;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x3FFFFFFFu));
            Assert.That(cpu.Registers.FLAGS16 & ArithmeticFlags, Is.Not.EqualTo(before));
        }
    }
}
