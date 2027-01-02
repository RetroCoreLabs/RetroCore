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
    /// A fault of the checks on the new task's selectors saves the new task's entry point with all 32 bits, also
    /// when the entry point is above 64 KB and the code segment selector is the one that failed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "Any errors detected in this step occur in the context of the new task. To an exception handler, the
    /// first instruction of the new task appears not to have executed" (Intel 386 DX Microprocessor Programmer's
    /// Reference Manual, 1990, section 7.5, step 5, page 7-9). The first instruction of the new task is at the
    /// EIP of its TSS, a 32-bit field (Figure 7-1, page 7-3), so that is the address the handler must be given.
    /// </para>
    /// <para>
    /// Why it could go wrong: when the code segment selector fails its check, CS has no descriptor behind it,
    /// and a code segment without the D bit is a 16-bit one, for which the instruction pointer is kept to 16
    /// bits. The tests pin that this does not cut the saved address.
    /// </para>
    /// <para>
    /// The fixture: task B is a level 3 task, so the handler gets the level 0 stack that task B's TSS names. The
    /// handler's gate is a 32-bit interrupt gate, which pushes, from the top: error code, EIP, CS, EFLAGS, ESP
    /// and SS, each as a doubleword.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchSavedEipTests
    {
        private const uint EntryAbove64K = 0x00012345u;
        private const byte VectorInvalidTss = 10;
        private const byte InterruptGate32 = 0x8E;
        private const uint TssOffEip = 0x20;

        private static Cpu8086 Arrange(CpuLevel level, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            MakeRing3Task(bus, TssBaseB, tss32: true);
            WriteDword(bus, TssBaseB + TssOffEip, EntryAbove64K);
            SeedGate(bus, IdtBase + (uint)VectorInvalidTss * 8, TsHandler, SelCode0, InterruptGate32);
            return cpu;
        }

        private static void AssertInvalidTssWithFullEip(Cpu8086 cpu, TestBus bus, ushort errorCode)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo(HandlerName(TsHandler)), "the fault that was raised");
            Assert.That(s.TrSelector, Is.EqualTo(SelTssB), "TR names the new task");
            Assert.That(s.ESP, Is.EqualTo((uint)(NewTaskRing0StackTop - 24)), "six doublewords on the level 0 stack of the new task");
            uint top = Ring0DataBase + s.ESP;
            Assert.That(ReadWord(bus, top), Is.EqualTo(errorCode), "error code");
            uint savedEip = (uint)(ReadWord(bus, top + 4) | (ReadWord(bus, top + 6) << 16));
            Assert.That(savedEip, Is.EqualTo(EntryAbove64K), "saved EIP = the EIP field of the new TSS, all 32 bits");
        }

        // The code segment selector names a data segment: invalid TSS with that selector.
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        public void A_bad_CS_in_the_new_task_saves_the_whole_entry_point(CpuLevel level, bool call)
        {
            Cpu8086 cpu = Arrange(level, out TestBus bus);
            SetTssField(bus, TssBaseB, tss32: true, TssField.Cs, SelData3 | 3);
            PlaceFar(cpu, bus, ring3: false, call, SelTssB);

            cpu.ExecuteOne();

            AssertInvalidTssWithFullEip(cpu, bus, SelData3);
        }

        // The code segment is good and a data segment selector is bad: the same saved address.
        [TestCase(CpuLevel.Intel80386)]
        public void A_bad_DS_in_the_new_task_saves_the_whole_entry_point(CpuLevel level)
        {
            Cpu8086 cpu = Arrange(level, out TestBus bus);
            SetTssField(bus, TssBaseB, tss32: true, TssField.Ds, SelTssC);      // a TSS is no data segment
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);

            cpu.ExecuteOne();

            AssertInvalidTssWithFullEip(cpu, bus, SelTssC);
        }
    }
}
