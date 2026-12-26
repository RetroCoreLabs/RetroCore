//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// The debugger's register list carries the x86 system registers: the control registers,
    /// the descriptor-table registers, the task register, the debug registers and the hidden
    /// base and limit of each segment register.
    /// </summary>
    /// <remarks>
    /// Without them a protected-mode address such as 040F:1A58 (an LDT selector and an
    /// offset, as Windows 3.11 reports a fault) cannot be turned into a memory address from
    /// the debugger: the LDT's base and the GDT's base are needed. On 2026-11-09 cpu.reg CR0,
    /// GDTR and LDTR all answered "Cannot evaluate".
    /// </remarks>
    [TestFixture]
    public class SystemRegistersDebuggerTests
    {
        [Test]
        public void RegisterList_CarriesTheSystemRegistersWithTheirLiveValues()
        {
            var cpu = new Cpu8086(new TestBus(), CpuLevel.Intel80486);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CR0 = 0x80000011;
            s.CR2 = 0x80400000;
            s.CR3 = 0x00123000;
            s.GdtrBase = 0x00012340;
            s.GdtrLimit = 0x03FF;
            s.IdtrBase = 0x00045670;
            s.IdtrLimit = 0x07FF;
            s.LdtrSelector = 0x0048;
            s.LdtrBase = 0x00089AB0;
            s.LdtrLimit = 0x1FFF;
            s.TrSelector = 0x0050;
            s.TrBase = 0x000CDEF0;
            s.TrLimit = 0x0067;
            s.DR7 = 0x00000400;
            s.DsBase = 0x00360D20;
            s.DsLimit = 0x0000FFFF;

            RegisterInfo info = cpu.Registers.GetRegisterInfo();

            AssertRegister(info, "CR0", 0x80000011);
            AssertRegister(info, "CR2", 0x80400000);
            AssertRegister(info, "CR3", 0x00123000);
            AssertRegister(info, "GDTR_BASE", 0x00012340);
            AssertRegister(info, "GDTR_LIMIT", 0x03FF);
            AssertRegister(info, "IDTR_BASE", 0x00045670);
            AssertRegister(info, "IDTR_LIMIT", 0x07FF);
            AssertRegister(info, "LDTR", 0x0048);
            AssertRegister(info, "LDTR_BASE", 0x00089AB0);
            AssertRegister(info, "LDTR_LIMIT", 0x1FFF);
            AssertRegister(info, "TR", 0x0050);
            AssertRegister(info, "TR_BASE", 0x000CDEF0);
            AssertRegister(info, "TR_LIMIT", 0x0067);
            AssertRegister(info, "DR7", 0x00000400);
            AssertRegister(info, "DS_BASE", 0x00360D20);
            AssertRegister(info, "DS_LIMIT", 0x0000FFFF);
        }

        private static void AssertRegister(RegisterInfo info, string name, ulong expected)
        {
            RegisterDetail? detail = info.GetRegisterByName(name);
            Assert.That(detail, Is.Not.Null, name + " is in the debugger's register list");
            Assert.That(detail!.registerValue, Is.EqualTo(expected), name + " value");
        }
    }
}
