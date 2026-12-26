//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Pathological-SP behaviour on the 6502: the stack lives in page 1
    /// ($0100..$01FF) and SP is 8-bit, so pushes wrap WITHIN page 1 (SP=$00
    /// pushed becomes SP=$FF). The stack never escapes page 1. This fixture
    /// pins (a) the wrap semantics with SP near $01 and (b) the silent
    /// behaviour when SP is set into the zero page (which lives BELOW the
    /// hardware stack page).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapStackBoundaryTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Wrap test — SP=$01 before JSR. JSR pushes 2 bytes:
        //   write PCH at $0100 + $01 = $0101, SP = $00
        //   write PCL at $0100 + $00 = $0100, SP = $FF (wrap)
        //   $F000  A2 01           LDX  #$01        ; SP = $01 via TXS
        //   $F002  9A              TXS
        //   $F003  20 10 F0        JSR  $F010       ; pushes — wraps SP to $FF
        //   $F006  4C 06 F0        JMP  $F006       ; idle (never reached)
        //   $F010  4C 10 F0        JMP  $F010       ; SUB idles
        private static byte[] WrapAroundProgram()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0xA2; p[0x01] = 0x01;
            p[0x02] = 0x9A;
            p[0x03] = 0x20; p[0x04] = 0x10; p[0x05] = 0xF0;
            p[0x06] = 0x4C; p[0x07] = 0x06; p[0x08] = 0xF0;
            p[0x10] = 0x4C; p[0x11] = 0x10; p[0x12] = 0xF0;
            return p;
        }

        [Test]
        public void StackUnderflow_SpAtOne_JsrWrapsWithinPage1()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — JSR with SP=$01 wraps SP within page 1",
                "6502 SP is 8-bit; pushes are mod 256 within page 1. With SP=$01, JSR writes PCH at " +
                "$0101 (SP=$00) and PCL at $0100 (SP wraps to $FF). The CPU does not fault. This pins " +
                "the silicon behaviour and verifies the tracker stays consistent (depth=1 after the " +
                "wrap-around JSR — OnCall is event-driven and SP-arithmetic-independent).");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = WrapAroundProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.MOS6502.ExecuteOne();                          // LDX #$01
            machine.MOS6502.ExecuteOne();                          // TXS
            Assert.That(machine.MOS6502.Registers.SP, Is.EqualTo((byte)0x01));

            machine.MOS6502.ExecuteOne();                          // JSR — triggers wrap
            byte spAfter = machine.MOS6502.Registers.SP;
            Assert.That(spAfter, Is.EqualTo((byte)0xFF),
                "SP must wrap from $01 down through $00 to $FF after JSR's two-byte push.");
            // JSR pushes PC-1 = $F002 of the JSR's last operand byte. PCH lands at $0101 (high),
            // PCL at $0100 (low). After wrap SP=$FF.
            byte pclSlot = machine.Bus.ReadMemory(0x0100);
            byte pchSlot = machine.Bus.ReadMemory(0x0101);
            Assert.That(pclSlot, Is.EqualTo((byte)0x05),
                "PCL at $0100 must be low byte of JSR's last operand PC = $F005.");
            Assert.That(pchSlot, Is.EqualTo((byte)0xF0),
                "PCH at $0101 must be high byte $F0.");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Tracker is event-driven — depth=1 regardless of wrap.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After wrap-around JSR — SP = $" + spAfter.ToString("X2")
                + ", mem[$0100] = $" + pclSlot.ToString("X2") + " (PCL), mem[$0101] = $"
                + pchSlot.ToString("X2") + " (PCH). Tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "SP wrap $01 → $FF ✅, no fault ✅, PCL/PCH at expected page-1 slots ✅, tracker depth = 1 ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // SP into zero-page semantics: TXS just sets the low byte of the
        // stack pointer; pushes still go to $0100+SP. So a TXS with X=$30
        // means subsequent pushes land at $0130 (NOT into zero-page).
        //   $F000  A2 30           LDX  #$30        ; intended SP
        //   $F002  9A              TXS
        //   $F003  20 10 F0        JSR  $F010
        //   $F006  4C 06 F0        JMP  $F006       ; idle (never reached)
        //   $F010  4C 10 F0        JMP  $F010
        private static byte[] StackLowSpProgram()
        {
            byte[] p = new byte[0x13];
            p[0x00] = 0xA2; p[0x01] = 0x30;
            p[0x02] = 0x9A;
            p[0x03] = 0x20; p[0x04] = 0x10; p[0x05] = 0xF0;
            p[0x06] = 0x4C; p[0x07] = 0x06; p[0x08] = 0xF0;
            p[0x10] = 0x4C; p[0x11] = 0x10; p[0x12] = 0xF0;
            return p;
        }

        [Test]
        public void StackPointerLow_PushesStayInsidePage1_NeverEscapeToZeroPage()
        {
            DapTestReporter.BeginTest(Fixture, "Stack boundary — TXS with X=$30 leaves stack in page 1",
                "Pins the 6502 silicon contract: TXS sets the low byte of SP only. Pushes always go " +
                "to $0100+SP — the stack NEVER escapes page 1 even when SP names an address that " +
                "would otherwise look like zero-page. With X=$30, JSR pushes land at $012F (PCL) and " +
                "$0130 (PCH), NOT at zero-page $002F/$0030.");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = StackLowSpProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            machine.MOS6502.ExecuteOne();                          // LDX #$30
            machine.MOS6502.ExecuteOne();                          // TXS
            Assert.That(machine.MOS6502.Registers.SP, Is.EqualTo((byte)0x30));

            machine.MOS6502.ExecuteOne();                          // JSR — pushes 2 bytes
            byte spAfter = machine.MOS6502.Registers.SP;
            Assert.That(spAfter, Is.EqualTo((byte)0x2E),
                "SP = $30 - 2 = $2E after the two-byte JSR push.");

            // PCH at $0100 + $30 = $0130; PCL at $0100 + $2F = $012F.
            // Pushed PC = $F005 (JSR last byte at $F005, since JSR at $F003+2=$F005).
            byte pclSlot = machine.Bus.ReadMemory(0x012F);
            byte pchSlot = machine.Bus.ReadMemory(0x0130);
            byte zeroPageProbe = machine.Bus.ReadMemory(0x002F);
            byte zeroPageProbe2 = machine.Bus.ReadMemory(0x0030);

            Assert.That(pclSlot, Is.EqualTo((byte)0x05), "PCL must land at $012F (page 1).");
            Assert.That(pchSlot, Is.EqualTo((byte)0xF0), "PCH must land at $0130 (page 1).");
            Assert.That(zeroPageProbe, Is.EqualTo((byte)0x00),
                "Zero-page $002F must remain untouched — stack never escapes page 1.");
            Assert.That(zeroPageProbe2, Is.EqualTo((byte)0x00),
                "Zero-page $0030 must remain untouched.");
            Assert.That(tracker.Depth, Is.EqualTo(1));

            DapTestReporter.RecordStep(Fixture, machine,
                "After JSR with SP=$30 — SP = $" + spAfter.ToString("X2")
                + ", page-1 slots $012F/$0130 hold the pushed PC, zero-page $002F/$0030 untouched."
                + " Tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Pushes stayed in page 1 ✅, zero-page untouched ✅, SP = $2E ✅, tracker depth = 1 ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
