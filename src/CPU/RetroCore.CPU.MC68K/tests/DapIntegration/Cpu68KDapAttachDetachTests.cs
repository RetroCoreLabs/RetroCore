//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Attach/detach edge cases: attach while a TRAP frame is being serviced,
    /// detach while the CPU is inside a JSR frame, reconnect a fresh session
    /// to a machine whose tracker already holds frames. All three exercise
    /// the lifecycle boundaries of DapDebugSession.Attach / Detach against a
    /// running CPU + populated CallStackTracker.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapAttachDetachTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Nested-call program for the mid-frame attach/detach scenarios.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L           ; -> SUB1
        //   $1006  60 FE               BRA  *                    ; idle after both RTSs
        //   $1010  4E B9 00 00 10 20   JSR  ($1020).L           ; SUB1 -> SUB2
        //   $1016  4E 75               RTS
        //   $1020  4E 71               NOP                       ; SUB2
        //   $1022  4E 71               NOP
        //   $1024  4E 75               RTS
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x26];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x10] = 0x4E; p[0x11] = 0xB9; p[0x12] = 0x00; p[0x13] = 0x00; p[0x14] = 0x10; p[0x15] = 0x20;
            p[0x16] = 0x4E; p[0x17] = 0x75;
            p[0x20] = 0x4E; p[0x21] = 0x71;
            p[0x22] = 0x4E; p[0x23] = 0x71;
            p[0x24] = 0x4E; p[0x25] = 0x75;
            return p;
        }

        // Trap program for the attach-during-pending-trap scenario.
        //   $1000  4E 71               NOP
        //   $1002  4E 45               TRAP #5                   ; vector 37, $94
        //   $1004  4E 71               NOP                       ; post-RTE landing
        //   $1006  60 FE               BRA  *
        //   $1100  70 7F               MOVEQ #$7F, D0            ; handler
        //   $1102  4E 73               RTE
        private static byte[] TrapProgram()
        {
            byte[] p = new byte[0x104];
            p[0x000] = 0x4E; p[0x001] = 0x71;
            p[0x002] = 0x4E; p[0x003] = 0x45;
            p[0x004] = 0x4E; p[0x005] = 0x71;
            p[0x006] = 0x60; p[0x007] = 0xFE;
            p[0x100] = 0x70; p[0x101] = 0x7F;
            p[0x102] = 0x4E; p[0x103] = 0x73;
            return p;
        }

        private static void WriteVectorBE(Generic68KMachine m, uint vectorAddress, uint handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress + 0u, (byte)((handlerAddress >> 24) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 1u, (byte)((handlerAddress >> 16) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 2u, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 3u, (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void Attach_BeforeTrapServiced_SessionSeesTrapFrameAfterDispatch()
        {
            DapTestReporter.BeginTest(Fixture, "Attach before TRAP serviced — session sees the trap frame correctly",
                "Step the CPU up to (but not past) the TRAP instruction. Attach the DAP session, " +
                "then service the TRAP. The tracker (which already exists on the CPU) captures the " +
                "trap frame via ProcessException's OnCall hook; the session reads it on the very " +
                "first stackTrace request. Validates that mid-execution attach picks up frames " +
                "pushed AFTER attach without losing earlier silicon state.");

            Generic68KMachine machine = new Generic68KMachine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x100u, "TRAP5_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(TrapProgram());
            WriteVectorBE(machine, (32 + 5) * 4u, Origin + 0x100u);
            machine.Cpu.ClearStopMode();

            // Step until PC is at the TRAP #5 instruction ($1002).
            machine.MC68K.ExecuteOneSafe();   // NOP at $1000
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x02u));
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-TRAP: no frames yet.");

            // Now attach the DAP session — mid-execution, with TRAP next to dispatch.
            // session.Attach overwrites Cpu.CallStack with its stub; restore the
            // rich tracker explicitly so the DAP surface reads through the same
            // instance the test holds a reference to.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Service the TRAP — one ExecuteOneSafe dispatches it via ProcessException.
            machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x100u),
                "TRAP #5 vectored to handler at $1100.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker captured the trap frame even though it was pushed AFTER session attach.");

            // DAP stackTrace must show the trap frame.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2),
                "Frame 0 (current PC in TRAP5_HANDLER) + frame 1 (caller PC at TRAP instruction).");

            DapTestReporter.RecordStep(Fixture, machine,
                "Attached AFTER stepping to TRAP — tracker depth = " + tracker.Depth
                + ", DAP frames = " + stack.StackFrames.Count + ".");
            DapTestReporter.EndTest(Fixture,
                "Attach-before-trap-dispatch OK, TRAP serviced post-attach OK, frame visible in DAP OK");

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
                "without the DAP session. Both RTSs fire; tracker drains to 0; the program halts at " +
                "MAIN's BRA-self idle. No leaked hooks, no NullRef, no stale event handlers.");

            Generic68KMachine machine = new Generic68KMachine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "SUB1");
            symbols.Add(Origin + 0x20u, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;     // restore rich tracker (session overwrites)
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(NestedProgram());
            machine.Cpu.ClearStopMode();

            // Step until inside SUB2 (PC ∈ [$1020, $1024]).
            for (int i = 0; i < 30; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                uint pc = machine.MC68K.Registers.PC;
                if (pc >= Origin + 0x20u && pc <= Origin + 0x24u) break;
            }
            Assert.That(machine.MC68K.Registers.PC, Is.InRange(Origin + 0x20u, Origin + 0x24u));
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
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x06u) break;
            }
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u),
                "CPU must have settled at the BRA-self idle at $1006 after both RTSs.");
            Assert.That(tracker.Depth, Is.EqualTo(0), "Both RTSs popped after detach — tracker drained.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Detached mid-frame at depth = " + trackerDepthAtDetach + ". Resumed sans session. "
                + "Final tracker depth = " + tracker.Depth + ", PC = $"
                + machine.MC68K.Registers.PC.ToString("X8") + ".");
            DapTestReporter.EndTest(Fixture,
                "Detach mid-frame OK, tracker survived OK, CPU ran cleanly to idle OK, tracker drained OK");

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

            Generic68KMachine machine = new Generic68KMachine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "SUB1");
            symbols.Add(Origin + 0x20u, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(NestedProgram());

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
                machine.MC68K.ExecuteOneSafe();
                uint pc = machine.MC68K.Registers.PC;
                if (pc >= Origin + 0x20u && pc <= Origin + 0x24u) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(2));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            session1.Detach();
            client1.Dispose();
            Assert.That(tracker.Depth, Is.EqualTo(2), "Detach must preserve tracker frames.");

            // Session 2 — new session, same machine.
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
                "Session 1 attach+detach OK, tracker survived OK, Session 2 reattach saw 3 frames OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session2.Detach();
            client2.Dispose();
        }
    }
}
