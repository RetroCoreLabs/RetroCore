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
    /// Pins debugger robustness against unbalanced 6502 control flow:
    /// an RTS issued without a matching JSR. The 6502's RTS pops 16 bits
    /// from the stack then adds 1 — so a pre-loaded pair of bytes redirects
    /// execution to (pulled + 1). The tracker must handle OnReturn on an
    /// empty stack without throwing.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapInvalidFlowTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // RTS-without-JSR program:
        //   $F000  A9 4F           LDA #$4F          ; push high+low of "PC-1 of target"
        //   $F002  48              PHA               ; push PCH = $F0... no wait, target is $F050
        //   $F003  A9 F0           LDA #$F0          ; high byte of target-1 = $F0 (target $F050; -1 = $F04F)
        //   $F005  48              PHA
        //   $F006  A9 4F           LDA #$4F          ; low byte of target-1 = $4F
        //   $F008  48              PHA
        //   $F009  60              RTS               ; pops $F04F, +1 = $F050
        //   $F050  A9 7E           LDA #$7E          ; HANDLER sentinel
        //   $F052  4C 52 F0        JMP $F052         ; idle
        //
        // Wait — I have wrong order. PHA pushes A onto stack at SP--. So we
        // push high byte FIRST then low byte LAST (RTS pulls low first, then
        // high). Actually 6502 stack grows downward, push decrements SP:
        //   PHA: mem[$0100+SP] = A; SP--
        // RTS: SP++; PCL = mem[$0100+SP]; SP++; PCH = mem[$0100+SP]; PC = PCx+1
        // So to put PCL+PCH in the right slots: push PCH first, then PCL.
        // We want pull to yield $F04F (low $4F, high $F0). So push $F0 first,
        // then $4F.
        //
        // Fix:
        //   $F000  A9 F0           LDA #$F0          ; PCH of target-1
        //   $F002  48              PHA
        //   $F003  A9 4F           LDA #$4F          ; PCL of target-1
        //   $F005  48              PHA
        //   $F006  60              RTS               ; → $F050
        //   $F050  A9 7E           LDA #$7E
        //   $F052  4C 52 F0        JMP $F052
        private static byte[] RtsWithoutJsrProgram()
        {
            byte[] p = new byte[0x55];
            p[0x00] = 0xA9; p[0x01] = 0xF0;
            p[0x02] = 0x48;
            p[0x03] = 0xA9; p[0x04] = 0x4F;
            p[0x05] = 0x48;
            p[0x06] = 0x60;
            p[0x50] = 0xA9; p[0x51] = 0x7E;
            p[0x52] = 0x4C; p[0x53] = 0x52; p[0x54] = 0xF0;
            return p;
        }

        [Test]
        public void RtsWithoutJsr_TrackerDriftsGracefully_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "RTS-without-JSR — tracker must not crash on unbalanced flow",
                "The guest pushes a fake return-PC-minus-1 ($F04F) via two PHA instructions then " +
                "issues RTS without a matching JSR. RTS pops the word + 1, transferring control to " +
                "$F050. The tracker must handle OnReturn on an empty stack without throwing — clean " +
                "drift, never a crash.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF050, "HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RtsWithoutJsrProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0xF000] = "MAIN",
                    [0xF050] = "HANDLER",
                });

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until A=$7E and idle ($F052).
            for (int i = 0; i < 50; i++)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.A == 0x7E
                    && (uint)machine.MOS6502.Registers.PC == 0xF052) break;
            }
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x7E),
                "HANDLER at $F050 must have run — proves RTS-without-JSR transferred control.");
            Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                "Tracker depth must be non-negative — OnReturn on empty stack must clamp, not underflow.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HANDLER ran and reached idle — RTS-without-JSR transferred to $F050 successfully. "
                + "Tracker depth = " + tracker.Depth + " (unbalanced flow tolerated; no crash).");

            // DAP stackTrace should still respond cleanly.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True,
                "DAP stackTrace must succeed even after unbalanced control flow.");
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.GreaterThanOrEqualTo(1),
                "DAP must return at least the current frame, never zero or negative.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "RTS-without-JSR completed safely ✅, A=$7E (handler ran) ✅, tracker non-negative ✅, DAP stackTrace OK ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
