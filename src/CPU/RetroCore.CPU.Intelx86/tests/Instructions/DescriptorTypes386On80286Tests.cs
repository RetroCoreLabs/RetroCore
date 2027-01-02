//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using static RetroCore.CPU.Intelx86.Tests.Instructions.TaskSwitchBench;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The system descriptor types the 80386 added - 9 and B (32-bit TSS), C (32-bit call gate), E and F (32-bit
    /// interrupt and trap gate) - are not known to an 80286, and it refuses them with a protection exception.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "The 80386 uses more descriptor types than the 80286. Numeric values of 8-15 in bits 3-0 of the access
    /// byte for control descriptors will cause a protection exception on the 80286, but may be defined for other
    /// segment types on the 80386" (80286 and 80287 Programmer's Reference Manual, 1987, order number
    /// 210498-005, Appendix D, item 4, page D-1). Figure 6-4 (page 6-6) lists the types of a system descriptor:
    /// 1 available TSS, 2 LDT, 3 busy TSS, 4-7 control descriptor, "8 = INVALID DESCRIPTOR (reserved by Intel)",
    /// "9-F = RESERVED BY INTEL".
    /// </para>
    /// <para>
    /// Which exception, from the page of each instruction in the same manual:
    /// </para>
    /// <para>
    ///  - far JMP to the descriptor: the list of legal access bytes ends "Else GP (selector)" (page B-58).
    ///  - far CALL to the descriptor: "ELSE #GP (code segment selector)" (page B-25).
    ///  - a task gate that names it: "Descriptor AR byte must specify available TSS (bottom bits 00001) else #GP
    ///    (TSS selector)" (JMP page B-57, CALL page B-25, INT page B-49).
    ///  - IRET with NT set, for the back link: "AR byte must specify TSS else #TS (new TSS selector)" (page B-51).
    ///  - LTR: "#GP (selector) if the object named by the source selector is not a TSS" (page B-72).
    ///  - a gate in the IDT: "Descriptor AR byte must indicate interrupt gate, trap gate, or task gate else
    ///    #GP(vector number X 8+2+EXT)" (INT page B-49).
    /// </para>
    /// <para>
    /// Until these tests were written an 80286 switched to a 32-bit TSS, loaded one with LTR, and went through
    /// the three 32-bit gates. Each test has the same case on the 80386 beside it, where the type is known and
    /// the transfer is made, so the refusal is for the processor and for nothing in the fixture.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class DescriptorTypes386On80286Tests
    {
        private const byte Tss32Available = 0x89;
        private const byte Tss32Busy = 0x8B;
        private const byte CallGate32 = 0x8C;
        private const byte InterruptGate32 = 0x8E;
        private const byte TrapGate32 = 0x8F;
        private const uint Tss32Limit = 0x67;
        private const ushort GateTarget = 0x0456;

        // A 32-bit TSS at TssBaseB that can run, and a descriptor of the given type for it in SelFree1.
        private static Cpu8086 MakeCpuWith32BitTss(CpuLevel level, byte access, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            SeedTask(bus, TssBaseB, tss32: true);
            SeedSeg(bus, GdtBase + SelFree1, Tss32Limit, TssBaseB, access);
            return cpu;
        }

        private static void AssertRefusedOn286(Cpu8086 cpu, TestBus bus, ushort handler, ushort errorCode)
        {
            AssertFault(cpu, bus, handler, errorCode);
            AssertInOldTaskOnInstruction(cpu, bus, tss32: false);
        }

        [TestCase(false, Tss32Available)]
        [TestCase(true, Tss32Available)]
        [TestCase(false, Tss32Busy)]
        [TestCase(true, Tss32Busy)]
        public void Far_JMP_or_CALL_to_a_32_bit_TSS_on_the_80286_is_GP_with_the_selector(bool call, byte access)
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(CpuLevel.Intel80286, access, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertRefusedOn286(cpu, bus, GpHandler, SelFree1);
            Assert.That(bus.Memory[GdtBase + SelFree1 + 5], Is.EqualTo(access), "the descriptor is not touched");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Far_JMP_or_CALL_to_a_32_bit_TSS_on_the_80386_switches(bool call)
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(CpuLevel.Intel80386, Tss32Available, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelFree1, nested: call);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void A_task_gate_that_names_a_32_bit_TSS_on_the_80286_is_GP_with_the_TSS_selector(bool call)
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(CpuLevel.Intel80286, Tss32Available, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree2, 0, SelFree1, 0x85);
            PlaceFar(cpu, bus, ring3: false, call, SelFree2);

            cpu.ExecuteOne();

            AssertRefusedOn286(cpu, bus, GpHandler, SelFree1);
        }

        [Test]
        public void INT_n_through_a_task_gate_that_names_a_32_bit_TSS_on_the_80286_is_GP_with_the_TSS_selector()
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(CpuLevel.Intel80286, Tss32Available, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelFree1, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertRefusedOn286(cpu, bus, GpHandler, SelFree1);
        }

        [Test]
        public void IRET_with_NT_set_and_a_back_link_to_a_busy_32_bit_TSS_on_the_80286_is_TS_with_the_back_link()
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(CpuLevel.Intel80286, Tss32Busy, out TestBus bus);
            PlaceTaskReturn(cpu, bus, SelFree1);

            cpu.ExecuteOne();

            AssertRefusedOn286(cpu, bus, TsHandler, SelFree1);
            // The handler itself runs with NT clear; the flags saved for it are the ones of the refused IRET.
            ushort savedFlags = ReadWord(bus, Ring0DataBase + cpu.Registers.SP + 6u);
            Assert.That(savedFlags & 0x4000, Is.EqualTo(0x4000), "NT of the task that stays is still set in its saved flags");
            Assert.That(bus.Memory[GdtBase + SelTssA + 5] & 0x02, Is.EqualTo(0x02), "the task that stays is still busy");
        }

        [Test]
        public void IRET_with_NT_set_and_a_back_link_to_a_busy_32_bit_TSS_on_the_80386_returns_to_it()
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(CpuLevel.Intel80386, Tss32Busy, out TestBus bus);
            PlaceTaskReturn(cpu, bus, SelFree1);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelFree1, nested: false);
        }

        // LTR AX is 0F 00 D8.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void LTR_with_a_32_bit_TSS_is_GP_on_the_80286_and_loads_on_the_80386(CpuLevel level, bool loads)
        {
            Cpu8086 cpu = MakeCpuWith32BitTss(level, Tss32Available, out TestBus bus);
            PlaceCode(cpu, bus, ring3: false, 0x0F, 0x00, 0xD8, 0x90, 0x90);
            cpu.Registers.AX = SelFree1;

            cpu.ExecuteOne();

            if (loads)
            {
                Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelFree1));
                Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)(CodeStart + 3)));
                return;
            }
            AssertFault(cpu, bus, GpHandler, SelFree1);
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssA), "TR is left as it was");
            Assert.That(bus.Memory[GdtBase + SelFree1 + 5], Is.EqualTo(Tss32Available), "the descriptor is not marked busy");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Far_JMP_or_CALL_to_a_32_bit_call_gate_on_the_80286_is_GP_with_the_selector(bool call)
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80286, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, GateTarget, SelCode0, CallGate32);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertRefusedOn286(cpu, bus, GpHandler, SelFree1);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Far_JMP_or_CALL_to_a_32_bit_call_gate_on_the_80386_goes_through_it(bool call)
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80386, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, GateTarget, SelCode0, CallGate32);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo(HandlerName(GateTarget)), "the offset in the gate");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode0));
        }

        // The error code of a bad gate in the IDT: vector number times 8, plus 2 (the IDT bit).
        [TestCase(InterruptGate32)]
        [TestCase(TrapGate32)]
        public void INT_n_through_a_32_bit_gate_in_the_IDT_on_the_80286_is_GP_with_the_vector(byte access)
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80286, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, GateTarget, SelCode0, access);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertRefusedOn286(cpu, bus, GpHandler, (ushort)(IntFree * 8 + 2));
        }

        [TestCase(InterruptGate32)]
        [TestCase(TrapGate32)]
        public void INT_n_through_a_32_bit_gate_in_the_IDT_on_the_80386_goes_through_it(byte access)
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80386, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, GateTarget, SelCode0, access);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo(HandlerName(GateTarget)), "the offset in the gate");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode0));
        }
    }
}
