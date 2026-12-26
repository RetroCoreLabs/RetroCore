//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.PhaseAB
{
    /// <summary>
    /// Coverage for Phase A (WaitForClient + Run/PauseRequested) and Phase B
    /// (real disassemble fallback, watchpoint matchers, exception-filter
    /// toggle, thread/exited lifecycle events).
    /// </summary>
    [TestFixture]
    public class WaitForClientAndPhaseBTests
    {
        // ── Phase A — WaitForClient ─────────────────────────────────────────

        [Test]
        public void WaitForClient_OnAttach_PutsCpuInPausedState()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.WaitForClient = true;
            s.Attach(m);
            Assert.That((m.Cpu.StopMode & StopMode.PAUSED) != 0, Is.True);
        }

        [Test]
        public void WaitForClient_OnAttach_RaisesPauseRequested()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            int pauseCount = 0;
            s.PauseRequested += () => Interlocked.Increment(ref pauseCount);
            s.WaitForClient = true;
            s.Attach(m);
            Assert.That(pauseCount, Is.EqualTo(1));
        }

        [Test]
        public void WaitForClient_OnLaunch_EmitsStoppedEntry()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.WaitForClient = true;
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            c.Stopped += body => { captured = body; gate.Set(); };

            c.Launch(stopOnEntry: true);

            Assert.That(gate.Wait(500), Is.True, "stopped/entry must be emitted in response to launch");
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.Entry));
            Assert.That(captured.ThreadId, Is.EqualTo(1));
            Assert.That(captured.AllThreadsStopped, Is.True);
        }

        [Test]
        public void WaitForClient_SecondLaunch_DoesNotReEmitStoppedEntry()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.WaitForClient = true;
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            int entryCount = 0;
            c.Stopped += body => { if (body.Reason == DapStopReason.Entry) Interlocked.Increment(ref entryCount); };

            c.Launch();
            c.Launch();
            Thread.Sleep(100);
            Assert.That(entryCount, Is.EqualTo(1), "WaitForClient is single-shot");
        }

        [Test]
        public void Continue_RaisesRunRequested()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            int runCount = 0;
            s.RunRequested += () => Interlocked.Increment(ref runCount);

            c.Continue();
            Assert.That(runCount, Is.EqualTo(1));
        }

        [Test]
        public void Pause_RaisesPauseRequested()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            int pauseCount = 0;
            s.PauseRequested += () => Interlocked.Increment(ref pauseCount);

            c.Pause();
            Assert.That(pauseCount, Is.EqualTo(1));
        }

        // ── Phase B — disassemble fallback ──────────────────────────────────

        [Test]
        public void Disassemble_NoCpuDisassembler_FallsBackToDbStub()
        {
            MockMachine m = MockMachine.Create();
            // MockCpu has no DebuggerDisassembler override — base
            // returns null — so the handler must emit .db records.
            Assert.That(m.Cpu.DebuggerDisassembler, Is.Null);

            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            DisassembleResponseBody body = c.Disassemble("0x0", 4);
            Assert.That(body.Instructions.Count, Is.EqualTo(4));
            for (int i = 0; i < body.Instructions.Count; i++)
            {
                Assert.That(body.Instructions[i].Instruction, Does.StartWith(".db"));
            }
        }

        // ── Phase B — watchpoint matcher ────────────────────────────────────

        [Test]
        public void OnPhysicalMemoryAccessed_MatchingWrite_EmitsDataBreakpointStop()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            IWatchpointManager wm = s;
            int id = wm.AddPhysical(0x1000, MemoryAccessType.Write);

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            c.Stopped += body => { captured = body; gate.Set(); };

            // Synthesise a bus event the same way the bus would.
            s.OnPhysicalMemoryAccessed(0x1000, WatchpointSpace.Any, 0xAB, isWrite: true, deviceName: "RAM", accessType: MemoryAccessType.Write);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.DataBreakpoint));
            Assert.That(captured.HitBreakpointIds, Is.Not.Null);
            Assert.That(captured.HitBreakpointIds!, Does.Contain(id));
        }

        [Test]
        public void OnPhysicalMemoryAccessed_NonMatchingAddress_DoesNotEmit()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            IWatchpointManager wm = s;
            wm.AddPhysical(0x1000, MemoryAccessType.Write);

            int fireCount = 0;
            c.Stopped += _ => Interlocked.Increment(ref fireCount);

            s.OnPhysicalMemoryAccessed(0x2000, WatchpointSpace.Any, 0xAB, isWrite: true, deviceName: "RAM", accessType: MemoryAccessType.Write);
            Thread.Sleep(50);
            Assert.That(fireCount, Is.EqualTo(0));
        }

        [Test]
        public void OnPhysicalMemoryAccessed_DebugFlag_SuppressesMatch()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            IWatchpointManager wm = s;
            wm.AddPhysical(0x1000, MemoryAccessType.Read | MemoryAccessType.Write);

            int fireCount = 0;
            c.Stopped += _ => Interlocked.Increment(ref fireCount);

            // Debug-flagged read is the IDE peeking at memory — must not re-fire.
            s.OnPhysicalMemoryAccessed(0x1000, WatchpointSpace.Any, 0xAB, isWrite: false, deviceName: "RAM", accessType: MemoryAccessType.Read | MemoryAccessType.Debug);
            Thread.Sleep(50);
            Assert.That(fireCount, Is.EqualTo(0));
        }

        [Test]
        public void OnVirtualMemoryAccessed_MatchingRead_EmitsDataBreakpointStop()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            IWatchpointManager wm = s;
            wm.AddVirtualRange(0x4000, 0x40FF, MemoryAccessType.Read);

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            c.Stopped += body => { captured = body; gate.Set(); };

            s.OnVirtualMemoryAccessed(0x4080, WatchpointSpace.Any, 0xCC, isWrite: false, accessType: MemoryAccessType.Read);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(DapStopReason.DataBreakpoint));
        }

        // ── Phase B — exception filter ──────────────────────────────────────

        [Test]
        public void Capabilities_AdvertisesCpuExceptionFilter()
        {
            DapSessionOptions opts = new DapSessionOptions();
            Assert.That(opts.Capabilities.ExceptionBreakpointFilters, Is.Not.Null);
            bool hasCpu = false;
            for (int i = 0; i < opts.Capabilities.ExceptionBreakpointFilters!.Count; i++)
            {
                if (opts.Capabilities.ExceptionBreakpointFilters[i].Filter == "cpu") { hasCpu = true; break; }
            }
            Assert.That(hasCpu, Is.True);
        }

        [Test]
        public void SetExceptionBreakpoints_DisableCpuFilter_SuppressesCrashedStopEvent()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            // Turn the filter off — request with empty filter list.
            c.SendRequest(DapCommands.SetExceptionBreakpoints, new SetExceptionBreakpointsRequest { Filters = new List<string>() });

            int exceptionCount = 0;
            c.Stopped += body => { if (body.Reason == DapStopReason.Exception) Interlocked.Increment(ref exceptionCount); };

            m.MockCpu.TriggerStop(StopMode.CRASHED, "bad opcode");
            Thread.Sleep(50);
            Assert.That(exceptionCount, Is.EqualTo(0));
        }

        [Test]
        public void SetExceptionBreakpoints_EnableCpuFilter_AllowsCrashedStopEvent()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            c.SendRequest(DapCommands.SetExceptionBreakpoints, new SetExceptionBreakpointsRequest { Filters = new List<string> { "cpu" } });

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            c.Stopped += body => { if (body.Reason == DapStopReason.Exception) gate.Set(); };

            m.MockCpu.TriggerStop(StopMode.CRASHED, "bad opcode");
            Assert.That(gate.Wait(500), Is.True);
        }

        // ── Phase B — thread/started + exited/terminated lifecycle ──────────

        [Test]
        public void Attach_EmitsThreadStartedEvent()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            ThreadEventBody? captured = null;
            c.ThreadChanged += body => { captured = body; gate.Set(); };

            s.Attach(m);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Reason, Is.EqualTo(DapThreadEventReason.Started));
            Assert.That(captured.ThreadId, Is.EqualTo(1));
        }

        [Test]
        public void Disconnect_EmitsThreadExitedThenExitedThenTerminated()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            using InProcessTransport tr = new InProcessTransport(s);
            using DapClient c = new DapClient(tr);
            tr.Open();

            List<string> order = new List<string>();
            object lk = new object();
            c.ThreadChanged += body => { if (body.Reason == DapThreadEventReason.Exited) lock (lk) order.Add("thread"); };
            c.Exited += _ => { lock (lk) order.Add("exited"); };
            c.Terminated += _ => { lock (lk) order.Add("terminated"); };

            c.SendRequest(DapCommands.Disconnect, new DisconnectRequest());
            Thread.Sleep(150);

            // Order: thread/exited, exited, terminated. Match by checking
            // each event arrived AND in the right relative position.
            Assert.That(order, Contains.Item("thread"));
            Assert.That(order, Contains.Item("exited"));
            Assert.That(order, Contains.Item("terminated"));
            int idxThread = order.IndexOf("thread");
            int idxExited = order.IndexOf("exited");
            int idxTerm = order.IndexOf("terminated");
            Assert.That(idxThread, Is.LessThan(idxExited));
            Assert.That(idxExited, Is.LessThan(idxTerm));
        }

        // Modules / loadedSources / source — deferred to Phase D
        // (ISymbolProvider). Existing CustomAndSourceHandlerTests pins the
        // empty-stub contract; per-machine fill comes with the symbol work.
    }
}
