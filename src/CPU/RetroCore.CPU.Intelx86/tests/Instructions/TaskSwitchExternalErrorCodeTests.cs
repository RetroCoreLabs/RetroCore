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
    /// The EXT bit (bit 0) of the error code of a fault found by a task switch that an interrupt from outside
    /// asked for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Intel 386 DX Microprocessor Programmer's Reference Manual (1990), section 9.8 (page 9-12): "instead of an
    /// RPL field, the error code contains two one-bit fields: 1. The processor sets the EXT bit if an event
    /// external to the program caused the exception." Section 9.9.10 (page 9-17), on the invalid-TSS fault: "The
    /// EXT bit indicates whether the exception was caused by a condition outside the control of the program
    /// (e.g., if an external interrupt using a task gate attempted a task switch to an invalid TSS)." The 80286
    /// manual of 1987 (210498-005), INT, page B-50: "EXT is 1 if an external event (i.e., a single step, an
    /// external interrupt, an MF exception, or an MP exception) caused the interrupt; 0 if not (i.e., an INT
    /// instruction or other exceptions)."
    /// </para>
    /// <para>
    /// The tests cover the interrupt from outside (bit set) and INT n (bit clear). A processor exception that
    /// goes through a task gate is not tested here.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchExternalErrorCodeTests
    {
        // What is wrong with the TSS behind the task gate.
        public enum Refused
        {
            NotPresent,
            Busy,
            LimitTooSmall,
        }

        private static ushort Arrange(CpuLevel level, TestBus bus, Refused refused)
        {
            byte access = AvailableTss(level, 0);
            uint limit = TssLimit(level);
            ushort handler;
            switch (refused)
            {
                case Refused.NotPresent:
                    access &= 0x7F;
                    handler = NpHandler;
                    break;
                case Refused.Busy:
                    access |= 0x02;
                    handler = GpHandler;
                    break;
                default:
                    limit--;
                    handler = TsHandler;
                    break;
            }
            SeedSeg(bus, GdtBase + SelFree1, limit, TssBaseB, access);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelFree1, 0x85);
            return handler;
        }

        [TestCase(CpuLevel.Intel80286, Refused.NotPresent)]
        [TestCase(CpuLevel.Intel80286, Refused.Busy)]
        [TestCase(CpuLevel.Intel80286, Refused.LimitTooSmall)]
        [TestCase(CpuLevel.Intel80386, Refused.NotPresent)]
        [TestCase(CpuLevel.Intel80386, Refused.Busy)]
        [TestCase(CpuLevel.Intel80386, Refused.LimitTooSmall)]
        [TestCase(CpuLevel.Intel80486, Refused.NotPresent)]
        public void An_interrupt_from_outside_to_a_refused_TSS_has_the_EXT_bit_in_the_error_code(CpuLevel level, Refused refused)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            ushort handler = Arrange(level, bus, refused);
            PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseExternalInterrupt(ref cpu.Registers.State, IntFree);

            AssertFault(cpu, bus, handler, SelFree1 | 1);
        }

        // The same through INT n: the program asked for it, so the bit is clear.
        [TestCase(CpuLevel.Intel80286, Refused.NotPresent)]
        [TestCase(CpuLevel.Intel80386, Refused.Busy)]
        [TestCase(CpuLevel.Intel80386, Refused.LimitTooSmall)]
        public void INT_n_to_a_refused_TSS_has_the_EXT_bit_clear(CpuLevel level, Refused refused)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            ushort handler = Arrange(level, bus, refused);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, handler, SelFree1);
        }

        // A fault found after the new state is loaded: the new task (level 3) has a DS selector past the end of
        // the GDT. The fault is taken in the new task and its error code has the EXT bit too.
        [TestCase(CpuLevel.Intel80286, GpHandler)]
        [TestCase(CpuLevel.Intel80386, TsHandler)]
        public void An_interrupt_from_outside_to_a_task_with_a_bad_DS_has_the_EXT_bit_in_the_error_code(CpuLevel level, ushort handler)
        {
            const ushort pastGdt = 0x0068;
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bool tss32 = level >= CpuLevel.Intel80386;
            MakeRing3Task(bus, TssBaseB, tss32);
            SetTssField(bus, TssBaseB, tss32, TssField.Ds, pastGdt | 3);
            cpu.Registers.State.GdtrLimit = 0x0067;
            PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseExternalInterrupt(ref cpu.Registers.State, IntGateDpl0);

            AssertFaultInNewTask(cpu, bus, handler, pastGdt | 1, SelTssB, SelCode3 | 3);
        }
    }
}
