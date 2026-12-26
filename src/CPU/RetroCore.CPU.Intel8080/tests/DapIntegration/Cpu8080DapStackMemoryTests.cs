//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the Intel 8080's actual stack memory matches what the
    /// call-stack tracker says. Without this layer, a CPU whose tracker
    /// bookkeeping is correct but whose silicon-level stack handling is
    /// broken would still pass every other DAP test.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapStackMemoryTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Tight program: init SP, CALL into a subroutine that ends with RET,
        // followed by a NOP we'll use as the natural landing site.
        //   $0000  31 FF FF        LXI SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  00              NOP   (return-landing PC)
        //   $0007  76              HLT
        //   $0010  3E 42           MVI A, $42
        //   $0012  C9              RET
        private static byte[] StackProbeProgram()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x00;
            p[0x07] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x42;
            p[0x12] = 0xC9;
            return p;
        }

        [Test]
        public void StackMemory_CallPushesReturnAddress_RetPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "Stack memory — CALL push / RET pop validation",
                "Beyond the tracker bookkeeping (which OnCall/OnReturn alone can satisfy without a " +
                "working stack), this test reads the actual silicon stack: SP value before and after " +
                "CALL, the two return-address bytes pushed at the new SP (little-endian PCL/PCH), " +
                "and SP after RET. A broken stack-push or wrong-endianness implementation that " +
                "compensates with a wrong-endianness pop would still satisfy the tracker but fails here.");

            Generic8080Machine machine = new Generic8080Machine();
            byte[] prog = StackProbeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            // Attach a tracker so we can assert depth in lockstep with the
            // silicon-stack assertions. Validating BOTH together proves the
            // tracker and the actual stack agree — neither one alone is
            // enough (per ChatGPT's round-3 critique).
            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0x0000] = "MAIN",
                [0x0010] = "SUB",
            };
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) symbols.Add(kv.Key, kv.Value);
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordProgram(Fixture, prog, syms);

            // Step LXI SP. After this, SP = $FFFF.
            machine.Intel8080.ExecuteOne();
            ushort spBeforeCall = machine.Intel8080.Registers.State.SP;
            Assert.That(spBeforeCall, Is.EqualTo((ushort)0xFFFF),
                "LXI SP must have initialised SP to $FFFF.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Pre-CALL: no frames on tracker.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `LXI SP, $FFFF` — SP = $" + spBeforeCall.ToString("X4") + ", tracker depth = " + tracker.Depth);

            // Step CALL. After this, PC = $0010 (inside SUB), SP decremented by 2.
            machine.Intel8080.ExecuteOne();
            ushort spAfterCall = machine.Intel8080.Registers.State.SP;
            Assert.That(spAfterCall, Is.EqualTo((ushort)0xFFFD),
                "CALL must have decremented SP by 2 (pushed 16-bit return address).");
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0010));

            // Read the two pushed bytes. The 8080 is little-endian: PCL at
            // lower address (SP), PCH at higher (SP+1). The pushed value is
            // the return PC = $0006 (next instruction after the 3-byte CALL).
            byte pushedLow = machine.Ram.Memory[spAfterCall];
            byte pushedHigh = machine.Ram.Memory[spAfterCall + 1];
            ushort pushedReturnPc = (ushort)(pushedLow | (pushedHigh << 8));
            Assert.That(pushedLow, Is.EqualTo((byte)0x06),
                "Pushed low byte at $" + spAfterCall.ToString("X4") + " must be $06 (PCL of return-PC $0006).");
            Assert.That(pushedHigh, Is.EqualTo((byte)0x00),
                "Pushed high byte at $" + (spAfterCall + 1).ToString("X4") + " must be $00 (PCH of return-PC).");
            Assert.That(pushedReturnPc, Is.EqualTo((ushort)0x0006),
                "Reconstructed return-PC must equal the instruction AFTER the CALL.");

            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Inside SUB after CALL: tracker must hold one frame — matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `CALL $0010` — SP = $" + spAfterCall.ToString("X4")
                + ", memory[$" + spAfterCall.ToString("X4") + "..$" + (spAfterCall + 1).ToString("X4")
                + "] = $" + pushedLow.ToString("X2") + " $" + pushedHigh.ToString("X2")
                + " (little-endian return-PC $" + pushedReturnPc.ToString("X4") + "), tracker depth = " + tracker.Depth);

            // Step MVI inside SUB. SP unchanged.
            machine.Intel8080.ExecuteOne();
            Assert.That(machine.Intel8080.Registers.State.SP, Is.EqualTo(spAfterCall),
                "MVI must not touch the stack.");

            // Step RET. PC restored to $0006, SP back to $FFFF.
            machine.Intel8080.ExecuteOne();
            ushort spAfterRet = machine.Intel8080.Registers.State.SP;
            Assert.That(spAfterRet, Is.EqualTo(spBeforeCall),
                "RET must have restored SP to its pre-CALL value.");
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0006),
                "RET must have popped the return PC into PC.");

            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After RET: tracker must drain to zero — matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `RET` — SP = $" + spAfterRet.ToString("X4")
                + ", PC = $" + machine.Intel8080.Registers.PC.ToString("X4")
                + " (return landed exactly at the instruction after the CALL), tracker depth = " + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Tracker + silicon stack agreement: depth 0 → 1 → 0 in lockstep ✅, SP delta CALL = -2 ✅, pushed bytes = $06 $00 (LE return-PC $0006) ✅, SP delta RET = +2 ✅, PC = $0006 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
