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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 mid-execution debugger attach.
    /// </summary>
    /// <remarks>
    /// Pins the ADR 0001 pure-tracker limit: when the CPU has been running CALLs and RETs before the DAP session
    /// attaches, the tracker has NO history, so the post-attach stack trace reports only the current PC even if the
    /// guest is genuinely nested. Future hybrid mode will lift this; this fixture migrates then.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapMidAttachTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void MidExecutionAttach_StackTraceShowsCurrentPcOnly_NoFakeHistory()
        {
            DapTestReporter.BeginTest(Fixture, "Mid-execution attach — tracker has no history, DAP reports current PC only",
                "Runs the nested program a few instructions WITHOUT the DAP session attached, " +
                "stopping while the CPU is paused inside SUB2 (mid-call). THEN attaches the DAP " +
                "session and sends a stackTrace request. Per ADR 0001 (pure-tracker source-of-truth) " +
                "the tracker missed every prior CALL so DAP returns only the current PC — no fake " +
                "frames invented from memory. This test pins the contract so a future hybrid-mode " +
                "implementation can replace the assertion deliberately.");

            // Step 1: build machine WITHOUT a debugger.
            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = NestedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "SUB1",
                    [0x0020] = "SUB2",
                });

            // Step 2: run through CALLs into SUB2's LD A,$99 — tracker is null,
            // so frames go unrecorded, but the hardware stack still pushes.
            for (int i = 0; i < 20; i++)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc == 0x0022) break;
            }
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x99),
                "LD A,$99 must have set A = $99 before mid-attach.");
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0022),
                "Mid-attach PC should be at SUB2's RET — depth = 2 on the actual hardware stack.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-attach state — CPU paused inside SUB2 (PC = $0022, A = $99). The hardware "
                + "stack holds two return addresses but the tracker has NO history because no "
                + "debugger was attached during the CALLs.");

            // Step 3: attach DAP session NOW.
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
                + "Documented limit of pure-tracker architecture (ADR 0001).");

            // Step 5: keep running — RET pops a frame the tracker never saw.
            machine.Cpu.ClearStopMode();
            machine.Z80.ExecuteOne(); // RET from SUB2 → SUB1 at $0013
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0013));

            DapTestReporter.EndTest(Fixture,
                "Mid-attach correctly reports 1 frame (current PC) — no fake-history invention. "
                + "Lifted via ADR 0001 to hybrid mode whenever ND-100 / OS-context machines land.");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Same nested program as the StepOut fixture — MAIN→SUB1→SUB2 with
        // SUB2 doing LD A,$99 + RET, all binary-compatible with 8080.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HALT
        //   $0010  CD 20 00        CALL $0020
        //   $0013  C9              RET
        //   $0020  3E 99           LD   A, $99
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
    }
}
