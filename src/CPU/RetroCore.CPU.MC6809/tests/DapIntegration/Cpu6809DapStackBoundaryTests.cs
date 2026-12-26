//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Pathological-SP behaviour on the 6809. S is 16-bit so meaningful
    /// boundary cases are: (a) S wraps at $0000 → $FFFE during JSR push;
    /// (b) S pointed into the code area, JSR silently overwrites bytes.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapStackBoundaryTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Test 1: S = $0001 — JSR pushes a 16-bit BE word, decrementing S to
        // $FFFF (PCL goes to $0000) then to $FFFF (PCH goes there). Per
        // CpuMC6809.Interrupts.cs PushInterruptFrame and the 6809 JSR push
        // order: cycle A writes PCL at S-1, cycle B writes PCH at S-2.
        // So with S=$0001: S becomes $0000, mem[$0000]=PCL; then S=$FFFF,
        // mem[$FFFF]=PCH. After JSR: S=$FFFF, mem[$FFFF]=PCH, mem[$0000]=PCL.
        //
        //   $F000  10 CE 00 01  LDS  #$0001     ; S one above wrap
        //   $F004  BD F0 10     JSR  $F010      ; should wrap S, push BE PC=$F007
        //   $F007  20 FE        BRA  *
        //   $F010  86 88        LDA  #$88
        //   $F012  39           RTS              ; pops the wrapped PC -> $F007
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0x00; p[0x03] = 0x01;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x10] = 0x86; p[0x11] = 0x88;
            p[0x12] = 0x39;
            return p;
        }

        [Test]
        public void StackPointer_AtOne_JsrWrapsSilently()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — S=$0001 wraps on JSR push",
                "6809 S is 16-bit. With S=$0001, JSR pushes a 16-bit BE return PC: cycle A decrements " +
                "S to $0000 and writes PCL there; cycle B decrements S to $FFFF and writes PCH there. " +
                "Final S=$FFFF, mem[$FFFF]=PCH=$F0, mem[$0000]=PCL=$07 — silicon-defined wraparound. " +
                "RTS pops them back; PC resumes at $F007.");

            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = WrapAroundProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.MC6809.ExecuteOne();   // LDS #$0001
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0x0001));

            // JSR should wrap S without throwing.
            Assert.DoesNotThrow(() => machine.MC6809.ExecuteOne(),
                "JSR at S=$0001 must wrap to $FFFF without crashing.");
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0xFFFF),
                "S must wrap from $0001 down through $0000 to $FFFF after the 16-bit push.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker registered the JSR regardless of wraparound.");

            // The 6809 push writes PCL first (to S-1=$0000), then PCH (to S-2=$FFFF).
            byte pchAtFfff = machine.Bus.ReadMemory(0xFFFFu);
            byte pclAtZero = machine.Bus.ReadMemory(0x0000u);
            Assert.That(pchAtFfff, Is.EqualTo((byte)0xF0),
                "PCH at $FFFF (wrapped — lower BE address).");
            Assert.That(pclAtZero, Is.EqualTo((byte)0x07),
                "PCL at $0000 (the byte BEFORE wrap, higher BE address).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After JSR at S=$0001 — S=$" + machine.MC6809.Registers.S.ToString("X4")
                + ", mem[$FFFF]=$" + pchAtFfff.ToString("X2") + " (PCH), mem[$0000]=$"
                + pclAtZero.ToString("X2") + " (PCL). Silicon wraparound clean.");

            // LDA + RTS — RTS pulls the wrapped return PC.
            machine.MC6809.ExecuteOne();   // LDA
            machine.MC6809.ExecuteOne();   // RTS
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "RTS resumed at $F007 — the wrapped bytes round-tripped cleanly.");
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0x0001),
                "RTS restored S to $0001.");

            DapTestReporter.EndTest(Fixture,
                "S=$0001 JSR wrapped to $FFFF OK, mem[$FFFF/$0000] = $F0/$07 OK, RTS pulled wrapped PC OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Test 2: S into the code area. JSR pushes the 2-byte return PC over
        // code memory; the silicon doesn't notice (no ROM enforcement) and
        // RTS still works because the popped bytes are byte-exact what was
        // pushed.
        //
        //   $F000  10 CE F0 30  LDS  #$F030     ; S points into code/pad area
        //   $F004  BD F0 50     JSR  $F050      ; pushes $F007 at $F02E..$F02F
        //   $F007  20 FE        BRA  *
        //   $F050  86 AA        LDA  #$AA       ; SUB
        //   $F052  39           RTS
        private static byte[] StackIntoCodeProgram()
        {
            byte[] p = new byte[0x54];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xF0; p[0x03] = 0x30;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x50;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x50] = 0x86; p[0x51] = 0xAA;
            p[0x52] = 0x39;
            return p;
        }

        [Test]
        public void StackPointerIntoCodeArea_JsrSilentlyOverwrites_NoFault()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — S set into the code area, JSR overwrites silently",
                "6809 has no ROM enforcement on the flat-RAM harness. After LDS #$F030 the system " +
                "stack points into the program region. JSR $F050 decrements S by 2 (S becomes $F02E) " +
                "and writes the 2-byte BE return PC ($F007) at $F02E..$F02F — silently overwriting " +
                "pad bytes. RTS pops the same bytes and resumes at $F007 cleanly.");

            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = StackIntoCodeProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF050, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.MC6809.ExecuteOne();                  // LDS
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0xF030));

            machine.MC6809.ExecuteOne();                  // JSR
            ushort spAfter = machine.MC6809.Registers.S;
            Assert.That(spAfter, Is.EqualTo((ushort)0xF02E),
                "S after JSR 16-bit push = $F030 - 2 = $F02E.");
            Assert.That(tracker.Depth, Is.EqualTo(1));

            // Verify BE return PC at $F02E..$F02F.
            byte b0 = machine.Bus.ReadMemory(spAfter);
            byte b1 = machine.Bus.ReadMemory((uint)(spAfter + 1));
            ushort reconstructed = (ushort)((b0 << 8) | b1);
            Assert.That(reconstructed, Is.EqualTo((ushort)0xF007),
                "Pushed return PC ($F007) is byte-exact at the new S — even though the bytes overwrote code.");

            // LDA + RTS.
            machine.MC6809.ExecuteOne();                  // LDA
            machine.MC6809.ExecuteOne();                  // RTS
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "RTS resumed at $F007 — the pushed bytes round-tripped through the overwrite.");
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xAA));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After JSR+RTS with S=$F030 into code area — silently overwrote $F02E..$F02F. "
                + "Final S = $" + machine.MC6809.Registers.S.ToString("X4")
                + ", PC = $" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + ", A = $" + machine.MC6809.Registers.A.ToString("X2")
                + ", tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Stack-into-code silent overwrite OK, no fault OK, RTS round-tripped OK, tracker consistent OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
