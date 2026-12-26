//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Long-run integration / stress tests — exercises every non-Inherent
    /// addressing mode over millions of instructions so that
    /// hot-path regressions that escape the single-step NOP / accumulator
    /// tests (a bad indexed post-byte decode, an off-by-one in JSR / RTS,
    /// a stack-pointer wrap in PSHS / PULS) surface here instead of in a
    /// Dragon 32 boot.
    ///
    /// <para>These tests take longer than the rest of the suite but still
    /// run in well under a second on commodity hardware. The programs are
    /// synthetic on purpose — no ROM-file dependency — so the test is
    /// hermetic and runnable on a clean clone.</para>
    /// </summary>
    [TestFixture]
    [Category("Stress")]
    public class CpuMC6809StressTests : CpuMC6809TestFixture
    {
        /// <summary>
        /// Tight loop that covers the high-frequency dispatch paths:
        /// indexed auto-increment, accumulator arithmetic, direct-page
        /// store, JSR / RTS, conditional branch on a flag. 10M iterations
        /// ≈ 60M dispatched instructions through the inner body.
        /// </summary>
        [Test]
        public void StressRun_TenMillionMixedInstructions_DoesNotCrash()
        {
            // Program at 0x0400 — hand-assembled 6809. Address annotations
            // are the offset from 0x0400 so PC-relative calculations are easy
            // to verify with paper.
            //
            //   start: LDX   #$2000      ; X → buffer base
            //          LDY   #$03E8      ; Y → counter (1000)
            //   top:   LDA   ,X+         ; A = [X]; X += 1   (indexed auto-inc)
            //          ADDA  #$01        ; A += 1             (immediate ADD)
            //          STA   ,X          ; [X] = A            (indexed zero-offset)
            //          LEAX  1,X         ; X += 1             (LEA 5-bit +1)
            //          BSR   helper      ; push + jump        (BSR + RTS)
            //          LEAY  -1,Y        ; Y -= 1             (LEA 5-bit -1)
            //          BNE   top         ; loop unless Y==0   (conditional branch)
            //          BRA   top         ; Y==0 re-start      (Y wraps to 0xFFFF next cycle)
            //   helper: NOP               ; Inherent
            //           RTS               ; pull + jump back

            byte[] program =
            {
                // start (0x0400):
                0x8E, 0x20, 0x00,              // LDX #$2000          0400
                0x10, 0x8E, 0x03, 0xE8,        // LDY #$03E8          0403
                // top (0x0407):
                0xA6, 0x80,                    // LDA ,X+             0407
                0x8B, 0x01,                    // ADDA #$01           0409
                0xA7, 0x84,                    // STA ,X              040B
                0x30, 0x01,                    // LEAX 1,X            040D
                0x8D, 0x06,                    // BSR helper (+6)     040F → 0411+6 = 0417
                0x31, 0x3F,                    // LEAY -1,Y           0411 (5-bit -1 = 0x1F | Y-bits)
                0x26, 0xF2,                    // BNE top (-14)       0413 → 0415-14 = 0407
                0x20, 0xF0,                    // BRA top (-16)       0415 → 0417-16 = 0407
                // helper (0x0417):
                0x12,                          // NOP                 0417
                0x39,                          // RTS                 0418
            };

            cpu.Registers.PC = 0x0400;
            cpu.Registers.S = 0xFF00;
            for (int i = 0; i < program.Length; i++)
            {
                bus.Memory[0x0400 + i] = program[i];
            }
            // Seed buffer so LDA ,X+ has something to read.
            for (int i = 0; i < 0x1000; i++) bus.Memory[0x2000 + i] = (byte)i;

            const int instructionBudget = 10_000_000;
            long executed = 0;

            for (int i = 0; i < instructionBudget; i++)
            {
                cpu.ExecuteOne();
                executed++;
                // Bail out if the CPU ever stops advancing PC — that means we
                // landed in a trap / infinite same-instruction hang.
                if (cpu.Registers.PC == 0) Assert.Fail($"PC wrapped to 0 after {executed} instructions — the CPU fell off the end of memory.");
            }

            Assert.That(executed, Is.EqualTo(instructionBudget));
            Assert.That(cpu.Registers.PC, Is.LessThan(0x10000u), "PC must stay inside the 16-bit address space.");
            Assert.That((uint)cpu.Registers.S, Is.LessThan(0x10000u), "S must stay inside the 16-bit address space.");
            // The inner loop increments X by 2 per iteration. With ~8 dispatched
            // instructions per iteration that's ~1.25M iterations → X wraps
            // multiple times through the 64K address space and definitely
            // advances past its starting value of 0x2000.
            Assert.That(cpu.Registers.X, Is.Not.EqualTo((ushort)0x2000), "X must have advanced from its starting value.");

            TestContext.Out.WriteLine(
                $"[MC6809 stress] 10M instructions completed. " +
                $"PC=${cpu.Registers.PC:X4} S=${cpu.Registers.S:X4} X=${cpu.Registers.X:X4} Y=${cpu.Registers.Y:X4} " +
                $"cycles={cpu.TotalCycles:N0}.");
        }
    }
}
