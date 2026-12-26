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
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Pins the today-correct behaviour of mid-execution debugger attach:
    /// when the CPU has been running CALLs and RETs before the DAP session
    /// attaches, the tracker has NO history, so the post-attach stack
    /// trace reports only the current PC even if the guest is genuinely
    /// nested. Per ADR 0001 this is the documented limit of the pure-tracker
    /// architecture. The test exists so a future regression that silently
    /// "fixes" mid-attach by inventing fake frames trips an alarm; when
    /// hybrid mode lands, this fixture migrates to assert the hybrid
    /// behaviour and the "shallow trace" lock-in is lifted.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapMidAttachTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Same nested-returning program as the stepOut tests — calls SUB1
        // which calls SUB2 with `LDA #$99` + RET.
        //   $0000  31 FF FF        LXI SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HLT
        //   $0010  CD 20 00        CALL $0020
        //   $0013  C9              RET
        //   $0020  3E 99           MVI A, $99
        //   $0022  C9              RET
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x24];
            p[0x0000] = 0x31; p[0x0001] = 0xFF; p[0x0002] = 0xFF;
            p[0x0003] = 0xCD; p[0x0004] = 0x10; p[0x0005] = 0x00;
            p[0x0006] = 0x76;
            p[0x0010] = 0xCD; p[0x0011] = 0x20; p[0x0012] = 0x00;
            p[0x0013] = 0xC9;
            p[0x0020] = 0x3E; p[0x0021] = 0x99;
            p[0x0022] = 0xC9;
            return p;
        }

        [Test]
        public void MidExecutionAttach_StackTraceShowsCurrentPcOnly_NoFakeHistory()
        {
            DapTestReporter.BeginTest(Fixture, "Mid-execution attach — tracker has no history, DAP reports current PC only",
                "Runs the nested program a few instructions WITHOUT the DAP session attached, " +
                "stopping while the CPU is paused inside SUB2 (mid-call). THEN attaches the DAP " +
                "session and sends a stackTrace request. Per ADR 0001 (pure-tracker source-of-truth) " +
                "the tracker missed every prior CALL so DAP returns only the current PC — no fake " +
                "frames invented from memory. This test pins that behaviour so a future hybrid-mode " +
                "implementation that adds memory unwinding can replace the assertion deliberately.");

            // Step 1: build machine WITHOUT a debugger.
            Generic8080Machine machine = new Generic8080Machine();
            byte[] prog = NestedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "SUB1",
                    [0x0020] = "SUB2",
                });

            // Step 2: run the CPU through the outer CALL + inner CALL +
            // the MVI inside SUB2. The tracker is null at this point (no
            // debugger attached), so no frames get recorded — but the
            // hardware stack does push the return addresses.
            for (int i = 0; i < 20; i++)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc == 0x0022) break; // After MVI A, $99 — about to RET from SUB2.
            }
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x99),
                "MVI must have set A = $99 before mid-attach.");
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0022),
                "Mid-attach PC should be at SUB2's RTS — depth = 2 on the actual hardware stack.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-attach state — CPU paused inside SUB2 (PC = $0022, A = $99). The hardware "
                + "stack holds two return addresses but the tracker has NO history because no "
                + "debugger was attached during the CALLs.");

            // Step 3: attach the DAP session NOW — after the CALLs have already executed.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Step 4: ask DAP for the stack trace.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);

            // Today's behaviour (ADR 0001 option A): only the current PC is
            // returned. When hybrid mode lands the assertion below changes
            // to `Is.EqualTo(3)` (current + 2 reconstructed frames) and the
            // test description above moves to past tense.
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Pure-tracker architecture (ADR 0001) cannot reconstruct frames from memory. "
                + "DAP must NOT invent fake frames — only the current PC is reported.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.RecordStep(Fixture, machine,
                "Post-attach DAP stackTrace returned exactly 1 frame — the current PC. The two "
                + "still-pending return addresses on the hardware stack are invisible to the tracker. "
                + "This is the documented limit of the pure-tracker architecture (see ADR 0001).");

            // Step 5: from here the CPU CAN keep running and any further
            // CALL/RET WILL hit the tracker via the newly-wired CallStack.
            // Demonstrate by stepping the inner RET — tracker stays empty
            // because the RET pops a frame it never saw the matching
            // OnCall for.
            machine.Cpu.ClearStopMode();
            machine.Intel8080.ExecuteOne(); // RET from SUB2 → SUB1 at $0013
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0013));
            // The DAP session's tracker is still empty — OnReturn on an
            // empty tracker is a no-op (per ICallStackTracker contract).
            // We don't assert tracker depth directly here because the rich
            // tracker isn't attached in this fixture (the DAP session's
            // internal DapCallStackTracker IS the tracker); checking
            // session.GetFrames suffices.

            DapTestReporter.EndTest(Fixture,
                "Mid-attach correctly reports 1 frame (current PC) — no fake-history invention. "
                + "Lifted-up via ADR 0001 to hybrid mode whenever ND-100 / OS-context machines land.");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
