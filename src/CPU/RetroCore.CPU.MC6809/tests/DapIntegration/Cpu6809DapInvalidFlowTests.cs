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
    /// Pins 6809 debugger robustness against unbalanced / unconventional
    /// control flow: <b>RTS-without-JSR</b> — guest manually pushes a 16-bit
    /// return address big-endian and RTSs into pre-loaded memory. Tracker
    /// must drift gracefully (pop more than it has), never crash.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapInvalidFlowTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // RTS-without-JSR via PSHS PC-pair pre-loaded into D.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  CC F0 50     LDD  #$F050           ; D = target PC
        //   $F007  34 06        PSHS B,A              ; push A:B onto S as 16-bit BE word
        //   $F009  39           RTS                    ; pops $F050 -> PC
        //   $F00A  20 FE        BRA  *                 ; never reached
        //   $F050  86 7E        LDA  #$7E              ; HANDLER
        //   $F052  20 FE        BRA  *                 ; idle
        //
        // PSHS B,A pushes A (high) then B (low) — exactly the BE return-PC layout.
        private static byte[] RtsWithoutJsrProgram()
        {
            byte[] p = new byte[0x54];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xCC; p[0x05] = 0xF0; p[0x06] = 0x50;
            p[0x07] = 0x34; p[0x08] = 0x06;
            p[0x09] = 0x39;
            p[0x0A] = 0x20; p[0x0B] = 0xFE;
            p[0x50] = 0x86; p[0x51] = 0x7E;
            p[0x52] = 0x20; p[0x53] = 0xFE;
            return p;
        }

        [Test]
        public void RtsWithoutJsr_TrackerDriftsGracefully_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "RTS-without-JSR — tracker must not crash on unbalanced flow",
                "The guest pushes a 16-bit BE return address via PSHS B,A (with A=high, B=low pre-loaded " +
                "by LDD), then issues RTS without a matching JSR. Canonical 'unbalanced stack' case " +
                "real 6809 firmware produces (dispatch tables, jump tables, return-via-jump idioms). " +
                "The tracker must handle OnReturn on an empty stack without throwing.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF050, "HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RtsWithoutJsrProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF050] = "HANDLER",
                }, origin: 0xF000);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until HANDLER's idle.
            for (int i = 0; i < 30; i++)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF052) break;
            }
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x7E),
                "HANDLER at $F050 must have run — proves the RTS-without-JSR transferred control.");
            Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                "Tracker depth must be non-negative — OnReturn on empty stack must clamp, not underflow.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After idle inside HANDLER — RTS-without-JSR transferred control to $F050. "
                + "Tracker depth = " + tracker.Depth + " (unbalanced flow tolerated; no crash).");

            // DAP stackTrace should still respond cleanly.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True,
                "DAP stackTrace must succeed even after unbalanced control flow.");
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.GreaterThanOrEqualTo(1),
                "DAP must return at least the current frame.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "RTS-without-JSR completed safely OK, A=$7E (handler ran) OK, tracker non-negative OK, DAP stackTrace OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
