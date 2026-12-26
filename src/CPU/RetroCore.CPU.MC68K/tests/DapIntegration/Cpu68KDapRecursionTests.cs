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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the call-stack tracker handles recursion correctly:
    /// (a) duplicate-symbol frames are NOT collapsed in the DAP response;
    /// (b) depth grows linearly with each recursive entry; (c) after every
    /// recursive return the depth winds back down to zero.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapRecursionTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Recursive countdown:
        //   $1000  70 03               MOVEQ #3, D0            ; recursion depth = 3
        //   $1002  4E B9 00 00 10 10   JSR  ($1010).L          ; -> RECURSE
        //   $1008  60 FE               BRA  *
        //   $1010  4A 00               TST.B D0                ; RECURSE: if (D0 == 0) RTS via base
        //   $1012  67 0C               BEQ.S base_case ($1020)
        //   $1014  53 00               SUBQ.B #1, D0           ; D0 -= 1
        //   $1016  4E B9 00 00 10 10   JSR  ($1010).L          ; recurse
        //   $101C  4E 75               RTS
        //   $101E  ...                                          ; padding
        //   $1020  4E 75               RTS                     ; base_case
        //
        // Execution trace (D0 starts at 3):
        //   - Outer JSR pushes one frame (RECURSE) — depth 1.
        //   - RECURSE: D0=3, not zero, decrement to 2, JSR — depth 2.
        //   - D0=2, not zero, decrement to 1, JSR — depth 3.
        //   - D0=1, not zero, decrement to 0, JSR — depth 4.
        //   - D0=0, BEQ taken to base_case, RTS — depth 3.
        //   - 3× RTS — depth 0.
        // Tracker should see depth grow 1 -> 2 -> 3 -> 4 then unwind to 0.
        private static byte[] RecursionProgram()
        {
            byte[] p = new byte[0x22];
            p[0x00] = 0x70; p[0x01] = 0x03;
            p[0x02] = 0x4E; p[0x03] = 0xB9; p[0x04] = 0x00; p[0x05] = 0x00; p[0x06] = 0x10; p[0x07] = 0x10;
            p[0x08] = 0x60; p[0x09] = 0xFE;
            p[0x10] = 0x4A; p[0x11] = 0x00;
            p[0x12] = 0x67; p[0x13] = 0x0C;
            p[0x14] = 0x53; p[0x15] = 0x00;
            p[0x16] = 0x4E; p[0x17] = 0xB9; p[0x18] = 0x00; p[0x19] = 0x00; p[0x1A] = 0x10; p[0x1B] = 0x10;
            p[0x1C] = 0x4E; p[0x1D] = 0x75;
            p[0x20] = 0x4E; p[0x21] = 0x75;
            return p;
        }

        [Test]
        public void Recursion_FramesGrowAndUnwindCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Recursion — depth grows + DAP stackTrace shows duplicate frames",
                "RECURSE calls itself 4 times (D0 = 3 down to D0 = 0), then unwinds. While paused at " +
                "the deepest level the DAP stackTrace response should show 5 frames — current PC + " +
                "4 recursive call-sites — all labelled RECURSE. After full unwind the tracker depth " +
                "returns to 0. Catches debugger bugs that collapse identical frame names into one.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            // Override CallStack with the rich tracker so we can inspect frame names directly.
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "RECURSE");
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
                    [Origin] = "MAIN",
                    [Origin + 0x10u] = "RECURSE",
                }, origin: (ushort)Origin);
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Step until D0=0 and PC at RECURSE entry — the deepest level.
            int maxDepthSeen = 0;
            int safety = 200;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOneSafe();
                int depth = tracker.Depth;
                if (depth > maxDepthSeen) maxDepthSeen = depth;
                if (machine.MC68K.Registers.PC == Origin + 0x10u
                    && (machine.MC68K.Registers.D0 & 0xFFu) == 0)
                    break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(4),
                "Max tracker depth = 4 — MAIN's outer JSR plus 3 recursive entries (D0 starts at 3, recurses until D0=0).");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u));
            Assert.That(machine.MC68K.Registers.D0 & 0xFFu, Is.EqualTo(0u));

            DapTestReporter.RecordStep(Fixture, machine,
                "At the deepest recursion (D0 = 0, PC = $" + machine.MC68K.Registers.PC.ToString("X8")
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
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x08u) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After full unwind the tracker must be empty — every recursive entry returned.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x08u),
                "After unwind the CPU settles at the BRA-self idle at $1008.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After idle — tracker depth = " + tracker.Depth + " (all recursive frames unwound cleanly).");

            DapTestReporter.EndTest(Fixture,
                "max depth = 4 OK, DAP stackTrace shows 5 frames (no collapse) OK, final depth = 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
