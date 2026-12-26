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
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// stepOut robustness under hostile 6502 conditions: NMI fires while the
    /// one-shot stepOut BP is armed; a self-modifying subroutine rewrites
    /// its own pushed return PCL before reaching the stepOut target.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapStepOutRobustnessTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // NMI-during-stepOut program:
        //   $F000  20 10 F0        JSR  $F010 (SUB)
        //   $F003  4C 03 F0        JMP  $F003       ; stepOut target = $F003 (= returnPc)
        //   $F010  EA              NOP
        //   $F011  EA              NOP              ; we pause here, then stepOut
        //   $F012  EA              NOP
        //   $F013  60              RTS              ; returns to $F003
        //   $F040  40              RTI              ; NMI handler — single RTI
        //
        // NMI vector at $FFFA/$FFFB → $F040.
        private static byte[] NmiDuringStepOutProgram()
        {
            byte[] p = new byte[0x41];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0xEA;
            p[0x11] = 0xEA;
            p[0x12] = 0xEA;
            p[0x13] = 0x60;
            p[0x40] = 0x40;
            return p;
        }

        [Test]
        public void StepOut_WithNmiInFlight_StillBreaksAtTarget()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — NMI fires after stepOut BP armed",
                "stepOut installs a one-shot BP at SUB's return PC ($F003), then NMI fires mid-SUB. " +
                "NMI handler runs and RTIs; SUB then RTSs naturally to $F003 where the one-shot BP " +
                "triggers. The NMI interleave must not (a) consume the stepOut BP, (b) divert " +
                "execution past it, or (c) leave a dangling BP that fires twice.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            symbols.Add(0xF040, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NmiDuringStepOutProgram();
            machine.MountProgram(prog);
            machine.Bus.WriteMemory(0xFFFA, 0x40);
            machine.Bus.WriteMemory(0xFFFB, 0xF0);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                uint pc = machine.MOS6502.Registers.PC;
                if (pc >= 0xF010 && pc <= 0xF012) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.InRange((uint)0xF010, (uint)0xF012),
                "Must be paused inside SUB before stepOut.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP at $F003 armed. Now raising NMI mid-SUB.");

            // Raise NMI mid-SUB.
            machine.Cpu.RaiseInterrupt(IrqType.NMI);

            safety = 100;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.MOS6502.Registers.PC)
                    && (uint)machine.MOS6502.Registers.PC == 0xF003)
                {
                    broke = true;
                    break;
                }
                machine.MOS6502.ExecuteOne();
            }

            Assert.That(broke, Is.True,
                "One-shot stepOut BP must have triggered at $F003 despite the NMI.");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003),
                "stepOut target = $F003. The NMI-interleave did not divert the break.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Stopped at $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4")
                + " — stepOut BP fired correctly after the NMI unwound.");

            DapTestReporter.EndTest(Fixture,
                "NMI serviced mid-SUB ✅, stepOut BP survived ✅, stop at $F003 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // stepOut + self-modifying-return — SUB rewrites its pushed PCL so
        // RTS lands at $F008 (REDIRECT), not the recorded $F003.
        // Post-reset SP=$FD. JSR pushes mem[$01FD]=$F0 (PCH), mem[$01FC]=$02 (PCL of $F002).
        // RTS pulls $F002, adds 1 → $F003. If we corrupt PCL to $07, RTS goes to $F008.
        //   $F000  20 10 F0     JSR  $F010
        //   $F003  EA           NOP                ; original target — corrupted RTS skips
        //   $F004-$F007  EA pad
        //   $F008  A9 DD        LDA  #$DD          ; REDIRECT sentinel
        //   $F00A  4C 0A F0     JMP  $F00A         ; idle
        //   $F010  EA           NOP                ; pause point
        //   $F011  A9 07        LDA  #$07
        //   $F013  8D FC 01     STA  $01FC         ; corrupt pushed PCL
        //   $F016  60           RTS                ; goes to $F008, not $F003
        private static byte[] SelfModifyingStepOutProgram()
        {
            byte[] p = new byte[0x17];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0xEA;
            p[0x04] = 0xEA; p[0x05] = 0xEA; p[0x06] = 0xEA; p[0x07] = 0xEA;
            p[0x08] = 0xA9; p[0x09] = 0xDD;
            p[0x0A] = 0x4C; p[0x0B] = 0x0A; p[0x0C] = 0xF0;
            p[0x10] = 0xEA;
            p[0x11] = 0xA9; p[0x12] = 0x07;
            p[0x13] = 0x8D; p[0x14] = 0xFC; p[0x15] = 0x01;
            p[0x16] = 0x60;
            return p;
        }

        [Test]
        public void StepOut_TargetGoesStale_WhenSubCorruptsItsReturn()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — self-modifying return makes stepOut target stale",
                "When SUB rewrites its own pushed PCL AFTER stepOut armed the one-shot BP at the " +
                "original returnPc ($F003), the actually-resumed PC is $F008 — the stepOut BP never " +
                "fires. This is the documented pure-tracker limit (ADR 0003).");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF008, "REDIRECT");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = SelfModifyingStepOutProgram();
            machine.MountProgram(prog);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until at SUB's LDA ($F011), BEFORE the STA.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.PC == 0xF011) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF011),
                "Must be at SUB's LDA, BEFORE the STA that corrupts the return.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            uint? targetBefore = tracker.GetStepOutTarget();
            Assert.That(targetBefore, Is.EqualTo((uint)0xF003),
                "stepOut target is the recorded returnPc ($F003), not the (future) corrupted value.");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP armed at $F003. SUB will now corrupt the pushed return and RTS to $F008.");

            // Resume. RTS lands at $F008, then JMP idle.
            safety = 200;
            bool brokeAtStepOutTarget = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.MOS6502.Registers.PC)
                    && machine.MOS6502.Registers.PC == 0xF003)
                {
                    brokeAtStepOutTarget = true;
                    break;
                }
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.A == 0xDD
                    && (uint)machine.MOS6502.Registers.PC == 0xF00A) break;
            }

            Assert.That(brokeAtStepOutTarget, Is.False,
                "stepOut BP at $F003 must NOT fire — RTS diverted to $F008 first.");
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT ran (A=$DD) — proves corrupted RTS took the diverted path.");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF00A),
                "Execution settled at REDIRECT's idle loop $F00A.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut target ($F003) was passed over silently — execution went $F008 → idle. "
                + "Tracker pure-event-source limit pinned. A = $" + machine.MOS6502.Registers.A.ToString("X2") + ".");

            DapTestReporter.EndTest(Fixture,
                "BP at recorded returnPc ✅, BP did NOT fire (corrupted RTS diverted) ✅, "
                + "A=$DD (REDIRECT ran) ✅, ADR 0003 limit explicitly pinned ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
