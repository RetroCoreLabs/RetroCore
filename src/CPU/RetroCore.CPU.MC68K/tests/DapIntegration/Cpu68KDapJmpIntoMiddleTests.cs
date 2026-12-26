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
    /// JMP into the middle of a "function" — not a JSR — so the tracker
    /// must NOT push a frame, and DAP must render the new PC as
    /// "SUB+offset" using the symbol provider's nearest-preceding lookup.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapJmpIntoMiddleTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Program:
        //   $1000  4E F9 00 00 10 14   JMP  ($1014).L           ; jumps INTO SUB, past its entry at $1010
        //   $1006  60 FE               BRA  *                    ; never reached
        //   $1010  70 11               MOVEQ #$11, D0            ; SUB entry — SKIPPED via JMP-into-middle
        //   $1012  60 FE               BRA  *                    ; SUB entry's idle (skipped)
        //   $1014  70 22               MOVEQ #$22, D0            ; jump-target (SUB+4): we land here
        //   $1016  60 FE               BRA  *                    ; idle
        private static byte[] JmpIntoMiddleProgram()
        {
            byte[] p = new byte[0x18];
            p[0x00] = 0x4E; p[0x01] = 0xF9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x14;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x10] = 0x70; p[0x11] = 0x11;
            p[0x12] = 0x60; p[0x13] = 0xFE;
            p[0x14] = 0x70; p[0x15] = 0x22;
            p[0x16] = 0x60; p[0x17] = 0xFE;
            return p;
        }

        [Test]
        public void JmpIntoMiddleOfFunction_TrackerStaysEmpty_DapRendersOffset()
        {
            DapTestReporter.BeginTest(Fixture, "JMP into the middle of SUB — tracker stays empty, DAP shows SUB+offset",
                "Real 68K firmware regularly JMPs into a function past its entry point (jump tables, " +
                "dispatch trampolines, optimised entry shortcuts). Per ADR 0002, JMP must NOT push " +
                "a tracker frame — only JSR/BSR do. The DAP stackTrace name must render via the " +
                "symbol provider's nearest-preceding lookup, showing SUB+offset for PC = $1014.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = JmpIntoMiddleProgram();
            machine.MountProgram(prog);

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [Origin] = "MAIN",
                    [Origin + 0x10u] = "SUB",
                }, origin: (ushort)Origin);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 20; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x16u) break;
            }

            // SUB-entry MOVEQ #$11 was SKIPPED; jump-target MOVEQ #$22 ran.
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000022u),
                "Execution jumped past SUB's entry — D0 = $22, not $11.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "JMP must NOT push a tracker frame. Depth stays 0.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x16u),
                "PC settles at the BRA-self idle past the jump-target MOVEQ.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After idle — D0 = $22 (jump-target ran), SUB's entry MOVEQ was skipped. "
                + "Tracker depth = " + tracker.Depth + " (JMP doesn't push a frame).");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Only the current frame — no JMP-induced fake frame.");
            // PC at idle ($1016) — past SUB's entry at $1010. Should resolve to SUB+offset.
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB"),
                "DAP frame name must resolve to the nearest-preceding symbol — SUB.");
            Assert.That(stack.StackFrames[0].Name, Does.Contain("+"),
                "Name must show '+offset' since PC isn't at SUB's start.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "D0=$22 (JMP target ran) OK, tracker depth = 0 (no fake frame) OK, DAP renders SUB+offset OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
