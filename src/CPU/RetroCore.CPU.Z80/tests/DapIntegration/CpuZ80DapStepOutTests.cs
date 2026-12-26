//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapStepOutTests
    {
        private const string Fixture = "Z80.DapIntegration";

        // Same byte sequence as Intel8080 — Z80 is binary-compatible for
        // CALL / RET / HALT / LD A,n.
        private static byte[] ProgramNestedReturning()
        {
            byte[] p = new byte[0x24];
            p[0x0000] = 0x31; p[0x0001] = 0xFF; p[0x0002] = 0xFF;
            p[0x0003] = 0xCD; p[0x0004] = 0x10; p[0x0005] = 0x00;
            p[0x0006] = 0x76;
            p[0x0010] = 0xCD; p[0x0011] = 0x20; p[0x0012] = 0x00;
            p[0x0013] = 0xC9;
            p[0x0020] = 0x3E; p[0x0021] = 0x99;
            p[0x0022] = 0xC9;
            return p;
        }

        [Test]
        public void StepOut_FromInsideSub2_BreaksAtSub1ReturnPc()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut — break at SUB1's return PC after RET from SUB2",
                "Z80 version of the step-out flow: single-step into SUB2, read the rich tracker's " +
                "step-out target ($0013), install a DAP instruction breakpoint, resume, and verify " +
                "the CPU stops at exactly the post-CALL PC inside SUB1.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB1");
            symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = ProgramNestedReturning();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "SUB1",
                [0x0020] = "SUB2",
            };
            DapTestReporter.RecordProgram(Fixture, prog, symMap);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            int safety = 50;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.InRange((uint)0x0020, (uint)0x0022));

            DapTestReporter.RecordStep(Fixture, machine,
                "Paused inside SUB2. Tracker holds 2 frames.");

            uint? target = tracker.GetStepOutTarget();
            Assert.That(target, Is.Not.Null);
            Assert.That(target!.Value, Is.EqualTo((uint)0x0013));

            DapTestReporter.RecordDapInstructionBreakpoint(Fixture, client, target.Value);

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
                if (machine.Z80.Registers.State.stopMode != StopMode.NONE) break;
            }
            Assert.That(broke, Is.True);
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0013));

            DapTestReporter.RecordStep(Fixture, machine,
                "CPU stopped at $0013 — DAP breakpoint fired after RET from SUB2.");

            DapTestReporter.EndTest(Fixture,
                "GetStepOutTarget=$0013 ✅, DAP BP verified ✅, CPU broke at $0013 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
