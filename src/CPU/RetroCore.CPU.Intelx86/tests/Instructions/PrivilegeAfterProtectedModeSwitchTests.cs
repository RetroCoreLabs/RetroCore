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
    /// The current privilege level between the write that sets CR0.PE and the far jump that
    /// loads a protected-mode CS.
    /// </summary>
    /// <remarks>
    /// <para>The CPL is held in the processor. Setting PE does not change it, so the program
    /// is still at privilege 0 until CS is reloaded; the low two bits of a real-mode CS value
    /// are part of a paragraph number, not a privilege level. Privileged instructions such as
    /// LLDT must therefore run in that gap even when CS happens to end in binary 11.</para>
    /// <para>Found 2026-11-02 on IBM PC Xenix 2.00: LMSW, then LLDT 0 with CS = 0DCF, then the
    /// far jump. The LLDT took a general protection fault and the kernel panicked.</para>
    /// </remarks>
    [TestFixture]
    public class PrivilegeAfterProtectedModeSwitchTests
    {
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void Lldt_right_after_lmsw_runs_at_privilege_0_with_a_real_mode_cs_ending_in_3(CpuLevel level)
        {
            // MOV AX,1 / LMSW AX / SUB AX,AX / LLDT AX
            byte[] code = { 0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, 0x2B, 0xC0, 0x0F, 0x00, 0xD0 };
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1003;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1003);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[0x10030 + i] = code[i];
            }

            for (int i = 0; i < 4; i++)
            {
                cpu.ExecuteOne();
            }

            Assert.That(cpu.Registers.State.CR0 & 1u, Is.EqualTo(1u), "LMSW set PE");
            Assert.That(cpu.Registers.State.Shutdown, Is.False, "no fault was raised");
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x1003), "still in the same code segment");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x000B), "all four instructions ran");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo((ushort)0));
        }
    }
}
