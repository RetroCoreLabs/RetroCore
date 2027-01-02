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
    /// MOV CR0 with a value that has PG (paging, bit 31) set and PE (protection, bit 0) clear is refused with a
    /// general protection fault, and CR0 keeps its value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The list of causes of the general protection exception has "Loading the CR0 register with a set PG bit
    /// (paging enabled) and a clear PE bit (protection disabled)": Intel 386 DX Microprocessor Programmer's
    /// Reference Manual (1990), section 9.9.13, page 9-20; i486 Processor Programmer's Reference Manual (1990),
    /// section 9.9.13, page 9-21; Intel Architecture Software Developer's Manual, Volume 3 (1997, order number
    /// 243192-001), chapter 5, Interrupt 13, page 5-39. The error code: "If loading a descriptor causes the
    /// exception, the error code contains a selector to the descriptor; otherwise, the error code is null" (386
    /// manual, page 9-20). In real-address mode there is no error code: "Exceptions do not return error codes in
    /// real-address mode" (section 14.3, page 14-3).
    /// </para>
    /// <para>
    /// It is a fault, so the saved address is the address of the MOV and CR0 keeps its value: "The return address
    /// for the fault handler points to the instruction which generated the fault" (section 9.1, page 9-2) and "if
    /// the exception is a fault, the processor registers are restored to the state they held before execution of
    /// the instruction began" (section 9.2, page 9-3).
    /// </para>
    /// <para>
    /// LMSW cannot make this state: "The LMSW instruction does not affect the PG bit, and it cannot be used to
    /// clear the PE bit" (section 4.2, page 4-9). With the check in MOV CR0 there is no way left to have PG set
    /// and PE clear, so LMSW has no check of its own.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Cr0PagingWithoutProtectionTests
    {
        private const uint Pg = 0x8000_0000u;
        private const uint Pe = 0x0000_0001u;

        // MOV CR0, EAX is 0F 22 C0.
        private static void PlaceMovCr0(Cpu8086 cpu, TestBus bus, uint eax)
        {
            PlaceCode(cpu, bus, ring3: false, 0x0F, 0x22, 0xC0, 0x90, 0x90);
            cpu.Registers.State.EAX = eax;
        }

        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        [TestCase(CpuLevel.Intel80486DX)]
        public void In_protected_mode_a_value_with_PG_set_and_PE_clear_is_GP_0_and_CR0_is_kept(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            uint before = cpu.Registers.State.CR0;
            PlaceMovCr0(cpu, bus, (before | Pg) & ~Pe);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, 0);
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP + 2u), Is.EqualTo(CodeStart), "saved IP = the address of the MOV");
            Assert.That(cpu.Registers.State.CR0, Is.EqualTo(before), "CR0 is as it was: still protected mode, paging still off");
        }

        // The same MOV with a value that keeps PG clear is not refused: the fault above is for PG with PE clear
        // and nothing else. TS (bit 3) is the bit that changes.
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void In_protected_mode_a_value_with_PG_clear_is_stored(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            uint before = cpu.Registers.State.CR0;
            PlaceMovCr0(cpu, bus, before ^ 0x8u);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)(CodeStart + 3)), "the MOV ran and the next instruction is next");
            Assert.That(cpu.Registers.State.CR0 & 0x8u, Is.EqualTo((before ^ 0x8u) & 0x8u), "the value was stored");
        }

        // Real-address mode: the program tries to switch paging on without protection. Interrupt 13 goes through
        // the real-mode interrupt table (4 bytes for each vector, offset then segment), and no error code is
        // pushed: the stack holds IP, CS and FLAGS.
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void In_real_address_mode_a_value_with_PG_set_and_PE_clear_is_interrupt_13_and_CR0_is_kept(CpuLevel level)
        {
            const ushort codeSegment = 0x1000;
            const ushort stackSegment = 0x2000;
            const ushort handlerIp = 0x3456;
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.CR0 & (Pg | Pe), Is.EqualTo(0u), "FIXTURE BROKEN, not the code under test: the processor is not in real-address mode after a reset");
            uint before = s.CR0;
            WriteWord(bus, 13 * 4, handlerIp);
            WriteWord(bus, 13 * 4 + 2, 0x0000);
            RetroCore.CPU.Intelx86.Translation.SegmentLoader.Load(ref s, 1, codeSegment);
            RetroCore.CPU.Intelx86.Translation.SegmentLoader.Load(ref s, 2, stackSegment);
            cpu.Registers.SP = 0x1000;
            cpu.Registers.IP = CodeStart;
            uint at = ((uint)codeSegment << 4) + CodeStart;
            bus.Memory[at] = 0x0F;
            bus.Memory[at + 1] = 0x22;
            bus.Memory[at + 2] = 0xC0;
            s.EAX = before | Pg;

            cpu.ExecuteOne();

            Assert.That(s.CR0, Is.EqualTo(before), "CR0 is as it was: paging is not switched on");
            Assert.That(cpu.Registers.IP, Is.EqualTo(handlerIp), "the processor is in the handler of interrupt 13");
            Assert.That(s.CS, Is.EqualTo(0));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x1000 - 6), "three words on the stack: no error code in real-address mode");
            uint top = ((uint)stackSegment << 4) + cpu.Registers.SP;
            Assert.That(ReadWord(bus, top), Is.EqualTo(CodeStart), "saved IP = the address of the MOV");
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo(codeSegment), "saved CS");
        }
    }
}
