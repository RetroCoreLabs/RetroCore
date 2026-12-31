//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// What a client can ask the session to do with the machine when it joins and when it
    /// goes. Without a wish, joining leaves a running machine running and leaving lets it run on.
    /// </summary>
    [TestFixture]
    public class SessionLifeTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();
        private int _pauseRequests;

        [SetUp]
        public void SetUp()
        {
            _stops.Clear();
            _pauseRequests = 0;
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _session.PauseRequested += () => _pauseRequests++;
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

        private bool Running => _machine.MockCpu.StopMode == StopMode.NONE;

        private StoppedEventBody OnlyStop()
        {
            lock (_stops)
            {
                Assert.That(_stops, Has.Count.EqualTo(1));
                return _stops[0];
            }
        }

        private int Stops { get { lock (_stops) return _stops.Count; } }

        // ── joining ──────────────────────────────────────────────

        [Test]
        public void Attach_WithoutAWish_LeavesARunningMachineRunning()
        {
            _client.Attach();

            Assert.That(Running, Is.True);
            Assert.That(Stops, Is.EqualTo(0));
            Assert.That(_pauseRequests, Is.EqualTo(0));
        }

        [Test]
        public void Attach_WithStop_PausesARunningMachine_AndTellsTheClient()
        {
            _client.Attach(stop: true);

            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_pauseRequests, Is.EqualTo(1), "the host is told to stop feeding the machine");
            StoppedEventBody stop = OnlyStop();
            Assert.That(stop.Reason, Is.EqualTo(DapStopReason.Pause));
            Assert.That(stop.Description, Is.EqualTo("paused on attach"));
        }

        [Test]
        public void Attach_WithStopFalse_LeavesARunningMachineRunning()
        {
            _client.SendRequest(DapCommands.Attach, new { stop = false });

            Assert.That(Running, Is.True);
        }

        [Test]
        public void Attach_WithTheWishUnderTheNameOfLaunch_PausesToo()
        {
            _client.SendRequest(DapCommands.Attach, new { stopOnEntry = true });

            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        /// <summary>
        /// Joining a machine that stands still leaves it as it is, and the client is told that it stands. An editor
        /// that connects after the pause has not heard of it: it shows the machine as running, with no registers and
        /// no steps (seen with Visual Studio Code 1.151).
        /// </summary>
        /// <param name="stop">Whether the client asks for a pause.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Attach_ToAMachineThatStandsStill_TellsTheClient_AndChangesNothing(bool stop)
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "paused by a person");
            lock (_stops) _stops.Clear();
            int pauses = _pauseRequests;

            _client.Attach(stop: stop);

            Assert.That(OnlyStop().Reason, Is.EqualTo(DapStopReason.Pause));
            Assert.That(_pauseRequests, Is.EqualTo(pauses));
            Assert.That(_machine.MockCpu.LastStopReason, Is.EqualTo("paused by a person"));
        }

        [Test]
        public void Launch_WithoutStopOnEntry_LeavesARunningMachineRunning()
        {
            _client.Launch();

            Assert.That(Running, Is.True);
            Assert.That(Stops, Is.EqualTo(0));
        }

        [Test]
        public void Launch_WithStopOnEntry_PausesARunningMachine_AndSaysStoppedAtEntry()
        {
            _client.Launch(stopOnEntry: true);

            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_pauseRequests, Is.EqualTo(1));
            Assert.That(OnlyStop().Reason, Is.EqualTo(DapStopReason.Entry));
        }

        [Test]
        public void Launch_WithStopOnEntry_OnAMachineThatStandsStill_SaysStoppedAtEntryOnce()
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "paused by a person");
            lock (_stops) _stops.Clear();

            _client.Launch(stopOnEntry: true);

            Assert.That(OnlyStop().Reason, Is.EqualTo(DapStopReason.Entry));
            Assert.That(_machine.MockCpu.LastStopReason, Is.EqualTo("paused by a person"));
        }

        [Test]
        public void Launch_WithStopOnEntry_OnAMachineHeldForTheFirstClient_SaysStoppedAtEntryOnce()
        {
            MockMachine held = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.WaitForClient = true;
            session.Attach(held);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            int entries = 0;
            client.Stopped += body => { if (body.Reason == DapStopReason.Entry) entries++; };

            client.Launch(stopOnEntry: true);

            Assert.That(entries, Is.EqualTo(1));
        }

        /// <summary>
        /// A machine that was held for its first client and then set running by its user does not stand at entry:
        /// the client is told nothing untrue, and its own wish for a pause is carried out.
        /// </summary>
        /// <param name="stop">Whether the client asks for a pause.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Attach_ToAMachineThatWasHeld_AndRunsSince(bool stop)
        {
            MockMachine held = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.WaitForClient = true;
            session.Attach(held);
            session.Continue();
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            List<string> stops = new List<string>();
            client.Stopped += body => stops.Add(body.Description ?? string.Empty);

            client.Attach(stop: stop);

            Assert.That(held.MockCpu.StopMode, Is.EqualTo(stop ? StopMode.PAUSED : StopMode.NONE));
            Assert.That(stops, Is.EqualTo(stop ? new[] { "paused on attach" } : System.Array.Empty<string>()));
        }

        // ── leaving ──────────────────────────────────────────────

        [Test]
        public void Disconnect_WithoutAWish_LetsAPausedMachineRunOn()
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "user pause");

            _client.Disconnect();

            Assert.That(Running, Is.True);
        }

        [Test]
        public void Disconnect_AskingToEndTheMachine_LeavesAPausedMachinePaused()
        {
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "user pause");

            _client.Disconnect(terminateDebuggee: true);

            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_machine.MockCpu.LastStopReason, Is.EqualTo("user pause"));
        }

        [Test]
        public void Disconnect_AskingToLeaveItSuspended_PausesARunningMachine()
        {
            _client.Disconnect(suspendDebuggee: true);

            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_machine.MockCpu.LastStopReason, Is.EqualTo("stopped on disconnect"));
            Assert.That(_pauseRequests, Is.EqualTo(1));
        }

        // What the Debug Adapter Protocol says about disconnect without a wish: end what a launch
        // started, leave running what was attached to.
        [TestCase(DapCommands.Launch, null, null, false)]
        [TestCase(DapCommands.Attach, null, null, true)]
        [TestCase(DapCommands.Launch, false, null, true)]
        [TestCase(DapCommands.Launch, null, true, true)]
        public void Disconnect_WithoutAWish_GoesByHowTheSessionBegan(string began, bool? terminate, bool? restart, bool runsOn)
        {
            Assert.That(_client.SendRequest(began, new { }).Success, Is.True);

            _client.SendRequest(DapCommands.Disconnect, new DisconnectRequest { TerminateDebuggee = terminate, Restart = restart });

            Assert.That(Running, Is.EqualTo(runsOn));
        }

        [Test]
        public void Terminate_StopsTheMachine_AndTellsTheClients()
        {
            using System.Threading.ManualResetEventSlim told = new System.Threading.ManualResetEventSlim(false);
            _client.Terminated += _ => told.Set();

            Assert.That(_client.SendRequest(DapCommands.Terminate, new { }).Success, Is.True);

            Assert.That(told.Wait(2000), Is.True);
            Assert.That(_machine.MockCpu.LastStopReason, Is.EqualTo("terminated"));
            Assert.That(_pauseRequests, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Restart_StopsAtEntryOnlyWhenTheClientsSettingsSaySo(bool stopOnEntry)
        {
            _client.SendRequest(DapCommands.Restart, new { arguments = new { stopOnEntry } });

            Assert.That(Running, Is.EqualTo(!stopOnEntry));
        }

        [Test]
        public void Disconnect_AskingToEndTheMachine_PausesARunningMachine()
        {
            _client.Disconnect(terminateDebuggee: true);

            Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }
    }
}
