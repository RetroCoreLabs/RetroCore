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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Attach/detach edge cases for the 6809: attach while a pending SWI is
    /// about to be serviced, detach while the CPU is inside a JSR frame,
    /// reconnect a fresh session to a machine whose tracker already holds
    /// frames. All three exercise the lifecycle boundaries of
    /// <see cref="DapDebugSession.Attach"/> / Detach against a running CPU
    /// and populated CallStackTracker.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapAttachDetachTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Nested-call program for the mid-frame attach/detach scenarios.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 10     JSR  $F010 (SUB1)
        //   $F007  20 FE        BRA  *               ; final idle
        //   $F010  BD F0 20     JSR  $F020 (SUB2)    ; returnPc=$F013
        //   $F013  39           RTS
        //   $F020  12           NOP                   ; SUB2 body
        //   $F021  12           NOP
        //   $F022  39           RTS                   ; returnPc=$F013
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x23];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0xBD; p[0x11] = 0xF0; p[0x12] = 0x20;
            p[0x13] = 0x39;
            p[0x20] = 0x12;
            p[0x21] = 0x12;
            p[0x22] = 0x39;
            return p;
        }

        // SWI program for the attach-before-SWI scenario.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  12           NOP                   ; idle
        //   $F005  3F           SWI                   ; vector at $FFFA -> $F100
        //   $F006  12           NOP                   ; post-RTI landing
        //   $F007  20 FE        BRA  *
        //   $F100  86 7F        LDA  #$7F             ; handler
        //   $F102  3B           RTI
        private static byte[] SwiProgram()
        {
            byte[] p = new byte[0x103];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0x12;
            p[0x005] = 0x3F;
            p[0x006] = 0x12;
            p[0x007] = 0x20; p[0x008] = 0xFE;
            p[0x100] = 0x86; p[0x101] = 0x7F;
            p[0x102] = 0x3B;
            return p;
        }

        // Write a 16-bit big-endian vector at the given address.
        private static void WriteVectorBE(Generic6809Machine m, ushort vectorAddress, ushort handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory((uint)(vectorAddress + 1), (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void Attach_BeforeSwiServiced_SessionSeesSwiFrameAfterDispatch()
        {
            DapTestReporter.BeginTest(Fixture, "Attach before SWI serviced — session sees the SWI frame correctly",
                "Step the CPU up to (but not past) the SWI instruction. Attach the DAP session, then " +
                "service the SWI. The tracker (which exists on the CPU) captures the SWI frame via " +
                "ServiceInterrupt's OnCall hook; the session reads it on the very first stackTrace " +
                "request. Validates mid-execution attach picks up frames pushed AFTER attach without " +
                "losing earlier silicon state.");

            Generic6809Machine machine = new Generic6809Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF100, "SWI_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(SwiProgram());
            // Patch SWI vector at $FFFA/$FFFB -> $F100.
            WriteVectorBE(machine, 0xFFFA, 0xF100);
            machine.Cpu.ClearStopMode();

            // Step LDS + NOP; PC must now point at the SWI ($F005).
            machine.MC6809.ExecuteOne();   // LDS
            machine.MC6809.ExecuteOne();   // NOP
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF005));
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-SWI: no frames yet.");

            // Attach DAP session mid-execution, with SWI next to dispatch.
            // session.Attach overwrites Cpu.CallStack; restore the rich tracker.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Service the SWI — one ExecuteOne dispatches it.
            machine.MC6809.ExecuteOne();
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF100),
                "SWI vectored to handler at $F100.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker captured the SWI frame even though it was pushed AFTER session attach.");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2),
                "Frame 0 (current PC in SWI_HANDLER) + frame 1 (caller PC at SWI instruction).");

            DapTestReporter.RecordStep(Fixture, machine,
                "Attached AFTER stepping to SWI — tracker depth = " + tracker.Depth
                + ", DAP frames = " + stack.StackFrames.Count + ".");
            DapTestReporter.EndTest(Fixture,
                "Attach-before-SWI-dispatch OK, SWI serviced post-attach OK, frame visible in DAP OK");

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

            Generic6809Machine machine = new Generic6809Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB1");
            symbols.Add(0xF020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;   // restore rich tracker
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(NestedProgram());
            machine.Cpu.ClearStopMode();

            // Step until inside SUB2 (PC ∈ [$F020, $F022]).
            for (int i = 0; i < 30; i++)
            {
                machine.MC6809.ExecuteOne();
                uint pc = machine.MC6809.Registers.PC;
                if (pc >= 0xF020 && pc <= 0xF022) break;
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.InRange((uint)0xF020, (uint)0xF022));
            Assert.That(tracker.Depth, Is.EqualTo(2), "Two frames on the tracker — MAIN→SUB1→SUB2.");

            int trackerDepthAtDetach = tracker.Depth;
            session.Detach();
            client.Dispose();

            // Tracker survives detach.
            Assert.That(tracker.Depth, Is.EqualTo(trackerDepthAtDetach),
                "Detach must NOT clear the tracker — it belongs to the CPU.");

            // CPU keeps running without the session.
            for (int i = 0; i < 30; i++)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF007) break;
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "CPU must have settled at the BRA-self idle at $F007 after both RTSs.");
            Assert.That(tracker.Depth, Is.EqualTo(0), "Both RTSs popped after detach — tracker drained.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Detached mid-frame at depth = " + trackerDepthAtDetach + ". Resumed sans session. "
                + "Final tracker depth = " + tracker.Depth + ", PC = $"
                + ((uint)machine.MC6809.Registers.PC).ToString("X4") + ".");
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
                "new session's first stackTrace request must report them.");

            Generic6809Machine machine = new Generic6809Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB1");
            symbols.Add(0xF020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(NestedProgram());

            // Session 1.
            DapDebugSession session1 = new DapDebugSession();
            session1.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport1 = new InProcessTransport(session1);
            DapClient client1 = new DapClient(transport1);
            transport1.Open();

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 30; i++)
            {
                machine.MC6809.ExecuteOne();
                uint pc = machine.MC6809.Registers.PC;
                if (pc >= 0xF020 && pc <= 0xF022) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(2));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            session1.Detach();
            client1.Dispose();
            Assert.That(tracker.Depth, Is.EqualTo(2), "Detach must preserve tracker frames.");

            // Session 2.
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
