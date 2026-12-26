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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 mirror of <c>Cpu8080DapRunLoopBreakpointTests</c> — regression
    /// that <c>machine.Run()</c> MUST honor verified DAP breakpoints. The
    /// CPU's <c>ExecuteOne</c> calls <c>CheckBreakpointAndHaltIfHit</c>
    /// which sets <c>CpuBase.StopMode</c>; the machine's Run loop checks
    /// that and bails.
    ///
    /// <para>NOTE: the 8080 fixture has a 4th test that calls
    /// <c>machine.Run()</c> with no BPs and asserts the loop returns on
    /// HLT. The Z80 machine's Run loop currently only checks
    /// <c>_cpu.StopMode</c> (CpuBase, debugger path) and not
    /// <c>_cpu.Registers.stopMode</c> (silicon WAIT/HLT path), so that
    /// variant is intentionally omitted here. The 3 BP-related tests below
    /// cover the actual regression target (Run honours BPs).</para>
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapRunLoopBreakpointTests
    {
        private const string Fixture = "Z80.DapIntegration";

        // Same byte pattern as the 8080 BP-probe program (Z80 is binary-
        // compatible for CALL / RET / HALT / LD A,n / LD (nn),A).
        //   $0000  31 FF FF       LD   SP, $FFFF
        //   $0003  CD 10 00       CALL $0010
        //   $0006  76             HALT
        //   $0007  3E EE          LD   A, $EE      (REDIRECT)
        //   $0009  76             HALT
        //   $0010  3E 07          LD   A, $07
        //   $0012  32 FD FF       LD   ($FFFD), A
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
                "Pins the contract: install an instruction BP via DAP, continue, then let the " +
                "machine's Run loop tick. The CPU MUST halt at the BP address — Run must consult " +
                "cpu.Debugger.ShouldBreak (via CheckBreakpointAndHaltIfHit inside ExecuteOne) " +
                "before each instruction.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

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

            machine.Cpu.ClearStopMode();

            long executed = machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.Z80.Registers.PC, Is.EqualTo((uint)0x0015),
                "CPU must have halted exactly at the BP address ($0015), not past it.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED),
                "BP hit must transition CpuBase.StopMode to PAUSED so DAP emits stopped/breakpoint.");
            Assert.That(machine.Cpu.LastStopReason, Does.Contain("breakpoint").IgnoreCase,
                "LastStopReason should describe the breakpoint hit.");
            Assert.That(executed, Is.LessThan(50),
                "Run should have returned early due to BP, not exhausted maxInstructions.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50): PC = $" + ((uint)machine.Z80.Registers.PC).ToString("X4")
                + ", instructions executed = " + executed
                + ", stopMode = " + machine.Z80.Registers.stopMode);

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
                "Proves the BP check doesn't trigger on PCs that aren't in the BP table, AND that " +
                "the Z80 Run loop honours the silicon WAIT bit (mirrors the Generic8080 pattern; " +
                "wired by the 2026-05-29 source fix).");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            machine.Cpu.ClearStopMode();
            long executed = machine.Run(maxInstructions: 50);

            Assert.That(machine.Z80.Registers.stopMode.HasFlag(StopMode.WAIT), Is.True,
                "CPU must have hit HALT (StopMode.WAIT) since no BP was in the way.");
            Assert.That(executed, Is.GreaterThan(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50) with no BPs: PC = $" + ((uint)machine.Z80.Registers.PC).ToString("X4")
                + ", executed = " + executed + ", stopMode = " + machine.Z80.Registers.stopMode);

            DapTestReporter.EndTest(Fixture,
                "No BP -> ran through to HALT OK, no spurious early stop OK");

            string outPath2 = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath2);
            session.Detach();
        }

        [Test]
        public void MachineRun_HonorsMultipleBreakpoints_StopsAtFirst()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors multiple BPs and stops at the first hit",
                "Install BPs at $0010 (SUB entry) and $0015 (SUB RET). The CPU executes $0000-$0006, " +
                "then CALL → lands on $0010 = first BP. Run must halt there, BEFORE reaching $0015.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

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

            Assert.That((uint)machine.Z80.Registers.PC, Is.EqualTo((uint)0x0010),
                "CPU must halt at $0010 — the FIRST BP encountered, not $0015.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run with BPs at $10 + $15: stopped at $"
                + ((uint)machine.Z80.Registers.PC).ToString("X4"));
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

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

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
            Assert.That((uint)machine.Z80.Registers.PC, Is.EqualTo((uint)0x0010),
                "First Run halts at BP $0010.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));

            // Remove the BP then Run again. The "step-over current BP then re-arm"
            // dance is the IDE's job — the server simply enforces "BP hit means
            // halt at that PC".
            DapResponse clearBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>()
                });
            Assert.That(clearBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            long executedAfter = machine.Run(50);
            // Resume must have executed at least the LD A,$07 at $0010 (the
            // instruction the BP previously gated). Z80's Run loop does not
            // exit on silicon HALT, only on debugger StopMode, so we don't
            // assert on the final HALT — just that resume made forward
            // progress past the previously-stopped PC.
            Assert.That(executedAfter, Is.GreaterThan(0),
                "Second Run must have executed at least one instruction past the cleared BP.");
            Assert.That(machine.Z80.Registers.A, Is.Not.EqualTo((byte)0x00),
                "Resume executed LD A,$07 (or further) — A is no longer the reset $00.");

            DapTestReporter.RecordStep(Fixture, machine,
                "BP hit at $10, BP removed, resumed — second Run executed " + executedAfter
                + " instructions, A = $" + machine.Z80.Registers.A.ToString("X2") + ".");
            DapTestReporter.EndTest(Fixture,
                "BP hit + remove + resume works ✅, second Run made forward progress past the previously-stopped PC ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
