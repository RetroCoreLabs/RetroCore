//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100TcpIpFirmwareExecutionTests.cs
// PURPOSE: RUN the COSMOS TCP/IP Gateway D02 PIOC firmware on the emulated 68000
//          and check that its TCP state machine DISPATCHES the way the decoded
//          transition matrix says it should.
//
//   Nd100TcpIpFirmwareTests decodes the matrix as DATA. This file is the other
//   half: it executes FSMR_StateMachineStep on the real 68K core, for every
//   (state, event) pair, and records which action routine the firmware actually
//   jumps to. If the two ever disagree, the reading of the table is wrong.
//
//   NO SINTRAN, NO NETWORK, NO XMSG. The routine is called directly, the way a
//   bench harness calls a subroutine: build a PLANC frame by hand, put the
//   arguments where the calling convention says they go, point the PC at the
//   routine and step. That works because the firmware address space RetroCore
//   gives the card is the same one the disassembly uses - the LANCE constant
//   inside the firmware (0x00EF00A0) is exactly where NDEthernetMemory puts the
//   Am7990.
//
//   HOW THE CALL IS STAGED (PLANC-MC on MC68000)
//   Frames are bump-allocated in an arena, not on the stack. A6 points at a
//   cell holding the NEXT-FREE cursor; the prologue follows it to reach its own
//   frame:
//       move.l  A6,-(SP)        save caller frame pointer
//       movea.l (A6),A6         follow the cursor -> MY frame
//       move.l  SP,(0x8,A6)     park SP so the unwinder can find it
//       lea     (0x48,A6),A2    frame size for this routine
//       move.l  A2,(A6)         publish my own next-free
//   Arguments live in the CALLEE's frame, so they are written before the call:
//       frame+0x14  event      (long)   read at 0xB22C
//       frame+0x18  param 2    (word)
//       frame+0x1A  TCB        (long)   read at 0xB248 -> movea.l (0x1a,A6),A2
//       frame+0x1E  param 4    (long)
//   and the state is TCB+0xBC, read at 0xB24C.
//
//   WHERE IT STOPS
//   The dispatch is at 0xB384, "jsr (A1)", with A1 loaded from the action table
//   at 0x6A2D8. Stepping stops the moment the PC reaches any of the 26 action
//   routines - so the action's BODY never runs. That is deliberate: the bodies
//   touch TCBs, buffers and XMSG, none of which exist on a cold bench. All this
//   harness needs to know is WHICH arm was chosen.
//
//   WHAT A PASS DOES AND DOES NOT PROVE
//   It proves RetroCore's 68000, executing these firmware bytes, selects the
//   action the table says. It is evidence about the FIRMWARE only to the extent
//   the CPU model is faithful - a trace proves what the emulator did.
//
// Fast - the whole fixture is well under a second. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100TcpIpFirmwareExecutionTests"
// ============================================================================

