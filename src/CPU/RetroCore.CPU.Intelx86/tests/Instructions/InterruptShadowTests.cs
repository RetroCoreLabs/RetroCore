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
    /// STI, MOV SS and POP SS hold off a pending interrupt until the instruction after them
    /// has run; LSS does not.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992):</para>
    /// <para>STI (486prm.txt lines 33646-33649): "The processor then responds to external
    /// interrupts after executing the next instruction ... the RET instruction is allowed to
    /// execute before external interrupts are recognized."</para>
    /// <para>Section 9.3 (lines 10087-10091): "the Intel486 processor inhibits interrupts,
    /// debug exceptions, and single-step trap exceptions after either a MOV to SS instruction
    /// or a POP to SS instruction, until the instruction boundary following the next
    /// instruction is reached ... If the LSS instruction is used to modify the contents of
    /// the SS register, the problem does not occur."</para>
    /// <para>Until 2026-11-09 the flag for this was set on every SS load and never read, so a
    /// pending interrupt was taken straight after STI, MOV SS or POP SS. STI followed by HLT,
    /// the usual idle loop, then took the interrupt before the HLT and halted until the next
    /// one.</para>
    /// </remarks>
    [TestFixture]
    public class InterruptShadowTests
    {
        private const uint Code = 0x10100u;   // 1000:0100

        [Test]
        public void Sti_LetsTheNextInstructionRunFirst()
        {
            var (cpu, _) = MakeRealMode(0xFB, 0x90, 0x90);   // sti; nop; nop
            cpu.Registers.State.IF = false;
            cpu.SetInterruptLine(true);

            cpu.ExecuteOne();   // STI
            cpu.ExecuteOne();   // the NOP runs before the interrupt

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "still in the program");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0102), "the NOP after STI ran");

            cpu.ExecuteOne();   // now the interrupt

            AssertInHandler(cpu, "after the NOP");
        }

        [Test]
        public void MovSs_LetsTheNextInstructionRunFirst()
        {
            // mov ss,ax; mov sp,1000; nop
            var (cpu, _) = MakeRealMode(0x8E, 0xD0, 0xBC, 0x00, 0x10, 0x90);
            cpu.Registers.State.EAX = 0x3000;

            cpu.ExecuteOne();   // MOV SS
            cpu.SetInterruptLine(true);
            cpu.ExecuteOne();   // MOV SP must run before the interrupt

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "still in the program");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0105), "MOV SP ran");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x1000), "MOV SP ran");

            cpu.ExecuteOne();

            AssertInHandler(cpu, "after MOV SP");
        }

        [Test]
        public void PopSs_LetsTheNextInstructionRunFirst()
        {
            var (cpu, bus) = MakeRealMode(0x17, 0x90, 0x90);   // pop ss; nop; nop
            bus.Memory[0x20000 + 0x0100] = 0x00;   // the popped SS = 2000 (unchanged)
            bus.Memory[0x20000 + 0x0101] = 0x20;

            cpu.ExecuteOne();   // POP SS
            cpu.SetInterruptLine(true);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "still in the program");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0102), "the NOP after POP SS ran");

            cpu.ExecuteOne();

            AssertInHandler(cpu, "after the NOP");
        }

        [Test]
        public void Lss_DoesNotHoldOffTheInterrupt()
        {
            // lss sp,[0600]; nop - the pointer there is 3000:1000.
            var (cpu, bus) = MakeRealMode(0x0F, 0xB2, 0x26, 0x00, 0x06, 0x90);
            bus.Memory[0x10600] = 0x00;
            bus.Memory[0x10601] = 0x10;
            bus.Memory[0x10602] = 0x00;
            bus.Memory[0x10603] = 0x30;

            cpu.ExecuteOne();   // LSS
            cpu.SetInterruptLine(true);
            cpu.ExecuteOne();   // the interrupt comes at once

            AssertInHandler(cpu, "straight after LSS");
        }

        private static void AssertInHandler(Cpu8086 cpu, string when)
        {
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0700), "interrupt 8 taken " + when);
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0040), "interrupt 8 taken " + when);
        }

        // An 80486 in real mode: CS = DS = 1000, IP = 0100, SS = 2000, SP = 0100, IF = 1.
        // The interrupt controller answers vector 8, whose IVT entry is 0700:0040.
        private static (Cpu8086 cpu, TestBus bus) MakeRealMode(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            Translation.SegmentLoader.Load(ref s, 1, 0x1000);
            Translation.SegmentLoader.Load(ref s, 3, 0x1000);
            Translation.SegmentLoader.Load(ref s, 2, 0x2000);
            s.InterruptInhibit = false;
            s.EIP = 0x0100;
            s.ESP = 0x0100;
            s.IF = true;
            bus.Memory[8 * 4 + 0] = 0x40;
            bus.Memory[8 * 4 + 1] = 0x00;
            bus.Memory[8 * 4 + 2] = 0x00;
            bus.Memory[8 * 4 + 3] = 0x07;
            cpu.OnInterruptAcknowledge = () => 0x08;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[Code + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
