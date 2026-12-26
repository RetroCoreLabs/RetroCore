//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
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

namespace RetroCore.Debugger.Dap.Server.Tests.PhaseAB
{
    /// <summary>
    /// End-to-end TCP test of the autostart scenario a real MCP / IDE would
    /// drive: <c>DapAutoStartHelper</c> binds the listener with
    /// <c>waitForClient=true</c>, a <see cref="DapClient"/> connects over a
    /// real loopback socket, the <c>launch</c> request triggers a
    /// <c>stopped/entry</c> event before any instruction executes, and
    /// <c>continue</c> raises <see cref="DapDebugSession.RunRequested"/> on
    /// the server so the host's auto-tick can re-open. This is the smoke
    /// test for the <c>retrocore-cli --dap --machine</c> flow — everything
    /// the IDE sees, end-to-end over TCP.
    /// </summary>
    [TestFixture]
    public class TcpAutoStartScenarioTests
    {
        [Test]
        public void AutoStartWithWaitForClient_ClientSeesStoppedEntryThenContinueResumes()
        {
            MockMachine machine = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();

            // Host plumbing: a host like retrocore-cli wires these to its
            // IMachineRunControl gate. We capture the calls so the test can
            // assert that the IDE's `continue` actually reaches the host's
            // run-control surface (the bug we'd ship if RunRequested wasn't
            // wired up).
            int runRequested = 0;
            int pauseRequested = 0;
            session.RunRequested += () => Interlocked.Increment(ref runRequested);
            session.PauseRequested += () => Interlocked.Increment(ref pauseRequested);

            // The exact call sequence retrocore-cli makes for `--dap --machine`:
            // 1) Session.Attach with WaitForClient already set → CPU paused.
            // 2) DapAutoStartHelper binds the TCP listener on an OS-assigned
            //    port (port 0 here for test isolation).
            session.WaitForClient = true;
            session.Attach(machine);
            DapAutoStartHelper.Start(session, port: 0, waitForClient: true);

            Assert.That(session.TcpPort, Is.GreaterThan(0), "listener must bind a real port");
            Assert.That((machine.Cpu.StopMode & StopMode.PAUSED) != 0, Is.True, "CPU must be paused at entry");
            Assert.That(pauseRequested, Is.EqualTo(1), "host run-control must have been told to pause");

            // Real DAP client over a real TCP socket — same code path an
            // MCP host or VS Code would take.
            using TcpTransport tr = new TcpTransport("127.0.0.1", session.TcpPort);
            using DapClient client = new DapClient(tr);
            tr.Open();

            using ManualResetEventSlim stoppedGate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            client.Stopped += body => { captured = body; stoppedGate.Set(); };

            // initialize first — most clients (VSCode, libdap) won't send
            // launch until they've seen the capabilities response.
            var initResp = client.SendRequest(DapCommands.Initialize, new InitializeRequest { AdapterId = "autostart-test" });
            Assert.That(initResp.Success, Is.True);

            // launch — this is the request that emits stopped/entry under
            // WaitForClient, matching nd100x's launch(stopOnEntry=true).
            client.Launch(stopOnEntry: true);

            Assert.That(stoppedGate.Wait(2000), Is.True, "stopped/entry must arrive within 2s of launch");
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Entry));
            Assert.That(captured.ThreadId, Is.EqualTo(1));

            // continue — emits continued event AND must raise RunRequested
            // on the server so the host opens its auto-tick gate. Without
            // RunRequested the gate stays closed and the CPU never advances
            // even though StopMode is clear.
            client.Continue();

            // The continue request is synchronous from the client's
            // perspective; RunRequested fires inside the request handler
            // before the response is sent, so the count is up to date by
            // the time Continue() returns. Tiny sleep tolerates any
            // pending message-pump work.
            Thread.Sleep(50);

            Assert.That(runRequested, Is.EqualTo(1), "host run-control must have been told to resume");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE), "continue must clear the CPU stop mode");
        }

        [Test]
        public void AutoStartWithoutWaitForClient_MachineIsNotPaused()
        {
            // Sanity inverse: --dap without --machine (or any flow that
            // sets waitForClient=false) leaves the CPU runnable. The
            // listener is still bound and accepts clients, but they don't
            // see an unprompted stopped/entry.
            MockMachine machine = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();

            int pauseRequested = 0;
            session.PauseRequested += () => Interlocked.Increment(ref pauseRequested);

            session.Attach(machine);
            DapAutoStartHelper.Start(session, port: 0, waitForClient: false);

            Assert.That(session.TcpPort, Is.GreaterThan(0));
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(pauseRequested, Is.EqualTo(0));
        }

        [Test]
        public void AutoStart_Idempotent_SecondCallDoesNotRebind()
        {
            // Helper is safe to call twice — the second call must not
            // throw or replace the listener. Important because hosts may
            // call it both from --dap startup and from a later dap.start
            // command without realising the listener is already up.
            MockMachine machine = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            DapAutoStartHelper.Start(session, port: 0, waitForClient: false);
            int firstPort = session.TcpPort;
            DapAutoStartHelper.Start(session, port: 0, waitForClient: false);
            Assert.That(session.TcpPort, Is.EqualTo(firstPort));
        }
    }
}
