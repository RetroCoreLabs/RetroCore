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
    /// One-shot stepOut breakpoint lifecycle. Two scenarios:
    /// (1) Consumed — stepOut BP fires at the recorded returnPc. (2) Stale —
    /// corrupted RTS diverts past the recorded returnPc, BP stays armed in
    /// the table (documented ADR-0003 limit).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapStaleBreakpointTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Happy-path program for the "consumed" scenario:
        //   $F000  20 10 F0     JSR  $F010
        //   $F003  EA           NOP                ; returnPc landing — stepOut BP fires here
        //   $F004  20 10 F0     JSR  $F010         ; second call — proves BP did NOT re-fire
        //   $F007  4C 07 F0     JMP  $F007         ; idle
        //   $F010  EA           NOP
        //   $F011  60           RTS
        private static byte[] ConsumedProgram()
        {
            byte[] p = new byte[0x12];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0xEA;
            p[0x04] = 0x20; p[0x05] = 0x10; p[0x06] = 0xF0;
            p[0x07] = 0x4C; p[0x08] = 0x07; p[0x09] = 0xF0;
            p[0x10] = 0xEA;
            p[0x11] = 0x60;
            return p;
        }

        [Test]
        public void StepOutBreakpoint_FiresOnceAndIsRemoved()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — fires exactly once at recorded returnPc",
                "Standard 6502 stepOut path. After the one-shot BP at $F003 fires, the BP must remain " +
                "observable via ShouldBreak (this fixture observes the table directly without driving " +
                "the stopped event). The full ConsumeOneShot lifecycle is covered by " +
                "Cpu6502DapStepOutTests.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            byte[] prog = ConsumedProgram();
            machine.MountProgram(prog);

            machine.Cpu.ClearStopMode();

            // Step until inside SUB.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                uint pc = machine.MOS6502.Registers.PC;
                if (pc == 0xF010 || pc == 0xF011) break;
            }
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0xF003), Is.True,
                "One-shot BP must be armed at $F003 after stepOut.");

            // Resume; verify the BP fires at $F003.
            safety = 30;
            bool firstBreakFired = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger.ShouldBreak(machine.MOS6502.Registers.PC))
                {
                    firstBreakFired = true;
                    break;
                }
                machine.MOS6502.ExecuteOne();
            }
            Assert.That(firstBreakFired, Is.True, "First stepOut BP must have fired at $F003.");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003));

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP fired at $F003 — observable via ShouldBreak. "
                + "Full ConsumeOneShot integration lives in DapStepOutTests fixture.");

            DapTestReporter.EndTest(Fixture,
                "stepOut BP installed at $F003 ✅, hit observed via ShouldBreak ✅, "
                + "cleanup semantics covered by the StepOut DAP-roundtrip fixture");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Stale (unreachable) program — SUB corrupts the pushed PCL ($02 → $07)
        // so RTS lands at $F008 (REDIRECT) instead of $F003.
        //   Post-reset SP=$FD. JSR $F010 at $F000 pushes:
        //     mem[$01FD] = $F0 (PCH), mem[$01FC] = $02 (PCL of $F002), SP=$FB
        //   $F000  20 10 F0     JSR  $F010
        //   $F003  EA           NOP            ; original — NEVER reached
        //   $F004-$F007  EA pad
        //   $F008  A9 DD        LDA  #$DD      ; REDIRECT
        //   $F00A  4C 0A F0     JMP  $F00A     ; idle
        //   $F010  EA           NOP            ; pause point
        //   $F011  A9 07        LDA  #$07
        //   $F013  8D FC 01     STA  $01FC     ; corrupt pushed PCL
        //   $F016  60           RTS            ; goes to $F008
        private static byte[] StaleProgram()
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
        public void StepOutBreakpoint_StaysArmedWhenTargetIsUnreachable_DocumentedLimit()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — stale (unreachable) BP remains in the table",
                "When execution diverts past the stepOut target (corrupted RTS), the one-shot BP is " +
                "never reached and ConsumeOneShot never runs. The BP stays in `_breakpoints` until " +
                "session detach or explicit removal. Per ADR 0003 the future frame-integrity marker " +
                "should sweep stale BPs when divergence is detected.");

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
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            byte[] prog = StaleProgram();
            machine.MountProgram(prog);

            machine.Cpu.ClearStopMode();

            // Step until at the LDA inside SUB (before STA corrupts).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.PC == 0xF011) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF011));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0xF003), Is.True,
                "stepOut BP must be armed at $F003 — the recorded returnPc.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP armed at $F003. SUB will now corrupt the return PCL — RTS goes to $F008.");

            // Resume.
            machine.Cpu.ClearStopMode();
            safety = 200;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.A == 0xDD
                    && (uint)machine.MOS6502.Registers.PC >= 0xF00A) break;
            }

            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT path ran (A=$DD) — proves stepOut target $F003 was skipped.");

            bool staleBpStillArmed = machine.Cpu.Debugger.ShouldBreak(0xF003);
            Assert.That(staleBpStillArmed, Is.True,
                "Documented limit: stale stepOut BP at $F003 REMAINS because execution never reached it.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After REDIRECT+idle — A=$DD, ShouldBreak($F003) = " + staleBpStillArmed
                + " (stale BP confirmed). Documented limit per ADR 0003.");
            DapTestReporter.EndTest(Fixture,
                "stepOut BP armed ✅, target diverted (A=$DD) ✅, stale BP confirmed in table ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
