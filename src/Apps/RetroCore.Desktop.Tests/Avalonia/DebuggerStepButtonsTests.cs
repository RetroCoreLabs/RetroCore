//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.Diagnostics;
using System.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Hosting;
using RetroCore.Machines.Generic6502;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The debugger window's three step buttons on a running engine: over a subroutine, into it and
    /// out of it.
    /// </summary>
    [TestFixture]
    public class DebuggerStepButtonsTests
    {
        private const uint Call = 0xF003;
        private const uint AfterCall = 0xF006;
        private const uint Subroutine = 0xF010;

        private EmulationEngine _engine = null!;
        private Generic6502Machine _machine = null!;
        private DapSession _dap = null!;

        [SetUp]
        public void Start()
        {
            _machine = new Generic6502Machine();
            _machine.MountProgram(new byte[]
            {
                0xA2, 0xFF, 0x9A,               // LDX #$FF ; TXS
                0x20, 0x10, 0xF0,               // JSR sub
                0x4C, 0x03, 0xF0,               // JMP back to the JSR
                0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA,
                0xE8,                           // sub: INX
                0x60,                           // RTS
            }, 0xF000);
            _engine = new EmulationEngine();
            _engine.AttachMachine(_machine);
            _engine.SetAutoRun(false);
            _dap = new DapSession(_engine);
            _engine.Start();
        }

        [TearDown]
        public void Stop()
        {
            _dap.Shutdown();
            _engine.Dispose();
        }

        private uint WaitUntilItStands()
        {
            long start = Stopwatch.GetTimestamp();
            while (_engine.AutoRun)
            {
                Assert.That(Stopwatch.GetElapsedTime(start).TotalSeconds, Is.LessThan(20), "the step did not end");
                Thread.Yield();
            }
            uint pc = 0;
            _engine.Invoke(() => pc = _machine.Cpu.BreakpointAddress);
            return pc;
        }

        [AvaloniaTest]
        public void Over_In_AndOut_EachDoTheirOwnStep()
        {
            _dap.StepIn();
            _dap.StepIn();
            Assert.That(WaitUntilItStands(), Is.EqualTo(Call));

            _dap.StepOver();
            Assert.That(WaitUntilItStands(), Is.EqualTo(AfterCall), "the subroutine has run");

            _dap.StepIn();
            _dap.StepIn();
            Assert.That(WaitUntilItStands(), Is.EqualTo(Subroutine));

            _dap.StepOut();
            Assert.That(WaitUntilItStands(), Is.EqualTo(AfterCall));
            Assert.That(_dap.StepMessage, Is.Empty);
        }

        [AvaloniaTest]
        public void Out_WithNoSubroutine_SaysWhy_AndMovesNothing()
        {
            uint before = WaitUntilItStands();
            _dap.StepOut();

            Assert.That(_dap.StepMessage, Does.Contain("No call is known"));
            Assert.That(WaitUntilItStands(), Is.EqualTo(before));

            _dap.StepIn();
            Assert.That(_dap.StepMessage, Is.Empty, "a step that was made takes the message away");
        }

        /// <summary>
        /// A step off a break point leaves it as it was, with its number.
        /// </summary>
        [AvaloniaTest]
        public void AStepOffABreakpoint_KeepsIt()
        {
            DapDebugSession session = _engine.Debug.Session!;
            uint pc = WaitUntilItStands();
            session.Breakpoints.Add(pc);
            int id = session.Breakpoints.GetId(pc);

            _dap.StepIn();

            Assert.That(WaitUntilItStands(), Is.Not.EqualTo(pc));
            Assert.That(session.Breakpoints.GetId(pc), Is.EqualTo(id));
        }
    }
}
