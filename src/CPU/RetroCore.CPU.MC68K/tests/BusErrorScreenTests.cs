// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Integration tests that validate the full bus error → screen write flow.
    ///
    /// These simulate the Mac 128K boot scenario:
    ///   1. CPU reads from unmapped memory (e.g., probing RAM size)
    ///   2. Bus error fires, vectors to handler
    ///   3. Handler writes to screen RAM (e.g., "sad Mac" icon)
    ///   4. Screen RAM is verified to contain non-zero content
    ///
    /// Uses small hand-assembled 68K programs — no actual Mac ROM needed.
    /// Screen area is at 0xF000-0xFFFF in the mock bus (simulating Mac screen buffer).
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class BusErrorScreenTests
    {
        // Screen buffer area in the mock bus (simulates Mac display RAM)
        private const uint ScreenBase = 0xF000;
        private const int ScreenWords = 32; // 64 bytes of "screen"

        /// <summary>
        /// Bus error handler writes a pattern to screen memory.
        /// Validates: unmapped read → bus error → handler → screen has content.
        /// </summary>
        [Test]
        public void BusError_HandlerWritesToScreen_ScreenHasContent()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF); // Unmapped region

            // Verify screen area is initially all zeros
            for (uint i = 0; i < ScreenWords; i++)
            {
                Assert.That(bus.ReadMemory16(ScreenBase + i * 2), Is.EqualTo((ushort)0),
                    $"Screen word {i} should be zero initially");
            }

            // Vector table
            bus.WriteLong(0x00, 0x10000);    // SSP
            bus.WriteLong(0x04, 0x1000);     // PC → program
            bus.WriteLong(0x08, 0x2000);     // Bus error → handler

            // Program at 0x1000: read from unmapped address → triggers bus error
            // MOVE.B ($80000).L, D0 = opcode 0x1039, addr 0x00080000
            bus.WriteWord(0x1000, 0x1039);
            bus.WriteLong(0x1002, 0x00080000);

            // Bus error handler at 0x2000: write pattern to screen, then STOP
            uint handlerAddr = 0x2000;

            // MOVE.W #$DEAD, ($F000).L = 0x33FC DEAD 0000 F000
            bus.WriteWord(handlerAddr, 0x33FC);
            bus.WriteWord(handlerAddr + 2, 0xDEAD);
            bus.WriteLong(handlerAddr + 4, ScreenBase);
            handlerAddr += 8;

            // MOVE.W #$BEEF, ($F002).L = 0x33FC BEEF 0000 F002
            bus.WriteWord(handlerAddr, 0x33FC);
            bus.WriteWord(handlerAddr + 2, 0xBEEF);
            bus.WriteLong(handlerAddr + 4, ScreenBase + 2);
            handlerAddr += 8;

            // MOVE.W #$CAFE, ($F004).L = 0x33FC CAFE 0000 F004
            bus.WriteWord(handlerAddr, 0x33FC);
            bus.WriteWord(handlerAddr + 2, 0xCAFE);
            bus.WriteLong(handlerAddr + 4, ScreenBase + 4);
            handlerAddr += 8;

            // STOP #$2700 = 0x4E72 2700
            bus.WriteWord(handlerAddr, 0x4E72);
            bus.WriteWord(handlerAddr + 2, 0x2700);

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // Execute: program reads unmapped → bus error → handler writes screen → STOP
            // First: MOVE.B triggers bus error
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x2000u), "Should be at bus error handler");

            // Execute handler instructions: 3 MOVE.W + STOP
            cpu.ExecuteOneSafe(); // MOVE.W #$DEAD, ($F000)
            cpu.ExecuteOneSafe(); // MOVE.W #$BEEF, ($F002)
            cpu.ExecuteOneSafe(); // MOVE.W #$CAFE, ($F004)

            // Verify screen memory has the pattern
            Assert.That(bus.ReadMemory16(ScreenBase), Is.EqualTo((ushort)0xDEAD), "Screen word 0");
            Assert.That(bus.ReadMemory16(ScreenBase + 2), Is.EqualTo((ushort)0xBEEF), "Screen word 1");
            Assert.That(bus.ReadMemory16(ScreenBase + 4), Is.EqualTo((ushort)0xCAFE), "Screen word 2");

            // Screen is NOT all zeros anymore
            bool anyNonZero = false;
            for (uint i = 0; i < ScreenWords; i++)
            {
                if (bus.ReadMemory16(ScreenBase + i * 2) != 0)
                {
                    anyNonZero = true;
                    break;
                }
            }
            Assert.That(anyNonZero, Is.True, "Screen should have non-zero content after bus error handler");
        }

        /// <summary>
        /// Simulates the Mac "sad Mac" icon pattern: bus error handler fills a block
        /// of screen memory with a recognizable pixel pattern (alternating bits).
        /// Validates the full bus error → icon draw → screen verification flow.
        /// </summary>
        [Test]
        public void BusError_SadMacPattern_ScreenNotBlank()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            // Vector table
            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x2000); // Bus error handler

            // Program: read from unmapped → bus error
            bus.WriteWord(0x1000, 0x1039);       // MOVE.B ($80000).L, D0
            bus.WriteLong(0x1002, 0x00080000);

            // Bus error handler: use MOVE.L to fill screen with pattern using a loop.
            // For simplicity, just write 8 longs (32 bytes) of $FF00FF00 pattern.
            //
            // Handler at 0x2000:
            //   MOVEA.L #$F000, A0           ; A0 = screen base
            //   MOVE.L  #$FF00FF00, D0       ; D0 = pattern
            //   MOVEQ   #7, D1               ; D1 = loop counter (8 iterations)
            // loop:
            //   MOVE.L  D0, (A0)+            ; write pattern and advance
            //   DBRA    D1, loop             ; decrement and branch
            //   STOP    #$2700               ; halt

            uint a = 0x2000;

            // MOVEA.L #$0000F000, A0 = 0x207C 0000 F000
            bus.WriteWord(a, 0x207C);
            bus.WriteLong(a + 2, ScreenBase);
            a += 6;

            // MOVE.L #$FF00FF00, D0 = 0x203C FF00 FF00
            bus.WriteWord(a, 0x203C);
            bus.WriteWord(a + 2, 0xFF00);
            bus.WriteWord(a + 4, 0xFF00);
            a += 6;

            // MOVEQ #7, D1 = 0x7207
            bus.WriteWord(a, 0x7207);
            a += 2;

            // loop label is here (a = 0x200E)
            uint loopAddr = a;

            // MOVE.L D0, (A0)+ = 0x20C0
            bus.WriteWord(a, 0x20C0);
            a += 2;

            // DBRA D1, loop → DBF D1, displacement
            // DBF = 0x51C9, displacement = loopAddr - (a + 2)
            short disp = (short)(loopAddr - (a + 2));
            bus.WriteWord(a, 0x51C9);
            bus.WriteWord(a + 2, (ushort)disp);
            a += 4;

            // STOP #$2700
            bus.WriteWord(a, 0x4E72);
            bus.WriteWord(a + 2, 0x2700);

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // Execute: trigger bus error
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(0x2000u), "At bus error handler");

            // Execute handler: MOVEA.L + MOVE.L + MOVEQ = 3 instructions setup
            cpu.ExecuteOneSafe(); // MOVEA.L #$F000, A0
            cpu.ExecuteOneSafe(); // MOVE.L #$FF00FF00, D0
            cpu.ExecuteOneSafe(); // MOVEQ #7, D1

            // Execute loop: 8 iterations × 2 instructions (MOVE.L + DBRA)
            for (int i = 0; i < 8; i++)
            {
                cpu.ExecuteOneSafe(); // MOVE.L D0, (A0)+
                cpu.ExecuteOneSafe(); // DBRA D1, loop
            }

            // Verify screen is filled with pattern
            for (uint i = 0; i < 8; i++)
            {
                uint screenAddr = ScreenBase + i * 4;
                uint val = bus.ReadMemory32(screenAddr);
                Assert.That(val, Is.EqualTo(0xFF00FF00u),
                    $"Screen long at offset {i * 4}: expected $FF00FF00");
            }

            // Count non-zero screen words
            int nonZeroCount = 0;
            for (uint i = 0; i < ScreenWords; i++)
            {
                if (bus.ReadMemory16(ScreenBase + i * 2) != 0)
                    nonZeroCount++;
            }
            Assert.That(nonZeroCount, Is.GreaterThanOrEqualTo(16),
                "At least 16 screen words should be non-zero (32 bytes of pattern)");
        }

        /// <summary>
        /// Multiple bus errors in sequence — each one handled correctly.
        /// Uses 68010 which has proper RTE with format words (68000 RTE doesn't
        /// know the bus error frame size, making RTE from bus error unreliable).
        ///
        /// Simulates RAM probing: program tries multiple addresses, each triggers bus error,
        /// handler increments a counter in screen memory and returns via RTE.
        /// </summary>
        [Test]
        public void BusError_MultipleErrors_AllHandled_ScreenUpdated()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            // Vector table
            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x2000); // Bus error handler

            // Program at 0x1000:
            //   MOVE.B ($80000).L, D0    ; triggers bus error #1
            //   MOVE.B ($90000).L, D0    ; triggers bus error #2
            //   MOVE.B ($A0000).L, D0    ; triggers bus error #3
            //   STOP #$2700

            uint p = 0x1000;
            // #1: MOVE.B ($80000).L, D0
            bus.WriteWord(p, 0x1039); bus.WriteLong(p + 2, 0x00080000); p += 6;
            // #2: MOVE.B ($90000).L, D0
            bus.WriteWord(p, 0x1039); bus.WriteLong(p + 2, 0x00090000); p += 6;
            // #3: MOVE.B ($A0000).L, D0
            bus.WriteWord(p, 0x1039); bus.WriteLong(p + 2, 0x000A0000); p += 6;
            // STOP
            bus.WriteWord(p, 0x4E72); bus.WriteWord(p + 2, 0x2700);

            // Bus error handler at 0x2000:
            //   ADDQ.W #1, ($F000).L       ; increment screen counter
            //   ADDI.L #6, 2(SP)           ; skip past 6-byte MOVE.B in the frame
            //   RTE                          ; return from exception
            //
            // On 68010, bus error pushes Format $8 frame with PPC (start of faulting
            // instruction). The handler must advance the return PC to skip the
            // faulting instruction, simulating a page fault handler that resolved
            // the fault and wants to continue to the NEXT instruction.

            uint h = 0x2000;
            // ADDQ.W #1, ($F000).L = 0x5279 0000 F000
            bus.WriteWord(h, 0x5279); bus.WriteLong(h + 2, ScreenBase); h += 6;
            // ADDI.L #6, 2(SP) = 0x06AF 0000 0006 0002
            // Skips the 6-byte MOVE.B ($xxxxx).L, D0 instruction
            bus.WriteWord(h, 0x06AF); h += 2;
            bus.WriteLong(h, 0x00000006); h += 4;
            bus.WriteWord(h, 0x0002); h += 2;
            // RTE = 0x4E73
            bus.WriteWord(h, 0x4E73);

            // Use 68010 — RTE knows Format $8 frame size (58 bytes) via format word
            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
            cpu.Reset();

            // Screen counter starts at 0
            Assert.That(bus.ReadMemory16(ScreenBase), Is.EqualTo((ushort)0));

            // Execute: bus error #1 → handler increments counter → RTE → bus error #2 → etc.
            // Run enough instructions for all 3 bus errors + their handlers + program instructions
            for (int i = 0; i < 50; i++)
            {
                cpu.ExecuteOneSafe();
                if (cpu.State.StopFlag != 0) break;
            }

            // After 3 bus errors handled, counter at screen address should be 3
            ushort counter = bus.ReadMemory16(ScreenBase);
            Assert.That(counter, Is.EqualTo((ushort)3),
                "Screen counter should be 3 after handling 3 bus errors");
        }

        /// <summary>
        /// Bus error on write (not just read) also triggers handler and updates screen.
        /// Simulates the Mac trying to write beyond installed RAM.
        /// </summary>
        [Test]
        public void BusError_WriteToUnmapped_HandlerUpdatesScreen()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x2000);

            // Program: write D0 to unmapped address
            // CLR.L D0 = 0x4280
            bus.WriteWord(0x1000, 0x4280);
            // MOVE.B D0, ($80000).L = 0x13C0 0008 0000
            bus.WriteWord(0x1002, 0x13C0);
            bus.WriteLong(0x1004, 0x00080000);

            // Bus error handler: write marker to screen
            // MOVE.W #$FACE, ($F000).L = 0x33FC FACE 0000 F000
            bus.WriteWord(0x2000, 0x33FC);
            bus.WriteWord(0x2002, 0xFACE);
            bus.WriteLong(0x2004, ScreenBase);
            // STOP
            bus.WriteWord(0x200A, 0x4E72);
            bus.WriteWord(0x200C, 0x2700);

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            // Run: CLR.L D0, then MOVE.B triggers bus error, handler writes screen
            for (int i = 0; i < 10; i++)
            {
                cpu.ExecuteOneSafe();
                if (cpu.State.StopFlag != 0) break;
            }

            Assert.That(bus.ReadMemory16(ScreenBase), Is.EqualTo((ushort)0xFACE),
                "Screen should have marker from write-bus-error handler");
        }

        /// <summary>
        /// Verifies that a program that does NOT access unmapped memory
        /// leaves the screen blank — control test.
        /// </summary>
        [Test]
        public void NoBusError_ScreenRemainsBlank()
        {
            GenericBusErrorMockBus bus = new GenericBusErrorMockBus();
            bus.AddBusErrorRange(0x80000, 0xFFFFF);

            bus.WriteLong(0x00, 0x10000);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x08, 0x2000);

            // Program: just STOP (no unmapped access)
            bus.WriteWord(0x1000, 0x4E72);
            bus.WriteWord(0x1002, 0x2700);

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();

            cpu.ExecuteOneSafe(); // STOP

            // Screen should still be all zeros
            for (uint i = 0; i < ScreenWords; i++)
            {
                Assert.That(bus.ReadMemory16(ScreenBase + i * 2), Is.EqualTo((ushort)0),
                    $"Screen word {i} should remain zero when no bus error occurs");
            }
        }
    }
}
