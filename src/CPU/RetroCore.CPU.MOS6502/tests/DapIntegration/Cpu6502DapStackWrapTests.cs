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
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Page-1 stack-wrap silicon contract: pushing past SP=$00 must wrap to
    /// SP=$FF (within page 1). The CPU does not fault, and the DAP server
    /// must continue to respond.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapStackWrapTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Wraparound program — TXS SP=$00, then PHA. PHA at SP=$00 writes
        // mem[$0100] then SP wraps to $FF.
        //   $F000  A2 00           LDX  #$00
        //   $F002  9A              TXS
        //   $F003  A9 50           LDA  #$50
        //   $F005  48              PHA              ; mem[$0100]=$50, SP → $FF (wrap)
        //   $F006  4C 06 F0        JMP  $F006       ; idle
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x09];
            p[0x00] = 0xA2; p[0x01] = 0x00;
            p[0x02] = 0x9A;
            p[0x03] = 0xA9; p[0x04] = 0x50;
            p[0x05] = 0x48;
            p[0x06] = 0x4C; p[0x07] = 0x06; p[0x08] = 0xF0;
            return p;
        }

        [Test]
        public void StackWraparound_PushPastZero_DoesNotCrashTrackerOrDap()
        {
            DapTestReporter.BeginTest(Fixture, "Stack wraparound — SP push past $00 wraps within page 1 to $FF",
                "6502 SP is 8-bit. With SP=$00, a PHA writes mem[$0100]=A and decrements SP — which " +
                "wraps to $FF (within page 1). The flat RAM bus must accept the write at $0100 " +
                "without throwing, and DAP must continue to respond. This proves the framework can " +
                "debug firmware that exercises the page-1 wrap boundary.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = WrapAroundProgram();
            machine.MountProgram(prog);

            DapTestReporter.RecordProgram(Fixture, prog, new Dictionary<uint, string> { [0xF000] = "MAIN" });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // LDX #$00, TXS, LDA #$50
            for (int i = 0; i < 3; i++) machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.SP, Is.EqualTo((byte)0x00));

            // PHA — must wrap SP to $FF without throwing.
            Assert.DoesNotThrow(() => machine.MOS6502.ExecuteOne(),
                "PHA at SP=$00 must wrap to $FF without crashing the CPU.");
            Assert.That(machine.MOS6502.Registers.SP, Is.EqualTo((byte)0xFF),
                "SP must wrap from $00 to $FF after PHA (within page 1).");
            Assert.That(machine.Bus.ReadMemory(0x0100), Is.EqualTo((byte)0x50),
                "PHA must have written $50 to mem[$0100].");

            DapTestReporter.RecordStep(Fixture, machine,
                "After PHA at SP=$00 — SP wrapped to $" + machine.MOS6502.Registers.SP.ToString("X2")
                + ". mem[$0100] = $" + machine.Bus.ReadMemory(0x0100).ToString("X2")
                + " (the pushed byte).");

            // DAP stackTrace must still respond.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "PHA at SP=$00 wrapped to $FF cleanly ✅, no exception ✅, mem[$0100]=$50 ✅, DAP stackTrace responsive ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
