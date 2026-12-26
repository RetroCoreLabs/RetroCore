//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the tracker handles interrupts that fire WHILE a
    /// subroutine is already on the call stack. The interleave is:
    /// MAIN → CALL SUB → (inside SUB) TRAP fires → TRAPH runs → RET back to SUB → RET back to MAIN.
    /// At the deepest point the tracker should hold 2 frames (CALL + TRAP);
    /// after the RTs both pop cleanly.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapNestedInterruptTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Program:
        //   $0000  31 FF FF        LXI SP, $FFFF
        //   $0003  FB              EI
        //   $0004  CD 10 00        CALL $0010        ; MAIN -> SUB
        //   $0007  76              HLT               ; final landing
        //   $0010  00              NOP               ; SUB body — TRAP will arm somewhere here
        //   $0011  00              NOP
        //   $0012  C9              RET               ; SUB returns
        //   $0024  3E 5A           MVI A, $5A        ; TRAPH
        //   $0026  C9              RET
        private static byte[] NestedInterruptProgram()
        {
            byte[] p = new byte[0x28];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xFB;
            p[0x04] = 0xCD; p[0x05] = 0x10; p[0x06] = 0x00;
            p[0x07] = 0x76;
            p[0x10] = 0x00;
            p[0x11] = 0x00;
            p[0x12] = 0xC9;
            p[0x24] = 0x3E; p[0x25] = 0x5A;
            p[0x26] = 0xC9;
            return p;
        }

        [Test]
        public void NestedInterrupt_TrackerHoldsBothFrames_BothPopCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Nested interrupt — TRAP fires while inside a CALL",
                "MAIN issues CALL SUB. Mid-way through SUB we raise TRAP — the interrupt-service path " +
                "pushes a second tracker frame on top of the existing CALL frame. TRAPH runs + RETs; " +
                "then SUB RETs back to MAIN. Both pops must drain the tracker to zero — interrupt + " +
                "regular CALL frames interleave cleanly.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            symbols.Add(0x0024, "TRAPH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NestedInterruptProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "SUB",
                    [0x0024] = "TRAPH",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Run until PC is inside SUB (PC = $0010 or $0011).
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Intel8080.ExecuteOne();
                uint pc = machine.Intel8080.Registers.PC;
                if (pc >= 0x0010 && pc <= 0x0011) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.InRange((uint)0x0010, (uint)0x0011),
                "Must be inside SUB before raising TRAP.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "After CALL into SUB the tracker holds one frame.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB (PC = $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4") + "). "
                + "Tracker depth = " + tracker.Depth + " (the CALL frame).");

            // Fire TRAP — interrupt entry happens at the next instruction
            // boundary. The 8080's ExecuteOne batches the interrupt-service
            // with the first instruction of the handler.
            machine.Intel8080.SetInterruptPending(Intel8080Registers.InterruptPin.TRAP);
            machine.Intel8080.ExecuteOne();
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x5A),
                "TRAPH must have run — A = $5A.");
            Assert.That(tracker.Depth, Is.EqualTo(2),
                "TRAP must have stacked a second tracker frame on top of the CALL frame.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After TRAP fired inside SUB — TRAPH ran (A = $5A). Tracker depth = " + tracker.Depth
                + " (CALL + interrupt frames stacked).");

            // Run TRAPH's RET — depth drops to 1.
            machine.Intel8080.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "TRAPH's RET must pop the interrupt frame — tracker back to depth 1 (still in SUB).");
            // PC after the RET resumes whatever SUB instruction was interrupted.
            // Depending on which NOP had run before the TRAP fired, PC lands at
            // $0010, $0011, or $0012 — all valid spots inside the SUB body.
            Assert.That(machine.Intel8080.Registers.PC, Is.InRange((uint)0x0010, (uint)0x0012),
                "After interrupt RET, PC resumes somewhere inside SUB's body.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After TRAPH's RET — interrupt frame popped. Tracker depth = " + tracker.Depth
                + " (back to the CALL frame in SUB).");

            // Continue until HLT.
            for (int i = 0; i < 10; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After SUB's RET back to MAIN, tracker drains to zero.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After SUB's RET + HLT — tracker fully drained. Nested-interrupt unwind clean.");

            DapTestReporter.EndTest(Fixture,
                "Depth grew 1 → 2 on TRAP ✅, TRAPH ran (A=$5A) ✅, depth dropped 2 → 1 → 0 cleanly ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }
    }
}
