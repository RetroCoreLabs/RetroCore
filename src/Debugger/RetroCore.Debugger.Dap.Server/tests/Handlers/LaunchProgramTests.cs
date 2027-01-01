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
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED), "its break points may still come");
            lock (_stops) Assert.That(_stops, Is.Empty, "that wait is no stop to a client");

            _client.SendRequest<object>(DapCommands.ConfigurationDone, null);

            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void ConfigurationDone_BeforeTheLaunch_LetsTheProgramStartAtOnce()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);
            _client.SendRequest<object>(DapCommands.ConfigurationDone, null);

            Launch("test.bin");

            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void ConfigurationDone_WithoutALaunch_LeavesAPausedMachinePaused()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);
            _session.Pause();

            _client.SendRequest<object>(DapCommands.ConfigurationDone, null);

            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void APause_WhileTheProgramWaits_IsToldAsAStop()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);
            Launch("test.bin");

            _session.Pause();
            _client.SendRequest<object>(DapCommands.ConfigurationDone, null);

            lock (_stops) Assert.That(_stops, Has.Count.EqualTo(1));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED), "the user paused it");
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
            _client.SendRequest<object>(DapCommands.ConfigurationDone, null);

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE), "the loaded program is started");
        }

        /// <summary>
        /// The second program of a client: the load resets the processor, which takes the pause away from it, and
        /// the host still has to be asked to let the machine run.
        /// </summary>
        [Test]
        public void Launch_OfASecondProgram_LetsAHeldMachineRun_WhenTheLoadResetsIt()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            machine.ResetsOnLoad = true;
            Connect(machine);
            int runs = 0;
            _session.RunRequested += () => runs++;
            _client.SendRequest<object>(DapCommands.ConfigurationDone, null);
            _session.Pause();

            DapResponse answer = Launch("second.bin");

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(runs, Is.EqualTo(1));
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

        /// <summary>
        /// An Intel HEX and a Motorola S-record file go into a machine that has no loader of its own.
        /// </summary>
        /// <param name="content">
        /// The file: bytes 12 34 at 1000 hex, start at 1001 hex.
        /// </param>
        [TestCase(":021000001234A8\n:0400000500001001E6\n:00000001FF\n")]
        [TestCase("S10510001234A4\nS9031001EB\n")]
        public void Launch_WithATextFormat_GoesIntoAnyMachine(string content)
        {
            MockMachine machine = MockMachine.Create();
            Connect(machine);

            DapResponse answer = LaunchFile(System.Text.Encoding.ASCII.GetBytes(content), null);

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.Bus.Peek(0x1000), Is.EqualTo(0x12));
            Assert.That(machine.Bus.Peek(0x1001), Is.EqualTo(0x34));
            Assert.That(machine.MockCpu.BreakpointAddress, Is.EqualTo(0x1001u));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        /// <summary>
        /// With "textStart" any file is plain bytes for that hexadecimal address, and starts there.
        /// </summary>
        [Test]
        public void Launch_WithTextStart_LoadsPlainBytesThere()
        {
            MockProgramMachine machine = MockProgramMachine.Create();
            Connect(machine);

            DapResponse answer = LaunchFile(new byte[] { 0x56, 0x78 }, "0x2000");

            Assert.That(answer.Success, Is.True, answer.Message);
            Assert.That(machine.Paths, Is.Empty, "the machine's own loader is not asked");
            Assert.That(machine.MockCpu.ReadByteForDebugger(0x2001), Is.EqualTo(0x78));
            Assert.That(machine.MockCpu.BreakpointAddress, Is.EqualTo(0x2000u));
        }

        [Test]
        public void Launch_WithATextStartThatIsNoAddress_IsRefused()
        {
            Connect(MockMachine.Create());

            DapResponse answer = LaunchFile(new byte[] { 0x56 }, "here");

            Assert.That(answer.Success, Is.False);
            Assert.That(answer.Message, Does.Contain("'textStart'").And.Contain("'here'"));
        }

        private DapResponse LaunchFile(byte[] content, string? textStart)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "launch-" + System.Guid.NewGuid().ToString("N") + ".bin");
            System.IO.File.WriteAllBytes(path, content);
            try
            {
                return _client.SendRequest(DapCommands.Launch, new LaunchRequest { Program = path, StopOnEntry = true, TextStart = textStart });
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }
    }
}
