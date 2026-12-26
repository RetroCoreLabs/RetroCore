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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Regression: <c>machine.Run()</c> MUST honor verified DAP breakpoints on
    /// the 6809. The GUI client uses <c>continue</c>, which clears StopMode and
    /// lets the host's worker thread call <c>machine.Run(N)</c>. The Run loop
    /// drives <c>_cpu.ExecuteOne()</c> which has <c>CheckBreakpointAndHaltIfHit</c>
    /// at the top. Existing 6809 DAP fixtures drive the CPU directly via
    /// <c>machine.MC6809.ExecuteOne()</c> — this fixture pins the Run-loop path.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapRunLoopBreakpointTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // JSR + LDA + RTS at $F000.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 10     JSR  $F010
        //   $F007  20 FE        BRA  *
        //   $F010  86 77        LDA  #$77       ; SUB
        //   $F012  39           RTS
        private static byte[] Program()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0x86; p[0x11] = 0x77;
            p[0x12] = 0x39;
            return p;
        }

        [Test]
        public void MachineRun_HonorsInstructionBreakpoint_AndStopsAtRequestedPc()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors instruction breakpoints",
                "Pins the contract that bit GUI integration: install an instruction BP via DAP, " +
                "continue, then let the machine's Run loop tick. The CPU MUST halt at the BP address " +
                "— Run advances via ExecuteOne, which calls CheckBreakpointAndHaltIfHit at the top. " +
                "Existing fixtures called MC6809.ExecuteOne() directly, bypassing the Run loop.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(Program());

            // BP at $F012 (RTS inside SUB).
            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>
                    {
                        new InstructionBreakpoint { InstructionReference = "0xF012" }
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);
            SetBreakpointsResponseBody bpResp = DapClient.DeserializeBody<SetBreakpointsResponseBody>(setBpRaw);
            Assert.That(bpResp.Breakpoints, Is.Not.Null);
            Assert.That(bpResp.Breakpoints!.Count, Is.EqualTo(1));
            Assert.That(bpResp.Breakpoints[0].Verified, Is.True, "BP at $F012 must be verified.");

            machine.Cpu.ClearStopMode();

            long executed = machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF012),
                "CPU must have halted exactly at the BP address ($F012), not past it.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED),
                "BP hit must transition CpuBase.StopMode to PAUSED.");
            Assert.That(machine.Cpu.LastStopReason, Does.Contain("breakpoint").IgnoreCase,
                "LastStopReason should describe the breakpoint hit.");
            Assert.That(executed, Is.LessThan(50),
                "Run should have returned early due to BP, not exhausted maxInstructions.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50): PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + ", instructions executed = " + executed
                + ", StopMode = " + machine.Cpu.StopMode);
            DapTestReporter.EndTest(Fixture,
                "machine.Run honored BP at $F012 OK, halted exactly at BP OK, executed < 50 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_WithNoBreakpoints_RunsThroughToIdle()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop with no BPs settles at BRA-self idle",
                "Negative control: with no breakpoints installed, machine.Run executes past every PC " +
                "the program visits and stops only via budget exhaustion. 6809's BRA-self does not " +
                "set StopMode — the budget naturally exhausts and PC ends at the idle.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            machine.MountProgram(Program());

            machine.Cpu.ClearStopMode();
            long executed = machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "CPU must have settled at the BRA-self idle at $F007 after RTS unwound the JSR.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE),
                "No BP installed → CPU never enters PAUSED.");
            Assert.That(executed, Is.EqualTo(50),
                "Without BP and without HLT-equivalent, Run exhausts its budget.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50) with no BPs: PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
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
                "Install BPs at $F010 (SUB entry) and $F012 (RTS). The CPU executes the JSR, " +
                "lands at $F010 = first BP. Run must halt there, before reaching $F012.");

            Generic6809Machine machine = new Generic6809Machine();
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
                        new InstructionBreakpoint { InstructionReference = "0xF010" },
                        new InstructionBreakpoint { InstructionReference = "0xF012" },
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010),
                "CPU must halt at $F010 — the FIRST BP encountered, not $F012.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run with BPs at $F010 + $F012: stopped at $"
                + ((uint)machine.MC6809.Registers.PC).ToString("X4"));
            DapTestReporter.EndTest(Fixture,
                "First-hit BP wins (halted at $F010, not $F012) OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_AfterBreakpointHit_CanResumeAndContinue()
        {
            DapTestReporter.BeginTest(Fixture, "Resume after BP hit — second Run continues past the BP",
                "After a BP halts execution, clearing the BP + ClearStopMode then calling Run again " +
                "must continue execution from where it stopped. Pinning the contract so future " +
                "implementations don't try to silently skip past a BP on resume — IDEs explicitly " +
                "toggle BPs around resume.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(Program());

            client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>
                    {
                        new InstructionBreakpoint { InstructionReference = "0xF010" }
                    }
                });

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010),
                "First Run halts at BP $F010.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));

            // Clear BP and resume.
            DapResponse clearBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>()
                });
            Assert.That(clearBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x77),
                "LDA #$77 ran on resume — A = $77.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "After RTS unwinds the JSR, PC settles at the BRA-self idle.");

            DapTestReporter.RecordStep(Fixture, machine,
                "BP hit at $F010, then BP cleared + resumed. Final A = $"
                + machine.MC6809.Registers.A.ToString("X2") + ", PC = $"
                + ((uint)machine.MC6809.Registers.PC).ToString("X4") + ".");
            DapTestReporter.EndTest(Fixture,
                "BP hit + clear + resume works OK, A=$77 proves the full path executed OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
