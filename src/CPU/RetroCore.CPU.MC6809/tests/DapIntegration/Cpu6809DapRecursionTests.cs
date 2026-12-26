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
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the call-stack tracker handles 6809 recursion correctly:
    /// duplicate-symbol frames are NOT collapsed in the DAP response; depth
    /// grows linearly with each recursive entry; after every return the depth
    /// winds back down to zero.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapRecursionTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Recursive countdown driven by A.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  86 03        LDA  #3              ; recursion depth = 3
        //   $F006  BD F0 10     JSR  $F010 (RECURSE)
        //   $F009  20 FE        BRA  *
        //   $F010  4D           TSTA                 ; RECURSE: if (A == 0) RTS via base
        //   $F011  27 06        BEQ  +6 -> $F019     ; base case
        //   $F013  4A           DECA                 ; A -= 1
        //   $F014  BD F0 10     JSR  $F010           ; recurse
        //   $F017  39           RTS
        //   $F019  39           RTS                  ; base case
        //
        // Execution trace (A starts at 3):
        //   Outer JSR (depth 1), then A=3 recurses to A=2 (depth 2), A=1 (depth 3),
        //   A=0 BEQ base RTS (depth 4 at deepest -- after the 4th JSR), then unwind.
        private static byte[] RecursionProgram()
        {
            byte[] p = new byte[0x1B];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0x86; p[0x05] = 0x03;
            p[0x06] = 0xBD; p[0x07] = 0xF0; p[0x08] = 0x10;
            p[0x09] = 0x20; p[0x0A] = 0xFE;
            p[0x10] = 0x4D;
            p[0x11] = 0x27; p[0x12] = 0x06;
            p[0x13] = 0x4A;
            p[0x14] = 0xBD; p[0x15] = 0xF0; p[0x16] = 0x10;
            p[0x17] = 0x39;
            p[0x19] = 0x39;
            return p;
        }

        [Test]
        public void Recursion_FramesGrowAndUnwindCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Recursion — depth grows + DAP stackTrace shows duplicate frames",
                "RECURSE calls itself 4 times (A = 3 down to A = 0), then unwinds. While paused at " +
                "the deepest level the DAP stackTrace response shows 5 frames — current PC + 4 " +
                "recursive call-sites — all labelled RECURSE. After full unwind the tracker depth " +
                "returns to 0. Catches debugger bugs that collapse identical frame names into one.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "RECURSE");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RecursionProgram();
            machine.MountProgram(prog);

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF010] = "RECURSE",
                }, origin: 0xF000);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Step until A=0 AND PC at RECURSE entry — deepest level.
            int maxDepthSeen = 0;
            int safety = 200;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                int depth = tracker.Depth;
                if (depth > maxDepthSeen) maxDepthSeen = depth;
                if ((uint)machine.MC6809.Registers.PC == 0xF010 && machine.MC6809.Registers.A == 0) break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(4),
                "Max tracker depth = 4 — MAIN's outer JSR plus 3 recursive entries.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010));
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0));

            DapTestReporter.RecordStep(Fixture, machine,
                "At the deepest recursion (A = 0, PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + "). Tracker depth = " + tracker.Depth + ".");

            // DAP stackTrace at deepest level — must show 5 frames; no collapse.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(5),
                "DAP must render current frame + 4 caller frames, even when names repeat.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            // Run the rest — should unwind to depth 0 and settle at the BRA-self idle.
            safety = 200;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF009) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After full unwind the tracker must be empty.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF009),
                "After unwind the CPU settles at the BRA-self idle at $F009.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After idle — tracker depth = " + tracker.Depth + " (all recursive frames unwound).");

            DapTestReporter.EndTest(Fixture,
                "max depth = 4 OK, DAP stackTrace shows 5 frames (no collapse) OK, final depth = 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
