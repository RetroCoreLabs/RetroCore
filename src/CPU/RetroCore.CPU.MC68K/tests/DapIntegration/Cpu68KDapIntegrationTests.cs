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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// DAP integration tests for the Motorola MC68000. Programs load at
    /// $00001000 with SSP seeded to $000FFFFC and the PC reset vector
    /// patched to the load origin. Each program ends with a <c>BRA *</c>
    /// (0x60FE) idle loop so the run loop pins at a known PC.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapIntegrationTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin; // $00001000

        [OneTimeSetUp]
        public void InitReport()
        {
            DapTestReporter.BeginFixture(Fixture, "Motorola MC68000 DAP Integration Tests");
        }

        [OneTimeTearDown]
        public void FlushReport()
        {
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            TestContext.Out.WriteLine("DapTestReport written to: " + outPath);
        }

        // ── Programs ───────────────────────────────────────────────────────

        // Basic JSR / RTS — JSR (xxx).L absolute encoding.
        //   $1000  4E B9 00 00 10 10   JSR  ($00001010).L     ; -> MAIN
        //   $1006  60 FE               BRA  *                  ; idle after RTS
        //   $1010  70 77               MOVEQ #$77, D0          ; MAIN: D0 := $00000077 (sign-extended)
        //   $1012  4E 75               RTS                     ; -> $1006
        private static byte[] ProgramBasic()
        {
            byte[] p = new byte[0x14];
            // JSR (xxx).L $00001010
            p[0x00] = 0x4E; p[0x01] = 0xB9;
            p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            // BRA *
            p[0x06] = 0x60; p[0x07] = 0xFE;
            // MAIN @ $1010
            p[0x10] = 0x70; p[0x11] = 0x77;
            // RTS
            p[0x12] = 0x4E; p[0x13] = 0x75;
            return p;
        }

        // Nested JSR — idles inside SUB2.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L          ; -> SUB1
        //   $1006  60 FE               BRA  *
        //   $1010  4E B9 00 00 10 20   JSR  ($1020).L          ; SUB1: -> SUB2
        //   $1016  4E 75               RTS
        //   $1020  70 99               MOVEQ #-103, D0         ; D0 := $FFFFFF99
        //   $1022  60 FE               BRA  *                  ; SUB2 idles, depth = 2
        private static byte[] ProgramNested()
        {
            byte[] p = new byte[0x24];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x10] = 0x4E; p[0x11] = 0xB9; p[0x12] = 0x00; p[0x13] = 0x00; p[0x14] = 0x10; p[0x15] = 0x20;
            p[0x16] = 0x4E; p[0x17] = 0x75;
            p[0x20] = 0x70; p[0x21] = 0x99;
            p[0x22] = 0x60; p[0x23] = 0xFE;
            return p;
        }

        // BSR.W — 4-byte branch-to-subroutine.
        //   $1000  61 00 00 0E         BSR.W +$0E              ; -> $100E + 2 = $1010 — wait
        // BSR semantics in MC68KCpu: target = (PC after fetching disp word) - 2 + disp.
        // After 61 00 fetch, PC = $1002; after disp fetch, PC = $1004 (returnAddr).
        // target = $1004 - 2 + disp = $1002 + disp. To reach $1010, disp = +$0E.
        //   $1000  61 00 00 0E         BSR.W +$0E              ; -> $1010 (returnPc = $1004)
        //   $1004  60 FE               BRA  *
        //   $1010  70 55               MOVEQ #$55, D0
        //   $1012  4E 75               RTS                     ; -> $1004
        private static byte[] ProgramBsr()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x61; p[0x01] = 0x00; p[0x02] = 0x00; p[0x03] = 0x0E;
            p[0x04] = 0x60; p[0x05] = 0xFE;
            p[0x10] = 0x70; p[0x11] = 0x55;
            p[0x12] = 0x4E; p[0x13] = 0x75;
            return p;
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static (Generic68KMachine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        private static void RunUntilIdle(Generic68KMachine m, int instructions)
        {
            uint prev = 0xFFFFFFFFu;
            int stable = 0;
            for (int i = 0; i < instructions; i++)
            {
                m.MC68K.ExecuteOne();
                uint pc = m.MC68K.Registers.PC;
                if (pc == prev) { stable++; if (stable >= 2) return; }
                else { stable = 0; prev = pc; }
            }
        }

        private static void AttachSymbols(Generic68KMachine m, Dictionary<uint, string> syms)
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
                "Loads at $1000: JSR ($1010).L into MAIN, MAIN MOVEQs $77 into D0, RTS back to the " +
                "BRA-self idle at $1006. Tracker should be empty after RTS balances the JSR.");

            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramBasic();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [Origin] = "ENTRY",
                [Origin + 0x10u] = "MAIN",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: (ushort)Origin);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state — PC follows reset vector to $1000");

            machine.Cpu.ClearStopMode();
            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled at the $1006 idle loop after RTS");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000077u));
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "JSR + RTS balanced — only the current frame remains.");

            DapTestReporter.EndTest(Fixture, "D0=$77 OK, PC=$1006 (idle) OK, stackFrames.Count=1 OK");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Nested_ThreeFramesAtSub2()
        {
            DapTestReporter.BeginTest(Fixture, "Nested JSR / JSR — idle inside SUB2",
                "MAIN JSRs SUB1, SUB1 JSRs SUB2, SUB2 sets D0 := $FFFFFF99 (sign-extended MOVEQ #-103) " +
                "and idles on BRA-self. Tracker holds two pushed frames; DAP stackTrace returns three " +
                "(current + both call sites).");

            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramNested();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x10u] = "SUB1",
                [Origin + 0x20u] = "SUB2",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: (ushort)Origin);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled in SUB2's idle loop at $1022");
            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordDapSymbolList(Fixture, client);

            // MOVEQ #$99, D0 sign-extends byte $99 to $FFFFFF99.
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFF99u));
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x22u));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB2"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("SUB1"));
            Assert.That(stack.StackFrames[2].Name, Does.Contain("MAIN"));

            DapTestReporter.EndTest(Fixture, "D0=$FFFFFF99 OK, PC=$1022 OK, stackFrames.Count=3 OK");
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void Bsr_WordDisplacement_PopsCorrectly()
        {
            DapTestReporter.BeginTest(Fixture, "BSR.W — word-displacement branch-to-subroutine",
                "MC68000-specific: BSR.W is 4 bytes total — opcode 6100 plus a 16-bit signed displacement " +
                "applied relative to (PC after the BSR.W opcode word). Tracker must record the correct " +
                "callerPc ($1000) and returnPc ($1004) even though the call site is shorter than JSR.L.");

            (Generic68KMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            byte[] prog = ProgramBsr();
            machine.MountProgram(prog);
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x10u] = "BSR_TARGET",
            };
            AttachSymbols(machine, syms);

            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: (ushort)Origin);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            RunUntilIdle(machine, 50);

            DapTestReporter.RecordStep(Fixture, machine, "Settled at $1004 idle loop after RTS");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000055u));
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x04u));

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "BSR + RTS balanced — only current frame remains.");

            DapTestReporter.EndTest(Fixture, "D0=$55 OK, PC=$1004 (idle) OK, stackFrames.Count=1 OK");
            session.Detach();
            client.Dispose();
        }
    }
}
