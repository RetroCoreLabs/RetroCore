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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 SP wraparound — pushing past $0000 wraps to $FFFF.
    /// </summary>
    /// <remarks>
    /// Z80 SP is 16-bit (matches 8080), so this contract applies natively. Mirrors <c>Cpu8080DapStackWrapTests</c>.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapStackWrapTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void StackWraparound_PushPastZero_DoesNotCrashTrackerOrDap()
        {
            DapTestReporter.BeginTest(Fixture, "Stack wraparound — SP push past $0000 wraps to $FFFF",
                "Z80 SP is 16-bit. With SP=$0001, PUSH HL decrements SP twice — once to $0000, " +
                "once to $FFFF (silicon wrap). The flat RAM bus must accept the writes at $FFFF " +
                "and $0000 without throwing, and DAP must continue to respond. Pins that the " +
                "framework can debug firmware intentionally relying on wraparound.");

            GenericZ80Machine machine = new GenericZ80Machine();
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
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler,
                new Dictionary<uint, string> { [0x0000] = "MAIN" });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // LD SP, $0001 + LD HL, $0050
            for (int i = 0; i < 2; i++) machine.Z80.ExecuteOne();
            Assert.That(machine.Z80.Registers.SP, Is.EqualTo((ushort)0x0001));

            // PUSH HL must wrap SP to $FFFF without throwing.
            Assert.DoesNotThrow(() => machine.Z80.ExecuteOne(),
                "PUSH at SP=$0001 must wrap to $FFFF without crashing the CPU.");
            Assert.That(machine.Z80.Registers.SP, Is.EqualTo((ushort)0xFFFF),
                "SP must wrap from $0001 down to $FFFF after PUSH HL (two-byte decrement).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After PUSH HL at SP=$0001 — SP wrapped to $" + machine.Z80.Registers.SP.ToString("X4")
                + ". Memory at $FFFF / $0000 holds the pushed bytes (no exception).");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            DapTestReporter.RecordDapStackTrace(Fixture, client);

            for (int i = 0; i < 10; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Z80.Registers.StopMode, Is.Not.EqualTo(StopMode.NONE),
                "the program must come to its HALT within 10 instructions");

            DapTestReporter.EndTest(Fixture,
                "PUSH at SP=$0001 wrapped to $FFFF cleanly ✅, no exception ✅, DAP stackTrace responsive ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // PUSH at SP = $0001 wraps SP to $FFFF, writing into memory[$0000] and memory[$FFFF].
        //   $0000  31 01 00        LD   SP, $0001    ; SP one byte above wrap
        //   $0003  21 50 00        LD   HL, $0050
        //   $0006  E5              PUSH HL           ; SP wraps to $FFFF
        //   $0007  76              HALT
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x08];
            p[0x00] = 0x31; p[0x01] = 0x01; p[0x02] = 0x00;
            p[0x03] = 0x21; p[0x04] = 0x50; p[0x05] = 0x00;
            p[0x06] = 0xE5;
            p[0x07] = 0x76;
            return p;
        }
    }
}
