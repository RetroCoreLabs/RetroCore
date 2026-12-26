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
    /// JMP into the middle of a "function" — not a JSR — so the tracker must
    /// NOT push a frame, and DAP must render the new PC as "SUB+offset" using
    /// the symbol provider's nearest-preceding lookup.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapJmpIntoMiddleTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Program:
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  7E F0 14     JMP  $F014           ; into SUB+4, past entry at $F010
        //   $F007  20 FE        BRA  *               ; never reached
        //   $F010  86 11        LDA  #$11            ; SUB entry — SKIPPED
        //   $F012  20 FE        BRA  *               ; SUB entry's idle (skipped)
        //   $F014  86 22        LDA  #$22            ; jump-target (SUB+4)
        //   $F016  20 FE        BRA  *               ; idle
        private static byte[] JmpIntoMiddleProgram()
        {
            byte[] p = new byte[0x18];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0x7E; p[0x05] = 0xF0; p[0x06] = 0x14;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0x86; p[0x11] = 0x11;
            p[0x12] = 0x20; p[0x13] = 0xFE;
            p[0x14] = 0x86; p[0x15] = 0x22;
            p[0x16] = 0x20; p[0x17] = 0xFE;
            return p;
        }

        [Test]
        public void JmpIntoMiddleOfFunction_TrackerStaysEmpty_DapRendersOffset()
        {
            DapTestReporter.BeginTest(Fixture, "JMP into the middle of SUB — tracker stays empty, DAP shows SUB+offset",
                "Real 6809 firmware regularly JMPs into a function past its entry point (jump tables, " +
                "dispatch trampolines, optimised entry shortcuts). Per ADR 0002, JMP must NOT push " +
                "a tracker frame — only JSR/BSR do. The DAP stackTrace name must render via the " +
                "symbol provider's nearest-preceding lookup, showing SUB+offset for PC = $F014.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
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
                    [0xF000] = "MAIN",
                    [0xF010] = "SUB",
                }, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 20; i++)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF016) break;
            }

            // SUB-entry LDA #$11 was SKIPPED; jump-target LDA #$22 ran.
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x22),
                "Execution jumped past SUB's entry — A = $22, not $11.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "JMP must NOT push a tracker frame. Depth stays 0.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF016),
                "PC settles at the BRA-self idle past the jump-target LDA.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After idle — A = $22 (jump-target ran), SUB's entry LDA was skipped. "
                + "Tracker depth = " + tracker.Depth + " (JMP doesn't push a frame).");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Only the current frame — no JMP-induced fake frame.");
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB"),
                "DAP frame name must resolve to the nearest-preceding symbol — SUB.");
            Assert.That(stack.StackFrames[0].Name, Does.Contain("+"),
                "Name must show '+offset' since PC isn't at SUB's start.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "A=$22 (JMP target ran) OK, tracker depth = 0 (no fake frame) OK, DAP renders SUB+offset OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
