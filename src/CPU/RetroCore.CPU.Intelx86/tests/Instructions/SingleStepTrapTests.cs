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
    /// With TF set the processor raises interrupt 1 after each instruction, by the rules of
    /// the i486 Programmer's Reference Manual.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), section 11.3.1.4 (486prm.txt lines
    /// 12840-12868): "This trap occurs after an instruction is executed if the TF flag was set
    /// before the instruction was executed. Note the exception does not occur after an
    /// instruction which sets the TF flag ... The processor clears the TF flag before calling
    /// the exception handler ... When both an external interrupt and a single step interrupt
    /// occur together, the single step interrupt is processed first ... To single step an
    /// interrupt handler, single step an INTn instruction which calls the interrupt handler."</para>
    /// <para>Section 9.3 (lines 10087-10090): single-step traps are held off after MOV SS and
    /// POP SS until the boundary after the next instruction. Section 11.2.3, Table 11-2: DR6
    /// bit BS (bit 14) marks a single-step trap.</para>
    /// <para>Until 2026-11-10 TF was stored and cleared on interrupt entry but never caused a
    /// trap. OS/2 Warp 3 runs a new thread with TF set in the flags it hands it, and its
    /// installer stopped with a trap screen in DOSCALL1.DLL.</para>
    /// </remarks>
    [TestFixture]
    public class SingleStepTrapTests
    {
        private const uint Code = 0x10100u;       // 1000:0100
        private const uint StackTop = 0x20100u;   // 2000:0100

        [Test]
        public void AfterAnInstruction_TheTrapIsTaken_WithTheNextInstructionAsReturnAddress()
        {
            var (cpu, bus) = MakeRealMode(0x90, 0x90);   // nop; nop
            cpu.Registers.State.TF = true;

            cpu.ExecuteOne();   // NOP, then the trap

            AssertInStepHandler(cpu);
            Assert.That(ReadWord(bus, StackTop - 6), Is.EqualTo((ushort)0x0101), "saved IP names the next instruction");
            Assert.That(ReadWord(bus, StackTop - 4), Is.EqualTo((ushort)0x1000), "saved CS");
            Assert.That(ReadWord(bus, StackTop - 2) & 0x0100, Is.EqualTo(0x0100), "saved FLAGS keep TF set");
            Assert.That(cpu.Registers.State.TF, Is.False, "TF is cleared before the handler runs");
            Assert.That(cpu.Registers.State.DR6 & (1u << 14), Is.EqualTo(1u << 14), "DR6 BS marks a single step");
        }

        [Test]
        public void WithoutTf_NoTrap()
        {
            var (cpu, _) = MakeRealMode(0x90, 0x90);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "still in the program");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0101));
        }

        [Test]
        public void ThePopfThatSetsTf_IsNotItselfTrapped()
        {
            // popf (pops 0302 = TF and IF); nop
            var (cpu, bus) = MakeRealMode(0x9D, 0x90);
            bus.Memory[StackTop + 0] = 0x02;
            bus.Memory[StackTop + 1] = 0x03;

            cpu.ExecuteOne();   // POPF sets TF: no trap yet

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "no trap after the POPF");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0101));
            Assert.That(cpu.Registers.State.TF, Is.True);

            cpu.ExecuteOne();   // NOP, then the trap

            AssertInStepHandler(cpu);
        }

        [Test]
        public void MovSs_HoldsTheTrapOffUntilAfterTheNextInstruction()
        {
            // mov ss,ax; mov sp,0100; nop
            var (cpu, bus) = MakeRealMode(0x8E, 0xD0, 0xBC, 0x00, 0x01, 0x90);
            cpu.Registers.State.EAX = 0x2000;
            cpu.Registers.State.TF = true;

            cpu.ExecuteOne();   // MOV SS: no trap

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "no trap after MOV SS");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0102));

            cpu.ExecuteOne();   // MOV SP, then the trap

            AssertInStepHandler(cpu);
            Assert.That(ReadWord(bus, StackTop - 6), Is.EqualTo((ushort)0x0105), "trapped after MOV SP");
        }

        [Test]
        public void SteppingAnIntN_TrapsAtTheHandlersFirstInstruction()
        {
            var (cpu, bus) = MakeRealMode(0xCD, 0x08);   // int 8
            cpu.Registers.State.TF = true;

            cpu.ExecuteOne();   // INT 8 (clears TF), then the trap

            AssertInStepHandler(cpu);
            Assert.That(ReadWord(bus, StackTop - 12), Is.EqualTo((ushort)0x0040), "saved IP is the first instruction of the INT 8 handler");
            Assert.That(ReadWord(bus, StackTop - 10), Is.EqualTo((ushort)0x0700), "saved CS is that of the INT 8 handler");
            Assert.That(ReadWord(bus, StackTop - 8) & 0x0100, Is.EqualTo(0), "the INT 8 handler runs with TF clear");
            Assert.That(ReadWord(bus, StackTop - 6), Is.EqualTo((ushort)0x0102), "INT 8 saved the instruction after it");
            Assert.That(ReadWord(bus, StackTop - 2) & 0x0100, Is.EqualTo(0x0100), "INT 8 saved FLAGS with TF still set");
        }

        [Test]
        public void ThePendingExternalInterrupt_ComesAfterTheTrap()
        {
            var (cpu, _) = MakeRealMode(0x90, 0x90);
            cpu.Registers.State.TF = true;
            cpu.Registers.State.IF = false;   // the line must not be taken before the NOP
            cpu.SetInterruptLine(true);

            cpu.ExecuteOne();   // NOP, then the trap

            AssertInStepHandler(cpu);
        }

        [Test]
        public void AFaultingInstruction_GetsItsFault_NotTheTrap()
        {
            // div bl with BL = 0: divide error (interrupt 0)
            var (cpu, _) = MakeRealMode(0xF6, 0xF3, 0x90);
            cpu.Registers.State.EAX = 0x0010;
            cpu.Registers.State.EBX = 0;
            cpu.Registers.State.TF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0500), "in the divide-error handler");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0000));
            Assert.That(cpu.Registers.State.DR6 & (1u << 14), Is.EqualTo(0u), "no single step was reported");
        }

        private static void AssertInStepHandler(Cpu8086 cpu)
        {
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0600), "interrupt 1 taken");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0010), "interrupt 1 taken");
        }

        private static ushort ReadWord(TestBus bus, uint address)
        {
            return (ushort)(bus.Memory[address] | (bus.Memory[address + 1] << 8));
        }

        // An 80486 in real mode: CS = DS = 1000, IP = 0100, SS = 2000, SP = 0100, IF = 1.
        // IVT: 0 -> 0500:0000 (divide error), 1 -> 0600:0010 (debug), 8 -> 0700:0040.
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
            SetVector(bus, 0, 0x0500, 0x0000);
            SetVector(bus, 1, 0x0600, 0x0010);
            SetVector(bus, 8, 0x0700, 0x0040);
            cpu.OnInterruptAcknowledge = () => 0x08;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[Code + i] = code[i];
            }
            return (cpu, bus);
        }

        private static void SetVector(TestBus bus, int vector, ushort segment, ushort offset)
        {
            bus.Memory[vector * 4 + 0] = (byte)offset;
            bus.Memory[vector * 4 + 1] = (byte)(offset >> 8);
            bus.Memory[vector * 4 + 2] = (byte)segment;
            bus.Memory[vector * 4 + 3] = (byte)(segment >> 8);
        }
    }
}
