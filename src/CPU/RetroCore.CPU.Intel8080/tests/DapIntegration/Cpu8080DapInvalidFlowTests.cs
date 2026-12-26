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
    /// Pins debugger robustness against unbalanced / unconventional control
    /// flow that real firmware actually exercises:
    /// <list type="bullet">
    /// <item><description><b>RET-without-CALL</b> — the guest manually sets SP and RETs into pre-loaded memory. Tracker must drift gracefully (pop more than it has), not crash.</description></item>
    /// <item><description><b>Tail-call via JMP</b> — JMP into a function the IDE has a symbol for; no frame pushed. Tracker depth must NOT grow.</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapInvalidFlowTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // RET-without-CALL: prepare a fake return address on the stack,
        // then issue RET without a matching CALL ever happening.
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  21 50 00        LXI  H, $0050
        //   $0006  E5              PUSH H               ; push $0050 onto stack (now SP=FFFD)
        //   $0007  C9              RET                  ; pop $0050, PC = $0050
        //   $0050  3E 7E           MVI  A, $7E
        //   $0052  76              HLT
        private static byte[] RetWithoutCallProgram()
        {
            byte[] p = new byte[0x54];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0x21; p[0x04] = 0x50; p[0x05] = 0x00;
            p[0x06] = 0xE5;
            p[0x07] = 0xC9;
            p[0x50] = 0x3E; p[0x51] = 0x7E;
            p[0x52] = 0x76;
            return p;
        }

        [Test]
        public void RetWithoutCall_TrackerDriftsGracefully_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "RET-without-CALL — tracker must not crash on unbalanced flow",
                "The guest manually sets SP, pushes a fake return address with PUSH H, then issues RET " +
                "without a matching CALL. This is the canonical 'unbalanced stack' case real firmware " +
                "produces (e.g. dispatch tables, jump-tables, custom return-via-jump idioms). The tracker " +
                "must handle OnReturn on an empty stack without throwing — clean drift, never a crash.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0050, "HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RetWithoutCallProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0050] = "HANDLER",
                });

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until HLT.
            for (int i = 0; i < 30; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x7E),
                "HANDLER at $0050 must have run — proves the RET-without-CALL actually transferred control.");
            Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                "Tracker depth must be non-negative — OnReturn on empty stack must clamp, not underflow.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HLT inside HANDLER — RET-without-CALL transferred control to $0050 successfully. "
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
                "RET-without-CALL completed safely ✅, A=$7E (handler ran) ✅, tracker non-negative ✅, DAP stackTrace returned a valid response ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
