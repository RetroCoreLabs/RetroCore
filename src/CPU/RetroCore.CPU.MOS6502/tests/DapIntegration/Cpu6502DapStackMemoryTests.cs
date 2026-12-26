//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// MOS 6502 silicon-level stack-memory validation. The 6502's JSR/RTS
    /// quirk: JSR pushes PC-1 (high byte first, then low byte at lower
    /// page-1 addresses since S decrements between pushes), and RTS pulls
    /// the two bytes then ADDS 1 to compute the actual resume PC. A naive
    /// implementation that just pushes the return PC and pulls it back
    /// would land one byte short of where execution should resume. This
    /// test pins the PC-1 / +1 dance so neither side of the equation can
    /// drift silently.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapStackMemoryTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Program at $F000:
        //   $F000  20 10 F0        JSR  $F010       ; -> SUB (returnPc = $F003)
        //   $F003  EA              NOP              ; return-landing PC
        //   $F004  4C 04 F0        JMP  $F004       ; idle
        //   $F010  A9 88           LDA  #$88
        //   $F012  60              RTS
        private static byte[] StackProbeProgram()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0xEA;
            p[0x04] = 0x4C; p[0x05] = 0x04; p[0x06] = 0xF0;
            p[0x10] = 0xA9; p[0x11] = 0x88;
            p[0x12] = 0x60;
            return p;
        }

        [Test]
        public void StackMemory_JsrPushesPcMinusOne_RtsAddsOne()
        {
            DapTestReporter.BeginTest(Fixture, "Stack memory — JSR push PC-1 / RTS pop + 1 validation",
                "The 6502 JSR/RTS asymmetry is notorious. Three views, kept explicitly separate " +
                "because confusing them is how 6502 stack bugs land:\n\n" +
                "  (1) **Write sequence**, in the order the silicon issues bus cycles (per the MOS " +
                "datasheet and visual6502 traces):\n" +
                "        cycle A:  memory[$0100 | S] = PCH;  S = S-1   (high byte written FIRST)\n" +
                "        cycle B:  memory[$0100 | S] = PCL;  S = S-1   (low byte written SECOND)\n" +
                "      Note S decrements AFTER each write, so the second write lands one lower than\n" +
                "      the first. The address pushed is the PC of JSR's LAST operand byte (= JSR+2),\n" +
                "      not the next instruction's PC — that's the famous PC-1 quirk.\n\n" +
                "  (2) **Final memory layout**, after both writes, reading addresses upward from S:\n" +
                "        memory[$0100 | (S + 1)] = PCL\n" +
                "        memory[$0100 | (S + 2)] = PCH\n" +
                "      (S now points one BELOW the lowest written byte, so S+1 = PCL slot.)\n\n" +
                "  (3) **Logical pushed address** — `(PCH << 8) | PCL` — equals `JSR + 2`. RTS pulls " +
                "this word and ADDS 1 to compute the resume PC, which lands on the next instruction " +
                "(`JSR + 3`).\n\n" +
                "The test reads view (2) directly, asserts view (3) reconstructs to `$F002`, and " +
                "confirms RTS resumes at `$F003` (= $F002 + 1). The write sequence in (1) is the " +
                "implementation detail; what the debugger and any external reader observe is " +
                "always (2)/(3).");

            Generic6502Machine machine = new Generic6502Machine();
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

            // Pre-JSR state. Post-reset S = $FD (silicon convention).
            byte sBeforeJsr = machine.MOS6502.Registers.SP;
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-JSR: tracker holds no frames.");
            DapTestReporter.RecordStep(Fixture, machine,
                "Pre-JSR — S = $" + sBeforeJsr.ToString("X2") + " (post-reset $FD), tracker depth = " + tracker.Depth);

            // Execute JSR $F010
            machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF010));
            byte sAfterJsr = machine.MOS6502.Registers.SP;
            Assert.That(sAfterJsr, Is.EqualTo((byte)(sBeforeJsr - 2)),
                "JSR must decrement S by 2 (pushed 16-bit address).");

            // The 6502 pushes the address of JSR's LAST byte — i.e. $F002
            // (JSR is at $F000, operand bytes at $F001/$F002). The bytes
            // land in page 1 at $0100 + S+1 (PCL) and $0100 + S+2 (PCH).
            // (6502 stack pushes decrement S AFTER writing; consecutive
            // pushes therefore put the first-written byte at the higher
            // address. JSR writes PCH first, so PCH is at $0100 + S+2 and
            // PCL at $0100 + S+1.)
            byte pushedLow = machine.Bus.ReadMemory((uint)(0x0100 + sAfterJsr + 1));
            byte pushedHigh = machine.Bus.ReadMemory((uint)(0x0100 + sAfterJsr + 2));
            ushort pushedAddress = (ushort)(pushedLow | (pushedHigh << 8));
            Assert.That(pushedLow, Is.EqualTo((byte)0x02),
                "PCL at $0100+S+1 must be $02 (low byte of JSR operand-end PC $F002).");
            Assert.That(pushedHigh, Is.EqualTo((byte)0xF0),
                "PCH at $0100+S+2 must be $F0.");
            Assert.That(pushedAddress, Is.EqualTo((ushort)0xF002),
                "Reconstructed pushed address = $F002 (PC of JSR's LAST byte — silicon-quirk PC-1 pattern).");

            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Inside SUB after JSR: tracker depth = 1, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `JSR $F010` — S = $" + sAfterJsr.ToString("X2")
                + ", memory[$" + (0x0100 + sAfterJsr + 1).ToString("X4") + "..$" + (0x0100 + sAfterJsr + 2).ToString("X4")
                + "] = $" + pushedLow.ToString("X2") + " $" + pushedHigh.ToString("X2")
                + " (pushed = $" + pushedAddress.ToString("X4") + ", which is PC-1 of the return $F003), tracker depth = " + tracker.Depth);

            // LDA #$88 — SP unchanged
            machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.SP, Is.EqualTo(sAfterJsr));

            // RTS — pulls 2 bytes, adds 1, lands at $F003.
            machine.MOS6502.ExecuteOne();
            byte sAfterRts = machine.MOS6502.Registers.SP;
            Assert.That(sAfterRts, Is.EqualTo(sBeforeJsr),
                "RTS must have restored S to pre-JSR value.");
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF003),
                "RTS must resume at $F003 — pulled $F002 + 1 = $F003 (the NOP after the JSR).");

            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After RTS: tracker drains to zero, matches silicon stack.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After `RTS` — S = $" + sAfterRts.ToString("X2")
                + ", PC = $" + machine.MOS6502.Registers.PC.ToString("X4")
                + " (= pulled $F002 + 1 — RTS adds 1 to land on next instruction), tracker depth = " + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Tracker + silicon stack agreement: depth 0 → 1 → 0 ✅, S delta JSR = -2 ✅, pushed = $F002 (PC of JSR's last operand byte) ✅, S delta RTS = +2 ✅, RTS resumes at $F003 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
