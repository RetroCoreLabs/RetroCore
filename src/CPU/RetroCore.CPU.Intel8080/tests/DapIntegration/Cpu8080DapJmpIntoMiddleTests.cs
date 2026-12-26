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
    /// JMP into the middle of a "function" — not a CALL — so the tracker
    /// must NOT push a frame, and DAP must render the new PC as
    /// "SUB+offset" using the symbol provider's nearest-preceding lookup.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapJmpIntoMiddleTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Program:
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  C3 12 00        JMP  $0012        ; jumps INTO SUB, past its entry at $0010
        //   $0010  3E 11           MVI  A, $11       ; SUB entry — SKIPPED via JMP-into-middle
        //   $0012  3E 22           MVI  A, $22       ; jump-target (SUB+2): we land here, A = $22
        //   $0014  76              HLT
        private static byte[] JmpIntoMiddleProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xC3; p[0x04] = 0x12; p[0x05] = 0x00;
            p[0x10] = 0x3E; p[0x11] = 0x11;
            p[0x12] = 0x3E; p[0x13] = 0x22;
            p[0x14] = 0x76;
            return p;
        }

        [Test]
        public void JmpIntoMiddleOfFunction_TrackerStaysEmpty_DapRendersOffset()
        {
            DapTestReporter.BeginTest(Fixture, "JMP into the middle of SUB — tracker stays empty, DAP shows SUB+offset",
                "Real firmware regularly JMPs into a function past its entry point (jump tables, " +
                "dispatch trampolines, optimised entry shortcuts). Per ADR 0002, JMP must NOT push " +
                "a tracker frame — only CALL does. The DAP stackTrace name must render via the " +
                "symbol provider's nearest-preceding lookup, showing `SUB+0x2` for PC = $0012.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = JmpIntoMiddleProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "SUB",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 20; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }

            // SUB-entry MVI ($3E 11) was SKIPPED; jump-target MVI ($3E 22) ran.
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x22),
                "Execution jumped past SUB's entry — A = $22, not $11.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "JMP must NOT push a tracker frame. Depth stays 0.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HLT — A = $22 (jump-target ran), SUB's entry MVI was skipped. "
                + "Tracker depth = " + tracker.Depth + " (JMP doesn't push a frame).");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Only the current frame — no JMP-induced fake frame.");
            // The current frame should resolve to "SUB+offset" because PC
            // (post-HLT = $0015) is past SUB's entry at $0010, and SUB is
            // the nearest-preceding symbol.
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
