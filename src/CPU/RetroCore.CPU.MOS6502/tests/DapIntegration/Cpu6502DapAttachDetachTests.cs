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
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Attach/detach edge cases: attach while an NMI is pending, detach while
    /// the CPU is inside a JSR frame, reconnect a fresh session to a machine
    /// whose tracker already holds frames. Uses NMI because IRQ is masked
    /// post-reset (I flag set); the test would otherwise need an explicit CLI
    /// preamble.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapAttachDetachTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Nested program for the mid-frame attach/detach scenarios:
        //   $F000  20 10 F0        JSR  $F010 (SUB1)
        //   $F003  4C 03 F0        JMP  $F003       ; idle after SUB1 returns
        //   $F010  20 20 F0        JSR  $F020 (SUB2)
        //   $F013  60              RTS
        //   $F020  EA              NOP
        //   $F021  EA              NOP
        //   $F022  60              RTS
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x23];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0x20; p[0x11] = 0x20; p[0x12] = 0xF0;
            p[0x13] = 0x60;
            p[0x20] = 0xEA;
            p[0x21] = 0xEA;
            p[0x22] = 0x60;
            return p;
        }

        // NMI program (NMI is non-maskable on 6502, so no CLI / I-flag dance):
        //   $F000  EA              NOP   ; idle slot 1
        //   $F001  EA              NOP   ; idle slot 2 — NMI armed here
        //   $F002  EA              NOP
        //   $F003  4C 03 F0        JMP  $F003       ; idle
        //   $F040  A9 7F           LDA  #$7F        ; NMIH
        //   $F042  40              RTI
        //
        // NMI vector at $FFFA/$FFFB needs to point at $F040.
        private static byte[] NmiProgram()
        {
            byte[] p = new byte[0x43];
            p[0x00] = 0xEA;
            p[0x01] = 0xEA;
            p[0x02] = 0xEA;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x40] = 0xA9; p[0x41] = 0x7F;
            p[0x42] = 0x40;
            return p;
        }

        [Test]
        public void Attach_WhileNmiPending_SessionSeesNmiFrameAfterServicing()
        {
            DapTestReporter.BeginTest(Fixture, "Attach during pending NMI — session sees the NMIH frame correctly",
                "Pre-pending NMI is raised, THEN the DAP session attaches, THEN ExecuteOne services " +
                "the NMI. The tracker (which already exists on the CPU) captures the NMI frame; the " +
                "session reads it on the very first stackTrace request. Validates that mid-execution " +
                "attach picks up frames pushed AFTER attach without missing earlier silicon state.");

            Generic6502Machine machine = new Generic6502Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF040, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NmiProgram();
            machine.MountProgram(prog);
            // Patch NMI vector to $F040.
            machine.Bus.WriteMemory(0xFFFA, 0x40);
            machine.Bus.WriteMemory(0xFFFB, 0xF0);

            machine.Cpu.ClearStopMode();

            // Run a couple NOPs.
            machine.MOS6502.ExecuteOne();
            machine.MOS6502.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-NMI: no frames yet.");

            // Raise NMI BEFORE attaching the session.
            machine.Cpu.RaiseInterrupt(IrqType.NMI);

            // Now attach the DAP session — mid-execution, with NMI pending.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;     // restore rich tracker (session.Attach overwrites)
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // ExecuteOne services NMI (6502 services interrupt at instruction
            // boundary BEFORE executing the next instruction — handler PC is
            // latched but no handler instruction runs yet).
            machine.MOS6502.ExecuteOne();
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF040),
                "NMI serviced — PC at handler entry $F040.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker captured the NMI frame even though it was pushed AFTER session attach.");

            // Execute the first handler instruction (LDA #$7F).
            machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x7F),
                "NMI handler ran post-attach.");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2),
                "Frame 0 (current PC in NMIH) + frame 1 (caller PC at NMI entry).");

            DapTestReporter.RecordStep(Fixture, machine,
                "Attached AFTER raising NMI — A=$7F, tracker depth = " + tracker.Depth
                + ", DAP frames = " + stack.StackFrames.Count + ".");
            DapTestReporter.EndTest(Fixture,
                "Attach-during-NMI ✅, NMI serviced post-attach ✅, frame visible in DAP ✅");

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
                "without the DAP session. Both RTSs fire; tracker drains to 0; program halts at " +
                "MAIN's JMP-self idle loop at $F003. No leaked hooks, no NullRef, no stale handlers.");

            Generic6502Machine machine = new Generic6502Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB1");
            symbols.Add(0xF020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;     // restore rich tracker
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = NestedProgram();
            machine.MountProgram(prog);

            machine.Cpu.ClearStopMode();

            // Step until inside SUB2 (PC ∈ [$F020, $F022]).
            for (int i = 0; i < 30; i++)
            {
                machine.MOS6502.ExecuteOne();
                uint pc = machine.MOS6502.Registers.PC;
                if (pc >= 0xF020 && pc <= 0xF022) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.InRange((uint)0xF020, (uint)0xF022));
            Assert.That(tracker.Depth, Is.EqualTo(2), "Two frames on the tracker — MAIN→SUB1→SUB2.");

            int trackerDepthAtDetach = tracker.Depth;
            session.Detach();
            client.Dispose();

            Assert.That(tracker.Depth, Is.EqualTo(trackerDepthAtDetach),
                "Detach must NOT clear the tracker — it belongs to the CPU.");

            // CPU keeps running without the session — both RTSs fire, lands at idle.
            for (int i = 0; i < 30; i++)
            {
                machine.MOS6502.ExecuteOne();
                if ((uint)machine.MOS6502.Registers.PC == 0xF003) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003),
                "After both RTSs the CPU must idle at the JMP-self loop at $F003.");
            Assert.That(tracker.Depth, Is.EqualTo(0), "Both RTSs popped after detach — tracker drained.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Detached mid-frame at depth = " + trackerDepthAtDetach + ". Resumed sans session. "
                + "Final tracker depth = " + tracker.Depth + ", PC = $"
                + ((uint)machine.MOS6502.Registers.PC).ToString("X4") + ".");
            DapTestReporter.EndTest(Fixture,
                "Detach mid-frame ✅, tracker survived ✅, CPU ran cleanly to idle ✅, tracker drained ✅");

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

            Generic6502Machine machine = new Generic6502Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB1");
            symbols.Add(0xF020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NestedProgram();
            machine.MountProgram(prog);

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
                machine.MOS6502.ExecuteOne();
                uint pc = machine.MOS6502.Registers.PC;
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
                "Session 1 attach+detach ✅, tracker survived ✅, Session 2 reattach saw 3 frames ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session2.Detach();
            client2.Dispose();
        }
    }
}
