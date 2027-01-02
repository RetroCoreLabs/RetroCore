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
    /// An exception is delivered through a task gate, and the task behind the gate has a bad selector in its TSS,
    /// so the second part of the task switch raises a fault of its own. Whether that second fault is delivered as
    /// itself or becomes a double fault follows the double fault rule.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "Normally, when the processor detects an exception while trying to call the handler for a prior exception,
    /// the two exceptions can be handled serially. If, however, the processor cannot handle them serially, it
    /// signals the double-fault exception instead" and "When two benign exceptions or interrupts occur, or one
    /// benign and one contributory, the two events can be handled in succession. When two contributory events
    /// occur, they cannot be handled, and a double-fault exception is generated" (Intel 386 DX Microprocessor
    /// Programmer's Reference Manual, 1990, section 9.9.8, pages 9-15 and 9-16; Table 9-3 puts invalid TSS,
    /// segment not present, stack fault and general protection in the contributory class and invalid opcode in
    /// the benign class). "The processor always pushes an error code onto the stack of the double-fault handler;
    /// however, the error code is always 0" (page 9-16).
    /// </para>
    /// <para>
    /// When the handler is a task, calling the handler is the task switch, and the handler has not started while
    /// the selectors of its TSS are checked: "To an exception handler, the first instruction of the new task
    /// appears not to have executed" (section 7.5, step 5, page 7-9). So a fault of that check is found "while
    /// trying to call the handler for a prior exception" and the rule above holds for it. The manual has no
    /// sentence that names this very case; the tests pin the general rule.
    /// </para>
    /// <para>
    /// The 80286 (80286 and 80287 Programmer's Reference Manual, 1987, order number 210498-005, section 9.6.2,
    /// page 9-10): when the first fault is one of 0, 10, 11, 12 and 13, "exception 8 (Double Fault) occurs
    /// (e.g., a general protection fault in level 3 is followed by a not-present fault due to a segment
    /// not-present)", and the double fault does not occur for a new exception found "while trying to invoke
    /// handlers for the following exceptions: 1, 2, 3, 4, 5, 6, 7, 9, and 16". The same page: "A task gate must
    /// be used for the double fault handler to assure a proper task state to respond to the exception."
    /// </para>
    /// <para>
    /// The fixture: the first exception goes through a task gate to task B, whose TSS names a data segment as
    /// its code segment, which is an invalid-TSS fault with that selector, taken in task B. The handlers of the
    /// invalid-TSS fault and of the double fault are task gates to the good task C, as the manual asks: "To
    /// ensure a TSS is available to process the exception, the handler for an invalid-TSS exception must be a
    /// task called using a task gate" (section 9.9.10, page 9-17). Task B's own segment registers cannot be used
    /// after the failed check, so a handler that is a procedure would have no stack.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskGateExceptionSecondFaultTests
    {
        private const byte VectorInvalidOpcode = 6;
        private const byte VectorDoubleFault = 8;
        private const byte VectorInvalidTss = 10;
        private const byte VectorGeneralProtection = 13;
        private const ushort SelectorPastTheLdt = 0x0104;   // local bit set, index past the LDT limit of 0xFF

        private static Cpu8086 Arrange(CpuLevel level, byte firstVector, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            bool tss32 = level >= CpuLevel.Intel80386;
            SetTssField(bus, TssBaseB, tss32, TssField.Cs, SelData0);
            SeedGate(bus, IdtBase + (uint)firstVector * 8, 0, SelTssB, 0x85);
            SeedGate(bus, IdtBase + (uint)VectorInvalidTss * 8, 0, SelTssC, 0x85);
            SeedGate(bus, IdtBase + (uint)VectorDoubleFault * 8, 0, SelTssC, 0x85);
            return cpu;
        }

        // The word on top of task C's stack: the error code its handler was given. Into a 32-bit task it is
        // pushed as a doubleword, into a 16-bit task as a word.
        private static void AssertInTaskCWithErrorCode(Cpu8086 cpu, TestBus bus, CpuLevel level, ushort errorCode, string which)
        {
            bool tss32 = level >= CpuLevel.Intel80386;
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Shutdown, Is.False, "the processor shut down");
            Assert.That(s.TrSelector, Is.EqualTo(SelTssC), "TR names task C, the handler of " + which);
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(NewTaskSp - (tss32 ? 4 : 2))), "one error code on task C's stack");
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP), Is.EqualTo(errorCode), "the error code of " + which);
            Assert.That(ReadWord(bus, TssBaseC), Is.EqualTo(SelTssB), "task C's back link names task B, where the fault was taken");
            Assert.That(bus.Memory[GdtBase + SelTssB + 5] & 0x02, Is.EqualTo(0x02), "task B stays busy");
            Assert.That(ReadWord(bus, TssBaseB), Is.EqualTo(SelTssA), "task B's back link names the task that had the first exception");
        }

        // FIXTURE control: with a good code segment in task B the first exception reaches task B.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void A_general_protection_fault_through_a_task_gate_to_a_good_task_reaches_it(CpuLevel level)
        {
            Cpu8086 cpu = Arrange(level, VectorGeneralProtection, out TestBus bus);
            SetTssField(bus, TssBaseB, level >= CpuLevel.Intel80386, TssField.Cs, SelCode0);
            PlaceCode(cpu, bus, ring3: false, 0x8E, 0xD8, 0x90, 0x90, 0x90);    // MOV DS, AX
            cpu.Registers.AX = SelectorPastTheLdt;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB));
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp));
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP), Is.EqualTo(SelectorPastTheLdt),
                "the error code of the general protection fault, on task B's stack");
        }

        // Contributory, then contributory: a double fault with error code 0.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_general_protection_fault_whose_handler_task_has_a_bad_CS_becomes_a_double_fault(CpuLevel level)
        {
            Cpu8086 cpu = Arrange(level, VectorGeneralProtection, out TestBus bus);
            PlaceCode(cpu, bus, ring3: false, 0x8E, 0xD8, 0x90, 0x90, 0x90);    // MOV DS, AX
            cpu.Registers.AX = SelectorPastTheLdt;
            // The two handlers are told apart by the gate: only the double fault goes to task C here.
            SeedGate(bus, IdtBase + (uint)VectorInvalidTss * 8, TsHandler, SelCode0, 0x86);

            cpu.ExecuteOne();

            AssertInTaskCWithErrorCode(cpu, bus, level, 0, "the double fault");
        }

        // Benign, then contributory: the second fault is delivered as itself.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void An_invalid_opcode_whose_handler_task_has_a_bad_CS_is_followed_by_the_invalid_TSS_fault(CpuLevel level)
        {
            Cpu8086 cpu = Arrange(level, VectorInvalidOpcode, out TestBus bus);
            PlaceCode(cpu, bus, ring3: false, 0x0F, 0xFF, 0x90, 0x90, 0x90);    // no instruction has this code
            // Only the invalid-TSS fault goes to task C here; a double fault would shut the processor down.
            SeedGate(bus, IdtBase + (uint)VectorDoubleFault * 8, 0, 0, 0x00);

            cpu.ExecuteOne();

            AssertInTaskCWithErrorCode(cpu, bus, level, SelData0, "the invalid-TSS fault");
        }
    }
}
