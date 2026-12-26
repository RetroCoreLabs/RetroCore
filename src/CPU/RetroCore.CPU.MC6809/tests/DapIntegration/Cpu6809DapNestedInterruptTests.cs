//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Validates that the tracker handles a 6809 SWI that fires WHILE a JSR is
    /// already on the call stack. The interleave is: MAIN → JSR SUB → (inside
    /// SUB) SWI → handler → RTI back to SUB → RTS back to MAIN. At the deepest
    /// point the tracker holds 2 frames (JSR + SWI); both pops drain cleanly.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapNestedInterruptTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Program:
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 10     JSR  $F010 (SUB)
        //   $F007  20 FE        BRA  *               ; idle
        //   $F010  12           NOP                   ; SUB body
        //   $F011  3F           SWI                   ; mid-SUB SWI -> $F100
        //   $F012  39           RTS
        //   $F100  86 5A        LDA  #$5A             ; handler
        //   $F102  3B           RTI
        private static byte[] NestedInterruptProgram()
        {
            byte[] p = new byte[0x103];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xBD; p[0x005] = 0xF0; p[0x006] = 0x10;
            p[0x007] = 0x20; p[0x008] = 0xFE;
            p[0x010] = 0x12;
            p[0x011] = 0x3F;
            p[0x012] = 0x39;
            p[0x100] = 0x86; p[0x101] = 0x5A;
            p[0x102] = 0x3B;
            return p;
        }

        private static void WriteVectorBE(Generic6809Machine m, ushort vectorAddress, ushort handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory((uint)(vectorAddress + 1), (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void NestedInterrupt_TrackerHoldsBothFrames_BothPopCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Nested interrupt — SWI fires while inside a JSR",
                "MAIN JSRs SUB. Mid-way through SUB an SWI fires — the interrupt-service path " +
                "pushes a second tracker frame on top of the existing JSR frame. The handler runs " +
                "and RTIs; then SUB RTSs back to MAIN. Both pops drain the tracker to zero — " +
                "interrupt + regular JSR frames interleave cleanly.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            symbols.Add(0xF100, "SWI_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(NestedInterruptProgram());
            WriteVectorBE(machine, 0xFFFA, 0xF100);
            machine.Cpu.ClearStopMode();

            // Step through LDS + JSR + first NOP inside SUB.
            machine.MC6809.ExecuteOne();   // LDS
            machine.MC6809.ExecuteOne();   // JSR
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010));
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "After JSR into SUB the tracker holds one frame.");

            machine.MC6809.ExecuteOne();   // NOP inside SUB
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF011));

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB about to execute SWI (PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + "). Tracker depth = " + tracker.Depth + " (the JSR frame).");

            // SWI — pushes frame, vectors to $F100.
            machine.MC6809.ExecuteOne();
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF100));
            Assert.That(tracker.Depth, Is.EqualTo(2),
                "SWI must have stacked a second tracker frame on top of the JSR frame.");

            machine.MC6809.ExecuteOne();   // LDA #$5A
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x5A),
                "Handler must have run — A = $5A.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After SWI fired inside SUB — handler ran (A = $5A). Tracker depth = " + tracker.Depth
                + " (JSR + interrupt frames stacked).");

            // RTI — depth drops to 1.
            machine.MC6809.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "RTI must pop the interrupt frame — tracker back to depth 1 (still in SUB).");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF012),
                "After RTI, PC resumes at the instruction after SWI (RTS).");

            // RTS — drains to 0.
            machine.MC6809.ExecuteOne();
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "After SUB's RTS back to MAIN, tracker drains to zero.");
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "PC resumed at MAIN's BRA-self idle.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After RTI + RTS — tracker fully drained. Nested-interrupt unwind clean. PC = $"
                + ((uint)machine.MC6809.Registers.PC).ToString("X4") + ".");

            DapTestReporter.EndTest(Fixture,
                "Depth grew 1 -> 2 on SWI OK, handler ran (A=$5A) OK, depth dropped 2 -> 1 -> 0 cleanly OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
        }
    }
}
