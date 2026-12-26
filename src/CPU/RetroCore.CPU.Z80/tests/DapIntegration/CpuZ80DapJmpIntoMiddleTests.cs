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
    /// Z80 JP into the middle of a "function" — not a CALL — so the tracker
    /// must NOT push a frame, and DAP must render the new PC as
    /// "SUB+offset" via the symbol provider's nearest-preceding lookup.
    /// Mirrors <c>Cpu8080DapJmpIntoMiddleTests</c>; JP nn = $C3 on Z80, same
    /// opcode as 8080 JMP.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapJmpIntoMiddleTests
    {
        private const string Fixture = "Z80.DapIntegration";

        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  C3 12 00        JP   $0012        ; jumps INTO SUB, past its entry at $0010
        //   $0010  3E 11           LD   A, $11       ; SUB entry — SKIPPED via JP-into-middle
        //   $0012  3E 22           LD   A, $22       ; jump-target (SUB+2): land here, A = $22
        //   $0014  76              HALT
        private static byte[] JpIntoMiddleProgram()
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
        public void JpIntoMiddleOfFunction_TrackerStaysEmpty_DapRendersOffset()
        {
            DapTestReporter.BeginTest(Fixture, "JP into the middle of SUB — tracker stays empty, DAP shows SUB+offset",
                "Real firmware regularly JPs into a function past its entry (jump tables, dispatch " +
                "trampolines, optimised entry shortcuts). Per ADR 0002, JP must NOT push a tracker " +
                "frame — only CALL does. The DAP stackTrace name must render via the symbol " +
                "provider's nearest-preceding lookup, showing `SUB+0x2` for PC = $0012.");

            GenericZ80Machine machine = new GenericZ80Machine();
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

            byte[] prog = JpIntoMiddleProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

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
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.stopMode != StopMode.NONE) break;
            }

            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x22),
                "Execution jumped past SUB's entry — A = $22, not $11.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "JP must NOT push a tracker frame. Depth stays 0.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HALT — A = $22 (jump-target ran), SUB's entry LD A,$11 was skipped. "
                + "Tracker depth = " + tracker.Depth + " (JP doesn't push a frame).");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Only the current frame — no JP-induced fake frame.");
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB"),
                "DAP frame name must resolve to the nearest-preceding symbol — SUB.");
            Assert.That(stack.StackFrames[0].Name, Does.Contain("+"),
                "Name must show '+offset' since PC isn't at SUB's start.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "A=$22 (JP target ran) ✅, tracker depth = 0 (no fake frame) ✅, DAP renders SUB+offset ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
