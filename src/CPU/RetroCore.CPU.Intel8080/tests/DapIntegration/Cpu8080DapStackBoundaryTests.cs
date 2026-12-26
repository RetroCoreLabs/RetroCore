//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Pathological-SP behaviour: stack-pointer wraparound, and SP pointing
    /// into the program region so a CALL silently overwrites code. The 8080
    /// has no alignment constraints, no ROM enforcement, and no MMU — so
    /// these are the *only* hostile-SP cases that exist on this CPU. The
    /// equivalent tests on banked CPUs (6809 DP, 68K supervisor stack,
    /// ND-100 protected pages) will pin the additional invariants when
    /// those ports add their own boundary fixtures.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapStackBoundaryTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Wraparound test:
        //   $0000  31 01 00        LXI  SP, $0001       ; SP at low end of memory
        //   $0003  CD 10 00        CALL $0010           ; push decrements SP twice
        //                                               ;   SP $0001 → $0000 (write PCH at $0000)
        //                                               ;   SP $0000 → $FFFF (write PCL at $FFFF) — WRAP
        //   $0006  76              HLT
        //   $0010  76              HLT
        //
        // The 8080's SP is a 16-bit register; arithmetic is mod 65536. CALL
        // pushes PCH at SP-1, then PCL at SP-2, then sets SP = SP-2. Starting
        // at SP=$0001, the writes land at $0000 (PCH=$00) and $FFFF (PCL=$06),
        // and the new SP wraps to $FFFF.
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x12];
            p[0x00] = 0x31; p[0x01] = 0x01; p[0x02] = 0x00;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x10] = 0x76;
            return p;
        }

        [Test]
        public void StackUnderflow_SpAtOne_CallWrapsToHighMemory()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — CALL with SP=$0001 wraps to $FFFF",
                "8080 SP arithmetic is mod 65536 with no fault on wrap. With SP=$0001, a CALL writes " +
                "PCH at $0000 and PCL at $FFFF (the wrap), final SP=$FFFF. This pins the silicon " +
                "behaviour (no fault, no exception) and verifies the tracker stays consistent (depth=1 " +
                "after the wrap-around CALL, since OnCall is event-driven and SP-arithmetic-independent).");

            Generic8080Machine machine = new Generic8080Machine();
            byte[] prog = WrapAroundProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.Intel8080.ExecuteOne();                          // LXI SP
            Assert.That(machine.Intel8080.Registers.State.SP, Is.EqualTo((ushort)0x0001));

            machine.Intel8080.ExecuteOne();                          // CALL — triggers wrap
            ushort spAfter = machine.Intel8080.Registers.State.SP;
            Assert.That(spAfter, Is.EqualTo((ushort)0xFFFF),
                "SP must wrap from $0001 down through $0000 to $FFFF.");
            byte pchSlot = machine.Ram.Memory[0x0000];
            byte pclSlot = machine.Ram.Memory[0xFFFF];
            Assert.That(pchSlot, Is.EqualTo((byte)0x00), "PCH landed at $0000 (the byte BEFORE the wrap).");
            Assert.That(pclSlot, Is.EqualTo((byte)0x06), "PCL landed at $FFFF (post-wrap address).");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker is event-driven and ignores SP arithmetic — depth=1 regardless of wrap.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After wrap-around CALL — SP = $" + spAfter.ToString("X4")
                + ", mem[$0000] = $" + pchSlot.ToString("X2") + " (PCH), mem[$FFFF] = $"
                + pclSlot.ToString("X2") + " (PCL). Tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "SP wrap $0001 → $FFFF ✅, no fault ✅, PCH/PCL split across the wrap boundary ✅, tracker depth = 1 ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // SP-into-program-area test:
        //   $0000  31 06 00        LXI  SP, $0006       ; SP points INTO the code that runs after CALL
        //   $0003  CD 10 00        CALL $0010           ; pushes PCH at $0005, PCL at $0004 — overwrites
        //                                               ;   the bytes at $0004/$0005 (already executed,
        //                                               ;   so the corruption doesn't break this run)
        //   $0006  76              HLT
        //   $0010  3E AA           MVI  A, $AA
        //   $0012  C9              RET                  ; pulls from $0004 = $10, $0005 = $00 → goes to $0010
        //                                               ;   WAIT — that's not the original $0006 either!
        //                                               ;   Pushed PCL was $06 (low byte of return $0006),
        //                                               ;   pushed PCH was $00. So $0004=$06, $0005=$00.
        //                                               ;   RET reads $0004=$06 (PCL) and $0005=$00 (PCH)
        //                                               ;   → PC=$0006. Normal RET semantics — even when
        //                                               ;   the stack overwrites a region that previously
        //                                               ;   held the CALL's OWN operand bytes.
        //
        // The test pins: CALL silently overwrites $0004/$0005 (which used to
        // hold the CALL's operand bytes $10/$00), the tracker stays accurate,
        // RET still resumes correctly because the overwrite was self-consistent
        // (PCL of return $0006 happens to equal the old operand low byte $10's
        // neighbour). What's actually proven: no fault, no exception, no
        // detection of "stack into code" — the silicon does what we tell it.
        private static byte[] StackIntoCodeProgram()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x31; p[0x01] = 0x06; p[0x02] = 0x00;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0xAA;
            p[0x12] = 0xC9;
            return p;
        }

        [Test]
        public void StackPointerIntoCode_CallSilentlyOverwrites_NoFault()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — SP pointing into the code segment",
                "8080 has no ROM enforcement and no MMU. CALL with SP=$0006 writes the return PC at " +
                "$0004/$0005 — bytes that previously held the CALL's own operand. The silicon doesn't " +
                "notice or fault; the writes go through cleanly. This pins the contract: the debugger " +
                "must not assume any memory region is write-protected against stack pushes.");

            Generic8080Machine machine = new Generic8080Machine();
            byte[] prog = StackIntoCodeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.Intel8080.ExecuteOne();                          // LXI SP, $0006
            machine.Intel8080.ExecuteOne();                          // CALL $0010 — overwrites $0004/$0005

            ushort spAfter = machine.Intel8080.Registers.State.SP;
            Assert.That(spAfter, Is.EqualTo((ushort)0x0004),
                "SP=$0006 - 2 = $0004 — no fault, no exception.");
            // PCL of return $0006 = $06; PCH = $00. These now occupy $0004/$0005,
            // overwriting the original operand bytes $10/$00 (which had already
            // been consumed by the CALL's decode, so the corruption is benign).
            Assert.That(machine.Ram.Memory[0x0004], Is.EqualTo((byte)0x06),
                "$0004 now holds PCL of return PC — code byte was silently overwritten.");
            Assert.That(machine.Ram.Memory[0x0005], Is.EqualTo((byte)0x00),
                "$0005 now holds PCH of return PC.");
            Assert.That(tracker.Depth, Is.EqualTo(1));

            // Finish the call cleanly to confirm normal RET semantics still apply.
            machine.Intel8080.ExecuteOne();                          // MVI A, $AA
            machine.Intel8080.ExecuteOne();                          // RET
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0006));
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0xAA));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After CALL+RET with SP=$0006 — code bytes at $0004/$0005 were overwritten and then "
                + "popped back. Final SP = $" + machine.Intel8080.Registers.State.SP.ToString("X4")
                + ", PC = $" + ((uint)machine.Intel8080.Registers.PC).ToString("X4")
                + ", tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Stack-into-code silent overwrite ✅, no fault ✅, RET semantics intact ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
