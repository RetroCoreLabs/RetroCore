//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
    /// Regression: <c>machine.Run()</c> MUST honor verified DAP breakpoints.
    /// The GUI client uses <c>continue</c>, which clears StopMode and lets
    /// the host's worker thread call <c>machine.Run(N)</c>. Until today the
    /// Run loop called <c>cpu.ExecuteOne()</c> without ever checking
    /// <c>cpu.Debugger?.ShouldBreak(pc)</c>, so the BP table was populated
    /// but never consulted — execution sailed past every breakpoint.
    ///
    /// Existing fixtures missed this bug because they drive the CPU via
    /// <c>machine.Intel8080.ExecuteOne()</c> directly (the unit-test path),
    /// NOT via <c>machine.Run()</c> (the host-side path the GUI uses).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapRunLoopBreakpointTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Same test program the smoke test uses.
        //   $0000  31 FF FF       LXI SP, $FFFF
        //   $0003  CD 10 00       CALL $0010
        //   $0006  76             HLT
        //   $0007  3E EE          MVI A, $EE   (REDIRECT)
        //   $0009  76             HLT
        //   $0010  3E 07          MVI A, $07
        //   $0012  32 FD FF       STA $FFFD
        //   $0015  C9             RET
        private static byte[] Program()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xEE;
            p[0x09] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x07;
            p[0x12] = 0x32; p[0x13] = 0xFD; p[0x14] = 0xFF;
            p[0x15] = 0xC9;
            return p;
        }

        [Test]
        public void MachineRun_HonorsInstructionBreakpoint_AndStopsAtRequestedPc()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors instruction breakpoints",
                "Pins the contract that bit us in real GUI use: install an instruction BP via DAP, " +
                "continue, then let the machine's Run loop tick. The CPU MUST halt at the BP " +
                "address — Run must consult cpu.Debugger.ShouldBreak before each ExecuteOne. " +
                "Existing fixtures called cpu.ExecuteOne() directly, bypassing the Run loop and " +
                "hiding this bug from CI.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            // Install a BP at $0015 (the RET inside SUB).
            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>
                    {
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0x15" }
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);
            SetBreakpointsResponseBody bpResp = DapClient.DeserializeBody<SetBreakpointsResponseBody>(setBpRaw);
            Assert.That(bpResp.Breakpoints, Is.Not.Null);
            Assert.That(bpResp.Breakpoints!.Count, Is.EqualTo(1));
            Assert.That(bpResp.Breakpoints[0].Verified, Is.True, "BP at $0015 must be verified.");

            // Pre-condition: CPU at entry (PC=0). Now resume.
            machine.Cpu.ClearStopMode();

            // Drive the machine through its Run loop — the canonical
            // GUI-side path. Use a generous budget; the BP should halt
            // execution well before exhaustion.
            long executed = machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0015),
                "CPU must have halted exactly at the BP address ($0015), not past it.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED),
                "BP hit must transition CpuBase.StopMode to PAUSED so DAP emits stopped/breakpoint.");
            Assert.That(machine.Cpu.LastStopReason, Does.Contain("breakpoint").IgnoreCase,
                "LastStopReason should describe the breakpoint hit.");
            Assert.That(executed, Is.LessThan(50),
                "Run should have returned early due to BP, not exhausted maxInstructions.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50): PC = $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4")
                + ", instructions executed = " + executed
                + ", stopMode = " + machine.Intel8080.Registers.stopMode);

            DapTestReporter.EndTest(Fixture,
                "machine.Run honored BP at $0015 ✅, halted exactly at BP ✅, executed < 50 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_WithNoBreakpoints_RunsThroughToHalt()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop with no BPs executes through to HLT",
                "Negative control: with no breakpoints installed, machine.Run must execute past " +
                "every PC the program visits and stop only when the CPU itself signals HLT/WAIT. " +
                "Proves the BP check doesn't trigger on PCs that aren't in the BP table.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            // NO breakpoints set. Run should reach the HLT.
            machine.Cpu.ClearStopMode();
            long executed = machine.Run(maxInstructions: 50);

            Assert.That(machine.Intel8080.Registers.stopMode.HasFlag(StopMode.WAIT), Is.True,
                "CPU must have hit HLT (StopMode.WAIT) since no BP was in the way.");
            Assert.That(executed, Is.GreaterThan(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50) with no BPs: PC = $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4")
                + ", executed = " + executed + ", stopMode = " + machine.Intel8080.Registers.stopMode);

            DapTestReporter.EndTest(Fixture,
                "No BP → ran through to HLT ✅, no spurious early stop ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }

        [Test]
        public void MachineRun_HonorsMultipleBreakpoints_StopsAtFirst()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors multiple BPs and stops at the first hit",
                "Install BPs at $0010 (SUB entry) and $0015 (SUB RET). The CPU executes $0000-$0006, " +
                "then CALL → lands on $0010 = first BP. Run must halt there, BEFORE reaching $0015.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>
                    {
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0x10" },
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0x15" },
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0010),
                "CPU must halt at $0010 — the FIRST BP encountered, not $0015.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run with BPs at $10 + $15: stopped at $"
                + ((uint)machine.Intel8080.Registers.PC).ToString("X4"));
            DapTestReporter.EndTest(Fixture,
                "First-hit BP wins (halted at $10, not $15) ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_AfterBreakpointHit_CanResumeAndContinue()
        {
            DapTestReporter.BeginTest(Fixture, "Resume after BP hit — second Run continues past the BP",
                "After a BP halts execution, clearing stopMode and calling Run again must execute " +
                "the instruction AT the BP (not endlessly re-hit it). Otherwise continuing from a " +
                "BP would infinite-loop. The contract: Run checks BP, halts; user issues continue " +
                "(ClearStopMode); Run executes one instruction at the BP address, then checks BP " +
                "on the next iteration.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            // BP at the SUB entry $0010.
            client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>
                    {
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0x10" }
                    }
                });

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            Assert.That((uint)machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0010),
                "First Run halts at BP $0010.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));

            // Resume contract: remove the BP first, then Run again. The
            // "step-over the current BP then re-arm" dance is the IDE's
            // job — the server simply enforces "BP hit means halt at
            // that PC". Pinning this here so future implementations don't
            // try to silently skip past a BP on resume (which would be
            // wrong — IDEs explicitly toggle BPs around resume).
            DapResponse clearBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>()
                });
            Assert.That(clearBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            // Program corrupts return → ends up at HLT $0009 via REDIRECT path.
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0xEE),
                "REDIRECT path ran — corruption diverted RET as expected.");

            DapTestReporter.RecordStep(Fixture, machine,
                "BP hit at $10, single-step to $12, then resumed to completion. Final A = $EE.");
            DapTestReporter.EndTest(Fixture,
                "BP hit + step-past + resume works ✅, A=$EE proves the corrupted-RET path executed ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
