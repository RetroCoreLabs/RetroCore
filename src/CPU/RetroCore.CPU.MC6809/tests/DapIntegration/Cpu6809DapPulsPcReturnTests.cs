//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Regression for DOCS/BUG_MC6809_CallStack_PulsPC_Leak.md.
    ///
    /// The dominant 6809 / OS-9 subroutine-return idiom is <c>PULS …,PC</c> (a sub
    /// entered with <c>PSHS …</c> returns with <c>PULS …,PC</c>, pulling the
    /// caller's return address into PC). That return MUST notify the call-stack
    /// tracker just like <c>RTS</c> / <c>RTI</c>; otherwise every such return leaks
    /// an un-popped <c>OnCall</c> frame and the tracked stack grows without bound —
    /// which made the DAP stackTrace emit ~531,000 frames on a Dragon-64 NitrOS-9
    /// boot. <c>PULU …,PC</c> (user stack) is NOT a subroutine return and must NOT
    /// pop.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapPulsPcReturnTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        [Test]
        public void PulsPc_FromJsr_PopsTheTrackerFrame()
        {
            DapTestReporter.BeginTest(Fixture, "PULS …,PC return pops the call-stack frame",
                "MAIN JSRs SUB; SUB returns via the canonical PSHS A,B / PULS A,B,PC idiom " +
                "(not RTS). The tracker must pop the JSR frame on the PULS-PC, leaving depth 0.");

            // $F000  10 CE FF 00  LDS  #$FF00
            // $F004  BD F0 10     JSR  $F010 (SUB)
            // $F007  20 FE        BRA  *            ; idle
            // $F010  34 06        PSHS A,B          ; SUB entry
            // $F012  35 86        PULS A,B,PC       ; SUB return (pull A,B then PC)
            byte[] p = new byte[0x14];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xBD; p[0x005] = 0xF0; p[0x006] = 0x10;
            p[0x007] = 0x20; p[0x008] = 0xFE;
            p[0x010] = 0x34; p[0x011] = 0x06;
            p[0x012] = 0x35; p[0x013] = 0x86;

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(p);
            machine.Cpu.ClearStopMode();

            machine.MC6809.ExecuteOne();   // LDS
            machine.MC6809.ExecuteOne();   // JSR -> SUB
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF010));
            Assert.That(tracker.Depth, Is.EqualTo(1), "JSR pushed one frame.");

            machine.MC6809.ExecuteOne();   // PSHS A,B
            Assert.That(tracker.Depth, Is.EqualTo(1), "PSHS must not change the tracked depth.");

            machine.MC6809.ExecuteOne();   // PULS A,B,PC -> returns to $F007
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF007),
                "PULS A,B,PC must return to the JSR's return address.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "PULS …,PC is a return — it must pop the tracker frame (the bug left it at 1).");
        }

        [Test]
        public void RepeatedPulsPcReturns_DoNotAccumulate()
        {
            DapTestReporter.BeginTest(Fixture, "Repeated PULS-PC returns don't leak frames",
                "A loop JSRs a sub 16 times; the sub always returns via PULS …,PC. With the leak " +
                "the tracker would grow to 16; balanced, it returns to 0 after the loop.");

            // $F000  10 CE FF 00  LDS  #$FF00
            // $F004  C6 10        LDB  #$10          ; 16 iterations
            // $F006  BD F0 20     JSR  $F020 (SUB)
            // $F009  5A           DECB
            // $F00A  26 FA        BNE  $F006
            // $F00C  20 FE        BRA  *             ; idle
            // $F020  34 06        PSHS A,B
            // $F022  35 86        PULS A,B,PC
            byte[] p = new byte[0x24];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xC6; p[0x005] = 0x10;
            p[0x006] = 0xBD; p[0x007] = 0xF0; p[0x008] = 0x20;
            p[0x009] = 0x5A;
            p[0x00A] = 0x26; p[0x00B] = 0xFA;
            p[0x00C] = 0x20; p[0x00D] = 0xFE;
            p[0x020] = 0x34; p[0x021] = 0x06;
            p[0x022] = 0x35; p[0x023] = 0x86;

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF020, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.MountProgram(p);
            machine.Cpu.ClearStopMode();

            // Run until the idle BRA-to-self at $F00C (cap iterations as a guard).
            int guard = 0;
            while ((uint)machine.MC6809.Registers.PC != 0xF00C && guard++ < 100_000)
                machine.MC6809.ExecuteOne();

            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF00C),
                "Program should reach the idle loop.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "16 balanced JSR / PULS-PC pairs must leave the tracker at depth 0, not 16.");
        }
    }
}
