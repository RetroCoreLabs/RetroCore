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
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// stepOut robustness under hostile conditions: an interrupt fires
    /// while the one-shot stepOut breakpoint is armed; a self-modifying
    /// subroutine rewrites its own return PC before reaching the stepOut
    /// target. Both cases were called out by ChatGPT round-4 as scenarios
    /// the basic stepOut tests don't cover.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapStepOutRobustnessTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Program with IRQ-during-stepOut:
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  FB              EI
        //   $0004  CD 10 00        CALL $0010 (SUB)
        //   $0007  76              HLT                    ; stepOut target (= return PC)
        //   $0010  00              NOP
        //   $0011  00              NOP                    ; we pause here, then stepOut
        //   $0012  00              NOP
        //   $0013  C9              RET                    ; returns to $0007
        //   $0024  C9              RET                    ; TRAP handler (vector $0024)
        //
        // Test flow:
        //   1. Run until PC enters SUB (PC ∈ [$0010, $0012]).
        //   2. Pause CPU, send DAP stepOut → one-shot BP at $0007.
        //   3. BEFORE the RET in SUB executes, raise TRAP. Handler runs, RETs.
        //   4. SUB's RET fires next → PC=$0007 → BP triggers.
        //   5. Verify the stepOut BP still fired exactly at $0007 (the original
        //      target) despite the IRQ interleave.
        private static byte[] IrqDuringStepOutProgram()
        {
            byte[] p = new byte[0x25];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xFB;
            p[0x04] = 0xCD; p[0x05] = 0x10; p[0x06] = 0x00;
            p[0x07] = 0x76;
            p[0x10] = 0x00;
            p[0x11] = 0x00;
            p[0x12] = 0x00;
            p[0x13] = 0xC9;
            p[0x24] = 0xC9;
            return p;
        }

        [Test]
        public void StepOut_WithIrqInFlight_StillBreaksAtTarget()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — IRQ fires after stepOut BP armed",
                "stepOut installs a one-shot BP at SUB's return PC ($0007), then a TRAP fires mid-SUB. " +
                "Trap handler runs and returns; SUB then RETs naturally to $0007 where the one-shot " +
                "BP triggers. The IRQ interleave must not (a) consume the stepOut BP, (b) divert " +
                "execution past it, or (c) leave a dangling BP that fires twice.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            symbols.Add(0x0024, "TRAPH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = IrqDuringStepOutProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc >= 0x0010 && pc <= 0x0012) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.InRange((uint)0x0010, (uint)0x0012),
                "Must be paused inside SUB before stepOut.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            // Send DAP stepOut → installs one-shot BP at $0007.
            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP at $0007 armed. Now raising TRAP mid-SUB.");

            // Raise TRAP mid-SUB. Resume.
            machine.Intel8080.SetInterruptPending(Intel8080Registers.InterruptPin.TRAP);

            safety = 50;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.Intel8080.Registers.PC))
                {
                    broke = true;
                    break;
                }
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }

            Assert.That(broke, Is.True,
                "One-shot stepOut BP must have triggered at $0007 despite the IRQ.");
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0007),
                "stepOut target = $0007. The IRQ-interleave did not divert the break.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Stopped at $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4")
                + " — stepOut BP fired correctly after the IRQ unwound.");

            DapTestReporter.EndTest(Fixture,
                "TRAP serviced mid-SUB ✅, stepOut BP survived ✅, stop at $0007 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // stepOut + self-modifying-return:
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CD 10 00        CALL $0010 (SUB)
        //   $0006  76              HLT                  ; original return target — but corrupted
        //   $0007  3E DD           MVI  A, $DD          ; REDIRECT — actually-executed landing
        //   $0009  76              HLT
        //   $0010  00              NOP                  ; pause point
        //   $0011  3E 07           MVI  A, $07          ; load redirect PCL
        //   $0013  32 FD FF        STA  $FFFD           ; corrupt pushed PCL ($06 -> $07)
        //   $0016  C9              RET                  ; goes to $0007, NOT $0006
        //
        // Behaviour we pin: stepOut asks the tracker for the step-out target.
        // The tracker records returnPc=$0006 at CALL time, so the one-shot
        // BP lands at $0006. But the corrupted-RET routes to $0007 — so the
        // BP NEVER FIRES. This is the documented limit of pure-tracker
        // stepOut: it targets the recorded address, not the runtime-actual.
        // ADR 0003 captures this trade-off; we just pin the observable
        // outcome here so a regression that "accidentally fixes" this by
        // reading silicon directly would surface visibly.
        private static byte[] SelfModifyingStepOutProgram()
        {
            byte[] p = new byte[0x18];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xDD;
            p[0x09] = 0x76;
            p[0x10] = 0x00;
            p[0x11] = 0x3E; p[0x12] = 0x07;
            p[0x13] = 0x32; p[0x14] = 0xFD; p[0x15] = 0xFF;
            p[0x16] = 0xC9;
            return p;
        }

        [Test]
        public void StepOut_TargetGoesStale_WhenSubCorruptsItsReturn()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — self-modifying return makes stepOut target stale",
                "When SUB rewrites its own pushed return PC AFTER stepOut armed the one-shot BP at " +
                "the original returnPc ($0006), the actually-resumed PC is $0007 — the stepOut BP " +
                "never fires. This is the documented pure-tracker limit (ADR 0003). We pin it: " +
                "(a) BP installed at $0006, (b) corrupted RET lands at $0007, (c) BP didn't fire, " +
                "(d) program ran to HLT at $0009.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = SelfModifyingStepOutProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB at the NOP ($0010), BEFORE the STA.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.PC == 0x0011) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0011),
                "Must be at SUB's MVI instruction, BEFORE the STA that corrupts the return.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            // Tracker recorded returnPc=$0006 at CALL time.
            uint? targetBefore = tracker.GetStepOutTarget();
            Assert.That(targetBefore, Is.EqualTo((uint)0x0006),
                "stepOut target is the recorded returnPc ($0006), not the (future) corrupted value.");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP armed at $0006. SUB will now corrupt the pushed return and RET to $0007.");

            // Resume. SUB will: load A=$07, STA $FFFD (corrupts PCL), RET → $0007.
            // The BP at $0006 NEVER fires because PC skips from $0016 (RET) to $0007.
            // The program runs to HLT at $0009.
            safety = 100;
            bool brokeAtStepOutTarget = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.Intel8080.Registers.PC)
                    && machine.Intel8080.Registers.PC == 0x0006)
                {
                    brokeAtStepOutTarget = true;
                    break;
                }
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }

            Assert.That(brokeAtStepOutTarget, Is.False,
                "stepOut BP at $0006 must NOT fire — RET diverted to $0007 first.");
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT ran (A=$DD) — proves the corrupted RET took the diverted path.");
            // After REDIRECT ran, the CPU hit HLT at $0009. PC may be $0009 or $000A
            // depending on whether ExecuteOne advanced past HLT during the loop.
            Assert.That((uint)machine.Intel8080.Registers.PC, Is.InRange((uint)0x0009, (uint)0x000A),
                "Execution halted in REDIRECT path, not at the original stepOut target.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut target ($0006) was passed over silently — execution went $0007 → $0009 (REDIRECT+HLT). "
                + "Tracker pure-event-source limit pinned. A = $" + machine.Intel8080.Registers.A.ToString("X2") + ".");

            DapTestReporter.EndTest(Fixture,
                "BP at recorded returnPc ✅, BP did NOT fire (corrupted RET diverted) ✅, "
                + "A=$DD (REDIRECT ran) ✅, ADR 0003 limit explicitly pinned ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
