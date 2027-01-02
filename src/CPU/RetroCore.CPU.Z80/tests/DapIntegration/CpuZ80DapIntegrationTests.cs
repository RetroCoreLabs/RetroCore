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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// DAP integration tests for the Zilog Z80. Mirrors the Intel 8080
    /// fixture with Z80 mnemonics and one Z80-specific test (RETI from the
    /// ED prefix table).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapIntegrationTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [OneTimeSetUp]
        public void InitReport()
        {
            DapTestReporter.BeginFixture(Fixture, "Zilog Z80 DAP Integration Tests");
        }

        [OneTimeTearDown]
        public void FlushReport()
        {
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            TestContext.Out.WriteLine("DapTestReport written to: " + outPath);
        }

        // ── Tests ──────────────────────────────────────────────────────────

        [Test]
        public void Basic_StackEmptyAfterRet()
        {
            DapTestReporter.BeginTest(Fixture, "Basic CALL / RET",
                "Same byte pattern as 8080's basic test — Z80 is binary-compatible for CALL / RET / HALT. " +
                "Exercises the Z80 dispatch path through `OpCALL_nn` and `OpRET`.");

            (GenericZ80Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramBasic();
            Load(machine, prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "ENTRY",
                [0x0010] = "MAIN",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");
            machine.Cpu.ClearStopMode();
            RunUntilHalt(machine);

            DapTestReporter.RecordStep(Fixture, machine, "After HALT at $0006 — RET balanced the CALL");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x42));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1));

            DapTestReporter.EndTest(Fixture, "A=$42 ✅, stackFrames.Count=1 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Nested_ThreeFramesWithSymbolNames()
        {
            DapTestReporter.BeginTest(Fixture, "Nested CALL / CALL — halt inside SUB2",
                "Same nested pattern as 8080 — verifies Z80's `OpCALL_nn` pushes frames and HALT preserves " +
                "the tracker state for the debugger to inspect.");

            (GenericZ80Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramNested();
            Load(machine, prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "SUB1",
                [0x0020] = "SUB2",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            RunUntilHalt(machine);

            DapTestReporter.RecordStep(Fixture, machine, "After HALT inside SUB2");
            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordDapSymbolList(Fixture, client);

            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x99));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB2"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("SUB1"));
            Assert.That(stack.StackFrames[2].Name, Does.Contain("MAIN"));

            DapTestReporter.EndTest(Fixture, "A=$99 ✅, stackFrames.Count=3 ✅, names resolve to SUB2/SUB1/MAIN ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Reti_PopsFrame_LikePlainRet()
        {
            DapTestReporter.BeginTest(Fixture, "RETI — Z80 ED-prefix return",
                "Verifies the Z80-specific `RETI` (ED prefix, opcode $4D) pops the tracker the same way " +
                "plain `RET` does. RETI is what peripheral-driven IRQ handlers use to return; on real " +
                "hardware the peripheral chip snoops the bus for this byte pattern to clear its " +
                "interrupt-in-service flag.");

            (GenericZ80Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramReti();
            Load(machine, prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "IRQH",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            RunUntilHalt(machine);

            DapTestReporter.RecordStep(Fixture, machine, "After HALT — RETI returned to main, frame popped");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x88));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "RETI must have popped the frame the same way RET does.");

            DapTestReporter.EndTest(Fixture, "A=$88 ✅, stackFrames.Count=1 ✅ (RETI behaves as RET)");
            session.Detach();
            client.Dispose();
        }

        // Basic CALL / RET (binary identical to 8080).
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HALT
        //   $0010  3E 42           LD   A, $42
        //   $0012  C9              RET
        private static byte[] ProgramBasic()
        {
            byte[] p = new byte[0x14];
            p[0x0000] = 0x31; p[0x0001] = 0xFF; p[0x0002] = 0xFF;
            p[0x0003] = 0xCD; p[0x0004] = 0x10; p[0x0005] = 0x00;
            p[0x0006] = 0x76;
            p[0x0010] = 0x3E; p[0x0011] = 0x42;
            p[0x0012] = 0xC9;
            return p;
        }

        // Nested CALLs — halt inside SUB2, depth = 2.
        private static byte[] ProgramNested()
        {
            byte[] p = new byte[0x24];
            p[0x0000] = 0x31; p[0x0001] = 0xFF; p[0x0002] = 0xFF;
            p[0x0003] = 0xCD; p[0x0004] = 0x10; p[0x0005] = 0x00;
            p[0x0006] = 0x76;
            p[0x0010] = 0xCD; p[0x0011] = 0x20; p[0x0012] = 0x00;
            p[0x0013] = 0xC9;
            p[0x0020] = 0x3E; p[0x0021] = 0x99;
            p[0x0022] = 0x76;
            return p;
        }

        // Z80-specific: RETI (ED prefix) instead of plain RET.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HALT
        //   $0010  3E 88           LD   A, $88
        //   $0012  ED 4D           RETI
        private static byte[] ProgramReti()
        {
            byte[] p = new byte[0x14];
            p[0x0000] = 0x31; p[0x0001] = 0xFF; p[0x0002] = 0xFF;
            p[0x0003] = 0xCD; p[0x0004] = 0x10; p[0x0005] = 0x00;
            p[0x0006] = 0x76;
            p[0x0010] = 0x3E; p[0x0011] = 0x88;
            p[0x0012] = 0xED; p[0x0013] = 0x4D;
            return p;
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static (GenericZ80Machine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        private static void Load(GenericZ80Machine m, byte[] program)
        {
            for (int i = 0; i < program.Length; i++) m.Bus.WriteMemory((uint)i, program[i]);
            m.Z80.Reset();
        }

        private static void RunUntilHalt(GenericZ80Machine m, int maxInstr = 200)
        {
            for (int i = 0; i < maxInstr; i++)
            {
                m.Z80.ExecuteOne();
                if (m.Z80.Registers.State.StopMode != StopMode.NONE) return;
            }
            Assert.Fail("Z80 did not HALT after " + maxInstr + " instructions.");
        }

        private static void AttachSymbols(GenericZ80Machine m, Dictionary<uint, string> syms)
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            Dictionary<uint, string>.Enumerator entries = syms.GetEnumerator();
            while (entries.MoveNext()) sp.Add(entries.Current.Key, entries.Current.Value);
            m.Cpu.SymbolProvider = sp;
        }
    }
}
