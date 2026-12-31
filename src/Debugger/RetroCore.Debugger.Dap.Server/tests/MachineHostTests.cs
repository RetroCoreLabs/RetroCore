//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;

namespace RetroCore.Debugger.Dap.Server.Tests
{
    /// <summary>
    /// The session and the program that runs the machine, when that program has only
    /// <see cref="IDapMachineHost"/>: a stop holds the machine, and a step or a continue lets it run.
    /// </summary>
    [TestFixture]
    public class MachineHostTests
    {
        private sealed class Host : IDapMachineHost
        {
            private bool _inside;
            public int Turns;
            public bool IsRunning { get; private set; } = true;
            public void SetRunning(bool run) => IsRunning = run;

            public void RunBetweenSlices(DapMachineWork work)
            {
                if (!_inside) Turns++;
                bool before = _inside;
                _inside = true;
                try { work(); }
                finally { _inside = before; }
            }
        }

        private MockMachine _machine = null!;
        private Host _host = null!;
        private DapDebugSession _session = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockMachine.Create();
            _host = new Host();
            _session = new DapDebugSession { MachineHost = _host };
            _session.Attach(_machine);
        }

        [TearDown]
        public void TearDown() => _session.Dispose();

        [Test]
        public void ABreakpointStop_HoldsTheMachine_AndContinueLetsItRun()
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "break point");
            Assert.That(_host.IsRunning, Is.False, "the stop ends one slice only: the next one must not come");

            _session.Continue();
            Assert.That(_host.IsRunning, Is.True);
        }

        [Test]
        public void AStepOut_LetsTheMachineRun_AndItsEndHoldsIt()
        {
            _machine.MockCpu.CallStack!.OnCall(0x100, 0x200, 0x103);
            _session.Pause();
            Assert.That(_host.IsRunning, Is.False);

            Assert.That(_session.StepOut(out string? refusal), Is.True, refusal);
            Assert.That(_host.IsRunning, Is.True, "the subroutine must run to its end");

            _machine.MockCpu.CallStack!.OnReturn(0x103);
            Assert.That(_session.ShouldBreak(0x103), Is.True);
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "break point");
            Assert.That(_host.IsRunning, Is.False);
        }

        [Test]
        public void AStep_WhileTheMachineRuns_IsRefused_AndItRunsOn()
        {
            Assert.That(_session.StepIn(out string? refusal), Is.False);
            Assert.That(refusal, Does.Contain("running"));
            Assert.That(_host.IsRunning, Is.True);
        }

        [Test]
        public void EveryCallFromOutside_TakesATurnBetweenTwoSlices()
        {
            int before = _host.Turns;
            _session.Pause();
            _session.Continue();
            Assert.That(_host.Turns, Is.EqualTo(before + 2));
        }
    }
}
