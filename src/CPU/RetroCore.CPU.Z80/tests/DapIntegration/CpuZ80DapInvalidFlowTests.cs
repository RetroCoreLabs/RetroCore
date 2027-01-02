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
    /// Pins Z80 debugger robustness against unbalanced control flow —
    /// RET-without-CALL via a manually pushed fake return address. Mirrors
    /// <c>Cpu8080DapInvalidFlowTests</c>; Z80 PUSH HL / RET are byte-compatible
    /// so the same byte pattern works.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapInvalidFlowTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void RetWithoutCall_TrackerDriftsGracefully_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "RET-without-CALL — tracker must not crash on unbalanced flow",
                "The guest manually sets SP, pushes a fake return address via PUSH HL, then issues RET " +
                "without a matching CALL. Real firmware (jump tables, dispatch trampolines, custom " +
                "return-via-jump idioms) produces unbalanced stacks. The tracker must handle OnReturn " +
                "on an empty stack without throwing — clean drift, never a crash.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0050, "HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RetWithoutCallProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0050] = "HANDLER",
                });

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            for (int i = 0; i < 30; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x7E),
                "HANDLER at $0050 must have run — proves the RET-without-CALL transferred control.");
            Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                "Tracker depth must be non-negative — OnReturn on empty stack must clamp, not underflow.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HALT inside HANDLER — RET-without-CALL transferred control to $0050 successfully. "
                + "Tracker depth = " + tracker.Depth + " (unbalanced flow tolerated; no crash).");

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True,
                "DAP stackTrace must succeed even after unbalanced control flow.");
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.GreaterThanOrEqualTo(1),
                "DAP must return at least the current frame, never zero or negative.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "RET-without-CALL completed safely ✅, A=$7E (handler ran) ✅, tracker non-negative ✅, DAP stackTrace returned a valid response ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        // RET-without-CALL: prepare a fake return address on the stack, then
        // RET without a matching CALL.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  21 50 00        LD   HL, $0050
        //   $0006  E5              PUSH HL              ; push $0050 onto stack (SP=$FFFD)
        //   $0007  C9              RET                  ; pop $0050, PC = $0050
        //   $0050  3E 7E           LD   A, $7E
        //   $0052  76              HALT
        private static byte[] RetWithoutCallProgram()
        {
            byte[] p = new byte[0x54];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0x21; p[0x04] = 0x50; p[0x05] = 0x00;
            p[0x06] = 0xE5;
            p[0x07] = 0xC9;
            p[0x50] = 0x3E; p[0x51] = 0x7E;
            p[0x52] = 0x76;
            return p;
        }
    }
}
