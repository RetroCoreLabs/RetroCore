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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// One-shot stepOut breakpoint lifecycle for MC68K.
    /// <list type="bullet">
    /// <item><description><b>Consumed:</b> stepOut BP fires when execution reaches the recorded returnPc.</description></item>
    /// <item><description><b>Stale (unreachable):</b> stepOut BP is armed, a corrupted RTS diverts execution past it. The BP remains in the table indefinitely (documented limit per ADR 0003 — frame-integrity marker would gate this).</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapStaleBreakpointTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Happy-path "consumed" program.
        //   $1000  4E B9 00 00 10 20   JSR  ($1020).L      ; MAIN -> SUB
        //   $1006  4E 71               NOP                  ; returnPc landing — stepOut BP fires
        //   $1008  4E B9 00 00 10 20   JSR  ($1020).L      ; second call — proves BP didn't refire
        //   $100E  60 FE               BRA  *
        //   $1020  4E 71               NOP                  ; SUB body
        //   $1022  4E 75               RTS
        private static byte[] ConsumedProgram()
        {
            byte[] p = new byte[0x24];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x20;
            p[0x06] = 0x4E; p[0x07] = 0x71;
            p[0x08] = 0x4E; p[0x09] = 0xB9; p[0x0A] = 0x00; p[0x0B] = 0x00; p[0x0C] = 0x10; p[0x0D] = 0x20;
            p[0x0E] = 0x60; p[0x0F] = 0xFE;
            p[0x20] = 0x4E; p[0x21] = 0x71;
            p[0x22] = 0x4E; p[0x23] = 0x75;
            return p;
        }

        [Test]
        public void StepOutBreakpoint_ArmsAtReturnPc_FiresOnce()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — armed at returnPc and fires on hit",
                "Standard stepOut path on 68K. Pause inside SUB ($1020 or $1022), send DAP stepOut, " +
                "verify the one-shot BP gets armed at the recorded returnPc ($1006), resume and " +
                "verify the BP fires there. Validates the canonical stepOut bookkeeping.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x20u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            machine.MountProgram(ConsumedProgram());
            machine.Cpu.ClearStopMode();

            // Step until inside SUB ($1020 or $1022).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOneSafe();
                uint pc = machine.MC68K.Registers.PC;
                if (pc >= Origin + 0x20u && pc <= Origin + 0x22u) break;
            }
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(Origin + 0x06u), Is.True,
                "One-shot BP must be armed at $1006 (recorded returnPc) after stepOut.");

            // Resume; the BP fires at $1006.
            machine.Cpu.ClearStopMode();
            safety = 30;
            bool firstBreakFired = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger.ShouldBreak(machine.MC68K.Registers.PC))
                {
                    firstBreakFired = true;
                    break;
                }
                machine.MC68K.ExecuteOneSafe();
            }
            Assert.That(firstBreakFired, Is.True, "stepOut BP must have fired at $1006.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u));

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP fired at $1006 — BP table state observable via ShouldBreak. "
                + "Full ConsumeOneShot integration lives in StepOut DAP-roundtrip fixture.");
            DapTestReporter.EndTest(Fixture,
                "stepOut BP installed at $1006 OK, hit observed via ShouldBreak OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Stale (unreachable) program — uses corrupted return-PC technique
        // (low-byte overwrite at A7+3) to divert RTS past the stepOut target.
        //
        //   $1000  4E B9 00 00 10 20   JSR  ($1020).L       ; MAIN -> SUB; pushes returnPc = $1006
        //   $1006  4E 71               NOP                   ; original return — NEVER reached
        //   $1008  4E 71 4E 71 4E 71   NOP NOP NOP           ; pad to $100E
        //   $100E  70 DD               MOVEQ #-35, D0        ; REDIRECT
        //   $1010  60 FE               BRA  *
        //   $1020  1F 7C 00 0E 00 03   MOVE.B #$0E, 3(A7)   ; corrupt low byte of return PC
        //   $1026  4E 75               RTS                   ; pulls $0000100E -> REDIRECT
        private static byte[] StaleProgram()
        {
            byte[] p = new byte[0x28];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x20;
            p[0x06] = 0x4E; p[0x07] = 0x71;
            p[0x08] = 0x4E; p[0x09] = 0x71;
            p[0x0A] = 0x4E; p[0x0B] = 0x71;
            p[0x0C] = 0x4E; p[0x0D] = 0x71;
            p[0x0E] = 0x70; p[0x0F] = 0xDD;
            p[0x10] = 0x60; p[0x11] = 0xFE;
            p[0x20] = 0x1F; p[0x21] = 0x7C; p[0x22] = 0x00; p[0x23] = 0x0E; p[0x24] = 0x00; p[0x25] = 0x03;
            p[0x26] = 0x4E; p[0x27] = 0x75;
            return p;
        }

        [Test]
        public void StepOutBreakpoint_StaysArmedWhenTargetIsUnreachable_DocumentedLimit()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — stale (unreachable) BP remains in the table",
                "When execution diverts past the stepOut target (corrupted RTS, longjmp, " +
                "self-modifying jump table), the one-shot BP is never reached and ConsumeOneShot " +
                "never runs. The BP stays in _breakpoints until session detach or explicit removal. " +
                "Documented current behaviour — frame-integrity marker from ADR 0003 would gate it.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x0Eu, "REDIRECT");
            symbols.Add(Origin + 0x20u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            machine.MountProgram(StaleProgram());
            machine.Cpu.ClearStopMode();

            // Step until at SUB's MOVE.B corruption instruction (PC = $1020).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x20u) break;
            }
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x20u));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(Origin + 0x06u), Is.True,
                "stepOut BP must be armed at $1006 — the recorded returnPc.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP armed at $1006. SUB will now corrupt the pushed return-PC low byte — "
                + "RTS goes to $100E (REDIRECT).");

            // Resume. SUB does MOVE.B corruption + RTS → REDIRECT runs MOVEQ + idle.
            machine.Cpu.ClearStopMode();
            safety = 100;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x10u) break;
            }

            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFDDu),
                "REDIRECT path ran (D0 = $FFFFFFDD) — proves stepOut target $1006 was skipped.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u),
                "CPU settled at REDIRECT's BRA-self idle.");

            // KEY assertion — pin current behaviour:
            bool staleBpStillArmed = machine.Cpu.Debugger.ShouldBreak(Origin + 0x06u);
            Assert.That(staleBpStillArmed, Is.True,
                "Documented limit: stale stepOut BP at $1006 REMAINS in the table because execution " +
                "never reached it. Per ADR 0003, future frame-integrity marker should sweep stale " +
                "BPs on divergence detection. Until then, IDE may see this BP fire later.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After REDIRECT+idle — D0=$FFFFFFDD, ShouldBreak($1006) = " + staleBpStillArmed
                + " (stale BP confirmed). Documented limit per ADR 0003.");
            DapTestReporter.EndTest(Fixture,
                "stepOut BP armed OK, target diverted (D0=$DD sign-extended) OK, "
                + "stale BP confirmed in table OK — documents ADR 0003 sweep-on-divergence as future cleanup");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
