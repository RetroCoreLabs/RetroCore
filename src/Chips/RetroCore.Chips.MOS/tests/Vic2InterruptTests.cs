//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The line counter, the raster interrupt and the four interrupt flags: [B] 3.6.3 and 3.12 (see
    /// <see cref="Vic2Bench"/>).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2InterruptTests
    {
        private const int RasterFlag = 1;
        private const int GraphicsFlag = 2;
        private const int SpriteFlag = 4;
        private const int PenFlag = 8;

        /// <summary>
        /// The line number goes up in clock 1 of every line but line 0; there it still shows the last line in
        /// clock 1 and becomes 0 in clock 2 ([B] 3.6.3, 3.12).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void LineNumber_InEveryClockOfTheFrame([Values] bool longLine)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            string wrong = string.Empty;
            for (int i = 0; i < bench.Lines * bench.ClocksPerLine; i++)
            {
                bench.Tick();
                int expected = bench.Line == 0 && bench.Clock == 1 ? bench.Lines - 1 : bench.Line;
                if (bench.RasterRead != expected && wrong.Length < 500)
                {
                    wrong += "line " + bench.Line + " clock " + bench.Clock + ": " + bench.RasterRead + "; ";
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// For each of the 512 values of the interrupt line: the flag comes once in a frame, in clock 1 of that
        /// line, for line 0 in clock 2, and never for a line that does not exist ([B] 3.12).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void EveryInterruptLine_GivesOneInterrupt_InItsClock([Values] bool longLine)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            string wrong = string.Empty;
            bench.NextFrame();
            bench.RunTo(10, 30);
            for (int target = 0; target < 512; target++)
            {
                bench.Write(Vic2Bench.Raster, target & 0xFF);
                bench.Write(Vic2Bench.ControlY, (target >> 1) & 0x80);
                bench.Write(Vic2Bench.Flags, 0x0F);
                int count = 0;
                int clocks = bench.Lines * bench.ClocksPerLine;
                // The rest of line 10, where the present line may just have been written, does not count.
                bench.Ticks(1);
                bench.Write(Vic2Bench.Flags, 0x0F);
                for (int i = 1; i < clocks; i++)
                {
                    bench.Tick();
                    if ((bench.Peek(Vic2Bench.Flags) & RasterFlag) != 0)
                    {
                        count++;
                        if (bench.Line != target || bench.Clock != (target == 0 ? 2 : 1))
                        {
                            wrong += wrong.Length < 500 ? target + " came in line " + bench.Line + " clock " + bench.Clock + "; " : string.Empty;
                        }
                        bench.Write(Vic2Bench.Flags, RasterFlag);
                    }
                }
                // One frame from line 10 clock 31 holds every line but the start of line 10 itself.
                int expected = target < bench.Lines ? 1 : 0;
                bench.Ticks(bench.ClocksPerLine);
                bench.RunTo(10, 30);
                if (count != expected && wrong.Length < 500)
                {
                    wrong += target + " came " + count + " times; ";
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The present line written into the interrupt line in any clock of a line gives the interrupt at once
        /// ([B] 3.12), through $D012 as well as through bit 7 of $D011.
        /// A write in the last clock is compared with the line that begins (program rasterirq_hold of the C64 test programs).
        /// </summary>
        /// <param name="ninthBit">
        /// Change bit 8 only, with $D011.
        /// </param>
        /// <param name="from">
        /// The first clock tried.
        /// </param>
        /// <param name="to">
        /// The last clock tried.
        /// </param>
        [TestCase(false, 1, 62)]
        [TestCase(true, 1, 62)]
        public void PresentLine_WrittenInAnyClock_InterruptsAtOnce(bool ninthBit, int from, int to)
        {
            Vic2Bench bench = new Vic2Bench();
            string wrong = string.Empty;
            for (int clock = from; clock <= to; clock++)
            {
                int line = ninthBit ? 0x120 : 0x90;
                bench.Write(Vic2Bench.Raster, ninthBit ? 0x20 : 0x91);
                bench.Write(Vic2Bench.ControlY, 0);
                bench.Tick();
                bench.RunTo(line, clock);
                bench.Write(Vic2Bench.Flags, 0x0F);
                Assert.That(bench.Peek(Vic2Bench.Flags) & RasterFlag, Is.Zero);
                if (ninthBit)
                {
                    bench.Write(Vic2Bench.ControlY, 0x80);
                }
                else
                {
                    bench.Write(Vic2Bench.Raster, line);
                }
                bench.Tick();
                wrong += (bench.Peek(Vic2Bench.Flags) & RasterFlag) != 0 ? string.Empty : "clock " + clock + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// After the interrupt of a line the flag, once cleared, stays clear for the rest of the line when nothing is
        /// written, and a line written after it has passed waits for the next frame ([B] 3.12).
        /// </summary>
        [Test]
        public void LineThatHasInterrupted_DoesNotInterruptAgain()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.Raster, 0x90);
            bench.NextFrame();
            bench.RunTo(0x90, 1);
            Assert.That(bench.Peek(Vic2Bench.Flags) & RasterFlag, Is.EqualTo(RasterFlag));
            bench.Write(Vic2Bench.Flags, RasterFlag);
            int count = 0;
            for (int i = 1; i < bench.Lines * bench.ClocksPerLine; i++)
            {
                bench.Tick();
                count += (bench.Peek(Vic2Bench.Flags) & RasterFlag) != 0 ? 1 : 0;
            }
            Assert.That(count, Is.Zero);
            bench.Tick();
            Assert.That(bench.Peek(Vic2Bench.Flags) & RasterFlag, Is.EqualTo(RasterFlag), "the next frame");
        }

        /// <summary>
        /// Another line written, and then the present one again in the same line: at most one interrupt in each
        /// line ([B] 3.12: the comparison interrupts once per line).
        /// </summary>
        [Test]
        public void PresentLine_WrittenAgainInTheSameLine_GivesNoSecondInterrupt()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.Raster, 0x90);
            bench.NextFrame();
            bench.RunTo(0x90, 10);
            bench.Write(Vic2Bench.Flags, RasterFlag);
            bench.Tick();
            bench.Write(Vic2Bench.Raster, 0x95);
            bench.Tick();
            bench.Write(Vic2Bench.Raster, 0x90);
            bench.Tick();
            Assert.That(bench.Peek(Vic2Bench.Flags) & RasterFlag, Is.Zero);
        }

        /// <summary>
        /// All 16 sets of flags with all 16 masks: bit 7 of $D019 and the output are on when a flag is set whose
        /// mask bit is set, and only then ([B] 3.12). The unused bits read 1 ([B] 3.2).
        /// </summary>
        [Test]
        public void EveryFlagSet_WithEveryMask_DrivesTheOutput()
        {
            string wrong = string.Empty;
            for (int flags = 15; flags >= 0; flags--)
            {
                Vic2Bench bench = new Vic2Bench();
                SetAllFlags(bench);
                bench.Write(Vic2Bench.Flags, 15 & ~flags);
                for (int mask = 0; mask < 16; mask++)
                {
                    bench.Write(Vic2Bench.Mask, mask);
                    bool active = (flags & mask) != 0;
                    int expected = flags | 0x70 | (active ? 0x80 : 0);
                    bench.Tick();
                    if (bench.Read(Vic2Bench.Flags) != expected || bench.Chip.FlagIrq != active)
                    {
                        wrong += "flags " + flags + " mask " + mask + ": " + bench.Read(Vic2Bench.Flags) + " " + bench.Chip.FlagIrq + "; ";
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Writing $D019 clears the flags whose bits are 1 in the value and no others, for all 256 values
        /// ([B] 3.12).
        /// </summary>
        [Test]
        public void EveryValueWrittenToTheFlags_ClearsItsOwnBits()
        {
            Vic2Bench bench = new Vic2Bench();
            int wrong = 0;
            for (int value = 0; value < 256; value++)
            {
                if ((value & 15) == 0)
                {
                    bench = new Vic2Bench();
                }
                SetAllFlags(bench);
                Assert.That(bench.Read(Vic2Bench.Flags) & 15, Is.EqualTo(15));
                bench.Write(Vic2Bench.Flags, value);
                wrong += (bench.Read(Vic2Bench.Flags) & 15) == (15 & ~value) ? 0 : 1;
            }
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// Both collision flags: set by the first collision after the register was empty, not by later ones until
        /// the register is read; reading the register does not clear the flag ([B] 3.8.2, 3.12; for the last also
        /// the text of the test program spritecollclear, "read of the register does not clear the interrupt").
        /// </summary>
        /// <param name="register">
        /// $D01E or $D01F.
        /// </param>
        /// <param name="flag">
        /// Its flag.
        /// </param>
        [TestCase(Vic2Bench.SpriteHitSprite, SpriteFlag)]
        [TestCase(Vic2Bench.SpriteHitGraphics, GraphicsFlag)]
        public void CollisionFlag_ComesOnce_UntilTheRegisterIsRead(int register, int flag)
        {
            Vic2Bench bench = new Vic2Bench();
            SetAllFlags(bench);
            Assert.That(bench.Peek(register), Is.EqualTo(3));
            Assert.That(bench.Peek(Vic2Bench.Flags) & flag, Is.EqualTo(flag));

            bench.Write(Vic2Bench.Flags, 0x0F);
            bench.Tick();
            bench.RunTo(180, 1);
            Assert.That(bench.Peek(Vic2Bench.Flags) & flag, Is.Zero, "the register was not read");

            bench.Read(register);
            bench.Tick();
            bench.RunTo(180, 1);
            Assert.That(bench.Peek(Vic2Bench.Flags) & flag, Is.EqualTo(flag), "the register had been read");
            bench.Read(register);
            Assert.That(bench.Peek(Vic2Bench.Flags) & flag, Is.EqualTo(flag), "reading leaves the flag");
        }

        /// <summary>
        /// The flags come without their mask bits too; the mask only cuts the output ([B] 3.12).
        /// </summary>
        [Test]
        public void FlagsComeWithoutTheMask()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.Mask, 0);
            SetAllFlags(bench);
            Assert.That(bench.Peek(Vic2Bench.Flags), Is.EqualTo(0x70 | RasterFlag | GraphicsFlag | SpriteFlag | PenFlag));
            Assert.That(bench.Chip.FlagIrq, Is.False);
        }

        /// <summary>
        /// The event reports each change of the output once: on in the clock of the interrupt, off when the program
        /// clears the flag, never while a second flag still holds it ([B] 3.12; the event is a member of the chip class).
        /// </summary>
        [Test]
        public void OutputEvent_ReportsEachChangeOnce()
        {
            Vic2Bench bench = new Vic2Bench();
            string changes = string.Empty;
            bench.Chip.OnInterruptChanged += on => changes += (on ? "on " : "off ") + bench.Line + "; ";
            bench.Write(Vic2Bench.Mask, 0x0F);
            SetAllFlags(bench);
            changes = string.Empty;
            bench.Write(Vic2Bench.Flags, RasterFlag);
            bench.Tick();
            bench.Write(Vic2Bench.Flags, PenFlag | SpriteFlag);
            bench.Tick();
            Assert.That(changes, Is.Empty, "the fourth flag is still set");
            bench.Write(Vic2Bench.Flags, GraphicsFlag);
            bench.Tick();
            Assert.That(changes, Is.EqualTo("off 180; "));
            bench.Write(Vic2Bench.Raster, 190);
            bench.RunTo(200, 1);
            Assert.That(changes, Is.EqualTo("off 180; on 190; "));
        }

        // Runs through a frame in which all four sources come: sprites 0 and 1 on each other and on foreground in
        // line 151, the light pen in line 160, the raster line 170. Ends in line 180.
        private static void SetAllFlags(Vic2Bench bench)
        {
            Array.Fill(bench.Memory, (ushort)0xFF);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.ControlX, 0x08);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.Raster, 170);
            bench.PlaceSprite(0, 100, 150);
            bench.PlaceSprite(1, 100, 150);
            bench.Write(Vic2Bench.SpriteOn, 3);
            bench.Chip.SetLightPen(false);
            bench.NextFrame();
            bench.RunTo(20, 1);
            bench.Read(Vic2Bench.SpriteHitSprite);
            bench.Read(Vic2Bench.SpriteHitGraphics);
            bench.RunTo(160, 20);
            bench.Chip.SetLightPen(true);
            bench.RunTo(180, 1);
        }
    }
}
