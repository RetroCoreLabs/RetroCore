//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// A subroutine the guest leaves by moving S instead of returning must drop off the tracked
    /// call stack.
    /// </summary>
    /// <remarks>
    /// <para>Games do this all the time: <c>LEAS 2,S</c> throws the return address away and the
    /// code jumps on. The return address is then no longer on the stack, so on the real machine
    /// that subroutine is gone. A tracker that only counts calls and returns kept every such frame:
    /// Dragon 32 Chuckie Egg piled up 67,876 of them, and opening the debugger hung the app while
    /// it built a row for each.</para>
    /// <para>The 6809 now tells the tracker where each return address sits, and the tracker drops
    /// every frame the stack pointer has moved above.</para>
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapAbandonedFrameTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        /// <summary>Times the loop calls the subroutine that throws its return address away.</summary>
        private const int Iterations = 1000;

        /// <summary>
        /// The DAP session's own tracker (what the in-app debugger reads) stays one frame deep.
        /// </summary>
        [Test]
        public void SessionTracker_AbandonedSubroutines_DoNotAccumulate()
        {
            DapTestReporter.BeginTest(Fixture, "Abandoned subroutines leave the session's call stack",
                "A loop JSRs a sub " + Iterations + " times; the sub discards its return address with " +
                "LEAS 2,S and branches back. The session tracker must stay at depth 1, not grow to " + Iterations + ".");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            RunLoop(machine);

            Assert.That(machine.Cpu.CallStack, Is.SameAs(session), "the session must be the CPU's tracker");
            Assert.That(session.Depth, Is.LessThanOrEqualTo(1),
                "Each JSR stores its return address where the abandoned one was, so the old frame is gone.");
        }

        /// <summary>
        /// The rich tracker (names and return PCs) stays one frame deep too.
        /// </summary>
        [Test]
        public void RichTracker_AbandonedSubroutines_DoNotAccumulate()
        {
            DapTestReporter.BeginTest(Fixture, "Abandoned subroutines leave the rich call stack",
                "Same program with the symbol-aware CallStackTracker attached.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            CallStackTracker tracker = new CallStackTracker();
            machine.Cpu.CallStack = tracker;

            RunLoop(machine);

            Assert.That(tracker.Depth, Is.LessThanOrEqualTo(1),
                "Each JSR stores its return address where the abandoned one was, so the old frame is gone.");
        }

        /// <summary>
        /// A real return still pops exactly its own frame, and the frames below it stay.
        /// </summary>
        [Test]
        public void NestedCalls_ReturnPopsOnlyItsOwnFrame()
        {
            DapTestReporter.BeginTest(Fixture, "RTS pops one frame and keeps the caller's",
                "MAIN JSRs A, A JSRs B; B returns with RTS. Depth goes 1, 2, back to 1.");

            // $F000  10 CE FF 00  LDS  #$FF00
            // $F004  BD F0 10     JSR  $F010 (A)
            // $F007  20 FE        BRA  *
            // $F010  BD F0 20     JSR  $F020 (B)
            // $F013  20 FE        BRA  *
            // $F020  39           RTS
            byte[] p = new byte[0x21];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xBD; p[0x005] = 0xF0; p[0x006] = 0x10;
            p[0x007] = 0x20; p[0x008] = 0xFE;
            p[0x010] = 0xBD; p[0x011] = 0xF0; p[0x012] = 0x20;
            p[0x013] = 0x20; p[0x014] = 0xFE;
            p[0x020] = 0x39;

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            machine.MountProgram(p);
            machine.Cpu.ClearStopMode();

            ICallStackTracker tracker = machine.Cpu.CallStack!;
            machine.MC6809.ExecuteOne();   // LDS
            machine.MC6809.ExecuteOne();   // JSR A
            Assert.That(tracker.Depth, Is.EqualTo(1));
            machine.MC6809.ExecuteOne();   // JSR B
            Assert.That(tracker.Depth, Is.EqualTo(2));
            machine.MC6809.ExecuteOne();   // RTS -> $F013
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF013));
            Assert.That(tracker.Depth, Is.EqualTo(1), "RTS must pop B's frame and keep A's.");
        }

        /// <summary>
        /// Run the loop that calls a subroutine which discards its own return address.
        /// </summary>
        /// <param name="machine">
        /// The machine, with its tracker already attached.
        /// </param>
        private static void RunLoop(Generic6809Machine machine)
        {
            // $F000  10 CE FF 00  LDS  #$FF00
            // $F004  CC 03 E8     LDD  #1000
            // $F007  BD F0 20     JSR  $F020 (SUB)
            // $F00A  20 FE        BRA  *             ; never reached
            // $F020  32 62        LEAS 2,S           ; throw the return address away
            // $F022  83 00 01     SUBD #1
            // $F025  26 E0        BNE  $F007         ; call again
            // $F027  20 FE        BRA  *             ; done
            byte[] p = new byte[0x29];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xCC; p[0x005] = (byte)(Iterations >> 8); p[0x006] = (byte)(Iterations & 0xFF);
            p[0x007] = 0xBD; p[0x008] = 0xF0; p[0x009] = 0x20;
            p[0x00A] = 0x20; p[0x00B] = 0xFE;
            p[0x020] = 0x32; p[0x021] = 0x62;
            p[0x022] = 0x83; p[0x023] = 0x00; p[0x024] = 0x01;
            p[0x025] = 0x26; p[0x026] = 0xE0;
            p[0x027] = 0x20; p[0x028] = 0xFE;

            machine.MountProgram(p);
            machine.Cpu.ClearStopMode();

            int guard = 0;
            while ((uint)machine.MC6809.Registers.PC != 0xF027 && guard++ < 100_000)
            {
                machine.MC6809.ExecuteOne();
            }

            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF027), "the loop must finish");
        }
    }
}
