//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// RETT restores P, L and B from the trap-handler frame at B (ND-05.009.4 section 13.11:
    /// arg2 = resume P at B+24, arg3 = L at B+28, arg4 = pre-trap B at B+32).
    /// </summary>
    /// <remarks>
    /// B31 cause 3 (ND5000UC BUGS.md, 2026-09-27). The B restore is the `D,DAC,REG05` word
    /// RETT_USTS+16 (0o14504), which loads B from the address unit's result; the emulator kept
    /// that destination as a dead latch, so B stayed at the handler frame after RETT (and after
    /// ENTT it never moved to THA+256 in the first place). <see cref="EnttReadTraceDiagTests"/>
    /// only counted RETT's reads; this fixture asserts the three registers.
    /// </remarks>
    [TestFixture]
    public class RettRestoresFrameTests
    {
        private const int RettEntry = 456;   // 0o710, DispatchMapB30 map[0x83]
        private const uint FrameB = 0x2000;
        private const uint Tha = 0x5000;

        [Test]
        public void Rett_RestoresP_L_B_FromTheFrameAtB()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;

            const uint TrappingP = 0x00006100;
            const uint ResumeP = 0x00006100;   // Before/During class: retry the trapping instruction
            const uint SavedL = 0x00006200;
            const uint SavedB = 0x00001A40;
            const uint SavedTos = 0x00001F00;

            // PCB: THA and "inside trap handler" (pcb_ith), the two cells RETT consults first
            // (Rett_WhichBaseDoesItRestoreFrom seeds the same two).
            mem.Write(0xB6, 4, Tha);
            mem.Write(0xBB, 1, 1);

            // The trap-handler frame, laid out as ENTT builds it (functional Entt.cs, Table 5).
            mem.Write(FrameB + 0, 4, 0);            // PREVB
            mem.Write(FrameB + 4, 4, 0);            // RETA
            mem.Write(FrameB + 8, 4, FrameB + 0xDC); // SP
            mem.Write(FrameB + 12, 4, 0);           // AUX
            mem.Write(FrameB + 16, 4, 50);          // N
            mem.Write(FrameB + 20, 4, TrappingP);   // arg1
            mem.Write(FrameB + 24, 4, ResumeP);     // arg2
            mem.Write(FrameB + 28, 4, SavedL);      // arg3
            mem.Write(FrameB + 32, 4, SavedB);      // arg4
            mem.Write(FrameB + 100, 4, SavedTos);   // arg21 TOS
            mem.Write(FrameB + 112, 4, Tha);        // arg24 THA

            cpu.Regs.B = FrameB;
            cpu.Regs.L = 0;
            cpu.Regs.P = 0x7000;
            cpu.State.Mpc = RettEntry;

            int ticks = 0;
            for (; ticks < 3000; ticks++)
            {
                cpu.Tick();
                if (cpu.Regs.B == SavedB && cpu.Regs.L == SavedL && (cpu.Regs.P == ResumeP || cpu.Regs.P == ResumeP + 1))
                {
                    break;
                }
            }
            TestContext.Out.WriteLine($"after {ticks} ticks: P=0x{cpu.Regs.P:X8} L=0x{cpu.Regs.L:X8} B=0x{cpu.Regs.B:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}");

            Assert.That(cpu.Regs.B, Is.EqualTo(SavedB), "B must come back from arg4 (B+32) - the D,DAC,REG05 commit at RETT_USTS+16");
            Assert.That(cpu.Regs.L, Is.EqualTo(SavedL), "L must come back from arg3 (B+28)");
            Assert.That(cpu.Regs.P == ResumeP || cpu.Regs.P == ResumeP + 1, Is.True, $"P must come back from arg2 (B+24) = 0x{ResumeP:X8}, got 0x{cpu.Regs.P:X8}");
        }
    }
}
