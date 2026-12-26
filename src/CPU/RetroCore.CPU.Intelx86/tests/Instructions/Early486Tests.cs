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
    /// <see cref="CpuLevel.Intel80486"/> is an early i486 SX: no CPUID instruction, no ID flag,
    /// no CR4 and no floating-point unit, as the i486 Programmer's Reference Manual (1992)
    /// describes the processor.
    /// </summary>
    /// <remarks>
    /// <para>The 1992 manual has no CPUID instruction page and no CR4. Its own CPU
    /// identification code (section 3.11.1, 486prm.txt lines 5143 on) tells a 486 from a
    /// 386 by the AC flag: "The AC bit, bit #18, is a new bit introduced in the EFLAGS register
    /// on the Intel486 DX CPU ... This bit can be set on the Intel486 DX CPU, but not on the
    /// Intel386 CPU" (lines 5225-5227). MOV CR lists "Control registers CR0, CR2, and CR3"
    /// only (line 31101).</para>
    /// <para>Programs find out whether CPUID exists by trying to flip EFLAGS bit 21 (the ID
    /// flag) and only run CPUID when it flips. Until 2026-11-10 the core let the 386 and 486
    /// flip it, answered CPUID on the 486 as a 486DX with a floating-point unit, and kept a
    /// CR4 value, while the core has no floating-point unit at all. Decided by the owner on
    /// 2026-11-10: the 486 boards are early 486 SX processors, and a later 486 DX with CPUID,
    /// CR4 and a floating-point unit is a separate CPU type in a phased plan
    /// (src/docs/architecture/i486dx-later-cpu-plan.md).</para>
    /// <para>OUR READING, not a quote: the 1992 manual names no fault for a MOV to or from a
    /// control register other than CR0, CR2 and CR3. Intel's later manuals give #UD for an
    /// attempt to access a reserved control register, and these tests expect that.</para>
    /// </remarks>
    [TestFixture]
    public class Early486Tests
    {
        private const int CodeBase = 0x10000;

        [Test]
        public void Cpuid_IsAnInvalidInstruction()
        {
            var (cpu, bus) = Make(CpuLevel.Intel80486, 0x0F, 0xA2);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "CPUID on the early 486");
        }

        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Popfd_CannotSetTheIdFlag(CpuLevel level)
        {
            // 66 9D = POPFD; the dword on the stack has bit 21 (ID) and bit 1 set.
            var (cpu, bus) = Make(level, 0x66, 0x9D);
            bus.Memory[0x30100] = 0x02;
            bus.Memory[0x30101] = 0x00;
            bus.Memory[0x30102] = 0x20;
            bus.Memory[0x30103] = 0x00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.Id, Is.False, level + ": the ID flag stays clear");
        }

        [Test]
        public void Popfd_On486_CanSetTheAcFlag()
        {
            // The 486 is told apart from the 386 by AC (486prm.txt lines 5225-5227).
            var (cpu, bus) = Make(CpuLevel.Intel80486, 0x66, 0x9D);
            bus.Memory[0x30100] = 0x02;
            bus.Memory[0x30101] = 0x00;
            bus.Memory[0x30102] = 0x04;
            bus.Memory[0x30103] = 0x00;

            cpu.ExecuteOne();

            Assert.That(FlagCompute.PackEFlags(ref cpu.Registers.State) & FlagCompute.F_AC, Is.Not.Zero, "AC is set");
        }

        [TestCase(CpuLevel.Intel80386, (byte)0x22, (byte)0xE0, "MOV CR4,EAX")]
        [TestCase(CpuLevel.Intel80386, (byte)0x20, (byte)0xE0, "MOV EAX,CR4")]
        [TestCase(CpuLevel.Intel80486, (byte)0x22, (byte)0xE0, "MOV CR4,EAX")]
        [TestCase(CpuLevel.Intel80486, (byte)0x20, (byte)0xE0, "MOV EAX,CR4")]
        [TestCase(CpuLevel.Intel80486, (byte)0x22, (byte)0xC8, "MOV CR1,EAX")]
        [TestCase(CpuLevel.Intel80486, (byte)0x20, (byte)0xF8, "MOV EAX,CR7")]
        public void MovWithAControlRegisterTheCpuDoesNotHave_IsAnInvalidInstruction(CpuLevel level, byte opcode, byte modRm, string what)
        {
            var (cpu, bus) = Make(level, 0x0F, opcode, modRm);
            cpu.Registers.State.EAX = 0x10;
            cpu.Registers.State.CR4 = 0;

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, level + " " + what);
            Assert.That(cpu.Registers.State.CR4, Is.EqualTo(0u), what + ": nothing stored");
        }

        // Real mode at 1000:0000 with the given code, SS:SP = 3000:0100, and interrupt 6 to
        // 0700:0040.
        private static (Cpu8086 cpu, TestBus bus) Make(CpuLevel level, params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
