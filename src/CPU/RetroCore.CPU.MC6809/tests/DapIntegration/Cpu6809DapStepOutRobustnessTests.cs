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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// 6809 stepOut robustness: (a) SWI fires mid-SUB after stepOut armed —
    /// must not consume the BP or divert past it; (b) self-modifying-return
    /// — stepOut target goes stale, BP doesn't fire (documented ADR 0003 limit).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapStepOutRobustnessTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Program with SWI-during-stepOut.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 10     JSR  $F010 (SUB); returnPc=$F007
        //   $F007  12           NOP                ; stepOut target — BP must fire here
        //   $F008  20 FE        BRA  *
        //   $F010  12           NOP                ; SUB body — pause here
        //   $F011  3F           SWI                ; mid-SUB SWI -> $F100
        //   $F012  39           RTS                ; -> $F007
        //   $F100  12           NOP                ; SWI handler
        //   $F101  3B           RTI
        private static byte[] SwiDuringStepOutProgram()
        {
            byte[] p = new byte[0x102];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xBD; p[0x005] = 0xF0; p[0x006] = 0x10;
            p[0x007] = 0x12;
            p[0x008] = 0x20; p[0x009] = 0xFE;
            p[0x010] = 0x12;
            p[0x011] = 0x3F;
            p[0x012] = 0x39;
            p[0x100] = 0x12;
            p[0x101] = 0x3B;
            return p;
        }

        private static void WriteVectorBE(Generic6809Machine m, ushort vectorAddress, ushort handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory((uint)(vectorAddress + 1), (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void StepOut_WithSwiInFlight_StillBreaksAtTarget()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — SWI fires after stepOut BP armed",
                "stepOut installs a one-shot BP at SUB's return PC ($F007), then SUB issues an SWI " +
                "mid-execution. The handler runs and RTIs; SUB then RTSs to $F007 where the one-shot " +
                "BP triggers. The SWI interleave must not consume the stepOut BP or divert past it.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            symbols.Add(0xF100, "SWI_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(SwiDuringStepOutProgram());
            WriteVectorBE(machine, 0xFFFA, 0xF100);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB at the NOP ($F010).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF010) break;
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010),
                "Must be paused inside SUB before stepOut.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0xF007u), Is.True,
                "One-shot stepOut BP must be armed at $F007.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP at $F007 armed. SUB will hit SWI next, then RTS.");

            // Resume. Flow: NOP -> SWI -> handler NOP -> RTI -> RTS -> PC=$F007 -> BP fires.
            machine.Cpu.ClearStopMode();
            safety = 50;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.MC6809.Registers.PC))
                {
                    broke = true;
                    break;
                }
                machine.MC6809.ExecuteOne();
            }

            Assert.That(broke, Is.True,
                "One-shot stepOut BP must have triggered at $F007 despite the SWI interleave.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "stepOut target = $F007. The SWI-interleave did not divert the break.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Stopped at $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + " — stepOut BP fired correctly after the SWI unwound. Final tracker depth = "
                + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "SWI serviced mid-SUB OK, stepOut BP survived OK, stop at $F007 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Self-modifying-return — same shape as 8080's, 6809 BE math.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB); returnPc=$F007 pushed BE at S=$FEFE/$FEFF
        //   $F007  12           NOP                ; original landing — NEVER reached
        //   $F008  12 12 12 12  NOP pad
        //   $F00C  86 DD        LDA  #$DD          ; REDIRECT
        //   $F00E  20 FE        BRA  *
        //   $F020  12           NOP                ; SUB pause point
        //   $F021  86 0C        LDA  #$0C          ; redirect PCL
        //   $F023  B7 FE FF     STA  $FEFF         ; corrupt pushed PCL ($07 -> $0C)
        //   $F026  39           RTS                ; goes to $F00C, NOT $F007
        private static byte[] SelfModifyingStepOutProgram()
        {
            byte[] p = new byte[0x27];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x20;
            p[0x07] = 0x12;
            p[0x08] = 0x12; p[0x09] = 0x12; p[0x0A] = 0x12; p[0x0B] = 0x12;
            p[0x0C] = 0x86; p[0x0D] = 0xDD;
            p[0x0E] = 0x20; p[0x0F] = 0xFE;
            p[0x20] = 0x12;
            p[0x21] = 0x86; p[0x22] = 0x0C;
            p[0x23] = 0xB7; p[0x24] = 0xFE; p[0x25] = 0xFF;
            p[0x26] = 0x39;
            return p;
        }

        [Test]
        public void StepOut_TargetGoesStale_WhenSubCorruptsItsReturn()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — self-modifying return makes stepOut target stale",
                "When SUB rewrites its own pushed return PC AFTER stepOut armed the one-shot BP at " +
                "the original returnPc ($F007), the actually-resumed PC is $F00C — the stepOut BP " +
                "never fires. Documented pure-tracker limit (ADR 0003).");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00C, "REDIRECT");
            symbols.Add(0xF020, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(SelfModifyingStepOutProgram());
            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until at SUB's first NOP ($F020), BEFORE the STA corruption.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF021) break;   // post-NOP, pre-LDA
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF021));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            // Tracker recorded returnPc=$F007 at JSR time.
            uint? targetBefore = tracker.GetStepOutTarget();
            Assert.That(targetBefore, Is.EqualTo((uint)0xF007),
                "stepOut target is the recorded returnPc ($F007), not the future corrupted value.");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP armed at $F007. SUB will now corrupt the pushed return + RTS to $F00C.");

            // Resume. SUB will LDA + STA (corrupt) + RTS -> $F00C; REDIRECT runs LDA + idle.
            machine.Cpu.ClearStopMode();
            safety = 100;
            bool brokeAtStepOutTarget = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.MC6809.Registers.PC)
                    && (uint)machine.MC6809.Registers.PC == 0xF007)
                {
                    brokeAtStepOutTarget = true;
                    break;
                }
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF00E) break;
            }

            Assert.That(brokeAtStepOutTarget, Is.False,
                "stepOut BP at $F007 must NOT fire — RTS diverted to $F00C first.");
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT ran (A=$DD) — proves the corrupted RTS took the diverted path.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF00E),
                "Execution halted at REDIRECT's BRA-self idle, not at the original stepOut target.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut target ($F007) was passed over — execution went via REDIRECT to idle. "
                + "A = $" + machine.MC6809.Registers.A.ToString("X2") + ".");

            DapTestReporter.EndTest(Fixture,
                "BP at recorded returnPc OK, BP did NOT fire (corrupted RTS diverted) OK, "
                + "A=$DD (REDIRECT ran) OK, ADR 0003 limit pinned OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
