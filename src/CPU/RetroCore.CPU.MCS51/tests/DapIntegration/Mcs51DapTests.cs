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
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests.DapIntegration
{
    /// <summary>
    /// The core under the DAP server: registers, stack trace, breakpoints through the run loop,
    /// stepOut, interrupt frames, jumps that push no frame, and the stack bytes.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Mcs51DapTests
    {
        private const string Fixture = "MCS51.DapIntegration";

        [OneTimeSetUp]
        public void InitReport()
        {
            DapTestReporter.BeginFixture(Fixture, "Intel MCS-51 DAP Integration Tests");
        }

        [OneTimeTearDown]
        public void FlushReport()
        {
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Nested calls ending inside SUB2.
        //   0000  75 81 30   MOV SP,#30h
        //   0003  12 00 10   LCALL SUB1
        //   0006  80 FE      SJMP $
        //   0010  12 00 20   LCALL SUB2        (SUB1)
        //   0013  22         RET
        //   0020  74 99      MOV A,#99h        (SUB2)
        //   0022  80 FE      SJMP $            or 22 RET when returning
        private static void LoadNested(Mcs51TestMachine m, bool returning)
        {
            m.Load(0x0000, 0x75, 0x81, 0x30, 0x12, 0x00, 0x10, 0x80, 0xFE);
            m.Load(0x0010, 0x12, 0x00, 0x20, 0x22);
            m.Load(0x0020, 0x74, 0x99);
            if (returning) m.Load(0x0022, 0x22);
            else m.Load(0x0022, 0x80, 0xFE);
        }

        private static Dictionary<uint, string> NestedSymbols() => new Dictionary<uint, string>
        {
            [0x0000] = "MAIN",
            [0x0010] = "SUB1",
            [0x0020] = "SUB2",
        };

        private static MutableSymbolProvider Symbols(Dictionary<uint, string> map)
        {
            MutableSymbolProvider sp = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in map) sp.Add(kv.Key, kv.Value);
            return sp;
        }

        private static (Mcs51TestMachine machine, DapDebugSession session, DapClient client) BuildPipeline()
        {
            Mcs51TestMachine machine = new Mcs51TestMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return (machine, session, client);
        }

        /// <summary>
        /// The scopes and variables requests show the registers with their values.
        /// </summary>
        [Test]
        public void ScopesAndVariables_ShowRegisters()
        {
            DapTestReporter.BeginTest(Fixture, "Scopes and variables",
                "After MOV A,#99h the DAP variables of the register scope must hold A = 99 and the 8051 " +
                "register names (A, B, R0-R7, SP, DPTR, PSW).");
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            LoadNested(machine, false);
            machine.Mcs51.ClearStopMode();
            Assert.That(machine.RunTo(0x0022), Is.True);

            DapTestReporter.RecordDapScopesAndVariables(Fixture, client);
            DapResponse scopesResp = client.SendRequest(DapCommands.Scopes, new ScopesRequest { FrameId = 0 });
            ScopesResponseBody scopes = DapClient.DeserializeBody<ScopesResponseBody>(scopesResp);
            Assert.That(scopes.Scopes.Count, Is.GreaterThanOrEqualTo(1));
            DapResponse varsResp = client.SendRequest(DapCommands.Variables, new VariablesRequest { VariablesReference = scopes.Scopes[0].VariablesReference });
            VariablesResponseBody vars = DapClient.DeserializeBody<VariablesResponseBody>(varsResp);

            bool foundA = false;
            bool foundDptr = false;
            for (int i = 0; i < vars.Variables.Count; i++)
            {
                if (vars.Variables[i].Name == "A")
                {
                    foundA = true;
                    Assert.That(vars.Variables[i].Value ?? "", Does.Contain("99").IgnoreCase);
                }
                if (vars.Variables[i].Name == "DPTR") foundDptr = true;
            }
            Assert.That(foundA, Is.True, "A in the variables");
            Assert.That(foundDptr, Is.True, "DPTR in the variables");

            DapTestReporter.EndTest(Fixture, "A = 99 shown, DPTR listed");
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// Inside SUB2 the stack trace has three frames named SUB2, SUB1, MAIN.
        /// </summary>
        [Test]
        public void StackTrace_NestedCalls_ThreeNamedFrames()
        {
            DapTestReporter.BeginTest(Fixture, "Nested LCALL stack trace",
                "MAIN calls SUB1 which calls SUB2, which loops on SJMP $. The tracker holds two calls, so " +
                "the DAP stackTrace has the current frame plus two call sites, named from the symbols.");
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            LoadNested(machine, false);
            Dictionary<uint, string> map = NestedSymbols();
            machine.Mcs51.SymbolProvider = Symbols(map);
            DapTestReporter.RecordProgramDisassembled(Fixture, machine.Code[..0x24], machine.Mcs51.DebuggerDisassembler, map);

            machine.Mcs51.ClearStopMode();
            Assert.That(machine.RunTo(0x0022), Is.True);
            DapTestReporter.RecordStep(Fixture, machine, "Looping in SUB2");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("SUB2"));
            Assert.That(stack.StackFrames[1].Name, Does.Contain("SUB1"));
            Assert.That(stack.StackFrames[2].Name, Does.Contain("MAIN"));

            DapTestReporter.EndTest(Fixture, "three frames SUB2 / SUB1 / MAIN");
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// An instruction breakpoint stops the machine's run loop exactly at its address.
        /// </summary>
        [Test]
        public void RunLoop_HonorsInstructionBreakpoint()
        {
            DapTestReporter.BeginTest(Fixture, "Run loop honors an instruction breakpoint",
                "A breakpoint at 0013h (SUB1's RET) set through DAP; machine.Run must stop with PC = 0013h " +
                "and CpuBase.StopMode = PAUSED, well before its instruction budget.");
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            LoadNested(machine, true);

            DapResponse setBp = client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint> { new InstructionBreakpoint { InstructionReference = "0x13" } },
            });
            Assert.That(setBp.Success, Is.True);

            machine.Mcs51.ClearStopMode();
            long executed = machine.Run(100);
            Assert.That(machine.Mcs51.Registers.State.PC, Is.EqualTo(0x0013));
            Assert.That(machine.Mcs51.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(executed, Is.LessThan(100));

            DapTestReporter.RecordStep(Fixture, machine, "Stopped at the breakpoint");
            DapTestReporter.EndTest(Fixture, "stopped at 0013h, PAUSED");
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// The DAP stepOut request from SUB2 stops at SUB1's return point (0013h).
        /// </summary>
        [Test]
        public void StepOut_FromSub2_StopsInSub1()
        {
            DapTestReporter.BeginTest(Fixture, "stepOut roundtrip",
                "Paused inside SUB2, the DAP stepOut request installs a one-shot breakpoint at the " +
                "return address the tracker holds (0013h); running on stops there.");
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            LoadNested(machine, true);
            MutableSymbolProvider symbols = Symbols(NestedSymbols());
            machine.Mcs51.SymbolProvider = symbols;
            machine.Mcs51.CallStack = new CallStackTracker(symbols); // Attach replaced it; install the rich one again

            machine.Mcs51.ClearStopMode();
            Assert.That(machine.RunTo(0x0022), Is.True);
            machine.Mcs51.EnterStopMode(StopMode.PAUSED, "user-paused");

            DapResponse resp = client.SendRequest(DapCommands.StepOut, new { threadId = 1 });
            Assert.That(resp.Success, Is.True);

            long executed = machine.Run(100);
            Assert.That(machine.Mcs51.Registers.State.PC, Is.EqualTo(0x0013));
            Assert.That(executed, Is.LessThan(100));
            Assert.That(machine.Mcs51.CallStack!.Depth, Is.EqualTo(1));

            DapTestReporter.RecordStep(Fixture, machine, "After stepOut");
            DapTestReporter.EndTest(Fixture, "stopped at 0013h, depth 1");
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// A timer interrupt that lands inside a subroutine is a frame of its own: depth goes
        /// 1, 2 (interrupt), 1 (RETI), 0 (RET).
        /// </summary>
        [Test]
        public void Interrupt_InsideSubroutine_IsItsOwnFrame()
        {
            DapTestReporter.BeginTest(Fixture, "Interrupt inside a subroutine",
                "MAIN enables timer 0, calls SUB; SUB sets TF0. The hardware LCALL to 000Bh is a frame; " +
                "the RETI pops it, SUB's RET pops the last one.");
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            //   0000  75 81 30   MOV SP,#30h
            //   0003  75 A8 82   MOV IE,#82h
            //   0006  12 00 40   LCALL SUB
            //   0009  80 FE      SJMP $
            //   000B  74 55      MOV A,#55h   (timer 0 routine)
            //   000D  32         RETI
            //   0040  D2 8D      SETB TF0     (SUB)
            //   0042  00 00      NOP; NOP
            //   0044  22         RET
            machine.Load(0x0000, 0x75, 0x81, 0x30, 0x75, 0xA8, 0x82, 0x12, 0x00, 0x40, 0x80, 0xFE, 0x74, 0x55, 0x32);
            machine.Load(0x0040, 0xD2, 0x8D, 0x00, 0x00, 0x22);
            MutableSymbolProvider symbols = Symbols(new Dictionary<uint, string> { [0x0000] = "MAIN", [0x000B] = "T0ISR", [0x0040] = "SUB" });
            machine.Mcs51.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Mcs51.CallStack = tracker;

            machine.Mcs51.ClearStopMode();
            Assert.That(machine.RunTo(0x0040), Is.True);
            Assert.That(tracker.Depth, Is.EqualTo(1));
            Assert.That(machine.RunTo(0x000B), Is.True);
            Assert.That(tracker.Depth, Is.EqualTo(2));
            DapTestReporter.RecordStep(Fixture, machine, "In the timer 0 routine");
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));
            Assert.That(stack.StackFrames[0].Name, Does.Contain("T0ISR"));

            Assert.That(machine.RunTo(0x0044), Is.True);
            Assert.That(tracker.Depth, Is.EqualTo(1));
            Assert.That(machine.RunTo(0x0009), Is.True);
            Assert.That(tracker.Depth, Is.EqualTo(0));
            Assert.That(machine.Mcs51.Registers.State.ACC, Is.EqualTo(0x55));

            DapTestReporter.EndTest(Fixture, "depth 1, 2, 1, 0");
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// LJMP and SJMP push no frame.
        /// </summary>
        [Test]
        public void Jumps_PushNoFrame()
        {
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            machine.Load(0x0000, 0x02, 0x00, 0x30); // LJMP 0030h
            machine.Load(0x0030, 0x80, 0x0E);       // SJMP 0040h
            machine.Load(0x0040, 0x80, 0xFE);
            CallStackTracker tracker = new CallStackTracker(new MutableSymbolProvider());
            machine.Mcs51.CallStack = tracker;
            machine.Mcs51.ClearStopMode();
            Assert.That(machine.RunTo(0x0040), Is.True);
            Assert.That(tracker.Depth, Is.EqualTo(0));
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// The bytes on the 8051 stack match the frames: return address low byte first.
        /// </summary>
        [Test]
        public void StackMemory_MatchesFrames()
        {
            (Mcs51TestMachine machine, DapDebugSession session, DapClient client) = BuildPipeline();
            LoadNested(machine, false);
            CallStackTracker tracker = new CallStackTracker(new MutableSymbolProvider());
            machine.Mcs51.CallStack = tracker;
            machine.Mcs51.ClearStopMode();
            Assert.That(machine.RunTo(0x0022), Is.True);
            Assert.That(tracker.Depth, Is.EqualTo(2));
            Assert.That(machine.Mcs51.Registers.SP, Is.EqualTo(0x34));
            Assert.That(machine.Mcs51.PeekInternalRam(0x31), Is.EqualTo(0x06));
            Assert.That(machine.Mcs51.PeekInternalRam(0x32), Is.EqualTo(0x00));
            Assert.That(machine.Mcs51.PeekInternalRam(0x33), Is.EqualTo(0x13));
            Assert.That(machine.Mcs51.PeekInternalRam(0x34), Is.EqualTo(0x00));
            session.Detach();
            client.Dispose();
        }
    }
}
