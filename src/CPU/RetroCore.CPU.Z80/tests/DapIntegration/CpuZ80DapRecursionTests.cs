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
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 mirror of <c>Cpu8080DapRecursionTests</c> — recursion depth grows
    /// linearly, DAP <c>stackTrace</c> shows duplicate <c>RECURSE</c> frames
    /// without collapse, and the tracker drains cleanly back to zero.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapRecursionTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void Recursion_FramesGrowAndUnwindCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Recursion — depth grows + DAP stackTrace shows duplicate frames",
                "RECURSE calls itself 4 times (A=3 down to A=0), then unwinds. While paused at the " +
                "deepest level the DAP `stackTrace` response should show 5 frames — current PC + " +
                "4 recursive call-sites — all labelled `RECURSE`. After full unwind the tracker " +
                "depth returns to 0. This catches debugger bugs that collapse identical frame names.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "RECURSE");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RecursionProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "RECURSE",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            int maxDepthSeen = 0;
            int safety = 200;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                int depth = tracker.Depth;
                if (depth > maxDepthSeen) maxDepthSeen = depth;
                if (machine.Z80.Registers.PC == 0x0010 && machine.Z80.Registers.A == 0)
                    break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(4),
                "Max tracker depth = 4 — MAIN's outer CALL plus 3 recursive entries (A=3 → A=0).");
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0010));
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x00));

            DapTestReporter.RecordStep(Fixture, machine,
                "At the deepest recursion (A=0, PC=$0010). Tracker depth = " + tracker.Depth + ".");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(5),
                "DAP must render current frame + 4 caller frames, even when names repeat.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            safety = 200;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After full unwind the tracker must be empty — every recursive entry returned.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HALT — tracker depth = " + tracker.Depth + " (all recursive frames unwound cleanly).");

            DapTestReporter.EndTest(Fixture,
                "max depth = 4 ✅, DAP stackTrace shows 5 frames (no collapse) ✅, final depth = 0 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // Recursive countdown — byte-identical to the 8080 program (Z80 is
        // binary-compatible for CALL / RET / JP / CP / DEC A on this slice).
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  3E 03           LD   A, $03         ; recursion depth = 3
        //   $0005  CD 10 00        CALL $0010          ; -> RECURSE
        //   $0008  76              HALT
        //   $0010  FE 00           CP   $00            ; RECURSE: if (A == 0) RET
        //   $0012  CA 1A 00        JP   Z, $001A
        //   $0015  3D              DEC  A              ; A -= 1
        //   $0016  CD 10 00        CALL $0010          ; recurse
        //   $0019  C9              RET
        //   $001A  C9              RET                 ; base-case return
        private static byte[] RecursionProgram()
        {
            byte[] p = new byte[0x1C];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0x3E; p[0x04] = 0x03;
            p[0x05] = 0xCD; p[0x06] = 0x10; p[0x07] = 0x00;
            p[0x08] = 0x76;
            p[0x10] = 0xFE; p[0x11] = 0x00;
            p[0x12] = 0xCA; p[0x13] = 0x1A; p[0x14] = 0x00;
            p[0x15] = 0x3D;
            p[0x16] = 0xCD; p[0x17] = 0x10; p[0x18] = 0x00;
            p[0x19] = 0xC9;
            p[0x1A] = 0xC9;
            return p;
        }
    }
}
