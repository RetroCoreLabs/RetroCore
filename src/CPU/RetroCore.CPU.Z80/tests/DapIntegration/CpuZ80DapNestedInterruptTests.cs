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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 nested-interrupt: NMI fires WHILE a subroutine is already on the call stack.
    /// </summary>
    /// <remarks>
    /// The interleave is: MAIN → CALL SUB → (inside SUB) NMI fires → NMIH runs → RETN back to SUB → RET back to MAIN.
    /// At the deepest point the tracker should hold 2 frames (CALL + NMI); after the returns both pop cleanly. Mirrors
    /// <c>Cpu8080DapNestedInterruptTests</c>; Z80 NMI is the silicon-natural analogue of the 8080's always-on TRAP —
    /// vector $0066, non-maskable.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapNestedInterruptTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void NestedInterrupt_TrackerHoldsBothFrames_BothPopCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Nested interrupt — NMI fires while inside a CALL",
                "MAIN issues CALL SUB. Mid-way through SUB we raise NMI — the interrupt-service path " +
                "pushes a second tracker frame on top of the existing CALL frame. NMIH (vector $0066) " +
                "runs an LD then RETN ($ED $45); then SUB RETs back to MAIN. Both pops must drain " +
                "the tracker to zero — interrupt + regular CALL frames interleave cleanly.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            symbols.Add(0x0066, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = NestedInterruptProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0010] = "SUB",
                    [0x0066] = "NMIH",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Run until PC is inside SUB.
            int safety = 30;
            while (safety-- > 0)
            {
                machine.Z80.ExecuteOne();
                uint pc = machine.Z80.Registers.PC;
                if (pc >= 0x0010 && pc <= 0x0011) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.InRange((uint)0x0010, (uint)0x0011),
                "Must be inside SUB before raising NMI.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "After CALL into SUB the tracker holds one frame.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB (PC = $" + ((uint)machine.Z80.Registers.PC).ToString("X4") + "). "
                + "Tracker depth = " + tracker.Depth + " (the CALL frame).");

            // Fire NMI — service happens at the next instruction boundary.
            machine.Z80.SetNMI();

            // Drive a few steps to cover the NMI dispatch + NMIH's first
            // instruction. Stop once A=$5A so we know NMIH ran.
            int peakDepth = tracker.Depth;
            for (int i = 0; i < 5; i++)
            {
                machine.Z80.ExecuteOne();
                if (tracker.Depth > peakDepth) peakDepth = tracker.Depth;
                if (machine.Z80.Registers.A == 0x5A) break;
            }
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x5A),
                "NMIH must have run — A = $5A.");
            Assert.That(peakDepth, Is.EqualTo(2),
                "NMI must have stacked a second tracker frame on top of the CALL frame (peak = 2).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After NMI fired inside SUB — NMIH ran (A = $5A). Tracker peak depth = " + peakDepth
                + " (CALL + interrupt frames stacked).");

            // Run RETN ($ED $45) — depth drops back to 1.
            machine.Z80.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "RETN must pop the interrupt frame — tracker back to depth 1 (still in SUB).");
            Assert.That(machine.Z80.Registers.PC, Is.InRange((uint)0x0010, (uint)0x0012),
                "After interrupt RETN, PC resumes somewhere inside SUB's body.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After NMIH's RETN — interrupt frame popped. Tracker depth = " + tracker.Depth
                + " (back to the CALL frame in SUB).");

            // Continue until HALT.
            for (int i = 0; i < 10; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After SUB's RET back to MAIN, tracker drains to zero.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After SUB's RET + HALT — tracker fully drained. Nested-interrupt unwind clean.");

            DapTestReporter.EndTest(Fixture,
                "Depth grew 1 → 2 on NMI ✅, NMIH ran (A=$5A) ✅, depth dropped 2 → 1 → 0 cleanly ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }

        // Program:
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010        ; MAIN -> SUB
        //   $0006  76              HALT              ; final landing
        //   $0010  00              NOP               ; SUB body — NMI will arm somewhere here
        //   $0011  00              NOP
        //   $0012  C9              RET               ; SUB returns
        //   $0066  3E 5A           LD   A, $5A       ; NMI handler (Z80 NMI vector)
        //   $0068  ED 45           RETN              ; ED-prefix return-from-NMI
        private static byte[] NestedInterruptProgram()
        {
            byte[] p = new byte[0x6A];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x10] = 0x00;
            p[0x11] = 0x00;
            p[0x12] = 0xC9;
            p[0x66] = 0x3E; p[0x67] = 0x5A;
            p[0x68] = 0xED; p[0x69] = 0x45;
            return p;
        }
    }
}
