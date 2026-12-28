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
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Validates that hardware-interrupt entries appear on the call-stack
    /// tracker the same way explicit CALLs do. Before P1-3, the 8080
    /// interrupt-service path pushed PC and transferred control but did
    /// NOT notify the tracker — an IRQ that landed inside a handler was
    /// invisible to the debugger. This test pins the fix.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapInterruptTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Quiet polling loop + a TRAP handler at $0024 that ends with RET.
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  FB              EI                ; enable interrupts
        //   $0004  00              NOP               ; idle slot 1
        //   $0005  00              NOP               ; idle slot 2 — TRAP arms here
        //   $0006  00              NOP               ; idle slot 3 — TRAP fires
        //   $0007  76              HLT               ; end after handler RETs back
        //   $0024  3E 5A           MVI  A, $5A       ; TRAPH — load probe value
        //   $0026  C9              RET               ; return to main
        private static byte[] InterruptProgram()
        {
            byte[] p = new byte[0x28];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xFB;
            p[0x04] = 0x00;
            p[0x05] = 0x00;
            p[0x06] = 0x00;
            p[0x07] = 0x76;
            p[0x24] = 0x3E; p[0x25] = 0x5A;
            p[0x26] = 0xC9;
            return p;
        }

        [Test]
        public void Trap_PushesFrameOnTracker_RetPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "Hardware interrupt (TRAP) — appears on the call-stack tracker",
                "Loads a tiny program that EI's, runs a few NOPs, then we fire the non-maskable TRAP " +
                "interrupt mid-execution. The CPU pushes the return PC and vectors to $0024 (TRAPH). " +
                "Per ADR 0001 + the P1-3 fix, the interrupt-service path now calls `CallStack.OnCall`, " +
                "so an IRQ that lands inside a handler appears as a frame in DAP `stackTrace` — " +
                "previously the tracker was blind to interrupt entries.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0024, "TRAPH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = InterruptProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0024] = "TRAPH",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Step LXI + EI + first NOP.
            for (int i = 0; i < 3; i++) machine.Intel8080.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Before the interrupt fires the tracker must be empty.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-TRAP — CPU running idle NOPs (PC = $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4") + ")");

            // Fire TRAP — the non-maskable interrupt.
            machine.Intel8080.SetInterruptPending(Intel8080Registers.InterruptPin.TRAP);

            // The next ExecuteOne services the interrupt at instruction boundary
            // AND executes the first instruction at the vector ($0024 → MVI A,$5A).
            // The 8080's ExecuteOne batches interrupt-service + the first
            // instruction of the handler in one call. After this:
            //   PC = $0026 (post-MVI), A = $5A, tracker depth = 1.
            machine.Intel8080.ExecuteOne();
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0026),
                "TRAP serviced + MVI A,$5A executed — PC at $0026 (past MVI).");
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x5A),
                "MVI in handler must have set A = $5A.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Interrupt service must have pushed a tracker frame.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After TRAP fired + handler's MVI ran — PC = $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4")
                + ", A = $" + machine.Intel8080.Registers.A.ToString("X2") + ", tracker depth = " + tracker.Depth
                + ". The interrupt frame is now visible to the debugger.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            // RET back to main.
            machine.Intel8080.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RET must have popped the interrupt frame — tracker back to empty.");

            // Continue until HLT.
            for (int i = 0; i < 10; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Intel8080.Registers.stopMode, Is.Not.EqualTo(StopMode.NONE),
                "the program must come to its HLT within 10 instructions");
            Assert.That(tracker.Depth, Is.EqualTo(0), "no frame may be left at the HLT");

            DapTestReporter.RecordStep(Fixture, machine,
                "After TRAPH's RET + HLT — tracker depth = " + tracker.Depth + " (interrupt unwound cleanly)");

            DapTestReporter.EndTest(Fixture,
                "TRAP vectored to $0024 ✅, tracker depth grew to 1 on entry ✅, A=$5A inside TRAPH ✅, RET popped frame ✅, final depth = 0 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
