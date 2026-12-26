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
    /// stepOut robustness under hostile conditions: a TRAP #n fires WHILE the
    /// one-shot stepOut breakpoint is armed and the CPU is still inside SUB.
    /// The TRAP must not (a) consume the stepOut BP, (b) divert execution
    /// past it, or (c) leave a dangling BP that fires twice.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapStepOutRobustnessTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Program with TRAP-during-stepOut.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L      ; MAIN -> SUB; returnPc = $1006
        //   $1006  4E 71               NOP                  ; stepOut target — BP must fire here
        //   $1008  60 FE               BRA  *
        //   $1010  4E 71               NOP                  ; SUB body — we pause here
        //   $1012  4E 45               TRAP #5              ; mid-SUB trap (vector 37 = $94)
        //   $1014  4E 75               RTS                  ; -> $1006
        //   $1100  4E 71               NOP                  ; TRAP handler
        //   $1102  4E 73               RTE                  ; -> $1014
        private static byte[] TrapDuringStepOutProgram()
        {
            byte[] p = new byte[0x104];
            p[0x000] = 0x4E; p[0x001] = 0xB9; p[0x002] = 0x00; p[0x003] = 0x00; p[0x004] = 0x10; p[0x005] = 0x10;
            p[0x006] = 0x4E; p[0x007] = 0x71;
            p[0x008] = 0x60; p[0x009] = 0xFE;
            p[0x010] = 0x4E; p[0x011] = 0x71;
            p[0x012] = 0x4E; p[0x013] = 0x45;
            p[0x014] = 0x4E; p[0x015] = 0x75;
            p[0x100] = 0x4E; p[0x101] = 0x71;
            p[0x102] = 0x4E; p[0x103] = 0x73;
            return p;
        }

        private static void WriteVectorBE(Generic68KMachine m, uint vectorAddress, uint handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress + 0u, (byte)((handlerAddress >> 24) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 1u, (byte)((handlerAddress >> 16) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 2u, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 3u, (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void StepOut_WithTrapInFlight_StillBreaksAtTarget()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut robustness — TRAP #5 fires after stepOut BP armed",
                "stepOut installs a one-shot BP at SUB's return PC ($1006), then SUB issues a TRAP #5 " +
                "mid-execution. The handler runs and RTEs back; SUB then RTSs naturally to $1006 where " +
                "the one-shot BP triggers. The TRAP interleave must not consume the stepOut BP, divert " +
                "execution past it, or leave a dangling BP that fires twice.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "SUB");
            symbols.Add(Origin + 0x100u, "TRAP5_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(TrapDuringStepOutProgram());
            WriteVectorBE(machine, (32 + 5) * 4u, Origin + 0x100u);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Step until inside SUB at the NOP ($1010).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x10u) break;
            }
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u),
                "Must be paused inside SUB before stepOut.");
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);
            Assert.That(machine.Cpu.Debugger!.ShouldBreak(Origin + 0x06u), Is.True,
                "One-shot stepOut BP must be armed at $1006.");

            DapTestReporter.RecordStep(Fixture, machine,
                "stepOut sent — one-shot BP at $1006 armed. SUB will hit TRAP #5 next, then RTS.");

            // Resume. Flow: NOP → TRAP #5 (depth+1) → handler NOP → RTE (depth-1)
            // → RTS at $1014 → PC=$1006 → BP fires.
            machine.Cpu.ClearStopMode();
            safety = 50;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.MC68K.Registers.PC))
                {
                    broke = true;
                    break;
                }
                machine.MC68K.ExecuteOneSafe();
            }

            Assert.That(broke, Is.True,
                "One-shot stepOut BP must have triggered at $1006 despite the TRAP interleave.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u),
                "stepOut target = $1006. The TRAP-interleave did not divert the break.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Stopped at $" + machine.MC68K.Registers.PC.ToString("X8")
                + " — stepOut BP fired correctly after the TRAP unwound. Final tracker depth = "
                + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "TRAP serviced mid-SUB OK, stepOut BP survived OK, stop at $1006 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
