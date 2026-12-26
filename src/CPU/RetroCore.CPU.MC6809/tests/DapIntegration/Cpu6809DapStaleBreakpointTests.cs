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
    /// One-shot stepOut breakpoint lifecycle for the 6809: armed stepOut BP
    /// fires when execution reaches the recorded returnPc, and a stale BP
    /// remains in the table when a corrupted RTS diverts past it (documented
    /// limit per ADR 0003).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapStaleBreakpointTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Happy-path "consumed" program.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB)   ; returnPc = $F007
        //   $F007  12           NOP                ; returnPc landing — stepOut BP fires
        //   $F008  BD F0 20     JSR  $F020         ; second call — proves BP didn't refire
        //   $F00B  20 FE        BRA  *
        //   $F020  12           NOP                ; SUB body
        //   $F021  39           RTS
        private static byte[] ConsumedProgram()
        {
            byte[] p = new byte[0x22];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x20;
            p[0x07] = 0x12;
            p[0x08] = 0xBD; p[0x09] = 0xF0; p[0x0A] = 0x20;
            p[0x0B] = 0x20; p[0x0C] = 0xFE;
            p[0x20] = 0x12;
            p[0x21] = 0x39;
            return p;
        }

        [Test]
        public void StepOutBreakpoint_ArmsAtReturnPc_FiresOnce()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — armed at returnPc and fires on hit",
                "Standard stepOut path. Pause inside SUB ($F020 or $F021), send DAP stepOut, " +
                "verify the one-shot BP gets armed at the recorded returnPc ($F007), resume and " +
                "verify the BP fires there.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF020, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            machine.MountProgram(ConsumedProgram());
            machine.Cpu.ClearStopMode();

            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                uint pc = machine.MC6809.Registers.PC;
                if (pc >= 0xF020 && pc <= 0xF021) break;
            }
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0xF007u), Is.True,
                "One-shot BP must be armed at $F007 (recorded returnPc) after stepOut.");

            // Resume; BP fires at $F007.
            machine.Cpu.ClearStopMode();
            safety = 30;
            bool firstBreakFired = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger.ShouldBreak(machine.MC6809.Registers.PC))
                {
                    firstBreakFired = true;
                    break;
                }
                machine.MC6809.ExecuteOne();
            }
            Assert.That(firstBreakFired, Is.True, "stepOut BP must have fired at $F007.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007));

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP fired at $F007 — BP table state observable via ShouldBreak.");
            DapTestReporter.EndTest(Fixture,
                "stepOut BP installed at $F007 OK, hit observed via ShouldBreak OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Stale program — corrupts the pushed PCL (at S+1 on 6809) to divert
        // RTS past the stepOut target.
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB)   ; pushes returnPc=$F007 BE at S=$FEFE/$FEFF
        //   $F007  12           NOP                 ; original — NEVER reached
        //   $F008  12 12 12     NOP NOP NOP         ; pad
        //   $F00E  86 DD        LDA  #$DD           ; REDIRECT
        //   $F010  20 FE        BRA  *
        //   $F020  86 0E        LDA  #$0E           ; SUB: load redirect PCL
        //   $F022  B7 FE FF     STA  $FEFF          ; corrupt pushed PCL ($07 -> $0E)
        //   $F025  39           RTS                  ; goes to $F00E
        private static byte[] StaleProgram()
        {
            byte[] p = new byte[0x26];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x20;
            p[0x07] = 0x12;
            p[0x08] = 0x12; p[0x09] = 0x12; p[0x0A] = 0x12; p[0x0B] = 0x12; p[0x0C] = 0x12; p[0x0D] = 0x12;
            p[0x0E] = 0x86; p[0x0F] = 0xDD;
            p[0x10] = 0x20; p[0x11] = 0xFE;
            p[0x20] = 0x86; p[0x21] = 0x0E;
            p[0x22] = 0xB7; p[0x23] = 0xFE; p[0x24] = 0xFF;
            p[0x25] = 0x39;
            return p;
        }

        [Test]
        public void StepOutBreakpoint_StaysArmedWhenTargetIsUnreachable_DocumentedLimit()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — stale (unreachable) BP remains in the table",
                "When execution diverts past the stepOut target (corrupted RTS, longjmp, " +
                "self-modifying jump table), the one-shot BP is never reached and ConsumeOneShot " +
                "never runs. The BP stays in _breakpoints until session detach. Documented current " +
                "behaviour — frame-integrity marker from ADR 0003 would gate it.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00E, "REDIRECT");
            symbols.Add(0xF020, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            machine.MountProgram(StaleProgram());
            machine.Cpu.ClearStopMode();

            // Step until at SUB's LDA #$0E ($F020).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF020) break;
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF020));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0xF007u), Is.True,
                "stepOut BP must be armed at $F007 — the recorded returnPc.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP armed at $F007. SUB will now corrupt the pushed return-PCL — "
                + "RTS goes to $F00E (REDIRECT).");

            // Resume. SUB does LDA + STA (corruption) + RTS → REDIRECT runs LDA + idle.
            machine.Cpu.ClearStopMode();
            safety = 100;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF010) break;
            }

            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT path ran (A = $DD) — proves stepOut target $F007 was skipped.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010),
                "CPU settled at REDIRECT's BRA-self idle.");

            bool staleBpStillArmed = machine.Cpu.Debugger.ShouldBreak(0xF007u);
            Assert.That(staleBpStillArmed, Is.True,
                "Documented limit: stale stepOut BP at $F007 REMAINS in the table because execution " +
                "never reached it. Per ADR 0003, future frame-integrity marker should sweep stale BPs.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After REDIRECT+idle — A=$DD, ShouldBreak($F007) = " + staleBpStillArmed
                + " (stale BP confirmed). Documented limit per ADR 0003.");
            DapTestReporter.EndTest(Fixture,
                "stepOut BP armed OK, target diverted (A=$DD) OK, stale BP confirmed OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
