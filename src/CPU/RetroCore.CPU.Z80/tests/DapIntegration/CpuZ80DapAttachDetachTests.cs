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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 attach/detach lifecycle.
    /// </summary>
    /// <remarks>
    /// Mirrors the 8080 fixture — attach during pending NMI, detach mid-frame, reconnect-preserves-tracker. Same
    /// patterns pin: tracker is owned by CPU not session; session.Attach overwrites the rich tracker (workaround
    /// documented inline).
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapAttachDetachTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void Attach_WhileNmiPending_SessionSeesNmiFrameAfterServicing()
        {
            DapTestReporter.BeginTest(Fixture, "Attach during pending NMI — session sees the NMI frame",
                "Pre-pending NMI is raised, THEN the DAP session attaches, THEN ExecuteOne services " +
                "the NMI. The tracker (existing on the CPU) captures the NMI frame.\n\n" +
                "Note on caller-PC semantics for interrupts: unlike a CALL instruction (where " +
                "`callerPc` is the CALL opcode's PC and `returnPc = callerPc + InstructionSize`), " +
                "an interrupt has NO instruction generating it — silicon snapshots the current PC " +
                "between instruction boundaries and pushes that. So for an NMI frame, `callerPc` " +
                "and `returnPc` are NECESSARILY equal — both are the PC the CPU would have fetched " +
                "next had the NMI not fired. In this test that PC is $0003 (LD SP just finished). " +
                "This is the same semantics as 8080 TRAP, 6502 IRQ/NMI/BRK, and 6809 IRQ/FIRQ/NMI " +
                "— consistent across all four CPUs. See ADR 0002 §Frame quadruple — `callSitePc` " +
                "and `returnPc` coincide for interrupt-induced frames.");

            GenericZ80Machine machine = new GenericZ80Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0066, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NmiProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            machine.Z80.ExecuteOne();      // LD SP
            Assert.That(tracker.Depth, Is.EqualTo(0));

            // Raise NMI BEFORE attach.
            machine.Z80.SetNMI();

            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;    // restore rich tracker after Attach overwrites
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Z80 NMI service pushes PC + jumps to $0066 in one ExecuteOne;
            // the handler's first instruction (LD A,$7F) runs on the next.
            // Drive a few steps to cover both — the 8080's batched
            // service-plus-fetch behaviour is not assumed.
            for (int i = 0; i < 5; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.A == 0x7F) break;
            }
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x7F));
            Assert.That(tracker.Depth, Is.EqualTo(1));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2));

            DapTestReporter.RecordStep(Fixture, machine,
                "Attached after raising NMI — A=$7F, tracker depth=" + tracker.Depth
                + ", DAP frames=" + stack.StackFrames.Count);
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
            DapTestReporter.BeginTest(Fixture, "Detach mid-frame — Z80 keeps running cleanly",
                "Attach, step into SUB2 (tracker depth = 2), Detach. CPU continues; both RETs fire; " +
                "tracker drains to 0; program halts at MAIN's HLT.");

            GenericZ80Machine machine = new GenericZ80Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0010, "SUB1"); symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = NestedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            for (int i = 0; i < 30; i++)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.InRange((uint)0x0020, (uint)0x0022));
            Assert.That(tracker.Depth, Is.EqualTo(2));

            int depthAtDetach = tracker.Depth;
            session.Detach();
            client.Dispose();
            Assert.That(tracker.Depth, Is.EqualTo(depthAtDetach));

            for (int i = 0; i < 30; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Z80.Registers.StopMode, Is.Not.EqualTo(StopMode.NONE));
            Assert.That(machine.Z80.Registers.PC, Is.InRange((uint)0x0006, (uint)0x0007));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "Detached at depth = " + depthAtDetach + ". Resumed sans session. Final depth = "
                + tracker.Depth + ", PC = $" + ((uint)machine.Z80.Registers.PC).ToString("X4"));
            DapTestReporter.EndTest(Fixture,
                "Detach mid-frame ✅, tracker survived ✅, CPU ran cleanly to HLT ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void Reattach_TrackerPersists_AndNewSessionSeesExistingFrames()
        {
            DapTestReporter.BeginTest(Fixture, "Reconnect — fresh session sees existing tracker frames",
                "Attach, run into SUB2 (depth=2), Detach. Second session attaches; tracker still " +
                "holds 2 frames; new session's stackTrace returns them.");

            GenericZ80Machine machine = new GenericZ80Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0010, "SUB1"); symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NestedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapDebugSession session1 = new DapDebugSession();
            session1.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport1 = new InProcessTransport(session1);
            DapClient client1 = new DapClient(transport1);
            transport1.Open();

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 30; i++)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(2));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            session1.Detach();
            client1.Dispose();
            Assert.That(tracker.Depth, Is.EqualTo(2));

            DapDebugSession session2 = new DapDebugSession();
            session2.Attach(machine);
            machine.Cpu.CallStack = tracker;
            InProcessTransport transport2 = new InProcessTransport(session2);
            DapClient client2 = new DapClient(transport2);
            transport2.Open();

            DapResponse stRaw = client2.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            DapTestReporter.RecordStep(Fixture, machine,
                "Reconnected — new session sees " + stack.StackFrames.Count + " frames, depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "Session 1 attach+detach ✅, tracker survived ✅, Session 2 saw 3 frames ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session2.Detach();
            client2.Dispose();
        }

        // Nested program (8080-binary-compatible):
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010 (SUB1)
        //   $0006  76              HALT
        //   $0010  CD 20 00        CALL $0020 (SUB2)
        //   $0013  C9              RET
        //   $0020  00 00 C9        NOP NOP RET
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

        // NMI program — sets up NMI handler at $0066.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  00              NOP
        //   $0004  00              NOP
        //   $0005  76              HALT
        //   $0066  3E 7F           LD   A, $7F            ; NMI handler — sentinel
        //   $0068  C9              RET
        private static byte[] NmiProgram()
        {
            byte[] p = new byte[0x69];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0x00;
            p[0x04] = 0x00;
            p[0x05] = 0x76;
            p[0x66] = 0x3E; p[0x67] = 0x7F;
            p[0x68] = 0xC9;
            return p;
        }
    }
}
