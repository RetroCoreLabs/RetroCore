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
    /// ESC (D8-DF) and WAIT against the CR0 coprocessor bits on the 80286 and 80386: the
    /// device-not-available fault, vector 7.
    /// </summary>
    /// <remarks>
    /// <para>Source: 80386 Programmer's Reference Manual, chapter 9, interrupt 7: raised when
    /// "the processor executes an ESC instruction and the EM bit of CR0 is set", when it
    /// "executes a WAIT instruction or an ESC instruction and both the MP and TS bits of CR0
    /// are set", and for an ESC with TS set. WAIT: "#NM if both MP and TS in CR0 are set".
    /// The 80286 MSW has the same three bits. It is a fault: the saved CS:IP is the
    /// instruction itself, so the handler can read and emulate it.</para>
    /// <para>Why it matters: QNX 4 runs with EM = 1 and emulates the coprocessor in software.
    /// With ESC skipped its floating-point code ran wrong and the QNX 4.0 demo floppy
    /// triple-faulted (measured 2026-11-02).</para>
    /// </remarks>
    [TestFixture]
    public class CoprocessorNotAvailableTests
    {
        private const int CodeBase = 0x10000;
        private const uint Em = 0x4u;
        private const uint Mp = 0x2u;
        private const uint Ts = 0x8u;

        [Test]
        public void Esc_with_EM_set_raises_vector_7_at_the_esc_on_the_286()
        {
            // D9 06 00 01 = FLD dword [0100h], 4 bytes.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80286, 0xD9, 0x06, 0x00, 0x01);
            cpu.Registers.State.CR0 |= Em;
            cpu.ExecuteOne();
            AssertInVector7(cpu, bus);
        }

        [Test]
        public void Esc_with_TS_set_raises_vector_7_on_the_386()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80386, 0xDD, 0xD8);   // FSTP ST(0)
            cpu.Registers.State.CR0 |= Ts;
            cpu.ExecuteOne();
            AssertInVector7(cpu, bus);
        }

        [Test]
        public void Esc_with_EM_and_TS_clear_is_skipped_whole()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80286, 0xD9, 0x06, 0x00, 0x01, 0x90);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x1000));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0004), "the whole 4-byte ESC is skipped");
        }

        [Test]
        public void Wait_raises_vector_7_only_with_MP_and_TS_both_set()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(CpuLevel.Intel80286, 0x9B, 0x9B);
            cpu.Registers.State.CR0 |= Ts;   // TS alone: WAIT runs
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0001), "WAIT with TS only is not a fault");

            cpu.Registers.IP = 0x0000;
            cpu.Registers.State.CR0 |= Mp;   // MP and TS
            cpu.ExecuteOne();
            AssertInVector7(cpu, bus);
        }

        // In the vector 7 handler at 0500:0000, with the interrupt frame naming 1000:0000.
        private static void AssertInVector7(Cpu8086 cpu, TestBus bus)
        {
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0500), "CS of the vector 7 handler");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0000), "IP of the vector 7 handler");
            int sp = 0x30000 + cpu.Registers.SP;
            int ip = bus.Memory[sp] | (bus.Memory[sp + 1] << 8);
            int cs = bus.Memory[sp + 2] | (bus.Memory[sp + 3] << 8);
            Assert.That(cs, Is.EqualTo(0x1000), "saved CS");
            Assert.That(ip, Is.EqualTo(0x0000), "saved IP is the faulting instruction (a fault, not a trap)");
        }

        // A real-mode CPU at the given level with code at 1000:0000, SS:SP = 3000:0100 and the
        // real-mode vector 7 pointing at 0500:0000.
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(CpuLevel level, params byte[] code)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 3, 0x2000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            cpu.Registers.State.InterruptInhibit = false;
            bus.Memory[7 * 4] = 0x00;
            bus.Memory[7 * 4 + 1] = 0x00;
            bus.Memory[7 * 4 + 2] = 0x00;
            bus.Memory[7 * 4 + 3] = 0x05;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
