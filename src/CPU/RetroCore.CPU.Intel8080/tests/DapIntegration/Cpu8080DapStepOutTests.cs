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
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// End-to-end stepOut test for the Intel 8080: pauses inside a nested
    /// CALL, reads the step-out target from the rich <see cref="CallStackTracker"/>,
    /// installs a DAP instruction breakpoint at that PC, runs the CPU, and
    /// asserts the CPU stops exactly at the return PC of the inner function.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapStepOutTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Nested program WITHOUT idle inside SUB2 — SUB2 must return naturally
        // so the step-out break (installed at SUB2's return PC) can fire.
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CD 10 00        CALL $0010       ; MAIN -> SUB1
        //   $0006  76              HLT              ; landing after final RTS
        //   $0010  CD 20 00        CALL $0020       ; SUB1 -> SUB2 (returnPc = $0013)
        //   $0013  C9              RET
        //   $0020  3E 99           MVI  A, $99      ; SUB2: A := $99
        //   $0022  C9              RET              ; back to $0013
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
            DapTestReporter.BeginTest(Fixture, "stepOut — break at SUB1's return PC after RTS from SUB2",
                "Load a 2-level nested program that NATURALLY returns (no idle loops in SUB2). " +
                "Single-step until PC enters SUB2, then ask the rich `CallStackTracker` for the " +
                "step-out target (= SUB2's return PC = $0013). Install a DAP instruction breakpoint " +
                "at that address, then resume the CPU until `IDebuggerHost.ShouldBreak(PC)` fires. " +
                "Verify the CPU stopped exactly at $0013 — the instruction right after the inner CALL.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Symbols + rich tracker — override what AttachDebugger wired so
            // we can call GetStepOutTarget. The DAP session's internal
            // DapCallStackTracker loses updates after this — that's OK; this
            // test exercises the underlying stepOut primitives, not the
            // session's stack-trace surface.
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB1");
            symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;

            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = ProgramNestedReturning();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "SUB1",
                [0x0020] = "SUB2",
            };
            DapTestReporter.RecordProgram(Fixture, prog, symMap);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Step until PC enters SUB2.
            int safety = 50;
            while (safety-- > 0)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(machine.Intel8080.Registers.PC,
                Is.InRange((uint)0x0020, (uint)0x0022),
                "Must have stepped into SUB2.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Paused inside SUB2 (PC in [$0020, $0022]). Tracker holds 2 frames.");

            uint? target = tracker.GetStepOutTarget();
            Assert.That(target, Is.Not.Null);
            Assert.That(target!.Value, Is.EqualTo((uint)0x0013),
                "Step-out target must be SUB1's instruction after the inner CALL.");

            DapTestReporter.RecordDapInstructionBreakpoint(Fixture, client, target.Value);

            // Resume — execute until the debugger says break, or until the
            // CPU halts (which would mean we ran past the target).
            safety = 50;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.Intel8080.Registers.PC))
                {
                    broke = true;
                    break;
                }
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(broke, Is.True, "DAP breakpoint at step-out target must have triggered.");
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0013),
                "CPU must have stopped at the step-out target PC.");

            DapTestReporter.RecordStep(Fixture, machine,
                "CPU stopped at $0013 — the step-out breakpoint fired after RTS from SUB2.");

            DapTestReporter.EndTest(Fixture,
                "GetStepOutTarget=$0013 ✅, DAP BP installed + verified ✅, CPU resumed and broke at $0013 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void StepOut_DapCommand_RoundtripsAndBreaksAtReturnPc()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut — full DAP command roundtrip",
                "Sends the real DAP `stepOut` request via DapClient. The session reads " +
                "`Cpu.CallStack.GetStepOutTarget()`, installs a one-shot BP, and clears stopMode. " +
                "The test then runs the CPU until `ShouldBreak(PC)` fires and asserts PC = the " +
                "return PC of the inner function. This is the wire-level roundtrip that the " +
                "earlier StepOutPrimitives test bypassed.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            // Override with the rich tracker so GetStepOutTarget returns a value.
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB1");
            symbols.Add(0x0020, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            machine.Cpu.CallStack = new CallStackTracker(symbols);

            byte[] prog = ProgramNestedReturning();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "SUB1",
                    [0x0020] = "SUB2",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();
            int safety = 50;
            while (safety-- > 0)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc >= 0x0020 && pc <= 0x0022) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.InRange((uint)0x0020, (uint)0x0022));

            // CPU is now "paused" inside SUB2. Set its StopMode so the DAP
            // session sees it as halted (mirrors a breakpoint having hit).
            machine.Cpu.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapTestReporter.RecordStep(Fixture, machine,
                "Paused inside SUB2. Now sending DAP `stepOut`.");

            // Send the real DAP stepOut command.
            DapResponse resp = client.SendRequest(
                RetroCore.Debugger.Dap.Protocol.Constants.DapCommands.StepOut,
                new { threadId = 1 });
            Assert.That(resp.Success, Is.True, "stepOut DAP request must succeed.");

            // The session has installed a one-shot BP at $0013 and cleared
            // stopMode. Resume the CPU until ShouldBreak fires.
            safety = 50;
            bool broke = false;
            while (safety-- > 0)
            {
                if (machine.Cpu.Debugger != null
                    && machine.Cpu.Debugger.ShouldBreak(machine.Intel8080.Registers.PC))
                {
                    broke = true;
                    break;
                }
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(broke, Is.True, "Session-installed one-shot BP must have triggered.");
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0013));

            DapTestReporter.RecordStep(Fixture, machine,
                "CPU stopped at $0013. Real DAP stepOut roundtrip complete.");

            DapTestReporter.EndTest(Fixture,
                "DAP stepOut request success ✅, one-shot BP installed ✅, CPU broke at $0013 ✅");

            string outPath2 = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath2);
            session.Detach();
            client.Dispose();
        }
    }
}
