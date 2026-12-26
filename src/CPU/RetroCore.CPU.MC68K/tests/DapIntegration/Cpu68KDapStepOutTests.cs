//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapStepOutTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Nested JSR with naturally-returning SUB2 so step-out has a real
        // target to land on after the RTS unwinds the inner frame.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L     ; MAIN -> SUB1, returnPc = $1006
        //   $1006  60 FE               BRA  *             ; final idle after both RTSs
        //   $1010  4E B9 00 00 10 20   JSR  ($1020).L     ; SUB1 -> SUB2, returnPc = $1016
        //   $1016  4E 75               RTS
        //   $1020  70 99               MOVEQ #-103, D0    ; SUB2
        //   $1022  4E 75               RTS
        private static byte[] ProgramNestedReturning()
        {
            byte[] p = new byte[0x24];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x10] = 0x4E; p[0x11] = 0xB9; p[0x12] = 0x00; p[0x13] = 0x00; p[0x14] = 0x10; p[0x15] = 0x20;
            p[0x16] = 0x4E; p[0x17] = 0x75;
            p[0x20] = 0x70; p[0x21] = 0x99;
            p[0x22] = 0x4E; p[0x23] = 0x75;
            return p;
        }

        [Test]
        public void StepOut_FromInsideSub2_BreaksAtSub1ReturnPc()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut — break at SUB1's return PC after RTS from SUB2",
                "MC68K step-out flow: break inside SUB2 ($1020..$1022), read the deepest tracker " +
                "frame's stepOut target ($1016 — SUB1's returnPc after the second JSR), install a DAP " +
                "instruction breakpoint at it, resume, and verify the CPU breaks at $1016.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "SUB1");
            symbols.Add(Origin + 0x20u, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = ProgramNestedReturning();
            machine.MountProgram(prog);

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x10u] = "SUB1",
                [Origin + 0x20u] = "SUB2",
            };
            DapTestReporter.RecordProgram(Fixture, prog, symMap, origin: (ushort)Origin);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            int safety = 100;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOne();
                uint pc = machine.MC68K.Registers.PC;
                if (pc >= Origin + 0x20u && pc <= Origin + 0x22u) break;
            }
            Assert.That(machine.MC68K.Registers.PC,
                Is.InRange(Origin + 0x20u, Origin + 0x22u));

            DapTestReporter.RecordStep(Fixture, machine,
                "Paused inside SUB2 — tracker holds 2 frames.");

            uint? target = tracker.GetStepOutTarget();
            Assert.That(target, Is.Not.Null);
            Assert.That(target!.Value, Is.EqualTo(Origin + 0x16u));

            DapTestReporter.RecordDapInstructionBreakpoint(Fixture, client, target.Value);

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
                machine.MC68K.ExecuteOne();
            }
            Assert.That(broke, Is.True);
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x16u));

            DapTestReporter.RecordStep(Fixture, machine,
                "CPU stopped at $1016 — step-out breakpoint fired after RTS from SUB2.");

            DapTestReporter.EndTest(Fixture,
                "GetStepOutTarget=$1016 OK, DAP BP installed OK, CPU broke at $1016 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
