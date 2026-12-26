//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Perf
{
    /// <summary>
    /// Speed of the x86 with a debugger attached (the RetroCore app always has one while its
    /// debugger is connected): each instruction then goes through the shared breakpoint check
    /// (<c>CpuBase.CheckBreakpointAndHaltIfHit</c>), which also records the address in the
    /// recent-instruction history the disassembly view reads. Prints the median of five runs;
    /// compare the number before and after a change to that check. Writes no history file.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class Cpu8086DebuggerAttachedPerfTests
    {
        private const int InstructionCount = 10_000_000;
        private const int Rounds = 5;

        [Test]
        public void NopLoop_WithDebuggerAttached_PrintsMedianSpeed() => Run(true, false);

        /// <summary>A debugger and a call-stack tracker attached, as a DAP session has: every instruction is also decoded to see whether it is a call.</summary>
        [Test]
        public void NopLoop_WithDebuggerAndCallStack_PrintsMedianSpeed() => Run(true, true);

        /// <summary>The same loop with no debugger attached: the history is not recorded at all.</summary>
        [Test]
        public void NopLoop_WithoutDebugger_PrintsMedianSpeed() => Run(false, false);

        private static void Run(bool attach, bool callStack)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;
            for (int i = 0; i < 0x10000; i++) bus.Memory[i] = 0x90;
            if (attach) cpu.Debugger = new NeverBreakHost();
            if (callStack) cpu.CallStack = new NullTracker();

            for (int i = 0; i < 500_000; i++) cpu.ExecuteOne();

            double[] ips = new double[Rounds];
            for (int r = 0; r < Rounds; r++)
            {
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < InstructionCount; i++) cpu.ExecuteOne();
                sw.Stop();
                ips[r] = InstructionCount / sw.Elapsed.TotalSeconds;
            }
            Array.Sort(ips);
            TestContext.Out.WriteLine($"Cpu8086 NOP loop, debugger {(attach ? "attached" : "none")}{(callStack ? " + call stack" : "")}: median {ips[Rounds / 2]:N0} instr/sec (min {ips[0]:N0}, max {ips[Rounds - 1]:N0})");
            Assert.That(ips[Rounds / 2], Is.GreaterThan(1_000_000.0));
        }

        /// <summary>A call-stack tracker that keeps nothing.</summary>
        private sealed class NullTracker : ICallStackTracker
        {
            public int Depth => 0;
            public void OnCall(uint callerPc, uint targetPc, uint returnPc) { }
            public void OnReturn(uint toPc) { }
            public void Clear() { }
            public System.Collections.Generic.IReadOnlyList<uint> GetFrames() => System.Array.Empty<uint>();
            public uint? GetStepOutTarget() => null;
        }

        /// <summary>A debugger host that never stops the CPU.</summary>
        private sealed class NeverBreakHost : IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }
    }
}
