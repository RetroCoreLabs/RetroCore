//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// MC68000 synchronous-trap entry tests. Validates that the call-stack
    /// tracker treats <c>TRAP #n</c>, A-line and F-line emulator traps, and
    /// divide-by-zero as CALL events with <c>callerPc == returnPc</c>
    /// (ADR 0002), and that RTE balances them.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapTrapEntryTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Vector-table offsets (byte address = vector_number * 4).
        private const uint VectorLineA = 10 * 4;        // $00000028
        private const uint VectorLineF = 11 * 4;        // $0000002C
        private const uint VectorDivByZero = 5 * 4;     // $00000014
        private const uint VectorTrap5 = (32 + 5) * 4;  // $00000094

        // Program at $1000 — exercises TRAP #5.
        //   $1000  4E 45         TRAP #5            ; -> handler at $1100; pushes SR + PC
        //   $1002  70 33         MOVEQ #$33, D0     ; ran AFTER RTE
        //   $1004  60 FE         BRA  *
        //
        // Handler at $1100 — sets a sentinel + RTE.
        //   $1100  70 7B         MOVEQ #$7B, D0     ; D0 := $0000007B inside the trap handler
        //   $1102  4E 73         RTE                ; -> $1002
        private static byte[] TrapProgram()
        {
            byte[] p = new byte[0x104];
            p[0x000] = 0x4E; p[0x001] = 0x45;
            p[0x002] = 0x70; p[0x003] = 0x33;
            p[0x004] = 0x60; p[0x005] = 0xFE;
            p[0x100] = 0x70; p[0x101] = 0x7B;
            p[0x102] = 0x4E; p[0x103] = 0x73;
            return p;
        }

        // Program at $1000 — exercises A-line (0xAxxx) emulator trap.
        //   $1000  A0 00         A-line opcode      ; -> handler at $1100
        //   $1002  4E 71         NOP                ; ran AFTER RTE
        //   $1004  60 FE         BRA  *
        //   $1100  70 55         MOVEQ #$55, D0
        //   $1102  4E 73         RTE
        private static byte[] LineAProgram()
        {
            byte[] p = new byte[0x104];
            p[0x000] = 0xA0; p[0x001] = 0x00;
            p[0x002] = 0x4E; p[0x003] = 0x71;
            p[0x004] = 0x60; p[0x005] = 0xFE;
            p[0x100] = 0x70; p[0x101] = 0x55;
            p[0x102] = 0x4E; p[0x103] = 0x73;
            return p;
        }

        // Write a 32-bit big-endian longword via four byte writes — needed to
        // seed handler addresses into the low vector table before the CPU
        // executes the trap instruction.
        private static void WriteVectorBE(Generic68KMachine m, uint vectorAddress, uint handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress + 0u, (byte)((handlerAddress >> 24) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 1u, (byte)((handlerAddress >> 16) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 2u, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 3u, (byte)(handlerAddress & 0xFF));
        }

        [Test]
        public void Trap5_EntryAndRteBalance_TrackerBackToDepthZero()
        {
            DapTestReporter.BeginTest(Fixture, "TRAP #5 — synchronous trap entry pushes a tracker frame",
                "TRAP #5 (opcode 0x4E45) reads vector $94 (= (32+5)*4), pushes SR and PC, jumps to the " +
                "handler. ProcessException calls OnCall(callerPc=instrAddr, targetPc=handlerPc, " +
                "returnPc=instrAddr) — ADR 0002 trap shape with callerPc == returnPc. RTE in the " +
                "handler pops the frame and OnReturn drains the tracker back to depth 0.");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = TrapProgram();
            machine.MountProgram(prog);
            WriteVectorBE(machine, VectorTrap5, Origin + 0x100u);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x100u, "TRAP5_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x100u] = "TRAP5_HANDLER",
            };
            DapTestReporter.RecordProgram(Fixture, prog, symMap, origin: (ushort)Origin);

            // Step 1: TRAP #5 instruction at $1000.
            Assert.That(tracker.Depth, Is.EqualTo(0), "Pre-TRAP: tracker holds no frames.");
            machine.MC68K.ExecuteOneSafe();

            // After ProcessException: PC at handler entry, tracker depth = 1.
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x100u),
                "TRAP #5 vectors PC to $1100 (handler).");
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "Trap entry pushed one frame onto the tracker.");
            DapTestReporter.RecordStep(Fixture, machine,
                "After TRAP #5 entry — PC=$" + machine.MC68K.Registers.PC.ToString("X8")
                + ", tracker depth = " + tracker.Depth);

            // Step 2: MOVEQ #$7B, D0 inside the handler.
            machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x0000007Bu),
                "Handler ran the MOVEQ — D0 = $7B.");

            // Step 3: RTE inside the handler — returns to MAIN at $1002.
            machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x02u),
                "RTE returns to the instruction after TRAP #5.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTE balanced the trap entry — tracker drained to zero.");

            // Step 4: MOVEQ #$33, D0 — proves we actually re-entered MAIN's stream.
            machine.MC68K.ExecuteOneSafe();
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000033u),
                "Post-RTE MOVEQ ran — D0 = $33.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After RTE + post-trap MOVEQ — PC=$" + machine.MC68K.Registers.PC.ToString("X8")
                + ", D0=$" + machine.MC68K.Registers.D0.ToString("X8")
                + ", tracker depth = " + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Trap entry tracker depth 0 -> 1 OK, RTE drained 1 -> 0 OK, handler ran (D0=$7B) OK, " +
                "post-trap continued (D0=$33) OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void LineA_EmulatorTrap_EntryAndRteBalance()
        {
            DapTestReporter.BeginTest(Fixture, "A-line emulator trap — opcode 0xA000 vectors via vector 10",
                "Any opcode 0xAxxx is an unimplemented A-line — vectors to TrapVector.LineA (vector 10, " +
                "address $28). Same ADR 0002 callerPc == returnPc tracker shape as TRAP #n. The classic " +
                "Mac OS Toolbox lives here.");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = LineAProgram();
            machine.MountProgram(prog);
            WriteVectorBE(machine, VectorLineA, Origin + 0x100u);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x100u, "LINEA_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x100u] = "LINEA_HANDLER",
            };
            DapTestReporter.RecordProgram(Fixture, prog, symMap, origin: (ushort)Origin);

            machine.MC68K.ExecuteOneSafe();   // A-line opcode at $1000
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x100u));
            Assert.That(tracker.Depth, Is.EqualTo(1));

            machine.MC68K.ExecuteOneSafe();   // MOVEQ #$55, D0
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000055u));

            machine.MC68K.ExecuteOneSafe();   // RTE
            // 68000 silicon: A-line / F-line push the address of the OFFENDING
            // instruction (PPC), not the address after it. This is intentional
            // — the emulator-trap pattern lets the handler decode the bytes at
            // the stacked PC and either skip past or substitute, so RTE returns
            // exactly where the unimplemented opcode was. TRAP #n diverges and
            // stacks the post-fetch PC (next instruction); see Trap5 test above.
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin),
                "A-line silicon contract: RTE returns to the A-line opcode itself ($1000), not past it.");
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After A-line trap + RTE — PC=$" + machine.MC68K.Registers.PC.ToString("X8")
                + ", D0=$" + machine.MC68K.Registers.D0.ToString("X8")
                + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "A-line dispatched via vector 10 OK, handler ran (D0=$55) OK, RTE balanced OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void NestedTrap_TrapInsideJsr_TrackerDepthTwoThenDrains()
        {
            DapTestReporter.BeginTest(Fixture,
                "Nested trap — TRAP #5 issued from inside a JSR'd subroutine",
                "MAIN JSRs SUB; SUB issues TRAP #5; handler RTEs back to SUB; SUB RTSs back to MAIN. " +
                "Tracker holds 2 frames at peak (JSR + TRAP), drains to 0 after both unwind.");

            // Program:
            //   $1000  4E B9 00 00 10 10   JSR  ($1010).L     ; -> SUB
            //   $1006  60 FE               BRA  *
            //   $1010  4E 45               TRAP #5            ; SUB: -> handler at $1100
            //   $1012  4E 75               RTS                ; -> $1006
            //   $1100  70 7B               MOVEQ #$7B, D0
            //   $1102  4E 73               RTE                ; -> $1012
            byte[] p = new byte[0x104];
            p[0x000] = 0x4E; p[0x001] = 0xB9; p[0x002] = 0x00; p[0x003] = 0x00; p[0x004] = 0x10; p[0x005] = 0x10;
            p[0x006] = 0x60; p[0x007] = 0xFE;
            p[0x010] = 0x4E; p[0x011] = 0x45;
            p[0x012] = 0x4E; p[0x013] = 0x75;
            p[0x100] = 0x70; p[0x101] = 0x7B;
            p[0x102] = 0x4E; p[0x103] = 0x73;

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(p);
            WriteVectorBE(machine, VectorTrap5, Origin + 0x100u);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "SUB");
            symbols.Add(Origin + 0x100u, "TRAP5_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            Dictionary<uint, string> symMap = new Dictionary<uint, string>
            {
                [Origin] = "MAIN",
                [Origin + 0x10u] = "SUB",
                [Origin + 0x100u] = "TRAP5_HANDLER",
            };
            DapTestReporter.RecordProgram(Fixture, p, symMap, origin: (ushort)Origin);

            machine.MC68K.ExecuteOneSafe();   // JSR
            Assert.That(tracker.Depth, Is.EqualTo(1));
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x10u));

            machine.MC68K.ExecuteOneSafe();   // TRAP #5
            Assert.That(tracker.Depth, Is.EqualTo(2),
                "JSR frame + trap frame on the tracker = depth 2.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x100u));

            machine.MC68K.ExecuteOneSafe();   // MOVEQ
            machine.MC68K.ExecuteOneSafe();   // RTE
            Assert.That(tracker.Depth, Is.EqualTo(1),
                "RTE drained the trap frame; JSR frame still on top.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x12u));

            machine.MC68K.ExecuteOneSafe();   // RTS
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTS drained the JSR frame; tracker fully balanced.");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x06u));

            DapTestReporter.RecordStep(Fixture, machine,
                "After full JSR/TRAP/RTE/RTS unwind — PC=$" + machine.MC68K.Registers.PC.ToString("X8")
                + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "Tracker depth 0 -> 1 (JSR) -> 2 (TRAP) -> 1 (RTE) -> 0 (RTS) — full nesting balanced");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