using System;
using System.IO;
using RetroCore.Buses.NDBus;   // NDBusEthernetII
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100TcpIpFirmwareExecutionTests
    {
        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_TCPSER_D02")
            ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "TCP-SER-B0-D02.BIN");

        // ---- firmware structures -----------------------------------------
        private const uint FsmrStateMachineStep = 0x00B216;
        private const uint TransitionMatrix = 0x06A0A8;
        private const uint ActionTable = 0x06A2D8;
        private const int StateCount = 14;
        private const int EventCount = 10;
        private const int ActionCount = 26;

        // ---- bench scratch, in bank 2 -------------------------------------
        // Bank 2 of the D02 image (0x40000-0x5FFFF) is 100% zero - its own
        // checksum confirms it is an unused bank - so nothing here can trample
        // firmware code or data.
        private const uint CursorCell = 0x50000;   // A6 points here; holds the frame base
        private const uint FrameBase = 0x50100;   // the routine's frame, then the action's
        private const uint TcbBase = 0x50800;   // synthetic TCB
        private const uint GuardAddr = 0x50900;   // "bra.s *" - a place to land and stop
        private const uint StackTop = 0x50A00;

        private const int CycleBudget = 200_000;

        private static byte[] _image;
        private NDBusEthernetII _card;

        [OneTimeSetUp]
        public void LoadImage()
        {
            try
            {
                _image = File.ReadAllBytes(ImagePath);
            }
            catch (Exception ex)
            {
                Assert.Ignore($"TCP-SER-B0-D02.BIN not readable at '{ImagePath}' " +
                              $"({ex.GetType().Name}: {ex.Message}) - set RETROCORE_TCPSER_D02.");
            }

            if (_image.Length != 512 * 1024)
            {
                Assert.Ignore($"expected a 512 KB merged image, got {_image.Length} bytes");
            }
        }

        [SetUp]
        public void BuildCard()
        {
            _card = new NDBusEthernetII(0);

            // Load the firmware into card DRAM. Offsets into the file and 68K
            // addresses are the same thing on this card.
            for (uint i = 0; i < (uint)_image.Length; i++)
            {
                _card.DeviceRAM.WriteZ(i, _image[i]);
            }
        }

        [TearDown]
        public void DisposeCard()
        {
            _card?.Dispose();
            _card = null;
        }

        // ---- raw DRAM helpers (never route through the trapping memory map) --

        private void PokeU32(uint address, uint value)
        {
            _card.DeviceRAM.WriteZ(address, (byte)(value >> 24));
            _card.DeviceRAM.WriteZ(address + 1, (byte)(value >> 16));
            _card.DeviceRAM.WriteZ(address + 2, (byte)(value >> 8));
            _card.DeviceRAM.WriteZ(address + 3, (byte)value);
        }

        private void PokeU16(uint address, ushort value)
        {
            _card.DeviceRAM.WriteZ(address, (byte)(value >> 8));
            _card.DeviceRAM.WriteZ(address + 1, (byte)value);
        }

        private uint PeekU32(uint address)
        {
            return (uint)((_card.DeviceRAM.ReadZ(address) << 24)
                        | (_card.DeviceRAM.ReadZ(address + 1) << 16)
                        | (_card.DeviceRAM.ReadZ(address + 2) << 8)
                        | _card.DeviceRAM.ReadZ(address + 3));
        }

        private uint MatrixAction(int state, int ev)
        {
            return PeekU32((uint)(TransitionMatrix + ((state * EventCount) + ev) * 4));
        }

        private uint ActionRoutine(int action)
        {
            return PeekU32((uint)(ActionTable + action * 4));
        }

        /// <summary>
        /// Calls FSMR_StateMachineStep for one (state, event) and reports the
        /// address of the action routine the firmware dispatched to, or 0 if it
        /// never got there.
        /// </summary>
        private uint RunOneStep(int state, int ev)
        {
            // --- wipe the scratch so no case can leak into the next ---
            for (uint a = 0x50000; a < 0x50B00; a++)
            {
                _card.DeviceRAM.WriteZ(a, 0);
            }

            // "bra.s *" twice: the return link and link+2. Whether the routine
            // takes the normal skip return or the error path, the CPU ends up
            // spinning somewhere harmless instead of running off into firmware.
            PokeU16(GuardAddr, 0x60FE);
            PokeU16(GuardAddr + 2, 0x60FE);

            // The frame arena: A6 -> a cell holding the routine's frame base.
            PokeU32(CursorCell, FrameBase);

            // Arguments, in the callee's frame.
            PokeU32(FrameBase + 0x14, (uint)ev);     // the event
            PokeU16(FrameBase + 0x18, 0);            // param 2, unused here
            PokeU32(FrameBase + 0x1A, TcbBase);      // the TCB
            PokeU32(FrameBase + 0x1E, 0);            // param 4 - zero keeps the
                                                     // post-dispatch tail quiet

            // The connection state is a word at TCB+0xBC.
            PokeU16(TcbBase + 0xBC, (ushort)state);

            var cpu = _card.CPU;
            // The card resets its 68000 in the constructor, BEFORE any firmware
            // exists, so the reset vector reads as 0 and the core parks itself in
            // StopMode.STOP ("no valid code in RAM"). We set the PC by hand, so
            // clear the flag rather than re-resetting - a reset would send the PC
            // to the firmware's own entry point instead of the routine under test.
            cpu.regs.stopMode = RetroCore.CPU.Base.StopMode.NONE;
            cpu.regs.S = true;              // firmware runs supervisor
            cpu.regs.A6 = CursorCell;
            cpu.regs.A5 = GuardAddr;        // error unwind lands on the guard
            cpu.regs.A7 = StackTop;
            cpu.regs.PC = FsmrStateMachineStep;

            // Push the return link, so the epilogue has somewhere to go.
            cpu.regs.A7 -= 4;
            PokeU32(cpu.regs.A7, GuardAddr);

            // Collect the 26 action addresses once, so the step loop is a plain
            // compare rather than a lookup.
            uint[] actions = new uint[ActionCount];
            for (int i = 0; i < ActionCount; i++)
            {
                actions[i] = ActionRoutine(i);
            }

            for (int cycle = 0; cycle < CycleBudget; cycle++)
            {
                uint pc = cpu.regs.PC;

                // Reached an action routine - that is the answer, and the body
                // must not run.
                for (int i = 0; i < ActionCount; i++)
                {
                    if (pc == actions[i]) return pc;
                }

                // Landed on the guard: the routine returned or unwound without
                // dispatching anything.
                if (pc == GuardAddr || pc == GuardAddr + 2) return 0;

                cpu.ExecuteOne();
            }

            return 0;
        }

        // =====================================================================

        [Test]
        public void EveryLegalTransition_DispatchesTheActionTheMatrixNames()
        {
            int checkedCells = 0;
            int mismatches = 0;
            var report = new System.Text.StringBuilder();

            for (int s = 0; s < StateCount; s++)
            {
                for (int e = 0; e < EventCount; e++)
                {
                    uint action = MatrixAction(s, e);

                    // A zero cell is an ILLEGAL transition. The firmware reports it
                    // through NET_PostStatus instead of dispatching, and that path
                    // touches globals a cold bench has not initialised - so it is
                    // deliberately not exercised here.
                    if (action == 0) continue;

                    uint expected = ActionRoutine((int)action);
                    uint actual = RunOneStep(s, e);
                    checkedCells++;

                    if (actual != expected)
                    {
                        mismatches++;
                        report.AppendLine(
                            $"  s{s} e{e}: matrix says action {action} (0x{expected:X5}) " +
                            $"but the firmware went to 0x{actual:X5}");
                    }
                }
            }

            // Sanity: the matrix must not be so sparse that this proved nothing.
            Assert.That(checkedCells, Is.GreaterThan(90),
                "too few legal transitions exercised for this to mean anything");

            Assert.That(mismatches, Is.EqualTo(0),
                $"{mismatches} of {checkedCells} transitions dispatched to the wrong action:\n{report}");
        }

        [Test]
        public void CloseWaitPlusClose_DispatchesAction8_TheRfc793Anchor()
        {
            // The single cell the whole matrix decode is anchored on, executed
            // rather than read: CLOSE_WAIT (s9) + CLOSE (e4) -> LAST_ACK, which
            // RFC 793 pins unambiguously.
            uint expected = ActionRoutine(8);
            uint actual = RunOneStep(9, 4);

            Assert.That(actual, Is.EqualTo(expected),
                $"s9/e4 must dispatch action 8 at 0x{expected:X5}");
        }

        [Test]
        public void EstablishedPlusSegment_DispatchesAction7()
        {
            // ESTABLISHED (s5) + SEGMENT ARRIVES (e2) -> the established-segment
            // handler. The busiest cell in a working connection.
            uint expected = ActionRoutine(7);
            uint actual = RunOneStep(5, 2);

            Assert.That(actual, Is.EqualTo(expected),
                $"s5/e2 must dispatch action 7 at 0x{expected:X5}");
        }
    }
}
