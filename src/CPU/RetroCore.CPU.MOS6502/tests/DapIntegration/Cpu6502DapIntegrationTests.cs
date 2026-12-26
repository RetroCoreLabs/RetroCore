//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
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
    /// DAP integration tests for the MOS 6502. The 6502 has no HLT
    /// instruction; each test program ends in a tight <c>JMP *</c> loop
    /// (branch-to-self) and we run a fixed number of instructions, then
    /// observe the state via DAP.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapIntegrationTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        [OneTimeSetUp]
        public void InitReport()
        {
            DapTestReporter.BeginFixture(Fixture, "MOS 6502 DAP Integration Tests");
        }

        [OneTimeTearDown]
        public void FlushReport()
        {
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            TestContext.Out.WriteLine("DapTestReport written to: " + outPath);
        }

        // ── Programs ───────────────────────────────────────────────────────
        // 6502 loads at $F000 (Generic6502Machine.ProgramOrigin); the reset
        // vector at $FFFC/$FFFD gets patched to $F000 by MountProgram.

        // Basic JSR / RTS.
        //   $F000  20 10 F0        JSR  $F010       ; -> MAIN
        //   $F003  4C 03 F0        JMP  $F003       ; idle loop after return
        //   $F010  A9 88           LDA  #$88        ; MAIN: A := $88
        //   $F012  60              RTS              ; back to $F003
        private static byte[] ProgramBasic()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;  // JSR $F010
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;  // JMP $F003
            p[0x10] = 0xA9; p[0x11] = 0x88;                  // LDA #$88
            p[0x12] = 0x60;                                  // RTS
            return p;
        }

        // Nested JSR — halts looping inside SUB2.
        //   $F000  20 10 F0        JSR  $F010       ; -> SUB1
        //   $F003  4C 03 F0        JMP  $F003       ; reached only if SUB2 returned
        //   $F010  20 20 F0        JSR  $F020       ; SUB1: -> SUB2
        //   $F013  60              RTS
        //   $F020  A9 99           LDA  #$99        ; SUB2
        //   $F022  4C 22 F0        JMP  $F022       ; SUB2 idles here, depth = 2
        private static byte[] ProgramNested()
        {
            byte[] p = new byte[0x25];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0x20; p[0x11] = 0x20; p[0x12] = 0xF0;
            p[0x13] = 0x60;
            p[0x20] = 0xA9; p[0x21] = 0x99;
            p[0x22] = 0x4C; p[0x23] = 0x22; p[0x24] = 0xF0;
            return p;
        }

        // Tail-call via JMP — OUTER jumps directly to INNER without JSR; only
        // the original JSR frame remains on the tracker.
        //   $F000  20 10 F0        JSR  $F010       ; -> OUTER
        //   $F003  4C 03 F0        JMP  $F003       ; idle loop
        //   $F010  4C 20 F0        JMP  $F020       ; OUTER tail-calls INNER (no frame pushed)
        //   $F020  A9 AA           LDA  #$AA        ; INNER
        //   $F022  4C 22 F0        JMP  $F022       ; INNER idles here, depth = 1
        private static byte[] ProgramTailCall()
        {
            byte[] p = new byte[0x25];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0x4C; p[0x11] = 0x20; p[0x12] = 0xF0;
            p[0x20] = 0xA9; p[0x21] = 0xAA;
            p[0x22] = 0x4C; p[0x23] = 0x22; p[0x24] = 0xF0;
            return p;
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static (Generic6502Machine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        /// <summary>Run <paramref name="instructions"/> instructions or until PC stays at the same value for two ticks (idle-loop detection).</summary>
        private static void RunUntilIdle(Generic6502Machine m, int instructions)
        {
            uint prev = 0xFFFFFFFFu;
            int stable = 0;
            for (int i = 0; i < instructions; i++)
            {
                m.MOS6502.ExecuteOne();
                uint pc = m.MOS6502.Registers.PC;
                if (pc == prev) { stable++; if (stable >= 2) return; }
                else { stable = 0; prev = pc; }
            }
        }

        private static void AttachSymbols(Generic6502Machine m, Dictionary<uint, string> syms)
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) sp.Add(kv.Key, kv.Value);
            m.Cpu.SymbolProvider = sp;
        }

        // ── Tests ──────────────────────────────────────────────────────────

        [Test]
        public void Basic_StackEmptyAfterRts()
        {
            DapTestReporter.BeginTest(Fixture, "Basic JSR / RTS",
                "Loads a 3-line program at $F000 (reset-vector-patched): JSR into MAIN, MAIN loads A=$88, " +
                "RTS returns, then the program idles at a JMP-self. After execution the tracker should be empty.");

            (Generic6502Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramBasic();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0xF000] = "ENTRY",
                [0xF010] = "MAIN",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state — PC follows reset vector to $F000");

            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled in the $F003 idle loop after RTS");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x88));
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "JSR + RTS should balance — only the current frame remains.");

            DapTestReporter.EndTest(Fixture, "A=$88 ✅, PC=$F003 (idle) ✅, stackFrames.Count=1 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Nested_ThreeFramesAtSub2Idle()
        {
            DapTestReporter.BeginTest(Fixture, "Nested JSR / JSR — idle inside SUB2",
                "Program calls SUB1, which calls SUB2, which idles at JMP-self. The tracker reports two " +
                "pushed frames (caller-PC of SUB1 = $F000, caller-PC of SUB2 = $F010 — call site inside SUB1).");

            (Generic6502Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramNested();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0xF000] = "MAIN",
                [0xF010] = "SUB1",
                [0xF020] = "SUB2",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");
            machine.Cpu.ClearStopMode();

            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled in SUB2's idle loop at $F022");
            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordDapSymbolList(Fixture, client);

            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x99));
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF022));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB2"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("SUB1"));
            Assert.That(stack.StackFrames[2].Name, Does.Contain("MAIN"));

            DapTestReporter.EndTest(Fixture, "A=$99 ✅, PC=$F022 (idle in SUB2) ✅, stackFrames.Count=3 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void TailCall_OnlyOneFrame_BecauseInnerWasReachedViaJmp()
        {
            DapTestReporter.BeginTest(Fixture, "Tail call via JMP — only OUTER's frame on tracker",
                "MAIN JSRs into OUTER, which immediately JMPs into INNER. Because JMP doesn't push a return " +
                "address, the tracker only sees the original OUTER JSR — depth = 1, not 2. This exercises " +
                "the tracker's selectivity: only real calls push frames.");

            (Generic6502Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramTailCall();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0xF000] = "MAIN",
                [0xF010] = "OUTER",
                [0xF020] = "INNER",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");
            machine.Cpu.ClearStopMode();

            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled in INNER's idle loop at $F022 — tracker shows only OUTER's frame");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xAA));
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF022));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(2),
                "Only ONE JSR was issued — current frame + MAIN's frame = 2 total.");
            Assert.That(stack.StackFrames[0].Name, Does.Contain("INNER"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("MAIN"));

            DapTestReporter.EndTest(Fixture, "A=$AA ✅, PC=$F022 ✅, stackFrames.Count=2 ✅ (no spurious frame for tail-called INNER)");
            session.Detach();
            client.Dispose();
        }
    }
}
