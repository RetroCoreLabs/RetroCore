//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// "launch" with a program file: the file is handed to the machine
    /// (<see cref="IProgramLoadable"/>), which loads it its own way. The launch is refused when
    /// the machine cannot take a program file or says no to this one.
    /// </summary>
    [TestFixture]
    public class LaunchProgramTests
    {
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();

        private void Connect(MachineBase machine)
        {
            _stops.Clear();
            _session = new DapDebugSession();
            _session.Attach(machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _client.Stopped += body => { lock (_stops) _stops.Add(body); };
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private DapResponse Launch(string? program, bool stopOnEntry = false)
        {
            return _client.SendRequest(DapCommands.Launch, new LaunchRequest { Program = program, StopOnEntry = stopOnEntry });
        }

        [Test]
        public void Launch_WithAProgram_HandsTheFileToTheMachine_AndAsksForItToBeStarted()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);

            DapResponse answer = Launch("some/folder/test.bin");

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.Paths, Is.EqualTo(new[] { "some/folder/test.bin" }));
            Assert.That(machine.AutoRuns, Is.EqualTo(new[] { true }));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void Launch_WithAProgramAndStopOnEntry_LoadsWithoutStartingIt_AndStopsAtEntry()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);

            DapResponse answer = Launch("test.bin", stopOnEntry: true);

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.AutoRuns, Is.EqualTo(new[] { false }));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            lock (_stops)
            {
                Assert.That(_stops, Has.Count.EqualTo(1));
                Assert.That(_stops[0].Reason, Is.EqualTo(DapStopReason.Entry));
            }
        }

        [Test]
        public void Launch_WithAProgram_OnAPausedMachine_LetsItRun()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);
            _session.Pause();

            DapResponse answer = Launch("test.bin");

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE), "the loaded program is started");
        }

        [Test]
        public void Launch_WithoutAProgram_OnAPausedMachine_LeavesItPaused_AndLoadsNothing()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);
            _session.Pause();

            DapResponse answer = Launch(null);

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.Paths, Is.Empty);
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void Launch_WithAProgramTheMachineRefuses_IsRefused_WithTheFileName()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            machine.Accepts = false;
            Connect(machine);

            DapResponse answer = Launch("missing.bin", stopOnEntry: true);

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Is.EqualTo("Failed to load program: missing.bin"));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE), "a refused launch changes nothing");
            lock (_stops) Assert.That(_stops, Is.Empty);
        }

        [Test]
        public void Launch_WithAProgram_OnAMachineThatCannotTakeOne_IsRefused()
        {
            MockMachine machine = MockMachine.Create();
            Connect(machine);

            DapResponse answer = Launch("test.bin");

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Is.EqualTo("This machine cannot load a program file: test.bin"));
        }
    }
}
