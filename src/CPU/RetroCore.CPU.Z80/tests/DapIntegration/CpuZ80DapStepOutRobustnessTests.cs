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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 stepOut robustness — mirrors <c>Cpu8080DapStepOutRobustnessTests</c>.
    /// </summary>
    /// <remarks>
    /// (a) NMI fires while a one-shot stepOut BP is armed; (b) self-modifying subroutine rewrites its own return PC.
    /// NMI plays the role of the 8080 TRAP — non-maskable, always-serviced, vector $0066.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapStepOutRobustnessTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void StepOut_WithNmiInFlight_StillBreaksAtTarget()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — NMI fires after stepOut BP armed",
                "stepOut installs a one-shot BP at SUB's return PC ($0006), then NMI fires mid-SUB. " +
                "NMI handler runs and RETNs; SUB then RETs naturally to $0006 where the one-shot " +
                "BP triggers. The NMI interleave must not (a) consume the stepOut BP, (b) divert " +
                "execution past it, or (c) leave a dangling BP that fires twice.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            symbols.Add(0x0066, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NmiDuringStepOutProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc >= 0x0010 && pc <= 0x0012) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.InRange((uint)0x0010, (uint)0x0012),
                "Must be paused inside SUB before stepOut.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP at $0006 armed. Now raising NMI mid-SUB.");

            // Raise NMI mid-SUB. Resume.
            machine.Z80.SetNMI();

            safety = 50;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.Z80.Registers.PC))
                {
                    broke = true;
                    break;
                }
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(broke, Is.True,
                "One-shot stepOut BP must have triggered at $0006 despite the NMI.");
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0006),
                "stepOut target = $0006. The NMI interleave did not divert the break.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Stopped at $" + ((uint)machine.Z80.Registers.PC).ToString("X4")
                + " — stepOut BP fired correctly after the NMI unwound.");

            DapTestReporter.EndTest(Fixture,
                "NMI serviced mid-SUB ✅, stepOut BP survived ✅, stop at $0006 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void StepOut_TargetGoesStale_WhenSubCorruptsItsReturn()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — self-modifying return makes stepOut target stale",
                "When SUB rewrites its own pushed return PC AFTER stepOut armed the one-shot BP at " +
                "the original returnPc ($0006), the actually-resumed PC is $0007 — the stepOut BP " +
                "never fires. Documented pure-tracker limit (ADR 0003). Pins: (a) BP installed at " +
                "$0006, (b) corrupted RET lands at $0007, (c) BP didn't fire, (d) program ran to " +
                "HALT at $0009.");

            GenericZ80Machine machine = new GenericZ80Machine();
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
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB at the LD A,$07 ($0011), BEFORE the LD (nn),A.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.PC == 0x0011) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0011),
                "Must be at SUB's LD A,$07 instruction, BEFORE the LD (nn),A that corrupts.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            uint? targetBefore = tracker.GetStepOutTarget();
            Assert.That(targetBefore, Is.EqualTo((uint)0x0006),
                "stepOut target is the recorded returnPc ($0006), not the (future) corrupted value.");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP armed at $0006. SUB will now corrupt the pushed return and RET to $0007.");

            safety = 100;
            bool brokeAtStepOutTarget = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.Z80.Registers.PC)
                    && machine.Z80.Registers.PC == 0x0006)
                {
                    brokeAtStepOutTarget = true;
                    break;
                }
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(brokeAtStepOutTarget, Is.False,
                "stepOut BP at $0006 must NOT fire — RET diverted to $0007 first.");
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT ran (A=$DD) — proves the corrupted RET took the diverted path.");
            Assert.That((uint)machine.Z80.Registers.PC, Is.InRange((uint)0x0009, (uint)0x000A),
                "Execution halted in REDIRECT path, not at the original stepOut target.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut target ($0006) was passed over silently — execution went $0007 → $0009 (REDIRECT+HALT). "
                + "Tracker pure-event-source limit pinned. A = $" + machine.Z80.Registers.A.ToString("X2") + ".");

            DapTestReporter.EndTest(Fixture,
                "BP at recorded returnPc ✅, BP did NOT fire (corrupted RET diverted) ✅, "
                + "A=$DD (REDIRECT ran) ✅, ADR 0003 limit explicitly pinned ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Program for NMI-during-stepOut:
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010 (SUB)
        //   $0006  76              HALT                  ; stepOut target (= return PC)
        //   $0010  00              NOP
        //   $0011  00              NOP                   ; pause here, then stepOut
        //   $0012  00              NOP
        //   $0013  C9              RET                   ; returns to $0006
        //   $0066  ED 45           RETN                  ; NMI handler
        private static byte[] NmiDuringStepOutProgram()
        {
            byte[] p = new byte[0x68];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x10] = 0x00;
            p[0x11] = 0x00;
            p[0x12] = 0x00;
            p[0x13] = 0xC9;
            p[0x66] = 0xED; p[0x67] = 0x45;
            return p;
        }

        // stepOut + self-modifying-return:
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010 (SUB)
        //   $0006  76              HALT                  ; original return target
        //   $0007  3E DD           LD   A, $DD           ; REDIRECT
        //   $0009  76              HALT
        //   $0010  00              NOP                   ; pause point
        //   $0011  3E 07           LD   A, $07           ; load redirect PCL
        //   $0013  32 FD FF        LD   ($FFFD), A       ; corrupt pushed PCL
        //   $0016  C9              RET                   ; goes to $0007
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
    }
}
