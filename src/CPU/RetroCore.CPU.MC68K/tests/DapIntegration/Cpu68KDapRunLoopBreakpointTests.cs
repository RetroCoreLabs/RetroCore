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
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Regression: <c>machine.Run()</c> MUST honor verified DAP breakpoints.
    /// The GUI client uses <c>continue</c>, which clears StopMode and lets
    /// the host's worker thread call <c>machine.Run(N)</c>. The Run loop
    /// goes through <c>cpu.ExecuteOneSafe()</c> which calls <c>ExecuteOne</c>
    /// which has <c>CheckBreakpointAndHaltIfHit()</c> at the top. Existing
    /// MC68K DAP fixtures drive the CPU via direct <c>cpu.ExecuteOneSafe()</c>
    /// calls bypassing the machine's Run loop — this fixture pins the Run-loop
    /// path the GUI actually uses.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapRunLoopBreakpointTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Same shape as the integration-test ProgramBasic: JSR + MOVEQ + RTS.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L           ; -> MAIN
        //   $1006  60 FE               BRA  *                    ; idle
        //   $1010  70 77               MOVEQ #$77, D0
        //   $1012  4E 75               RTS                       ; -> $1006
        private static byte[] Program()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x10] = 0x70; p[0x11] = 0x77;
            p[0x12] = 0x4E; p[0x13] = 0x75;
            return p;
        }

        [Test]
        public void MachineRun_HonorsInstructionBreakpoint_AndStopsAtRequestedPc()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors instruction breakpoints",
                "Pins the contract that bit us in real GUI use: install an instruction BP via DAP, " +
                "continue, then let the machine's Run loop tick. The CPU MUST halt at the BP " +
                "address — Run must consult cpu.Debugger.ShouldBreak before each ExecuteOne. " +
                "Existing fixtures called cpu.ExecuteOneSafe() directly, bypassing the Run loop " +
                "and hiding this bug from CI.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(Program());

            // Install a BP at $1012 (the RTS inside SUB at MAIN target).
            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>
                    {
                        new InstructionBreakpoint { InstructionReference = "0x1012" }
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);
            SetBreakpointsResponseBody bpResp = DapClient.DeserializeBody<SetBreakpointsResponseBody>(setBpRaw);
            Assert.That(bpResp.Breakpoints, Is.Not.Null);
            Assert.That(bpResp.Breakpoints!.Count, Is.EqualTo(1));
            Assert.That(bpResp.Breakpoints[0].Verified, Is.True, "BP at $1012 must be verified.");

            machine.Cpu.ClearStopMode();

            long executed = machine.Run(maxInstructions: 50);

            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x12u),
                "CPU must have halted exactly at the BP address ($1012), not past it.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED),
                "BP hit must transition CpuBase.StopMode to PAUSED so DAP emits stopped/breakpoint.");
            Assert.That(machine.Cpu.LastStopReason, Does.Contain("breakpoint").IgnoreCase,
                "LastStopReason should describe the breakpoint hit.");
            Assert.That(executed, Is.LessThan(50),
                "Run should have returned early due to BP, not exhausted maxInstructions.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50): PC = $" + machine.MC68K.Registers.PC.ToString("X8")
                + ", instructions executed = " + executed
                + ", StopMode = " + machine.Cpu.StopMode);

            DapTestReporter.EndTest(Fixture,
                "machine.Run honored BP at $1012 OK, halted exactly at BP OK, executed < 50 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_WithNoBreakpoints_RunsThroughToHalt()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop with no BPs runs through to BRA-self idle",
                "Negative control: with no breakpoints installed, machine.Run must execute past " +
                "every PC the program visits and stop only via budget exhaustion (BRA-self idles " +
                "without halting StopMode on 68K). Proves the BP check doesn't trigger spuriously.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            machine.MountProgram(Program());

            machine.Cpu.ClearStopMode();
            long executed = machine.Run(maxInstructions: 50);

            // No BP → no PAUSED state. 68K BRA-self does not set StopMode; the
            // budget naturally exhausts. PC ends at the BRA-self idle.
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u),
                "CPU must have settled at the BRA-self idle at $1006 after RTS unwound the JSR.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE),
                "No BP installed → CPU never enters PAUSED.");
            Assert.That(executed, Is.EqualTo(50),
                "Without BP and without HLT, Run exhausts its budget.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50) with no BPs: PC = $" + machine.MC68K.Registers.PC.ToString("X8")
                + ", executed = " + executed + ", StopMode = " + machine.Cpu.StopMode);

            DapTestReporter.EndTest(Fixture,
                "No BP -> ran through to idle OK, no spurious early stop OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }

        [Test]
        public void MachineRun_HonorsMultipleBreakpoints_StopsAtFirst()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors multiple BPs and stops at the first hit",
                "Install BPs at $1010 (MAIN entry) and $1012 (RTS). The CPU executes the JSR at " +
                "$1000, lands on $1010 = first BP. Run must halt there, BEFORE reaching $1012.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(Program());

            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>
                    {
                        new InstructionBreakpoint { InstructionReference = "0x1010" },
                        new InstructionBreakpoint { InstructionReference = "0x1012" },
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(maxInstructions: 50);

            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u),
                "CPU must halt at $1010 — the FIRST BP encountered, not $1012.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run with BPs at $1010 + $1012: stopped at $"
                + machine.MC68K.Registers.PC.ToString("X8"));
            DapTestReporter.EndTest(Fixture,
                "First-hit BP wins (halted at $1010, not $1012) OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_AfterBreakpointHit_CanResumeAndContinue()
        {
            DapTestReporter.BeginTest(Fixture, "Resume after BP hit — second Run continues past the BP",
                "After a BP halts execution, clearing the BP and ClearStopMode then calling Run again " +
                "must continue execution from where it stopped. Pinning the contract so future " +
                "implementations don't try to silently skip past a BP on resume (which would be " +
                "wrong — IDEs explicitly toggle BPs around resume).");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(Program());

            // BP at MAIN entry $1010.
            client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>
                    {
                        new InstructionBreakpoint { InstructionReference = "0x1010" }
                    }
                });

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u),
                "First Run halts at BP $1010.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));

            // Resume contract: remove the BP first, then Run again.
            DapResponse clearBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>()
                });
            Assert.That(clearBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            // Should now run through MOVEQ + RTS + idle.
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000077u),
                "MOVEQ #$77, D0 ran on resume — D0 = $77.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u),
                "After RTS unwinds the JSR, PC settles at the BRA-self idle.");

            DapTestReporter.RecordStep(Fixture, machine,
                "BP hit at $1010, then BP cleared + resumed to completion. Final D0 = $"
                + machine.MC68K.Registers.D0.ToString("X8") + ", PC = $"
                + machine.MC68K.Registers.PC.ToString("X8") + ".");
            DapTestReporter.EndTest(Fixture,
                "BP hit + clear + resume works OK, D0=$77 proves the full path executed OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
