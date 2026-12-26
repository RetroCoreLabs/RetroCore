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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Pins ADR 0001 behaviour for mid-execution debugger attach: when the CPU
    /// has been running JSRs and RTSs before the DAP session attaches, the
    /// tracker has NO history, so the post-attach stack trace reports only
    /// the current PC even if the guest is genuinely nested. The pure-tracker
    /// architecture (no memory unwinding) is the documented limit; this test
    /// exists so a future regression that silently "fixes" mid-attach by
    /// inventing fake frames trips an alarm.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapMidAttachTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Same nested-returning program as the stepOut tests.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L     ; MAIN -> SUB1
        //   $1006  60 FE               BRA  *             ; final idle
        //   $1010  4E B9 00 00 10 20   JSR  ($1020).L     ; SUB1 -> SUB2
        //   $1016  4E 75               RTS
        //   $1020  70 99               MOVEQ #-103, D0    ; SUB2
        //   $1022  4E 75               RTS
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x24];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x10] = 0x4E; p[0x11] = 0xB9; p[0x12] = 0x00; p[0x13] = 0x00; p[0x14] = 0x10; p[0x15] = 0x20;
            p[0x16] = 0x4E; p[0x17] = 0x75;
            p[0x20] = 0x70; p[0x21] = 0x99;
            p[0x22] = 0x4E; p[0x23] = 0x75;
            return p;
        }

        [Test]
        public void MidExecutionAttach_StackTraceShowsCurrentPcOnly_NoFakeHistory()
        {
            DapTestReporter.BeginTest(Fixture, "Mid-execution attach — tracker has no history, DAP reports current PC only",
                "Runs the nested program a few instructions WITHOUT the DAP session attached, " +
                "stopping while the CPU is paused inside SUB2 (mid-call). THEN attaches the DAP " +
                "session and sends a stackTrace request. Per ADR 0001 (pure-tracker source-of-truth) " +
                "the tracker missed every prior JSR so DAP returns only the current PC — no fake " +
                "frames invented from the supervisor stack memory. This test pins that behaviour so " +
                "a future hybrid-mode implementation that adds memory unwinding can replace the " +
                "assertion deliberately.");

            // Step 1: build machine WITHOUT a debugger.
            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = NestedProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [Origin] = "MAIN",
                    [Origin + 0x10u] = "SUB1",
                    [Origin + 0x20u] = "SUB2",
                }, origin: (ushort)Origin);

            // Step 2: run the CPU through the outer JSR + inner JSR + the
            // MOVEQ inside SUB2. The tracker is null at this point (no
            // debugger attached), so no frames get recorded — but the
            // hardware stack does push the return addresses.
            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 20; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                uint pc = machine.MC68K.Registers.PC;
                if (pc == Origin + 0x22u) break; // After MOVEQ — about to RTS from SUB2.
            }
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFF99u),
                "MOVEQ #$99 must have sign-extended to D0 = $FFFFFF99 before mid-attach.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x22u),
                "Mid-attach PC should be at SUB2's RTS — depth = 2 on the actual hardware stack.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-attach state — CPU paused inside SUB2 (PC = $" + machine.MC68K.Registers.PC.ToString("X8")
                + ", D0 = $FFFFFF99). The supervisor stack holds two return addresses but the tracker "
                + "has NO history because no debugger was attached during the JSRs.");

            // Step 3: attach the DAP session NOW — after the JSRs have already executed.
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
            // to Is.EqualTo(3) and the test description above moves to past
            // tense.
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Pure-tracker architecture (ADR 0001) cannot reconstruct frames from memory. "
                + "DAP must NOT invent fake frames — only the current PC is reported.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordStep(Fixture, machine,
                "Post-attach DAP stackTrace returned exactly 1 frame — the current PC. The two "
                + "still-pending return addresses on the supervisor stack are invisible to the tracker. "
                + "This is the documented limit of the pure-tracker architecture (see ADR 0001).");

            DapTestReporter.EndTest(Fixture,
                "Mid-attach correctly reports 1 frame (current PC) — no fake-history invention. "
                + "Lifts to hybrid mode when ADR 0001 follow-up lands.");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
