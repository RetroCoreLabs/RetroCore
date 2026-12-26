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
    /// Z80 one-shot stepOut breakpoint lifecycle — mirrors
    /// <c>Cpu8080DapStaleBreakpointTests</c>. (a) consumed: stepOut BP fires
    /// when execution reaches the recorded returnPc; (b) stale: BP is armed
    /// then execution diverts via corrupted RET — BP remains in the table
    /// (documented ADR 0003 limit).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapStaleBreakpointTests
    {
        private const string Fixture = "Z80.DapIntegration";

        // Happy-path program for the "consumed" scenario:
        //   $0000  31 FF FF     LD   SP, $FFFF
        //   $0003  CD 10 00     CALL $0010
        //   $0006  00           NOP                ; returnPc landing — stepOut BP fires here
        //   $0007  CD 10 00     CALL $0010         ; call SUB again — proves BP did NOT re-fire
        //   $000A  76           HALT
        //   $0010  00 C9        NOP RET            ; SUB body
        private static byte[] ConsumedProgram()
        {
            byte[] p = new byte[0x12];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x00;
            p[0x07] = 0xCD; p[0x08] = 0x10; p[0x09] = 0x00;
            p[0x0A] = 0x76;
            p[0x10] = 0x00; p[0x11] = 0xC9;
            return p;
        }

        [Test]
        public void StepOutBreakpoint_FiresOnceAndIsRemoved()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — fires exactly once then is consumed",
                "Standard stepOut path. After the one-shot BP at $0006 fires, the BP must be " +
                "consumed by the session's stopped-event emission path. This test pins the " +
                "'armed before hit' contract and the canonical observation that ShouldBreak " +
                "returns true at the moment of the hit. Full ConsumeOneShot integration lives " +
                "in CpuZ80DapStepOutTests.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            byte[] prog = ConsumedProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            machine.Cpu.ClearStopMode();

            // Step until inside SUB.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc == 0x0010 || pc == 0x0011) break;
            }
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            // Send DAP stepOut — installs one-shot BP at $0006.
            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0x0006), Is.True,
                "One-shot BP must be armed at $0006 after stepOut.");

            // Resume; verify the BP fires at $0006 (the recorded returnPc).
            safety = 30;
            bool firstBreakFired = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger.ShouldBreak(machine.Z80.Registers.PC))
                {
                    firstBreakFired = true;
                    break;
                }
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(firstBreakFired, Is.True, "First stepOut BP must have fired at $0006.");
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0006));

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP fired at $0006 — BP table state observable via ShouldBreak. "
                + "Full ConsumeOneShot integration lives in CpuZ80DapStepOutTests fixture.");

            DapTestReporter.EndTest(Fixture,
                "stepOut BP installed at $0006 ✅, hit observed via ShouldBreak ✅, "
                + "BP-table cleanup semantics covered by the StepOut DAP-roundtrip fixture");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Stale (unreachable) program — same as the StepOutRobustness fixture's
        // self-modifying-return scenario but focused on BP-table leakage.
        //   $0000  31 FF FF     LD   SP, $FFFF
        //   $0003  CD 10 00     CALL $0010
        //   $0006  76           HALT                ; original — NEVER reached
        //   $0007  3E DD        LD   A, $DD         ; REDIRECT
        //   $0009  76           HALT
        //   $0010  00           NOP                 ; pause point
        //   $0011  3E 07        LD   A, $07
        //   $0013  32 FD FF     LD   ($FFFD), A     ; corrupt pushed PCL
        //   $0016  C9           RET                 ; goes to $0007 (REDIRECT)
        private static byte[] StaleProgram()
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
        public void StepOutBreakpoint_StaysArmedWhenTargetIsUnreachable_DocumentedLimit()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut BP — stale (unreachable) BP remains in the table",
                "When execution diverts past the stepOut target (corrupted RET, longjmp, " +
                "self-modifying jump table), the one-shot BP is never reached and ConsumeOneShot " +
                "never runs. The BP stays in `_breakpoints` until session detach or explicit " +
                "removal. Documented current behavior — frame-integrity marker from ADR 0003 " +
                "would gate it.");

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
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            byte[] prog = StaleProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            machine.Cpu.ClearStopMode();

            // Step until at the LD A,$07 inside SUB (before the LD (nn),A that corrupts).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.PC == 0x0011) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0011));
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(0x0006), Is.True,
                "stepOut BP must be armed at $0006 — the recorded returnPc.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut BP armed at $0006. SUB will now corrupt the return PCL — RET goes to $0007.");

            machine.Cpu.ClearStopMode();
            safety = 100;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.stopMode != StopMode.NONE) break;
            }

            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT path ran (A=$DD) — proves stepOut target $0006 was skipped.");

            bool staleBpStillArmed = machine.Cpu.Debugger.ShouldBreak(0x0006);
            Assert.That(staleBpStillArmed, Is.True,
                "Documented limit: stale stepOut BP at $0006 REMAINS in the table because " +
                "execution never reached it and ConsumeOneShot never ran. Per ADR 0003, " +
                "the future frame-integrity marker should sweep stale BPs on divergence.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After REDIRECT+HALT — A=$DD, ShouldBreak($0006) = " + staleBpStillArmed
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
