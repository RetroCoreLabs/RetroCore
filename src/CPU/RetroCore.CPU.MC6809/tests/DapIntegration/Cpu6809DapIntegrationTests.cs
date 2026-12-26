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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// DAP integration tests for the Motorola MC6809. Programs load at
    /// $F000 (reset-vector-patched); the MC6809 has no HLT — each test ends
    /// with a <c>BRA *</c> idle loop.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapIntegrationTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        [OneTimeSetUp]
        public void InitReport()
        {
            DapTestReporter.BeginFixture(Fixture, "Motorola MC6809 DAP Integration Tests");
        }

        [OneTimeTearDown]
        public void FlushReport()
        {
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            TestContext.Out.WriteLine("DapTestReport written to: " + outPath);
        }

        // ── Programs ───────────────────────────────────────────────────────

        // Basic JSR / RTS.
        //   $F000  10 CE FF 00     LDS  #$FF00       ; init system stack
        //   $F004  BD F0 10        JSR  $F010        ; -> MAIN (3-byte extended JSR)
        //   $F007  20 FE           BRA  $F007        ; idle loop after return
        //   $F010  86 88           LDA  #$88         ; MAIN: A := $88
        //   $F012  39              RTS               ; -> $F007
        private static byte[] ProgramBasic()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;  // LDS #$FF00
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;                  // JSR $F010
            p[0x07] = 0x20; p[0x08] = 0xFE;                                  // BRA *
            p[0x10] = 0x86; p[0x11] = 0x88;                                  // LDA #$88
            p[0x12] = 0x39;                                                  // RTS
            return p;
        }

        // Nested JSR — idles inside SUB2.
        //   $F000  10 CE FF 00     LDS  #$FF00
        //   $F004  BD F0 10        JSR  $F010        ; -> SUB1
        //   $F007  20 FE           BRA  $F007
        //   $F010  BD F0 20        JSR  $F020        ; SUB1: -> SUB2
        //   $F013  39              RTS
        //   $F020  86 99           LDA  #$99
        //   $F022  20 FE           BRA  $F022        ; SUB2 idles, depth = 2
        private static byte[] ProgramNested()
        {
            byte[] p = new byte[0x24];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0xBD; p[0x11] = 0xF0; p[0x12] = 0x20;
            p[0x13] = 0x39;
            p[0x20] = 0x86; p[0x21] = 0x99;
            p[0x22] = 0x20; p[0x23] = 0xFE;
            return p;
        }

        // BSR — 2-byte branch-to-subroutine.
        //   $F000  10 CE FF 00     LDS  #$FF00
        //   $F004  8D 0A           BSR  +10          ; -> $F010 (callerPc = $F004)
        //   $F006  20 FE           BRA  $F006
        //   $F010  86 77           LDA  #$77         ; BSR_TARGET
        //   $F012  39              RTS
        private static byte[] ProgramBsr()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0x8D; p[0x05] = 0x0A;                                  // BSR +10
            p[0x06] = 0x20; p[0x07] = 0xFE;                                  // BRA *
            p[0x10] = 0x86; p[0x11] = 0x77;                                  // LDA #$77
            p[0x12] = 0x39;                                                  // RTS
            return p;
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static (Generic6809Machine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        private static void RunUntilIdle(Generic6809Machine m, int instructions)
        {
            uint prev = 0xFFFFFFFFu;
            int stable = 0;
            for (int i = 0; i < instructions; i++)
            {
                m.MC6809.ExecuteOne();
                uint pc = m.MC6809.Registers.PC;
                if (pc == prev) { stable++; if (stable >= 2) return; }
                else { stable = 0; prev = pc; }
            }
        }

        private static void AttachSymbols(Generic6809Machine m, Dictionary<uint, string> syms)
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) sp.Add(kv.Key, kv.Value);
            m.Cpu.SymbolProvider = sp;
        }

        // ── Tests ──────────────────────────────────────────────────────────

        [Test]
        public void Basic_JsrRts_StackEmptyAfterReturn()
        {
            DapTestReporter.BeginTest(Fixture, "Basic JSR / RTS",
                "Loads at $F000: init S to $FF00, JSR into MAIN, MAIN loads A=$88, RTS back to BRA-self " +
                "idle loop. Tracker should be empty after RTS balances the JSR.");

            (Generic6809Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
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

            machine.Cpu.ClearStopMode();
            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled at the $F007 idle loop after RTS");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x88));
            Assert.That(machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "JSR + RTS balanced — only the current frame remains.");

            DapTestReporter.EndTest(Fixture, "A=$88 ✅, PC=$F007 (idle) ✅, stackFrames.Count=1 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Nested_ThreeFramesAtSub2()
        {
            DapTestReporter.BeginTest(Fixture, "Nested JSR / JSR — idle inside SUB2",
                "MAIN JSRs SUB1, SUB1 JSRs SUB2, SUB2 sets A=$99 and idles on BRA-self. The tracker holds " +
                "two pushed frames; the DAP stackTrace returns three (current + both call sites).");

            (Generic6809Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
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

            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x99));
            Assert.That(machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF022));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB2"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("SUB1"));
            Assert.That(stack.StackFrames[2].Name, Does.Contain("MAIN"));

            DapTestReporter.EndTest(Fixture, "A=$99 ✅, PC=$F022 ✅, stackFrames.Count=3 ✅");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Bsr_TwoByteCall_PopsCorrectly()
        {
            DapTestReporter.BeginTest(Fixture, "BSR — 2-byte branch-to-subroutine",
                "MC6809-specific: BSR uses an 8-bit signed displacement and is only 2 bytes (vs JSR's 3). " +
                "Tracker must record the correct callerPc ($F004) even though the instruction is shorter.");

            (Generic6809Machine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramBsr();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0xF000] = "MAIN",
                [0xF010] = "BSR_TARGET",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled at $F006 idle loop after RTS");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x77));
            Assert.That(machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF006));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "BSR + RTS balanced — only current frame remains.");

            DapTestReporter.EndTest(Fixture, "A=$77 ✅, PC=$F006 (idle) ✅, stackFrames.Count=1 ✅");
            session.Detach();
            client.Dispose();
        }
    }
}
