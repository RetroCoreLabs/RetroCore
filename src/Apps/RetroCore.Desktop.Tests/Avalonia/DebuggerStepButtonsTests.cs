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
using RetroCore.Machines.Generic8080;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The debugger window's three step buttons on a running engine: over a subroutine, into it and
    /// out of it.
    /// </summary>
    [TestFixture]
    public class DebuggerStepButtonsTests
    {
        private const uint Call = 0x0003;
        private const uint AfterCall = 0x0006;
        private const uint Subroutine = 0x0010;

        private EmulationEngine _engine = null!;
        private Generic8080Machine _machine = null!;
        private DapSession _dap = null!;

        [SetUp]
        public void Start()
        {
            _machine = new Generic8080Machine();
            byte[] program =
            {
                0x31, 0x00, 0x80,               // LXI SP,8000h
                0xCD, 0x10, 0x00,               // CALL sub
                0xC3, 0x03, 0x00,               // JMP back to the CALL
                0, 0, 0, 0, 0, 0, 0,
                0x04,                           // sub: INR B
                0xC9,                           // RET
            };
            for (uint i = 0; i < program.Length; i++) _machine.Bus.WriteMemory(i, program[i]);
            _machine.Cpu.CpuRegisters!.PC = 0;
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
