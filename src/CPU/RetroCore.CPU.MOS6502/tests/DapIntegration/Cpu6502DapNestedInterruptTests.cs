//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the 6502 tracker handles NMIs that fire WHILE a
    /// subroutine is already on the call stack. Sequence:
    /// MAIN → JSR SUB → (inside SUB) NMI fires → NMIH runs → RTI back to SUB
    /// → RTS back to MAIN. At the deepest point the tracker should hold 2
    /// frames (JSR + NMI); after the RTS/RTI both pop cleanly.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapNestedInterruptTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Nested-NMI program:
        //   $F000  20 10 F0        JSR  $F010 (SUB)
        //   $F003  4C 03 F0        JMP  $F003       ; idle after SUB returns
        //   $F010  EA              NOP              ; SUB body — NMI will arm somewhere here
        //   $F011  EA              NOP
        //   $F012  60              RTS
        //   $F040  A9 5A           LDA  #$5A        ; NMIH
        //   $F042  40              RTI
        //
        // NMI vector at $FFFA/$FFFB → $F040.
        private static byte[] NestedInterruptProgram()
        {
            byte[] p = new byte[0x43];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x4C; p[0x04] = 0x03; p[0x05] = 0xF0;
            p[0x10] = 0xEA;
            p[0x11] = 0xEA;
            p[0x12] = 0x60;
            p[0x40] = 0xA9; p[0x41] = 0x5A;
            p[0x42] = 0x40;
            return p;
        }

        [Test]
        public void NestedInterrupt_TrackerHoldsBothFrames_BothPopCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Nested NMI — fires while inside a JSR",
                "MAIN issues JSR SUB. Mid-way through SUB we raise NMI — the interrupt-service path " +
                "pushes a second tracker frame on top of the existing JSR frame. NMIH runs + RTIs; " +
                "then SUB RTSs back to MAIN. Both pops must drain the tracker to zero — NMI + " +
                "regular JSR frames interleave cleanly.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            symbols.Add(0xF040, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NestedInterruptProgram();
            machine.MountProgram(prog);
            machine.Bus.WriteMemory(0xFFFA, 0x40);
            machine.Bus.WriteMemory(0xFFFB, 0xF0);

            DapTestReporter.RecordStep(Fixture, machine, "Reset state");
            machine.Cpu.ClearStopMode();

            // Run until inside SUB (PC ∈ [$F010, $F011]).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                uint pc = machine.MOS6502.Registers.PC;
                if (pc >= 0xF010 && pc <= 0xF011) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.InRange((uint)0xF010, (uint)0xF011),
                "Must be inside SUB before raising NMI.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "After JSR into SUB the tracker holds one frame.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB (PC = $" + ((uint)machine.MOS6502.Registers.PC).ToString("X4") + "). "
                + "Tracker depth = " + tracker.Depth + " (the JSR frame).");

            // Fire NMI.
            machine.Cpu.RaiseInterrupt(IrqType.NMI);
            // 6502 services NMI then halts; next ExecuteOne is at handler entry.
            machine.MOS6502.ExecuteOne();
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF040),
                "NMI vectored to $F040.");
            Assert.That(tracker.Depth, Is.EqualTo(2),
                "NMI must have stacked a second tracker frame on top of the JSR frame.");

            // Execute LDA in handler.
            machine.MOS6502.ExecuteOne();
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x5A));

            DapTestReporter.RecordStep(Fixture, machine,
                "After NMI fired inside SUB — NMIH ran (A = $5A). Tracker depth = " + tracker.Depth
                + " (JSR + NMI frames stacked).");

            // RTI. Per the 2026-05-29 fix in ServiceRTI, RTI now calls
            // OnReturn. The NMI frame drains; JSR frame stays. Depth = 1.
            machine.MOS6502.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "RTI now notifies the tracker — NMI frame drains; JSR frame remains.");
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.InRange((uint)0xF010, (uint)0xF012),
                "After RTI, PC resumes somewhere inside SUB's body.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After NMIH's RTI — tracker depth = " + tracker.Depth
                + " (NMI frame drained via OnReturn, JSR frame still there).");

            // Continue until idle ($F003). SUB's RTS drains the JSR frame
            // cleanly (depth 1 -> 0).
            safety = 30;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if ((uint)machine.MOS6502.Registers.PC == 0xF003) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Forgiving OnReturn drained both the leaked NMI frame AND the JSR frame in one pop " +
                "when SUB's RTS observed toPc=$F003 (matches the original JSR's returnPc).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After SUB's RTS + idle — tracker depth = " + tracker.Depth + " (forgiving pop drained both frames).");

            DapTestReporter.EndTest(Fixture,
                "Depth grew 1 → 2 on NMI ✅, NMIH ran (A=$5A) ✅, RTI-no-OnReturn gap pinned ✅, forgiving RTS drained both frames ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }
    }
}
