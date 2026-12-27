//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The real TDV-2215 firmware from reset: the power-on ROM checksum, the frame-wait loop that
    /// follows it (VSYNC must arrive), and the screen after boot.
    /// </summary>
    [TestFixture]
    public class Tdv2215BootTests
    {
        /// <summary>The CPI AAh right after LDA 5E01h: A holds the finished ROM checksum there.</summary>
        private const uint ChecksumComparePc = 0x0B58;

        /// <summary>The error branch the firmware takes on a checksum mismatch (error 25).</summary>
        private const uint ChecksumErrorPc = 0x0B5D;

        /// <summary>The frame-wait loop: LDA 5DF5h ; ANA A ; JZ, released by the RST 7.5 VSYNC handler.</summary>
        private const uint FrameWaitLoopStart = 0x06D0;
        private const uint FrameWaitLoopEnd = 0x06D4;

        private static TDV2215Machine NewMachine()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory(); // ignore whatever setup image this box has saved
            machine.Reset();
            return machine;
        }

        private static bool RunUntilPc(TDV2215Machine machine, uint pc, long maxInstructions, out uint stoppedAt)
        {
            for (long i = 0; i < maxInstructions; i++)
            {
                machine.Run(1);
                if (machine.Intel8085.Registers.PC == pc)
                {
                    stoppedAt = pc;
                    return true;
                }
                if (machine.Intel8085.Registers.PC == ChecksumErrorPc)
                {
                    stoppedAt = ChecksumErrorPc;
                    return false;
                }
            }
            stoppedAt = machine.Intel8085.Registers.PC;
            return false;
        }

        [Test]
        public void PowerOnTest_RomChecksum_Is0xAA_WithoutAnyHook()
        {
            TDV2215Machine machine = NewMachine();
            bool reached = RunUntilPc(machine, ChecksumComparePc, 5_000_000, out uint stoppedAt);
            Assert.That(reached, Is.True, $"the firmware never reached the checksum compare at 0x0B58; PC = 0x{stoppedAt:X4}");
            Assert.That(machine.Intel8085.Registers.A, Is.EqualTo(0xAA), "power-on ROM checksum, a mismatch is the terminal's error 25");
        }

        [Test]
        public void AfterPowerOnTest_TheFirmwareGetsPastTheFrameWaitLoop()
        {
            TDV2215Machine machine = NewMachine();
            Assert.That(RunUntilPc(machine, ChecksumComparePc, 5_000_000, out _), Is.True);

            // The firmware goes round the frame-wait loop until RST 7.5 fires; with VSYNC wired it must
            // leave it again. Every instruction is looked at: a wait can be short, and where a coarser
            // look lands depends on how long the instructions take.
            int turns = 0;
            int waitsLeft = 0;
            bool waiting = false;
            uint previousPc = machine.Intel8085.Registers.PC;
            for (int i = 0; i < 800_000; i++)
            {
                machine.Run(1);
                uint pc = machine.Intel8085.Registers.PC;
                if (pc == FrameWaitLoopStart && previousPc == FrameWaitLoopEnd)
                {
                    waiting = true;
                    turns++;
                }
                else if (waiting && pc == FrameWaitLoopEnd + 3)
                {
                    waiting = false;
                    waitsLeft++;
                }
                previousPc = pc;
            }
            TestContext.Out.WriteLine(turns + " turns of the frame-wait loop, " + waitsLeft + " waits ended");
            Assert.That(turns, Is.GreaterThan(0), "the firmware never waited for a frame");
            Assert.That(waitsLeft, Is.GreaterThan(0), "the firmware stayed in the frame-wait loop: no VSYNC interrupt reached RST 7.5");
        }

        private static int CountLitPixels(TDV2215Machine machine)
        {
            uint[]? pixels = machine.Display.GetDisplayBuffer();
            if (pixels == null)
            {
                return 0;
            }
            int lit = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] != TdvDisplay.BackgroundColour) lit++;
            }
            return lit;
        }

        private static void AssertNoErrorNumberOnScreen(TDV2215Machine machine)
        {
            for (int row = 0; row < 25; row++)
            {
                string text = machine.Display.GetRowText(row);
                Assert.That(text, Does.Not.Contain("ERROR"), $"row {row}: {text}");
            }
        }

        [Test]
        public void AfterBoot_TheCursorBlinks_AndNoErrorNumberIsShown()
        {
            TDV2215Machine machine = NewMachine();
            machine.Run(3_000_000);
            AssertNoErrorNumberOnScreen(machine);

            // A booted terminal shows an empty page and a blinking cursor (the board's BLKFRQ: 20
            // frames a period, the line cursor lit for 12 of them). Within 60 frames the cursor
            // must be in its lit phase at least once.
            int lit = 0;
            for (int frame = 0; frame < 60 && lit == 0; frame++)
            {
                machine.Run(100_000);
                lit = CountLitPixels(machine);
            }
            Assert.That(lit, Is.GreaterThan(0), "no pixel lit after boot: the display is not being rendered, or the cursor never shows");
        }

        [Test]
        public void ModeTwice_OpensTheSetupMenu_OnScreen()
        {
            TDV2215Machine machine = NewMachine();
            machine.Run(3_000_000);

            // MODE, MODE from the keyboard (Alt+M twice), with time for the firmware to take each key.
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.Run(300_000);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.KeyUp(HostKey.LeftAlt);
            machine.Run(3_000_000);

            int lettersOnScreen = 0;
            System.Text.StringBuilder screen = new System.Text.StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                string text = machine.Display.GetRowText(row);
                screen.Append(row.ToString("D2")).Append(": ").Append(text.TrimEnd('.')).Append('\n');
                for (int i = 0; i < text.Length; i++)
                {
                    if (char.IsLetter(text[i])) lettersOnScreen++;
                }
            }
            TestContext.Out.WriteLine(screen.ToString());
            // The setup screen header: "T D V   2 2 1 5" on row 2 and "Rev. Lev. 11 / 1" on row 4.
            Assert.That(lettersOnScreen, Is.GreaterThan(5), "the setup screen did not appear in the character RAM:\n" + screen);
            Assert.That(machine.Display.GetRowText(2), Does.Contain("T D V   2 2 1 5"), screen.ToString());
            Assert.That(machine.Display.GetRowText(4), Does.Contain("Rev. Lev."), screen.ToString());
        }

        [Test]
        public void Reset_BringsTheCpuBackToZero_AndTheFirmwareBootsAgain()
        {
            TDV2215Machine machine = NewMachine();
            machine.Run(200_000);
            Assert.That(machine.Intel8085.Registers.PC, Is.Not.EqualTo(0u));
            machine.Reset();
            Assert.That(machine.Intel8085.Registers.PC, Is.EqualTo(0u));
            Assert.That(RunUntilPc(machine, ChecksumComparePc, 5_000_000, out _), Is.True);
        }
    }
}
