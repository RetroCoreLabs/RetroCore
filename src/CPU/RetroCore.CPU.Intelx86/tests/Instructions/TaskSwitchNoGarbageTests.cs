//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using static RetroCore.CPU.Intelx86.Tests.Instructions.TaskSwitchBench;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// A task switch that succeeds allocates no memory. A system that switches tasks on every timer tick would
    /// otherwise feed the garbage collector while the machine runs, which the house rule for the code that runs
    /// instructions forbids. Until this test was written each switch allocated an array of eight bytes for the
    /// descriptor it read.
    /// </summary>
    [TestFixture]
    public class TaskSwitchNoGarbageTests
    {
        // The first switch of a process pays for the one-time work of the runtime; the second one is measured.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void A_far_JMP_or_CALL_to_a_TSS_allocates_nothing(CpuLevel level, bool call)
        {
            Cpu8086 warmUp = MakeCpu(level, out TestBus warmUpBus);
            PlaceFar(warmUp, warmUpBus, ring3: false, call, SelTssB);
            warmUp.ExecuteOne();
            AssertSwitched(warmUp, SelTssB, nested: call);

            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, SelTssB);

            long before = GC.GetAllocatedBytesForCurrentThread();
            cpu.ExecuteOne();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            AssertSwitched(cpu, SelTssB, nested: call);
            Assert.That(allocated, Is.EqualTo(0), "bytes allocated by one task switch");
        }
    }
}
