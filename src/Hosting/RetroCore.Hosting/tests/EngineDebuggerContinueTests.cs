//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The engine runs a machine again after the debugger's continue from a breakpoint stop.
    /// </summary>
    /// <remarks>
    /// The engine never runs a Halted machine (it needs a reset). A breakpoint stop now marks the
    /// machine Paused (MachineBase.EnterStoppedByCpu); until 2026-11-10 the run loops marked it
    /// Halted and the CPU stood at the breakpoint for good after continue, while the debugger
    /// said it was running. The fake machine below ends its run the way the real run loops do.
    /// </remarks>
    [TestFixture]
    public class EngineDebuggerContinueTests
    {
        [Test]
        public void ContinueAfterABreakpointStop_TheEngineRunsTheMachineAgain()
        {
            using EmulationEngine engine = new EmulationEngine();
            StoppingMachine machine = new StoppingMachine();
            engine.AttachMachine(machine);
            engine.Start();
            try
            {
                machine.BreakOnNextRun = true;
                Assert.That(WaitFor(() => machine.RunState == MachineRunState.Paused), Is.True,
                    "the breakpoint stop must leave the machine Paused");
                long before = machine.Cpu.TotalCycles;

                // The debugger's continue (DapDebugSession.Continue): clear the CPU's stop mode
                // and turn the host's auto-run back on.
                machine.Cpu.ClearStopMode();
                engine.SetAutoRun(true);

                Assert.That(WaitFor(() => machine.Cpu.TotalCycles > before), Is.True,
                    "after continue the engine must run the machine again");
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void ABreakpointStop_WithNoDebuggerPanel_ParksTheEngine_AndIsReportedOnce()
        {
            using EmulationEngine engine = new EmulationEngine();
            StoppingMachine machine = new StoppingMachine();
            int pausedReports = 0;
            machine.OnRunStateChanged += (prev, next, reason) =>
            {
                if (next == MachineRunState.Paused) Interlocked.Increment(ref pausedReports);
            };
            engine.AttachMachine(machine);
            engine.Start();
            try
            {
                machine.BreakOnNextRun = true;
                Assert.That(WaitFor(() => !engine.AutoRun), Is.True, "the engine must stop running the machine");
                Assert.That(Volatile.Read(ref pausedReports), Is.EqualTo(1));
            }
            finally
            {
                engine.Stop();
            }
        }

        // Polls condition until it holds or 2 s pass.
        private static bool WaitFor(System.Func<bool> condition)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2000)
            {
                if (condition()) return true;
                Thread.Sleep(5);
            }
            return condition();
        }

        /// <summary>
        /// A machine that retires instructions, and on request stops on a breakpoint the way the
        /// real run loops do: the CPU enters the PAUSED stop mode and the run ends through
        /// <see cref="MachineBase.EnterStoppedByCpu"/>.
        /// </summary>
        private sealed class StoppingMachine : MachineBase
        {
            private readonly StoppingCpu _cpu;

            public StoppingMachine() : this(new Fakes.NullBus())
            {
            }

            private StoppingMachine(ISystemBus bus) : this(bus, new StoppingCpu(bus))
            {
            }

            private StoppingMachine(ISystemBus bus, StoppingCpu cpu) : base(bus, cpu)
            {
                _cpu = cpu;
                CpuClockHz = 1_000_000;
            }

            public volatile bool BreakOnNextRun;

            public override long Run(int maxInstructions)
            {
                EnterRunning();
                if (BreakOnNextRun)
                {
                    BreakOnNextRun = false;
                    _cpu.EnterStopMode(StopMode.PAUSED, "breakpoint");
                }
                if (_cpu.StopMode != StopMode.NONE)
                {
                    EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                    return 0;
                }
                _cpu.Retire(maxInstructions);
                return maxInstructions;
            }

            public override void Reset()
            {
            }
        }

        private sealed class StoppingCpu : CpuBase
        {
            public StoppingCpu(ISystemBus bus) : base(bus)
            {
            }

            public void Retire(long cycles)
            {
                TotalCycles += cycles;
            }
        }
    }
}
