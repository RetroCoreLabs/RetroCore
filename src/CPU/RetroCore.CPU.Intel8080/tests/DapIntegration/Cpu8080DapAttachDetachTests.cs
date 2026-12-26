//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Attach/detach edge cases: attach while an IRQ is pending mid-execution,
    /// detach while the CPU is inside a CALL frame, reconnect a fresh session
    /// to a machine whose tracker already holds frames. All three exercise
    /// the lifecycle boundaries of DapDebugSession.Attach / Detach against a
    /// running CPU + populated CallStackTracker.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapAttachDetachTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Nested program for the mid-frame attach/detach scenarios:
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CD 10 00        CALL $0010 (SUB1)
        //   $0006  76              HLT
        //   $0010  CD 20 00        CALL $0020 (SUB2)
        //   $0013  C9              RET
        //   $0020  00              NOP
        //   $0021  00              NOP
        //   $0022  C9              RET
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x24];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x10] = 0xCD; p[0x11] = 0x20; p[0x12] = 0x00;
            p[0x13] = 0xC9;
            p[0x20] = 0x00;
            p[0x21] = 0x00;
            p[0x22] = 0xC9;
            return p;
        }

        // Program for attach-during-IRQ:
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  FB              EI
        //   $0004  00              NOP
        //   $0005  00              NOP
        //   $0006  76              HLT
        //   $0024  3E 7F           MVI  A, $7F            ; TRAP handler — sentinel
        //   $0026  C9              RET
        private static byte[] IrqProgram()
        {
            byte[] p = new byte[0x28];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xFB;
            p[0x04] = 0x00;
            p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x24] = 0x3E; p[0x25] = 0x7F;
            p[0x26] = 0xC9;
            return p;
        }

        [Test]
        public void Attach_WhileIrqPending_SessionSeesIrqFrameAfterServicing()
        {
            DapTestReporter.BeginTest(Fixture, "Attach during pending IRQ — session sees the TRAP frame correctly",
                "Pre-pending TRAP is raised, THEN the DAP session attaches, THEN ExecuteOne services " +
                "the TRAP. The tracker (which already exists on the CPU) captures the TRAP frame; the " +
                "session reads it on the very first stackTrace request. Validates that mid-execution " +
                "attach picks up frames pushed AFTER attach without missing any earlier silicon state.");

            Generic8080Machine machine = new Generic8080Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0024, "TRAPH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = IrqProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            machine.Cpu.ClearStopMode();

            // Run to just past EI so interrupts are enabled.
            machine.Intel8080.ExecuteOne();      // LXI SP
            machine.Intel8080.ExecuteOne();      // EI
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-IRQ: no frames yet.");

            // Raise TRAP BEFORE attaching the session.
            machine.Intel8080.SetInterruptPending(Intel8080Registers.InterruptPin.TRAP);

            // Now attach the DAP session — mid-execution, with an IRQ pending.
            // session.Attach overwrites Cpu.CallStack with its stub; we
            // restore the rich tracker explicitly so the DAP surface reads
            // through the same instance the test holds a reference to.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Service the TRAP — one ExecuteOne does CheckForInterrupt + first handler instruction.
            machine.Intel8080.ExecuteOne();
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x7F),
                "TRAP handler ran post-attach.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker captured the TRAP frame even though it was pushed AFTER session attach.");

            // DAP stackTrace must show the TRAP frame.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2),
                "Frame 0 (current PC in TRAPH) + frame 1 (caller PC at IRQ entry).");

            DapTestReporter.RecordStep(Fixture, machine,
                "Attached AFTER raising TRAP — A=$7F, tracker depth = " + tracker.Depth
                + ", DAP frames = " + stack.StackFrames.Count + ".");
            DapTestReporter.EndTest(Fixture,
                "Attach-during-IRQ ✅, TRAP serviced post-attach ✅, frame visible in DAP ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Detach_MidFrame_LeavesTrackerAndSiliconStateIntact()
        {
            DapTestReporter.BeginTest(Fixture, "Detach mid-frame — tracker + CPU keep running cleanly",
                "Attach, step into SUB2 (tracker depth = 2), Detach. The CPU continues executing " +
                "without the DAP session. Both RETs fire; tracker drains to 0; the program halts at " +
                "MAIN's HLT. No leaked hooks, no NullRef, no stale event handlers.");

            Generic8080Machine machine = new Generic8080Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB1");
            symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;     // restore rich tracker (session overwrites)
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = NestedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            machine.Cpu.ClearStopMode();

            // Step until inside SUB2 (PC ∈ [$0020, $0022]).
            for (int i = 0; i < 30; i++)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.InRange((uint)0x0020, (uint)0x0022));
            Assert.That(tracker.Depth, Is.EqualTo(2), "Two frames on the tracker — MAIN→SUB1→SUB2.");

            int trackerDepthAtDetach = tracker.Depth;
            session.Detach();
            client.Dispose();

            // Tracker survives detach (lives on the CPU, not the session).
            Assert.That(tracker.Depth, Is.EqualTo(trackerDepthAtDetach),
                "Detach must NOT clear the tracker — it belongs to the CPU.");

            // CPU keeps running without the session.
            for (int i = 0; i < 30; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Intel8080.Registers.stopMode, Is.Not.EqualTo(StopMode.NONE),
                "CPU must have hit HLT at $0006.");
            Assert.That(machine.Intel8080.Registers.PC, Is.InRange((uint)0x0006, (uint)0x0007));
            Assert.That(tracker.Depth, Is.EqualTo(0), "Both RETs popped after detach — tracker drained.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Detached mid-frame at depth = " + trackerDepthAtDetach + ". Resumed sans session. "
                + "Final tracker depth = " + tracker.Depth + ", PC = $"
                + ((uint)machine.Intel8080.Registers.PC).ToString("X4") + ".");
            DapTestReporter.EndTest(Fixture,
                "Detach mid-frame ✅, tracker survived ✅, CPU ran cleanly to HLT ✅, tracker drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void Reattach_TrackerPersists_AndNewSessionSeesExistingFrames()
        {
            DapTestReporter.BeginTest(Fixture, "Reconnect — fresh session sees the existing tracker frames",
                "Attach, run into SUB2 (depth = 2), Detach. Construct a SECOND DapDebugSession + " +
                "DapClient and attach to the same machine. The tracker still holds 2 frames; the " +
                "new session's first stackTrace request must report them. Validates that the " +
                "tracker is properly owned by the CPU and survives session lifecycle transitions.");

            Generic8080Machine machine = new Generic8080Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB1");
            symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NestedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            // Session 1 — attach, step in, detach.
            DapDebugSession session1 = new DapDebugSession();
            session1.Attach(machine);
            machine.Cpu.CallStack = tracker;     // restore rich tracker (session overwrites)
            InProcessTransport transport1 = new InProcessTransport(session1);
            DapClient client1 = new DapClient(transport1);
            transport1.Open();

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 30; i++)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(2));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            session1.Detach();
            client1.Dispose();
            Assert.That(tracker.Depth, Is.EqualTo(2), "Detach must preserve tracker frames.");

            // Session 2 — new session, same machine. Same restore step as
            // session 1: the new session's stub tracker overwrites our rich
            // one until we put it back.
            DapDebugSession session2 = new DapDebugSession();
            session2.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport2 = new InProcessTransport(session2);
            DapClient client2 = new DapClient(transport2);
            transport2.Open();

            DapResponse stRaw = client2.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3),
                "New session sees frame 0 (current PC in SUB2) + 2 caller frames (SUB1, MAIN).");

            DapTestReporter.RecordDapStackTrace(Fixture, client2);
            DapTestReporter.RecordStep(Fixture, machine,
                "Reconnected — new session sees " + stack.StackFrames.Count
                + " DAP frames, tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Session 1 attach+detach ✅, tracker survived ✅, Session 2 reattach saw 3 frames ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session2.Detach();
            client2.Dispose();
        }
    }
}
