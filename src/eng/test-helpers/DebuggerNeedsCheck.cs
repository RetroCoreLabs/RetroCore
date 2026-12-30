//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for a CPU without a machine that LogicalDataBreakpointCheck.cs can run. A test project takes it in with
// a Compile line in its project file.

#nullable enable

using System.Text;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.Testing
{
    /// <summary>
    /// Runs one instruction.
    /// </summary>
    /// <returns>
    /// What it took, 0 when nothing ran.
    /// </returns>
    internal delegate int StepHandler();

    /// <summary>
    /// Checks that a CPU obeys a breakpoint, a register watch, a trace and the wish for the recent addresses from the
    /// next instruction on, when they come while it runs with an idle debugger, and that it asks nothing before.
    /// </summary>
    internal static class DebuggerNeedsCheck
    {
        /// <summary>
        /// Runs the program and lets each need come and go.
        /// </summary>
        /// <param name="cpu">
        /// The CPU, at the first of 20 instructions that follow each other and do nothing.
        /// </param>
        /// <param name="step">
        /// Runs one instruction of it.
        /// </param>
        public static void ObeyedFromTheNextInstruction(CpuBase cpu, StepHandler step)
        {
            Host host = new Host();
            cpu.Debugger = host;
            uint[] recent = new uint[CpuBase.PcHistoryCapacity];
            step();
            step();
            Assert.That(host.Asked, Is.Zero, "asked with no breakpoint set");
            Assert.That(cpu.CopyRecentPcs(recent), Is.Zero, "addresses nobody wants");

            uint here = cpu.BreakpointAddress;
            host.At = here;
            cpu.DebuggerNeedsChanged();
            Assert.That(step(), Is.Zero, "a breakpoint on the next instruction");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(here));

            // Taken away while the CPU stands at it, and set there again after it has gone on.
            host.At = null;
            cpu.DebuggerNeedsChanged();
            cpu.ClearStopMode();
            Assert.That(step(), Is.Not.Zero, "goes on");
            Assert.That(cpu.BreakpointAddress, Is.Not.EqualTo(here));
            int asked = host.Asked;
            step();
            Assert.That(host.Asked, Is.EqualTo(asked), "asked with the breakpoint gone");

            cpu.ArmRegisterWatch(new RegisterWatch { RegisterName = "PC", Mode = RegisterWatchMode.AnyChange, Read = regs => regs.PC });
            for (int i = 0; i < 2 && cpu.StopMode == StopMode.NONE; i++) step();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "a register watch");
            cpu.ClearRegisterWatches();
            cpu.ClearStopMode();
            step();

            FirstTraced tracer = new FirstTraced();
            here = cpu.CpuRegisters!.PC;
            cpu.Tracer = tracer;
            cpu.TracingEnabled = true;
            step();
            Assert.That(tracer.Address, Is.EqualTo(here), "a trace");
            cpu.TracingEnabled = false;
            int lines = tracer.Calls;
            step();
            Assert.That(tracer.Calls, Is.EqualTo(lines), "the trace switched off");

            cpu.ClearRecentPcs();
            host.WantsRecentAddresses = true;
            cpu.DebuggerNeedsChanged();
            here = cpu.BreakpointAddress;
            step();
            Assert.That(cpu.CopyRecentPcs(recent), Is.EqualTo(1), "the recent addresses");
            Assert.That(recent[0], Is.EqualTo(here));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        // A debugger that is there from the start and wants nothing until the test says so.
        private sealed class Host : IDebuggerHost
        {
            public uint? At { get; set; }

            public int Asked { get; private set; }

            public bool HasBreakpoints => At != null;

            public bool WantsRecentAddresses { get; set; }

            public bool ShouldBreak(uint pc)
            {
                Asked++;
                return pc == At;
            }

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }

        private sealed class FirstTraced : ICpuTracer
        {
            public uint? Address { get; private set; }

            public int Calls { get; private set; }

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                Address ??= evt.Pc;
                Calls++;
            }
        }
    }
}
