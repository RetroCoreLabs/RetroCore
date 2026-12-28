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
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Pins safe behaviour around SP underflow and 16-bit wraparound — real
    /// firmware that runs out of stack must not crash the tracker or the
    /// DAP server. The 8080 SP is 16-bit; pushing past $0000 wraps to
    /// $FFFF (silicon-defined), which our flat-RAM bus will see as a
    /// write to $FFFE/$FFFF.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapStackWrapTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Push at SP = $0001 — the push decrements SP to $FFFF (wraparound)
        // and writes to memory[$FFFF] / memory[$0000]. The next RET pulls
        // from memory[$FFFF] / memory[$0000], landing at whatever bytes
        // happen to be there ($31 = first opcode of the program — LXI SP).
        //   $0000  31 01 00        LXI SP, $0001     ; SP one byte above wrap
        //   $0003  21 50 00        LXI H, $0050
        //   $0006  E5              PUSH H            ; SP wraps to $FFFF; mem[$FFFF]=$00, mem[$0000]=$50
        //   $0007  76              HLT
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x08];
            p[0x00] = 0x31; p[0x01] = 0x01; p[0x02] = 0x00;
            p[0x03] = 0x21; p[0x04] = 0x50; p[0x05] = 0x00;
            p[0x06] = 0xE5;
            p[0x07] = 0x76;
            return p;
        }

        [Test]
        public void StackWraparound_PushPastZero_DoesNotCrashTrackerOrDap()
        {
            DapTestReporter.BeginTest(Fixture, "Stack wraparound — SP push past $0000 wraps to $FFFF",
                "8080 SP is 16-bit. With SP=$0001, pushing one word decrements SP twice — once to " +
                "$0000, once to $FFFF (silicon wrap). The flat RAM bus must accept the writes at " +
                "$FFFF and $0000 without throwing, and DAP must continue to respond. This proves " +
                "the framework can debug firmware that intentionally relies on wraparound (rare but " +
                "real — some boot loaders use SP near $0000 to gain a few bytes of zero-page space).");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = WrapAroundProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler,
                new Dictionary<uint, string> { [0x0000] = "MAIN" });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // LXI SP, $0001 + LXI H, $0050
            for (int i = 0; i < 2; i++) machine.Intel8080.ExecuteOne();
            Assert.That(machine.Intel8080.Registers.State.SP, Is.EqualTo((ushort)0x0001));

            // PUSH H — must wrap SP to $FFFF without throwing.
            Assert.DoesNotThrow(() => machine.Intel8080.ExecuteOne(),
                "PUSH at SP=$0001 must wrap to $FFFF without crashing the CPU.");
            Assert.That(machine.Intel8080.Registers.State.SP, Is.EqualTo((ushort)0xFFFF),
                "SP must wrap from $0001 down to $FFFF after PUSH H (two-byte decrement).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After PUSH H at SP=$0001 — SP wrapped to $" + machine.Intel8080.Registers.State.SP.ToString("X4")
                + ". Memory at $FFFF / $0000 holds the pushed bytes (no exception).");

            // DAP stackTrace must still respond — wraparound shouldn't break the debugger surface.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            // Run until HLT.
            for (int i = 0; i < 10; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Intel8080.Registers.stopMode, Is.Not.EqualTo(StopMode.NONE),
                "the program must come to its HLT within 10 instructions");

            DapTestReporter.EndTest(Fixture,
                "PUSH at SP=$0001 wrapped to $FFFF cleanly ✅, no exception ✅, DAP stackTrace responsive ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
