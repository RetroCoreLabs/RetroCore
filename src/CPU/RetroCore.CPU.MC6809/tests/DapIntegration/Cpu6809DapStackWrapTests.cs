//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Pins the 6809 silicon contract for S wraparound at $0000. The 6809
    /// has a 16-bit system stack pointer; pushing past $0000 wraps to $FFFF
    /// (silicon-defined). The flat-RAM bus must accept the writes and DAP
    /// must continue to respond.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapStackWrapTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // PSHS A,B at S = $0001 — pushes A (high), B (low). After cycle A,
        // S=$0000, mem[$0000]=B; after cycle B, S=$FFFF, mem[$FFFF]=A.
        //   $F000  10 CE 00 01  LDS  #$0001
        //   $F004  86 33        LDA  #$33
        //   $F006  C6 44        LDB  #$44
        //   $F008  34 06        PSHS B,A           ; 16-bit push wraps
        //   $F00A  20 FE        BRA  *
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x0C];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0x00; p[0x03] = 0x01;
            p[0x04] = 0x86; p[0x05] = 0x33;
            p[0x06] = 0xC6; p[0x07] = 0x44;
            p[0x08] = 0x34; p[0x09] = 0x06;
            p[0x0A] = 0x20; p[0x0B] = 0xFE;
            return p;
        }

        [Test]
        public void StackWraparound_PushPastZero_DoesNotCrashTrackerOrDap()
        {
            DapTestReporter.BeginTest(Fixture, "Stack wraparound — S push past $0000 wraps to $FFFF",
                "6809 S is 16-bit. With S=$0001, pushing one byte decrements S to $0000 (first byte " +
                "lands at $0000); pushing a second byte decrements S to $FFFF (second byte lands at " +
                "$FFFF) — silicon wrap. The flat RAM bus must accept the writes at $FFFF and $0000 " +
                "without throwing, and DAP must continue to respond. This proves the framework can " +
                "debug 6809 firmware that intentionally relies on wraparound.");

            Generic6809Machine machine = new Generic6809Machine();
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

            machine.MountProgram(WrapAroundProgram());
            machine.Cpu.ClearStopMode();

            // LDS, LDA, LDB.
            machine.MC6809.ExecuteOne();   // LDS
            machine.MC6809.ExecuteOne();   // LDA
            machine.MC6809.ExecuteOne();   // LDB
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0x0001));

            // PSHS B,A — must wrap S to $FFFF without throwing.
            Assert.DoesNotThrow(() => machine.MC6809.ExecuteOne(),
                "PSHS at S=$0001 must wrap to $FFFF without crashing.");
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0xFFFF),
                "S must wrap from $0001 down through $0000 to $FFFF after the 16-bit PSHS.");

            // PSHS push order (low → high): pushes B (low) first to S-1=$0000, then A (high) to S-2=$FFFF.
            byte aAtFfff = machine.Bus.ReadMemory(0xFFFFu);
            byte bAtZero = machine.Bus.ReadMemory(0x0000u);
            Assert.That(aAtFfff, Is.EqualTo((byte)0x33),
                "A ($33) at $FFFF — the high byte of the pushed pair landed at the wrapped address.");
            Assert.That(bAtZero, Is.EqualTo((byte)0x44),
                "B ($44) at $0000 — the low byte was pushed first before the wrap.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After PSHS B,A at S=$0001 — S wrapped to $" + machine.MC6809.Registers.S.ToString("X4")
                + ". Memory at $FFFF=$" + aAtFfff.ToString("X2") + " / $0000=$" + bAtZero.ToString("X2")
                + " (no exception).");

            // DAP stackTrace must still respond — wraparound shouldn't break the debugger surface.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "PSHS at S=$0001 wrapped to $FFFF cleanly OK, no exception OK, DAP stackTrace responsive OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
