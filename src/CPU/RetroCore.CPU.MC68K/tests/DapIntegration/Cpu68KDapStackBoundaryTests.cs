//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Pathological-SP behaviour on 68K. Unlike the 8080's 16-bit SP this is
    /// 32-bit so wrap-around at $00000000 isn't typical; the meaningful
    /// boundary cases are:
    /// <list type="bullet">
    /// <item><description><b>SP into code area</b> — JSR silently overwrites bytes in the code region; tracker tracks it via OnCall and silicon doesn't notice the overwrite (no ROM enforcement on the flat-RAM harness).</description></item>
    /// <item><description><b>SP at vector table</b> — JSR pushes into the low 1 KB vector area, corrupting unused vectors. Pins that the debugger handles this without faulting.</description></item>
    /// </list>
    /// The address-error case (odd SP) is covered indirectly by the bus-error
    /// machinery already exercised in `Cpu68KDapTrapEntryTests`.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapStackBoundaryTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Test 1: SP pointed into the code area. JSR pushes the 4-byte return
        // PC over code memory; the silicon doesn't notice (no ROM enforcement)
        // and RTS still works because the popped bytes are byte-exact what
        // was pushed.
        //
        //   $1000  4E 7A 08 00          MOVEC USP, A0?      ; no — use LEA to set A7
        // Actually 68K can't easily MOVE.L to A7 mid-program in supervisor
        // mode without privilege concerns. Use LEA absolute.long, A7:
        //   $1000  4F F9 00 00 10 30   LEA  ($1030).L, A7   ; SSP = $1030 (points into pad area)
        //   $1006  4E B9 00 00 10 50   JSR  ($1050).L       ; pushes long at $102C..$102F (over code/pad)
        //   $100C  60 FE               BRA  *               ; return-landing idle
        //   $1030  ... pad ...
        //   $1050  70 AA               MOVEQ #-86, D0        ; SUB
        //   $1052  4E 75               RTS                   ; pops $100C from $102C..$102F
        private static byte[] StackIntoCodeProgram()
        {
            byte[] p = new byte[0x54];
            // LEA ($1030).L, A7  (4F F9 + 32-bit addr)
            p[0x00] = 0x4F; p[0x01] = 0xF9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x30;
            // JSR ($1050).L
            p[0x06] = 0x4E; p[0x07] = 0xB9; p[0x08] = 0x00; p[0x09] = 0x00; p[0x0A] = 0x10; p[0x0B] = 0x50;
            // BRA *
            p[0x0C] = 0x60; p[0x0D] = 0xFE;
            // pad $100E..$104F is all zeroes (NOPs interpreted as ORI.B #0, D0 or similar)
            // SUB @ $1050
            p[0x50] = 0x70; p[0x51] = 0xAA;
            p[0x52] = 0x4E; p[0x53] = 0x75;
            return p;
        }

        [Test]
        public void StackPointerIntoCodeArea_JsrSilentlyOverwrites_NoFault()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — SP set into the code area, JSR overwrites silently",
                "MC68000 has no ROM enforcement on the flat-RAM harness. After LEA ($1030).L, A7 the " +
                "supervisor stack points into the program region. JSR ($1050).L decrements A7 by 4 " +
                "(SP becomes $0000102C) and writes the 4-byte big-endian return PC ($0000100C) at " +
                "$102C..$102F — silently overwriting the pad bytes. RTS pops the same bytes and " +
                "resumes at $100C cleanly. This pins: silicon doesn't notice, tracker is event-driven " +
                "(not SP-aware) so depth stays consistent, debugger continues to operate.");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = StackIntoCodeProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x50u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.MC68K.ExecuteOneSafe();                          // LEA ($1030).L, A7
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(Origin + 0x30u),
                "LEA must have set A7 (SSP) to $1030.");

            machine.MC68K.ExecuteOneSafe();                          // JSR ($1050).L
            uint spAfter = machine.MC68K.Registers.SSP;
            Assert.That(spAfter, Is.EqualTo(Origin + 0x2Cu),
                "SP after JSR longword push = $1030 - 4 = $102C.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker is event-driven — JSR registers regardless of where SP lives.");

            // Verify the 4-byte big-endian longword landed at $102C..$102F.
            byte b0 = machine.Bus.ReadMemory(spAfter + 0u);
            byte b1 = machine.Bus.ReadMemory(spAfter + 1u);
            byte b2 = machine.Bus.ReadMemory(spAfter + 2u);
            byte b3 = machine.Bus.ReadMemory(spAfter + 3u);
            uint reconstructed = ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
            Assert.That(reconstructed, Is.EqualTo(Origin + 0x0Cu),
                "Pushed return PC ($100C) is byte-exact at the new SP — even though the bytes overwrote code.");

            // MOVEQ + RTS — RTS pops the same bytes and lands cleanly at $100C.
            machine.MC68K.ExecuteOneSafe();                          // MOVEQ
            machine.MC68K.ExecuteOneSafe();                          // RTS
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x0Cu),
                "RTS resumed at $100C — the pushed bytes round-tripped cleanly through the overwrite.");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFAAu),
                "MOVEQ #-86 sign-extends $AA byte to D0 = $FFFFFFAA.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTS drained the tracker frame.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After JSR+RTS with SP=$1030 into code area — silently overwrote $102C..$102F. "
                + "Final A7 = $" + machine.MC68K.Registers.SSP.ToString("X8")
                + ", PC = $" + machine.MC68K.Registers.PC.ToString("X8")
                + ", D0 = $" + machine.MC68K.Registers.D0.ToString("X8")
                + ", tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Stack-into-code silent overwrite OK, no fault OK, RTS round-tripped OK, tracker consistent OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Test 2: SP set into the unused vector table area ($300, say —
        // user-interrupt vector 64+). JSR pushes over those vector slots.
        //   $1000  4F F9 00 00 03 04   LEA  ($0304).L, A7   ; SSP into user-vector area
        //   $1006  4E B9 00 00 10 50   JSR  ($1050).L
        //   $100C  60 FE               BRA  *
        //   $1050  4E 75               RTS
        private static byte[] StackIntoVectorAreaProgram()
        {
            byte[] p = new byte[0x52];
            p[0x00] = 0x4F; p[0x01] = 0xF9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x03; p[0x05] = 0x04;
            p[0x06] = 0x4E; p[0x07] = 0xB9; p[0x08] = 0x00; p[0x09] = 0x00; p[0x0A] = 0x10; p[0x0B] = 0x50;
            p[0x0C] = 0x60; p[0x0D] = 0xFE;
            p[0x50] = 0x4E; p[0x51] = 0x75;
            return p;
        }

        [Test]
        public void StackPointerIntoVectorTable_OverwritesVectorWithoutFault()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — SP set into the vector table",
                "After LEA ($0304).L, A7 the supervisor stack points into the user-interrupt vector " +
                "region of the table ($300+). JSR pushes the 4-byte return PC over vector slot $0300 " +
                "(user vector 64 in big-endian layout). No fault, no detection — this matches silicon " +
                "(the 68K has no concept of 'protected vector table' in user mode without an MMU). " +
                "Real-world: boot loaders sometimes use the vector area as scratch space before the " +
                "OS is loaded.");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = StackIntoVectorAreaProgram();
            machine.MountProgram(prog);
            machine.Cpu.ClearStopMode();

            machine.MC68K.ExecuteOneSafe();   // LEA
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(0x00000304u));

            machine.MC68K.ExecuteOneSafe();   // JSR — pushes $100C at $0300..$0303
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(0x00000300u));
            byte b0 = machine.Bus.ReadMemory(0x0300u);
            byte b1 = machine.Bus.ReadMemory(0x0301u);
            byte b2 = machine.Bus.ReadMemory(0x0302u);
            byte b3 = machine.Bus.ReadMemory(0x0303u);
            uint slot = ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
            Assert.That(slot, Is.EqualTo(Origin + 0x0Cu),
                "Vector slot at $0300 now holds the pushed return PC — silently overwritten.");

            machine.MC68K.ExecuteOneSafe();   // RTS
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x0Cu));
            Assert.That(machine.MC68K.Registers.SSP, Is.EqualTo(0x00000304u),
                "RTS restored A7 to $0304.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After JSR+RTS with SP in vector table — vector $0300 = $" + slot.ToString("X8")
                + " (overwritten silently). No fault. Final A7 = $"
                + machine.MC68K.Registers.SSP.ToString("X8") + ".");
            DapTestReporter.EndTest(Fixture,
                "SP into vector table OK, JSR overwrites vector silently OK, RTS recovers cleanly OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
