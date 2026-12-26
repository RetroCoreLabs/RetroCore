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
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Regression: <c>machine.Run()</c> MUST honor verified DAP breakpoints
    /// even when executed via the host-side Run loop (GUI continue path), not
    /// just when stepping via <c>ExecuteOne</c>. The 6502 has no HLT so the
    /// program ends in a <c>JMP *</c> idle loop, and Run is the only way to
    /// reliably observe BP honoring with the idle-loop pattern.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapRunLoopBreakpointTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Program at $F000:
        //   $F000  20 10 F0       JSR  $F010
        //   $F003  4C 03 F0       JMP  $F003       ; idle after RTS
        //   $F010  A9 88           LDA  #$88
        //   $F012  60              RTS
        private static byte[] Program()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0xA9; p[0x11] = 0x88;
            p[0x12] = 0x60;
            return p;
        }

        [Test]
        public void MachineRun_HonorsInstructionBreakpoint_AndStopsAtRequestedPc()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors instruction breakpoints",
                "Pins the contract for GUI-driven continues: install an instruction BP via DAP, " +
                "then let machine.Run tick the CPU. The Run loop MUST consult cpu.Debugger.ShouldBreak " +
                "before each ExecuteOne and halt at the BP address. 6502 ExecuteOne-driven fixtures " +
                "bypass the Run loop, so this fixture exists to lock the Run-path honoring.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            machine.MountProgram(prog);

            // BP at the RTS inside SUB ($F012).
            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>
                    {
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0xF012" }
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);
            SetBreakpointsResponseBody bpResp = DapClient.DeserializeBody<SetBreakpointsResponseBody>(setBpRaw);
            Assert.That(bpResp.Breakpoints, Is.Not.Null);
            Assert.That(bpResp.Breakpoints!.Count, Is.EqualTo(1));
            Assert.That(bpResp.Breakpoints[0].Verified, Is.True, "BP at $F012 must be verified.");

            machine.Cpu.ClearStopMode();
            long executed = machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF012),
                "CPU must halt exactly at the BP address ($F012), not past it.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED),
                "BP hit must transition CpuBase.StopMode to PAUSED.");
            Assert.That(machine.Cpu.LastStopReason, Does.Contain("breakpoint").IgnoreCase);
            Assert.That(executed, Is.LessThan(50),
                "Run should return early due to BP, not exhaust maxInstructions.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50): PC = $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4")
                + ", instructions executed = " + executed
                + ", stopMode = " + machine.MOS6502.Registers.stopMode);

            DapTestReporter.EndTest(Fixture,
                "machine.Run honored BP at $F012 ✅, halted exactly at BP ✅, executed < 50 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_WithNoBreakpoints_RunsThroughBudget()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop with no BPs executes the full budget",
                "Negative control: with no breakpoints installed, machine.Run consumes the full " +
                "maxInstructions budget (the 6502 has no HLT and the program ends in a JMP-self " +
                "idle loop). Proves the BP check doesn't trigger on PCs that aren't in the BP table.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            byte[] prog = Program();
            machine.MountProgram(prog);

            machine.Cpu.ClearStopMode();
            long executed = machine.Run(maxInstructions: 50);

            Assert.That(executed, Is.EqualTo(50),
                "Without BPs the Run loop must execute the full budget (no HLT on 6502).");
            // Should be idling at $F003 (the JMP-self) by now.
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003));

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run(50) with no BPs: PC = $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4")
                + ", executed = " + executed);

            DapTestReporter.EndTest(Fixture,
                "No BP → full budget consumed ✅, idle at $F003 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }

        [Test]
        public void MachineRun_HonorsMultipleBreakpoints_StopsAtFirst()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors multiple BPs and stops at the first hit",
                "Install BPs at $F010 (SUB entry) and $F012 (RTS). After JSR the CPU lands at " +
                "$F010 = first BP. Run must halt there, BEFORE reaching $F012.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            machine.MountProgram(prog);

            DapResponse setBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>
                    {
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0xF010" },
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0xF012" },
                    }
                });
            Assert.That(setBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(maxInstructions: 50);

            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF010),
                "CPU must halt at $F010 — the FIRST BP encountered, not $F012.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After Run with BPs at $F010 + $F012: stopped at $"
                + ((uint)machine.MOS6502.Registers.PC).ToString("X4"));
            DapTestReporter.EndTest(Fixture,
                "First-hit BP wins (halted at $F010, not $F012) ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void MachineRun_AfterBreakpointHit_CanResumeAndContinue()
        {
            DapTestReporter.BeginTest(Fixture, "Resume after BP hit — second Run continues past the BP",
                "After a BP halts execution, clearing stopMode + removing the BP + calling Run again " +
                "must execute past the BP and continue. The IDE explicitly toggles BPs around resume " +
                "(the server simply enforces 'BP hit means halt at that PC').");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = Program();
            machine.MountProgram(prog);

            client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>
                    {
                        new RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint { InstructionReference = "0xF010" }
                    }
                });

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF010),
                "First Run halts at BP $F010.");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));

            // Remove BP, resume.
            DapResponse clearBpRaw = client.SendRequest(DapCommands.SetInstructionBreakpoints,
                new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new System.Collections.Generic.List<RetroCore.Debugger.Dap.Protocol.Types.InstructionBreakpoint>()
                });
            Assert.That(clearBpRaw.Success, Is.True);

            machine.Cpu.ClearStopMode();
            machine.Run(50);
            // After resume the program lands at the idle loop at $F003 with A=$88.
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x88),
                "After resume the LDA executed (A=$88).");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003),
                "After full execution the program idles at $F003 (JMP-self).");

            DapTestReporter.RecordStep(Fixture, machine,
                "BP hit at $F010, then BP cleared and resumed to idle at $F003. A = $88.");
            DapTestReporter.EndTest(Fixture,
                "BP hit + clear + resume works ✅, A=$88 (LDA ran) ✅, idle at $F003 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
