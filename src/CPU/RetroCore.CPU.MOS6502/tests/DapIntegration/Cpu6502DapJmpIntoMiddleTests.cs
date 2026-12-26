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
    /// JMP into the middle of a "function" — not a JSR — so the tracker must
    /// NOT push a frame, and DAP must render the new PC as "SUB+offset" using
    /// the symbol provider's nearest-preceding lookup.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapJmpIntoMiddleTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Program:
        //   $F000  4C 12 F0        JMP  $F012        ; jumps INTO SUB, past its entry at $F010
        //   $F010  A9 11           LDA  #$11         ; SUB entry — SKIPPED
        //   $F012  A9 22           LDA  #$22         ; jump-target (SUB+2): A = $22
        //   $F014  4C 14 F0        JMP  $F014        ; idle
        private static byte[] JmpIntoMiddleProgram()
        {
            byte[] p = new byte[0x17];
            p[0x00] = 0x4C; p[0x01] = 0x12; p[0x02] = 0xF0;
            p[0x10] = 0xA9; p[0x11] = 0x11;
            p[0x12] = 0xA9; p[0x13] = 0x22;
            p[0x14] = 0x4C; p[0x15] = 0x14; p[0x16] = 0xF0;
            return p;
        }

        [Test]
        public void JmpIntoMiddleOfFunction_TrackerStaysEmpty_DapRendersOffset()
        {
            DapTestReporter.BeginTest(Fixture, "JMP into the middle of SUB — tracker stays empty, DAP shows SUB+offset",
                "Real firmware regularly JMPs into a function past its entry point. Per ADR 0002, JMP " +
                "must NOT push a tracker frame — only JSR does. The DAP stackTrace name must render " +
                "via the symbol provider's nearest-preceding lookup, showing `SUB+0x...` for PC past " +
                "SUB's entry.");

            Generic6502Machine machine = new Generic6502Machine();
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
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 20; i++)
            {
                machine.MOS6502.ExecuteOne();
                if ((uint)machine.MOS6502.Registers.PC == 0xF014
                    && machine.MOS6502.Registers.A == 0x22) break;
            }

            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x22),
                "Execution jumped past SUB's entry — A = $22, not $11.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "JMP must NOT push a tracker frame. Depth stays 0.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Idle at $F014 — A = $22 (jump-target ran), SUB's entry LDA was skipped. "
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
                "A=$22 (JMP target ran) ✅, tracker depth = 0 (no fake frame) ✅, DAP renders SUB+offset ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
