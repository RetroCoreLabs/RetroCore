//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// MC68000 supervisor-stack silicon validation. The 68K is big-endian and
    /// pushes the 32-bit return PC onto A7 (SSP) as a longword: high byte at
    /// the lowest address, low byte at the highest. SP decrements by 4 on JSR
    /// (vs the 6809's 2 and the 8080's 2) — this test pins the exact byte
    /// layout silicon produces, which is what every external debugger reader
    /// observes.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapStackMemoryTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Program at $1000:
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L     ; -> SUB, returnPc = $1006
        //   $1006  4E 71               NOP                ; return-landing PC
        //   $1008  60 FE               BRA  *             ; idle
        //   $1010  70 88               MOVEQ #-120, D0
        //   $1012  4E 75               RTS
        private static byte[] StackProbeProgram()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x4E; p[0x07] = 0x71;
            p[0x08] = 0x60; p[0x09] = 0xFE;
            p[0x10] = 0x70; p[0x11] = 0x88;
            p[0x12] = 0x4E; p[0x13] = 0x75;
            return p;
        }

        [Test]
        public void StackMemory_JsrPushesReturnAddress_RtsPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "Stack memory — JSR push / RTS pop validation (big-endian longword)",
                "MC68000 system-stack push order. Three views of the same fact:\n\n" +
                "  (1) Write sequence, in the order the silicon issues bus cycles:\n" +
                "        SP = SP - 4;  memory[SP+0..SP+3] = PC31..PC24, PC23..PC16, PC15..PC8, PC7..PC0\n" +
                "        (high byte first by address, big-endian)\n\n" +
                "  (2) Final memory layout, after the longword write:\n" +
                "        memory[SP + 0] = (PC >> 24) & $FF\n" +
                "        memory[SP + 1] = (PC >> 16) & $FF\n" +
                "        memory[SP + 2] = (PC >>  8) & $FF\n" +
                "        memory[SP + 3] = (PC      ) & $FF\n\n" +
                "  (3) Reconstructed 32-bit return-PC: " +
                "(memory[SP+0]<<24) | (memory[SP+1]<<16) | (memory[SP+2]<<8) | memory[SP+3].\n\n" +
                "Test reads view (2) directly and asserts (3) decodes to the post-JSR " +
                "return-PC ($1006), then confirms RTS restores SP and PC.");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = StackProbeProgram();
            machine.MountProgram(prog);

            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x10u] = "SUB",
            };
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) symbols.Add(kv.Key, kv.Value);
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: (ushort)Origin);

            // Reset-loaded SSP is what the 68K used as A7 — captured before any push.
            uint spBeforeJsr = machine.MC68K.Registers.SSP;
            Assert.That(spBeforeJsr, Is.EqualTo(Generic68KMachine.ResetStackPointer));
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-JSR: tracker holds no frames.");
            DapTestReporter.RecordStep(Fixture, machine,
                "Reset state — A7 (SSP) = $" + spBeforeJsr.ToString("X8") + ", tracker depth = " + tracker.Depth);

            // JSR ($1010).L — 6-byte instruction at $1000, returnPc = $1006.
            machine.MC68K.ExecuteOne();
            uint spAfterJsr = machine.MC68K.Registers.SSP;
            Assert.That(spAfterJsr, Is.EqualTo(spBeforeJsr - 4u),
                "JSR must decrement A7 by 4 (longword push).");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u));

            byte b0 = machine.Bus.ReadMemory(spAfterJsr + 0u);
            byte b1 = machine.Bus.ReadMemory(spAfterJsr + 1u);
            byte b2 = machine.Bus.ReadMemory(spAfterJsr + 2u);
            byte b3 = machine.Bus.ReadMemory(spAfterJsr + 3u);
            uint pushedReturnPc =
                ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
            Assert.That(b0, Is.EqualTo((byte)0x00),
                "PC31..24 at $" + spAfterJsr.ToString("X8") + " (lowest address — 68K is big-endian).");
            Assert.That(b1, Is.EqualTo((byte)0x00),
                "PC23..16 at $" + (spAfterJsr + 1u).ToString("X8") + ".");
            Assert.That(b2, Is.EqualTo((byte)0x10),
                "PC15..8 at $" + (spAfterJsr + 2u).ToString("X8") + ".");
            Assert.That(b3, Is.EqualTo((byte)0x06),
                "PC7..0 at $" + (spAfterJsr + 3u).ToString("X8") + ".");
            Assert.That(pushedReturnPc, Is.EqualTo(Origin + 0x06u),
                "Reconstructed return-PC matches the instruction AFTER the 6-byte JSR.");

            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Inside SUB after JSR: tracker depth = 1, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After JSR ($1010).L — A7 = $" + spAfterJsr.ToString("X8")
                + ", memory[A7..A7+3] = $" + b0.ToString("X2") + " $" + b1.ToString("X2")
                + " $" + b2.ToString("X2") + " $" + b3.ToString("X2")
                + " (BE longword $" + pushedReturnPc.ToString("X8") + "), tracker depth = " + tracker.Depth);

            // MOVEQ inside SUB — SP unchanged.
            machine.MC68K.ExecuteOne();
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(spAfterJsr));

            // RTS — pops longword, SP += 4, PC <- popped value.
            machine.MC68K.ExecuteOne();
            uint spAfterRts = machine.MC68K.Registers.SSP;
            Assert.That(spAfterRts, Is.EqualTo(spBeforeJsr));
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u));

            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After RTS: tracker drains to zero, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After RTS — A7 = $" + spAfterRts.ToString("X8")
                + ", PC = $" + machine.MC68K.Registers.PC.ToString("X8") + ", tracker depth = " + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Tracker + silicon stack agreement: depth 0 -> 1 -> 0 OK, A7 delta JSR = -4 OK, " +
                "pushed = $00 $00 $10 $06 (BE longword $00001006) OK, A7 delta RTS = +4 OK, PC = $1006 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
