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
    /// Pins debugger robustness against unbalanced / unconventional control
    /// flow that real 68K firmware actually exercises:
    /// <list type="bullet">
    /// <item><description><b>RTS-without-JSR</b> — guest manually pushes a longword return address and RTSs into pre-loaded memory. Tracker must drift gracefully (pop more than it has), not crash.</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapInvalidFlowTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // RTS-without-JSR: push a fake 32-bit return address via
        // MOVE.L #$00001050, -(A7), then RTS pops it and lands at $1050.
        //   $1000  2F 3C 00 00 10 50   MOVE.L #$00001050, -(A7)  ; push fake return PC
        //   $1006  4E 75               RTS                        ; pops $1050 -> PC=$1050
        //   $1008  60 FE               BRA  *                     ; never reached
        //   $1050  70 7E               MOVEQ #$7E, D0             ; HANDLER
        //   $1052  60 FE               BRA  *                     ; idle
        private static byte[] RtsWithoutJsrProgram()
        {
            byte[] p = new byte[0x54];
            p[0x00] = 0x2F; p[0x01] = 0x3C; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x50;
            p[0x06] = 0x4E; p[0x07] = 0x75;
            p[0x08] = 0x60; p[0x09] = 0xFE;
            p[0x50] = 0x70; p[0x51] = 0x7E;
            p[0x52] = 0x60; p[0x53] = 0xFE;
            return p;
        }

        [Test]
        public void RtsWithoutJsr_TrackerDriftsGracefully_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "RTS-without-JSR — tracker must not crash on unbalanced flow",
                "The guest manually pushes a 32-bit return address via MOVE.L #imm, -(A7), then issues " +
                "RTS without a matching JSR. Canonical 'unbalanced stack' case real firmware produces " +
                "(dispatch tables, jump-tables, custom return-via-jump idioms, exception trampolines). " +
                "The tracker must handle OnReturn on an empty stack without throwing — clean drift, " +
                "never a crash.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x50u, "HANDLER");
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
                    [Origin] = "MAIN",
                    [Origin + 0x50u] = "HANDLER",
                }, origin: (ushort)Origin);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until HANDLER's idle.
            for (int i = 0; i < 30; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x52u) break;
            }
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x0000007Eu),
                "HANDLER at $1050 must have run — proves the RTS-without-JSR actually transferred control.");
            Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                "Tracker depth must be non-negative — OnReturn on empty stack must clamp, not underflow.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After idle inside HANDLER — RTS-without-JSR transferred control to $1050 successfully. "
                + "Tracker depth = " + tracker.Depth + " (unbalanced flow tolerated; no crash).");

            // DAP stackTrace should still respond cleanly.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True,
                "DAP stackTrace must succeed even after unbalanced control flow.");
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.GreaterThanOrEqualTo(1),
                "DAP must return at least the current frame, never zero or negative.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "RTS-without-JSR completed safely OK, D0=$7E (handler ran) OK, tracker non-negative OK, "
                + "DAP stackTrace returned a valid response OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
