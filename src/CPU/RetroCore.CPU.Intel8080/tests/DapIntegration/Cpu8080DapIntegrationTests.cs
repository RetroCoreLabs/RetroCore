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
    /// End-to-end DAP integration tests for the Intel 8080. Each test
    /// records its execution into <see cref="DapTestReporter"/>; the report
    /// is flushed to <c>bin/{Config}/net10.0/DapTestReport.md</c> on fixture
    /// teardown so reviewers see exactly what the tests did, step by step.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapIntegrationTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        [OneTimeSetUp]
        public void InitReport()
        {
            DapTestReporter.BeginFixture(Fixture,
                "Intel 8080 DAP Integration Tests");
        }

        [OneTimeTearDown]
        public void FlushReport()
        {
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            TestContext.Out.WriteLine("DapTestReport written to: " + outPath);
        }

        // ── Test programs (hand-encoded, byte-level comments inline) ───────

        // Basic CALL/RET.
        //   $0000  31 FF FF        LXI  SP, $FFFF    ; init stack
        //   $0003  CD 10 00        CALL $0010        ; -> MAIN
        //   $0006  76              HLT               ; landing PC after RET
        //   $0010  3E 42           MVI  A, $42       ; MAIN: A := $42
        //   $0012  C9              RET               ; back to $0006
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
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CD 10 00        CALL $0010       ; -> SUB1
        //   $0006  76              HLT              ; never reached
        //   $0010  CD 20 00        CALL $0020       ; SUB1: -> SUB2
        //   $0013  C9              RET
        //   $0020  3E 99           MVI  A, $99      ; SUB2: A := $99
        //   $0022  76              HLT              ; stop here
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

        // RST 1 — one-byte vectored call.
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CF              RST  1            ; -> $0008
        //   $0004  76              HLT               ; never reached
        //   $0008  3E 77           MVI  A, $77       ; RST1H
        //   $000A  76              HLT
        private static byte[] ProgramRst()
        {
            byte[] p = new byte[0x0C];
            p[0x0000] = 0x31; p[0x0001] = 0xFF; p[0x0002] = 0xFF;
            p[0x0003] = 0xCF;
            p[0x0004] = 0x76;
            p[0x0008] = 0x3E; p[0x0009] = 0x77;
            p[0x000A] = 0x76;
            return p;
        }

        // ── Pipeline helpers ───────────────────────────────────────────────

        private static (Generic8080Machine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        private static void Load(Generic8080Machine m, byte[] program)
        {
            for (int i = 0; i < program.Length; i++) m.Ram.Memory[i] = program[i];
        }

        private static void RunUntilHalt(Generic8080Machine m, int maxInstr = 200)
        {
            for (int i = 0; i < maxInstr; i++)
            {
                m.Intel8080.ExecuteOne();
                if (m.Intel8080.Registers.stopMode != StopMode.NONE) return;
            }
            Assert.Fail("CPU did not halt after " + maxInstr + " instructions.");
        }

        // ── Tests ──────────────────────────────────────────────────────────

        [Test]
        public void Basic_StackTraceEmptyAfterRet()
        {
            DapTestReporter.BeginTest(Fixture, "Basic CALL / RET",
                "Loads a 3-line program: init SP, CALL into MAIN, HLT after return. " +
                "MAIN loads A=$42 and RETs. After execution the call-stack tracker should hold no frames.");

            (Generic8080Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramBasic();
            Load(machine, prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "ENTRY",
                [0x0010] = "MAIN",
            };
            MutableSymbolProvider sp = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) sp.Add(kv.Key, kv.Value);
            machine.Cpu.SymbolProvider = sp;

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler, syms);

            DapTestReporter.RecordStep(Fixture, machine, "Reset state, machine just attached to DAP");
            machine.Cpu.ClearStopMode();
            RunUntilHalt(machine);

            DapTestReporter.RecordStep(Fixture, machine, "After CPU halted (HLT at $0006 reached after RET returned)");
            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordDapSymbolList(Fixture, client);

            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x42),
                "MAIN should have set A = $42 before returning.");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "After CALL/RET balance the tracker should be empty — only current frame.");

            DapTestReporter.EndTest(Fixture, "A=$42 ✅, stackFrames.Count=1 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Nested_ThreeFramesResolveSymbolNames()
        {
            DapTestReporter.BeginTest(Fixture, "Nested CALL / CALL — halt inside SUB2",
                "Loads a program that calls SUB1, which calls SUB2, which halts before returning. " +
                "At HLT the tracker should report two pushed frames (SUB1 then SUB2). " +
                "DAP `stackTrace` returns three entries — current PC + the two call-site PCs — and " +
                "renders symbolic names from the attached `MutableSymbolProvider`.");

            (Generic8080Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramNested();
            Load(machine, prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "SUB1",
                [0x0020] = "SUB2",
            };
            MutableSymbolProvider sp = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) sp.Add(kv.Key, kv.Value);
            machine.Cpu.SymbolProvider = sp;

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler, syms);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state, no instructions executed yet");

            machine.Cpu.ClearStopMode();
            RunUntilHalt(machine);

            DapTestReporter.RecordStep(Fixture, machine, "After HLT inside SUB2 — both calls still on the tracker");
            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordDapSymbolList(Fixture, client);

            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x99));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB2"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("SUB1"));
            Assert.That(stack.StackFrames[2].Name, Does.Contain("MAIN"));

            DapResponse symRaw = client.SendRequest(DapCommands.SymbolList, new { });
            SymbolListResponseBody syms3 = DapClient.DeserializeBody<SymbolListResponseBody>(symRaw);
            Assert.That(syms3.Symbols.Count, Is.EqualTo(3));

            DapTestReporter.EndTest(Fixture, "A=$99 ✅, stackFrames.Count=3 ✅, names resolve to SUB2/SUB1/MAIN ✅, symbolList returns 3 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Rst_PushesSingleFrame()
        {
            DapTestReporter.BeginTest(Fixture, "RST 1 — one-byte vectored call",
                "Loads a program that uses `RST 1` to vector to $0008. Tracker should record one frame " +
                "(caller-PC = $0003, before the RST opcode), then the handler runs and HLTs. " +
                "DAP `stackTrace` should report two frames: current PC inside the handler + the RST call site.");

            (Generic8080Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramRst();
            Load(machine, prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0008] = "RST1H",
            };
            MutableSymbolProvider sp = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) sp.Add(kv.Key, kv.Value);
            machine.Cpu.SymbolProvider = sp;

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler, syms);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            RunUntilHalt(machine);

            DapTestReporter.RecordStep(Fixture, machine, "After HLT inside RST1H — RST pushed one frame");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x77));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("RST1H"));

            DapTestReporter.EndTest(Fixture, "A=$77 ✅, stackFrames.Count=2 ✅, current frame names RST1H ✅");
            session.Detach();
            client.Dispose();
        }
    }
}
