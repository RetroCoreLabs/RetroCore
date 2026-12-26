//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// Debugger breakpoints on the x86: the CPU checks them at every instruction boundary
    /// (CpuBase.CheckBreakpointAndHaltIfHit, as the other cores do) and names the instruction
    /// by its linear address, the segment base plus EIP (80386 Programmer's Reference Manual
    /// 1986, section 12.2.1: the processor's own breakpoint registers hold linear addresses).
    /// </summary>
    [TestFixture]
    public class Cpu8086BreakpointTests
    {
        [Test]
        public void RealMode_BreakpointAtLinearCsIp_StopsBeforeTheInstruction()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0010;
            bus.Memory[0x10010] = 0x40;             // INC AX
            cpu.Registers.State.EAX = 0;
            cpu.Debugger = new SingleAddressDebuggerHost(0x10010);

            int cycles = cpu.ExecuteOne();

            Assert.That(cycles, Is.EqualTo(0), "a breakpoint hit retires nothing");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x0010u), "stopped in front of the instruction");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0u), "INC AX has not run");
        }

        [Test]
        public void RealMode_SameIpInAnotherSegment_DoesNotStop()
        {
            // The breakpoint names linear 0x20010; IP 0x0010 in segment 0x1000 is 0x10010.
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0010;
            bus.Memory[0x10010] = 0x40;             // INC AX
            cpu.Registers.State.EAX = 0;
            cpu.Debugger = new SingleAddressDebuggerHost(0x20010);

            cpu.ExecuteOne();

            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(1u));
        }

        [Test]
        public void ResumeFromBreakpoint_RunsTheInstructionUnderIt()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0010;
            bus.Memory[0x10010] = 0x40;             // INC AX
            cpu.Registers.State.EAX = 0;
            cpu.Debugger = new SingleAddressDebuggerHost(0x10010);

            cpu.ExecuteOne();                        // stops at the breakpoint
            cpu.ClearStopMode();                     // the debugger's continue
            cpu.ExecuteOne();

            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(1u), "the instruction under the breakpoint ran");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x0011u));
        }

        [Test]
        public void ProtectedMode_BreakpointAbove64K_StopsAtCsBasePlusEip()
        {
            // The case in BUGS.md: a breakpoint at 0x100140 while the Slackware kernel runs
            // flat 32-bit code. CS base 0, EIP 0x100140: the 16-bit IP alone is 0x0140.
            TestBus bus = new TestBus(0x200000);
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.Registers.State.CsBase = 0x00000000u;
            cpu.Registers.State.EIP = 0x00100140u;
            cpu.Debugger = new SingleAddressDebuggerHost(0x100140);

            int cycles = cpu.ExecuteOne();

            Assert.That(cycles, Is.EqualTo(0));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x00100140u));
        }

        /// <summary>A debugger with one breakpoint.</summary>
        private sealed class SingleAddressDebuggerHost : IDebuggerHost
        {
            private readonly uint _address;

            public SingleAddressDebuggerHost(uint address)
            {
                _address = address;
            }

            public bool HasBreakpoints => true;

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
