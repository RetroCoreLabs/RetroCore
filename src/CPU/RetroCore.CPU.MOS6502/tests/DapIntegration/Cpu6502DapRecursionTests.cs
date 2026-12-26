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
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the 6502 call-stack tracker handles recursion correctly:
    /// (a) duplicate-symbol frames are NOT collapsed in the DAP response;
    /// (b) depth grows linearly with each recursive entry; (c) after every
    /// recursive return the depth winds back down to zero.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapRecursionTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Recursive countdown — RECURSE at $F010:
        //   $F000  A9 03           LDA #$03           ; recursion depth = 3
        //   $F002  20 10 F0        JSR $F010          ; -> RECURSE
        //   $F005  4C 05 F0        JMP $F005          ; idle after unwind
        //
        //   $F010  C9 00           CMP #$00           ; if A == 0 return
        //   $F012  F0 04           BEQ $F018          ; base-case (PC after BEQ = $F014, +4 = $F018)
        //   $F014  38              SEC                ; subtract 1: SEC + SBC #$01
        //   $F015  E9 01           SBC #$01           ; A -= 1
        //   $F017  20 10 F0        JSR $F010          ; recurse
        //
        // Wait — the inner JSR is at $F017, returns to $F01A. Then we need:
        //   $F01A  60              RTS                ; normal return
        //   $F018  60              RTS                ; base-case return
        //
        // BUT BEQ +4 from PC=$F014 lands at $F018 — that's where we want the
        // base-case RTS. So $F018 = 60 (RTS), $F019 = 60 (RTS, unused), $F01A
        // is the post-inner-JSR landing... but we put the RTS at $F018 which
        // is BEFORE the inner JSR. Layout problem. Reshape:
        //
        //   $F010  C9 00           CMP #$00          ; 2 bytes
        //   $F012  F0 07           BEQ $F01B         ; 2 bytes; +7 from PC=$F014 = $F01B (base-case RTS)
        //   $F014  38              SEC               ; 1 byte
        //   $F015  E9 01           SBC #$01          ; 2 bytes
        //   $F017  20 10 F0        JSR $F010         ; 3 bytes
        //   $F01A  60              RTS               ; normal return
        //   $F01B  60              RTS               ; base-case return
        private static byte[] RecursionProgram()
        {
            byte[] p = new byte[0x1C];
            p[0x00] = 0xA9; p[0x01] = 0x03;
            p[0x02] = 0x20; p[0x03] = 0x10; p[0x04] = 0xF0;
            p[0x05] = 0x4C; p[0x06] = 0x05; p[0x07] = 0xF0;
            p[0x10] = 0xC9; p[0x11] = 0x00;
            p[0x12] = 0xF0; p[0x13] = 0x07;
            p[0x14] = 0x38;
            p[0x15] = 0xE9; p[0x16] = 0x01;
            p[0x17] = 0x20; p[0x18] = 0x10; p[0x19] = 0xF0;
            p[0x1A] = 0x60;
            p[0x1B] = 0x60;
            return p;
        }

        [Test]
        public void Recursion_FramesGrowAndUnwindCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Recursion — depth grows + DAP stackTrace shows duplicate frames",
                "RECURSE calls itself 4 times (A=3 down to A=0), then unwinds via the base-case RTS. " +
                "While paused at the deepest level the DAP `stackTrace` response should show 5 frames " +
                "— current PC + 4 recursive call-sites — all labelled `RECURSE`. After full unwind " +
                "the tracker depth returns to 0.");

            Generic6502Machine machine = new Generic6502Machine();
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
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Step until at deepest entry: A=0 and PC = $F010 (RECURSE).
            int maxDepthSeen = 0;
            int safety = 300;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                int depth = tracker.Depth;
                if (depth > maxDepthSeen) maxDepthSeen = depth;
                if (machine.MOS6502.Registers.PC == 0xF010 && machine.MOS6502.Registers.A == 0)
                    break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(4),
                "Max tracker depth = 4 — MAIN's outer JSR plus 3 recursive entries.");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF010));
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x00));

            DapTestReporter.RecordStep(Fixture, machine,
                "At the deepest recursion (A=0, PC=$F010). Tracker depth = " + tracker.Depth + ".");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(5),
                "DAP must render current frame + 4 caller frames, even when names repeat.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            // Run until idle loop at $F005.
            safety = 300;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if ((uint)machine.MOS6502.Registers.PC == 0xF005 && tracker.Depth == 0) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After full unwind the tracker must be empty.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After full unwind — tracker depth = " + tracker.Depth + " (all recursive frames unwound cleanly).");

            DapTestReporter.EndTest(Fixture,
                "max depth = 4 ✅, DAP stackTrace shows 5 frames (no collapse) ✅, final depth = 0 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
