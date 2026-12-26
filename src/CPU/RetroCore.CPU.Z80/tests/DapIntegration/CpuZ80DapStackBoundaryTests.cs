//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 pathological-SP behaviour: SP wraparound and SP pointing into the
    /// code segment so a CALL silently overwrites code. Z80 inherits the
    /// 8080's CALL/RET semantics byte-for-byte, so the contract pinned here
    /// is identical to <c>Cpu8080DapStackBoundaryTests</c> — mirrored to
    /// guarantee dispatch-path parity.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapStackBoundaryTests
    {
        private const string Fixture = "Z80.DapIntegration";

        // Same as 8080:
        //   $0000  31 01 00        LD   SP, $0001
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HALT
        //   $0010  76              HALT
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
                "Z80 SP arithmetic is mod 65536 (same as 8080). With SP=$0001, CALL writes PCH at " +
                "$0000 and PCL at $FFFF (wrap), final SP=$FFFF. Tracker stays event-driven and " +
                "reports depth=1 regardless of the SP wrap.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = WrapAroundProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            machine.Z80.ExecuteOne();                           // LD SP, $0001
            Assert.That(machine.Z80.Registers.SP, Is.EqualTo((ushort)0x0001));

            machine.Z80.ExecuteOne();                           // CALL — triggers wrap
            ushort spAfter = machine.Z80.Registers.SP;
            Assert.That(spAfter, Is.EqualTo((ushort)0xFFFF));
            byte pchSlot = machine.Bus.ReadMemory(0x0000);
            byte pclSlot = machine.Bus.ReadMemory(0xFFFF);
            Assert.That(pchSlot, Is.EqualTo((byte)0x00));
            Assert.That(pclSlot, Is.EqualTo((byte)0x06));
            Assert.That(tracker.Depth, Is.EqualTo(1));

            DapTestReporter.RecordStep(Fixture, machine,
                "After wrap-around CALL — SP = $" + spAfter.ToString("X4")
                + ", mem[$0000] = $" + pchSlot.ToString("X2") + ", mem[$FFFF] = $"
                + pclSlot.ToString("X2") + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "SP wrap $0001 → $FFFF ✅, PCH/PCL split across wrap boundary ✅, tracker depth = 1 ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Same shape as 8080:
        //   $0000  31 06 00        LD   SP, $0006
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HALT
        //   $0010  3E AA           LD   A, $AA
        //   $0012  C9              RET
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
                "Z80 has no memory protection. CALL with SP=$0006 writes the return PC at $0004/$0005 " +
                "— code bytes that were already consumed by the CALL's decode. No fault, no trap; the " +
                "silicon writes through.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = StackIntoCodeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            machine.Z80.ExecuteOne();                           // LD SP
            machine.Z80.ExecuteOne();                           // CALL
            ushort spAfter = machine.Z80.Registers.SP;
            Assert.That(spAfter, Is.EqualTo((ushort)0x0004));
            Assert.That(machine.Bus.ReadMemory(0x0004), Is.EqualTo((byte)0x06));
            Assert.That(machine.Bus.ReadMemory(0x0005), Is.EqualTo((byte)0x00));
            Assert.That(tracker.Depth, Is.EqualTo(1));

            machine.Z80.ExecuteOne();                           // LD A, $AA
            machine.Z80.ExecuteOne();                           // RET
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0006));
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xAA));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After CALL+RET with SP=$0006 — code bytes at $0004/$0005 overwritten then popped back. "
                + "Final SP = $" + machine.Z80.Registers.SP.ToString("X4") + ", PC = $"
                + ((uint)machine.Z80.Registers.PC).ToString("X4") + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "Stack-into-code silent overwrite ✅, no fault ✅, RET semantics intact ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
