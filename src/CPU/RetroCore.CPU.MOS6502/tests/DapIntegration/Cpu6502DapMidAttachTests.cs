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
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Pins the today-correct behaviour of mid-execution debugger attach on
    /// the 6502: when the CPU has been running JSRs/RTSs before the DAP
    /// session attaches, the tracker has NO history, so the post-attach stack
    /// trace reports only the current PC even if the guest is genuinely
    /// nested. Per ADR 0001 this is the documented limit of the pure-tracker
    /// architecture.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapMidAttachTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Nested-returning program — same shape as the stepOut tests.
        //   $F000  20 10 F0       JSR  $F010
        //   $F003  4C 03 F0       JMP  $F003       ; idle
        //   $F010  20 20 F0       JSR  $F020
        //   $F013  60              RTS
        //   $F020  A9 99           LDA  #$99
        //   $F022  60              RTS
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x23];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0x20; p[0x11] = 0x20; p[0x12] = 0xF0;
            p[0x13] = 0x60;
            p[0x20] = 0xA9; p[0x21] = 0x99;
            p[0x22] = 0x60;
            return p;
        }

        [Test]
        public void MidExecutionAttach_StackTraceShowsCurrentPcOnly_NoFakeHistory()
        {
            DapTestReporter.BeginTest(Fixture, "Mid-execution attach — tracker has no history, DAP reports current PC only",
                "Runs the nested program a few instructions WITHOUT the DAP session attached, " +
                "stopping while the CPU is paused inside SUB2 at the RTS ($F022). THEN attaches the " +
                "DAP session and sends a stackTrace request. Per ADR 0001 (pure-tracker source-of-truth) " +
                "the tracker missed every prior JSR so DAP returns only the current PC — no fake " +
                "frames invented from memory.");

            // Step 1: build machine WITHOUT a debugger.
            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = NestedProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF010] = "SUB1",
                    [0xF020] = "SUB2",
                });

            // Step 2: run until PC = $F022 (RTS inside SUB2, A loaded).
            for (int i = 0; i < 20; i++)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.PC == 0xF022) break;
            }
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x99),
                "LDA must have set A = $99 before mid-attach.");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF022),
                "Mid-attach PC should be at SUB2's RTS — depth = 2 on the actual hardware stack.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-attach state — CPU paused inside SUB2 (PC = $F022, A = $99). The hardware "
                + "stack holds two return addresses but the tracker has NO history because no "
                + "debugger was attached during the JSRs.");

            // Step 3: attach the DAP session NOW.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Step 4: ask DAP for the stack trace.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);

            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Pure-tracker architecture (ADR 0001) cannot reconstruct frames from memory. "
                + "DAP must NOT invent fake frames — only the current PC is reported.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.RecordStep(Fixture, machine,
                "Post-attach DAP stackTrace returned exactly 1 frame — the current PC. The two "
                + "still-pending return addresses on the hardware stack are invisible to the tracker. "
                + "Documented limit of the pure-tracker architecture (see ADR 0001).");

            DapTestReporter.EndTest(Fixture,
                "Mid-attach correctly reports 1 frame (current PC) — no fake-history invention.");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
