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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapStepOutTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Nested JSR with naturally-returning SUB2.
        //   $F000  10 CE FF 00     LDS  #$FF00
        //   $F004  BD F0 10        JSR  $F010       ; -> SUB1
        //   $F007  20 FE           BRA  $F007       ; idle after final RTS
        //   $F010  BD F0 20        JSR  $F020       ; SUB1 -> SUB2 (returnPc = $F013)
        //   $F013  39              RTS
        //   $F020  86 99           LDA  #$99        ; SUB2
        //   $F022  39              RTS
        private static byte[] ProgramNestedReturning()
        {
            byte[] p = new byte[0x23];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0xBD; p[0x11] = 0xF0; p[0x12] = 0x20;
            p[0x13] = 0x39;
            p[0x20] = 0x86; p[0x21] = 0x99;
            p[0x22] = 0x39;
            return p;
        }

        [Test]
        public void StepOut_FromInsideSub2_BreaksAtSub1ReturnPc()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut — break at SUB1's return PC after RTS from SUB2",
                "MC6809 step-out flow: step into SUB2 (PC reaches $F020..$F022), read step-out target " +
                "($F013), install DAP breakpoint, resume, verify CPU breaks at $F013.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB1");
            symbols.Add(0xF020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = ProgramNestedReturning();
            machine.MountProgram(prog);

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [0xF000] = "MAIN",
                [0xF010] = "SUB1",
                [0xF020] = "SUB2",
            };
            DapTestReporter.RecordProgram(Fixture, prog, symMap, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            int safety = 100;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                uint pc = machine.MC6809.Registers.PC;
                if (pc >= 0xF020 && pc <= 0xF022) break;
            }
            Assert.That(machine.MC6809.Registers.PC, Is.InRange((uint)0xF020, (uint)0xF022));

            DapTestReporter.RecordStep(Fixture, machine,
                "Paused inside SUB2 — tracker holds 2 frames.");

            uint? target = tracker.GetStepOutTarget();
            Assert.That(target, Is.Not.Null);
            Assert.That(target!.Value, Is.EqualTo((uint)0xF013));

            DapTestReporter.RecordDapInstructionBreakpoint(Fixture, client, target.Value);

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
            Assert.That(broke, Is.True);
            Assert.That(machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF013));

            DapTestReporter.RecordStep(Fixture, machine,
                "CPU stopped at $F013 — step-out breakpoint fired after RTS from SUB2.");

            DapTestReporter.EndTest(Fixture,
                "GetStepOutTarget=$F013 ✅, DAP BP verified ✅, CPU broke at $F013 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
