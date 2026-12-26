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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Pins ADR 0001 behaviour for mid-execution debugger attach on the 6809:
    /// when the CPU has been running JSRs / RTSs before the DAP session
    /// attaches, the tracker has NO history so the post-attach stack trace
    /// reports only the current PC even if the guest is genuinely nested.
    /// The pure-tracker architecture (no memory unwinding) is the documented
    /// limit; this test pins it so a regression that silently invents fake
    /// frames trips an alarm.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapMidAttachTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Nested-returning program — MAIN -> SUB1 -> SUB2 with LDA + RTS.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 10     JSR  $F010 (SUB1)
        //   $F007  20 FE        BRA  *
        //   $F010  BD F0 20     JSR  $F020 (SUB2)
        //   $F013  39           RTS
        //   $F020  86 99        LDA  #$99
        //   $F022  39           RTS
        private static byte[] NestedProgram()
        {
            byte[] p = new byte[0x23];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0xBD; p[0x11] = 0xF0; p[0x12] = 0x20;
            p[0x13] = 0x39;
            p[0x20] = 0x86; p[0x21] = 0x99;
            p[0x22] = 0x39;
            return p;
        }

        [Test]
        public void MidExecutionAttach_StackTraceShowsCurrentPcOnly_NoFakeHistory()
        {
            DapTestReporter.BeginTest(Fixture, "Mid-execution attach — tracker has no history, DAP reports current PC only",
                "Runs the nested program without the DAP session attached, stopping while the CPU " +
                "is paused inside SUB2 (mid-call). Then attaches the DAP session and sends a " +
                "stackTrace request. Per ADR 0001 the tracker missed every prior JSR so DAP returns " +
                "only the current PC — no fake frames invented from the system-stack memory. Pins " +
                "that behaviour so a future hybrid-mode implementation can replace the assertion.");

            // Step 1: build machine WITHOUT a debugger.
            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = NestedProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF010] = "SUB1",
                    [0xF020] = "SUB2",
                }, origin: 0xF000);

            // Step 2: run through the outer JSR + inner JSR + the LDA inside SUB2.
            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 20; i++)
            {
                machine.MC6809.ExecuteOne();
                uint pc = machine.MC6809.Registers.PC;
                if (pc == 0xF022) break;     // At SUB2's RTS.
            }
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x99),
                "LDA #$99 must have loaded A before mid-attach.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF022),
                "Mid-attach PC should be at SUB2's RTS — depth = 2 on the actual hardware stack.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-attach state — CPU paused inside SUB2 (PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + ", A = $99). The system stack holds two return addresses but the tracker has NO "
                + "history because no debugger was attached during the JSRs.");

            // Step 3: attach the DAP session NOW.
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Step 4: ask DAP for the stack trace.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);

            // Today's behaviour (ADR 0001 option A): only the current PC is
            // returned. When hybrid mode lands the assertion below changes.
            Assert.That(stack.StackFrames.Count, Is.EqualTo(1),
                "Pure-tracker architecture (ADR 0001) cannot reconstruct frames from memory. "
                + "DAP must NOT invent fake frames — only the current PC is reported.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.RecordStep(Fixture, machine,
                "Post-attach DAP stackTrace returned exactly 1 frame — the current PC. The two "
                + "still-pending return addresses on the system stack are invisible to the tracker.");

            DapTestReporter.EndTest(Fixture,
                "Mid-attach correctly reports 1 frame (current PC) — no fake-history invention.");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
