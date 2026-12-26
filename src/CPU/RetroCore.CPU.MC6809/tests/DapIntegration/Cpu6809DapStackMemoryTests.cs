//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// MC6809 system-stack silicon validation. The 6809 is big-endian and
    /// pushes the return PC onto the system stack S as a 16-bit word with
    /// PCH at the lower address and PCL at the higher (S-1 = PCH, S = PCL
    /// after a push). The unique pattern compared to the 8080/Z80
    /// little-endian conventions is exactly what this test pins.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapStackMemoryTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Program at $F000:
        //   $F000  10 CE FF 00     LDS  #$FF00       ; init system stack
        //   $F004  BD F0 10        JSR  $F010        ; -> SUB (returnPc = $F007)
        //   $F007  12              NOP               ; return-landing PC
        //   $F008  20 FE           BRA  *            ; idle
        //   $F010  86 88           LDA  #$88
        //   $F012  39              RTS
        private static byte[] StackProbeProgram()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x12;                                  // NOP
            p[0x08] = 0x20; p[0x09] = 0xFE;                  // BRA *
            p[0x10] = 0x86; p[0x11] = 0x88;
            p[0x12] = 0x39;
            return p;
        }

        [Test]
        public void StackMemory_JsrPushesReturnAddress_RtsPopsIt()
        {
            DapTestReporter.BeginTest(Fixture, "Stack memory — JSR push / RTS pop validation (big-endian)",
                "MC6809 system-stack push order — per the Motorola 6809E datasheet plus " +
                "`MC6809Instructionset.Helpers.cs:123-129`. Three views of the same fact, kept " +
                "explicitly separate because confusing them is how endianness bugs land:\n\n" +
                "  (1) **Write sequence**, in the order the silicon issues bus cycles:\n" +
                "        cycle A:  S = S-1;  memory[S] = PCL  (low byte written FIRST, to the higher address)\n" +
                "        cycle B:  S = S-1;  memory[S] = PCH  (high byte written SECOND, to the lower address)\n\n" +
                "  (2) **Final memory layout**, after both writes, reading addresses upward from S:\n" +
                "        memory[S    ] = PCH\n" +
                "        memory[S + 1] = PCL\n\n" +
                "  (3) **Logical reconstructed word** — `(memory[S] << 8) | memory[S+1]` — which is\n" +
                "        the 16-bit return-PC stored big-endian.\n\n" +
                "The test reads view (2) directly and asserts view (3) decodes to the post-JSR " +
                "return-PC, then confirms RTS restores S and PC. The write sequence in (1) is the " +
                "implementation detail; what the debugger and any external reader observe is " +
                "always (2)/(3).");

            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = StackProbeProgram();
            machine.MountProgram(prog);

            Dictionary<uint, string> syms = new Dictionary<uint, string>
            {
                [0xF000] = "MAIN",
                [0xF010] = "SUB",
            };
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            foreach (KeyValuePair<uint, string> kv in syms) symbols.Add(kv.Key, kv.Value);
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordProgram(Fixture, prog, syms, origin: 0xF000);

            // LDS #$FF00 — sets system stack S = $FF00
            machine.MC6809.ExecuteOne();
            ushort sBeforeJsr = machine.MC6809.Registers.S;
            Assert.That(sBeforeJsr, Is.EqualTo((ushort)0xFF00));
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-JSR: tracker holds no frames.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `LDS #$FF00` — S = $" + sBeforeJsr.ToString("X4") + ", tracker depth = " + tracker.Depth);

            // JSR $F010
            machine.MC6809.ExecuteOne();
            ushort sAfterJsr = machine.MC6809.Registers.S;
            Assert.That(sAfterJsr, Is.EqualTo((ushort)(sBeforeJsr - 2)),
                "JSR must decrement S by 2.");
            Assert.That(machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010));

            // 6809 big-endian: PCH at the lower address (S), PCL at S+1.
            // Return PC = $F007 — so memory[S]=$F0, memory[S+1]=$07.
            byte pushedHigh = machine.Bus.ReadMemory(sAfterJsr);
            byte pushedLow = machine.Bus.ReadMemory((uint)(sAfterJsr + 1));
            ushort pushedReturnPc = (ushort)((pushedHigh << 8) | pushedLow);
            Assert.That(pushedHigh, Is.EqualTo((byte)0xF0),
                "PCH at $" + sAfterJsr.ToString("X4") + " (lower address — 6809 is big-endian).");
            Assert.That(pushedLow, Is.EqualTo((byte)0x07),
                "PCL at $" + (sAfterJsr + 1).ToString("X4") + ".");
            Assert.That(pushedReturnPc, Is.EqualTo((ushort)0xF007),
                "Reconstructed return-PC matches the instruction AFTER the 3-byte JSR.");

            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Inside SUB after JSR: tracker depth = 1, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `JSR $F010` — S = $" + sAfterJsr.ToString("X4")
                + ", memory[$" + sAfterJsr.ToString("X4") + "..$" + (sAfterJsr + 1).ToString("X4")
                + "] = $" + pushedHigh.ToString("X2") + " $" + pushedLow.ToString("X2")
                + " (big-endian return-PC $" + pushedReturnPc.ToString("X4") + "), tracker depth = " + tracker.Depth);

            // LDA #$88 inside SUB — S unchanged
            machine.MC6809.ExecuteOne();
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo(sAfterJsr));

            // RTS
            machine.MC6809.ExecuteOne();
            ushort sAfterRts = machine.MC6809.Registers.S;
            Assert.That(sAfterRts, Is.EqualTo(sBeforeJsr));
            Assert.That(machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007));

            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After RTS: tracker drains to zero, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `RTS` — S = $" + sAfterRts.ToString("X4")
                + ", PC = $" + machine.MC6809.Registers.PC.ToString("X4") + ", tracker depth = " + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Tracker + silicon stack agreement: depth 0 → 1 → 0 ✅, S delta JSR = -2 ✅, pushed = $F0 $07 (BE return-PC $F007) ✅, S delta RTS = +2 ✅, PC = $F007 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
