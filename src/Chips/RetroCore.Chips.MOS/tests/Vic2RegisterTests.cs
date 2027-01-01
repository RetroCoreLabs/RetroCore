//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The register block: [B] 3.2 (see <see cref="Vic2Bench"/>), table of the registers and the notes below it.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2RegisterTests
    {
        private const uint Base = 0xD000;
        private const int Registers = 0x2F;

        // The bits of each register that read as 1 because nothing is there ([B] 3.2, bits shown as "-").
        private static int UnusedBits(int register)
        {
            switch (register)
            {
                case Vic2Bench.ControlX:
                    return 0xC0;
                case Vic2Bench.Pointers:
                    return 0x01;
                case Vic2Bench.Flags:
                    return 0x70;
                case Vic2Bench.Mask:
                    return 0xF0;
                default:
                    return register >= Vic2Bench.BorderColour ? 0xF0 : 0;
            }
        }

        // Registers that do not give back what was written: line, light pen, flags, collisions, and $D011 for its bit 7.
        private static bool GivesBackWhatIsWritten(int register)
        {
            return register != Vic2Bench.ControlY && register != Vic2Bench.Raster && register != Vic2Bench.PenX
                && register != Vic2Bench.PenY && register != Vic2Bench.Flags && register != Vic2Bench.SpriteHitSprite
                && register != Vic2Bench.SpriteHitGraphics;
        }

        /// <summary>
        /// Every value of every plain register reads back with its unused bits as 1, written and read at any of
        /// the 16 places where the block shows between $D000 and $D3FF ([B] 3.2).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void EveryRegister_GivesBackEveryValue_AtEveryMirror([Values] bool longLine)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            string wrong = string.Empty;
            int tried = 0;
            for (int register = 0; register < Registers; register++)
            {
                if (!GivesBackWhatIsWritten(register))
                {
                    continue;
                }
                tried++;
                for (int value = 0; value < 256; value++)
                {
                    uint writeAt = Base + (uint)(((value & 15) * 64) + register);
                    bench.Chip.Write(writeAt, (byte)value);
                    for (uint mirror = 0; mirror < 16; mirror++)
                    {
                        uint readAt = Base + (mirror * 64) + (uint)register;
                        int found = bench.Chip.Read(readAt);
                        if (found != (value | UnusedBits(register)) || bench.Chip.PeekByte(readAt) != found)
                        {
                            wrong += wrong.Length < 500 ? "$" + readAt.ToString("X4") + " with " + value + " gives " + found + "; " : string.Empty;
                        }
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
            Assert.That(tried, Is.EqualTo(40), "47 registers without the seven that read otherwise");
        }

        /// <summary>
        /// Bits 6-0 of $D011 read back; bit 7 is bit 8 of the present line, whatever was written ([B] 3.2).
        /// </summary>
        [Test]
        public void ControlRegister1_GivesBackSevenBits_AndTheNinthBitOfTheLine()
        {
            Vic2Bench bench = new Vic2Bench();
            int wrong = 0;
            for (int half = 0; half < 2; half++)
            {
                bench.RunTo(half == 0 ? 100 : 300, 5);
                for (int value = 0; value < 256; value++)
                {
                    bench.Write(Vic2Bench.ControlY, value);
                    wrong += bench.Read(Vic2Bench.ControlY) == ((value & 0x7F) | (half << 7)) ? 0 : 1;
                }
            }
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// $D012 gives the present line and not the interrupt line written there ([B] 3.2, 3.12).
        /// </summary>
        [Test]
        public void RasterRegister_GivesTheLine_WhateverIsWritten()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.RunTo(100, 5);
            int wrong = 0;
            for (int value = 0; value < 256; value++)
            {
                bench.Write(Vic2Bench.Raster, value);
                wrong += bench.Read(Vic2Bench.Raster) == 100 ? 0 : 1;
            }
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// The light pen registers cannot be written ([B] 3.2: they are latches of the light pen), nor the
        /// collision registers ([B] 3.2, note on $D01E and $D01F), empty or not.
        /// </summary>
        [Test]
        public void LatchRegisters_CannotBeWritten()
        {
            Vic2Bench bench = new Vic2Bench();
            FillLatches(bench);
            int wrong = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int value = 0; value < 256; value++)
                {
                    bench.Write(Vic2Bench.PenX, value);
                    bench.Write(Vic2Bench.PenY, value);
                    bench.Write(Vic2Bench.SpriteHitSprite, value);
                    bench.Write(Vic2Bench.SpriteHitGraphics, value);
                    wrong += bench.Peek(Vic2Bench.PenX) == 0x1E ? 0 : 1;
                    wrong += bench.Peek(Vic2Bench.PenY) == 200 ? 0 : 1;
                    wrong += bench.Peek(Vic2Bench.SpriteHitSprite) == (pass == 0 ? 3 : 0) ? 0 : 1;
                    wrong += bench.Peek(Vic2Bench.SpriteHitGraphics) == (pass == 0 ? 3 : 0) ? 0 : 1;
                }
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.Tick();
                bench.Read(Vic2Bench.SpriteHitGraphics);
                bench.Tick();
            }
            Assert.That(wrong, Is.Zero);
        }

        // Two sprites over foreground in line 151, a light pen edge in clock 20 of line 200.
        private static void FillLatches(Vic2Bench bench)
        {
            Array.Fill(bench.Memory, (ushort)0xFF);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.ControlX, 0x08);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.PlaceSprite(0, 100, 150);
            bench.PlaceSprite(1, 100, 150);
            bench.Write(Vic2Bench.SpriteOn, 3);
            bench.Settle();
            bench.RunTo(200, 20);
            bench.Chip.SetLightPen(true);
            bench.Tick();
        }

        /// <summary>
        /// $D02F to $D03F give $FF and writing them changes nothing, neither there nor in the 47 registers
        /// ([B] 3.2, last note).
        /// </summary>
        [Test]
        public void UnusedAddresses_GiveFF_AndDoNothing()
        {
            Vic2Bench bench = new Vic2Bench();
            FillLatches(bench);
            byte[] before = new byte[Registers];
            for (int register = 0; register < Registers; register++)
            {
                before[register] = bench.Peek(register);
            }
            int wrong = 0;
            for (int register = Registers; register < 0x40; register++)
            {
                for (int value = 0; value < 256; value++)
                {
                    bench.Write(register, value);
                    wrong += bench.Read(register) == 0xFF && bench.Peek(register) == 0xFF ? 0 : 1;
                }
            }
            for (int register = 0; register < Registers; register++)
            {
                wrong += bench.Peek(register) == before[register] ? 0 : 1;
            }
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// Writing one register leaves all the others as they were ([B] 3.2: each has its own bits).
        /// </summary>
        [Test]
        public void EveryRegister_IsItsOwn()
        {
            Vic2Bench bench = new Vic2Bench();
            int wrong = 0;
            for (int written = 0; written < Registers; written++)
            {
                for (int register = 0; register < Registers; register++)
                {
                    bench.Write(register, (register * 37) & 0x7F);
                }
                bench.Write(Vic2Bench.Flags, 0x0F);
                bench.Write(written, ~(written * 37) & 0x7F);
                for (int register = 0; register < Registers; register++)
                {
                    if (register != written && GivesBackWhatIsWritten(register))
                    {
                        wrong += bench.Read(register) == (((register * 37) & 0x7F) | UnusedBits(register)) ? 0 : 1;
                    }
                }
            }
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// Looking at a register gives what reading gives and changes nothing; reading $D01E or $D01F empties that
        /// one and leaves the other ([B] 3.8.2; members of the chip class: PeekByte has no side effect).
        /// </summary>
        [Test]
        public void Peek_GivesWhatReadGives_AndOnlyReadEmptiesTheCollisions()
        {
            Vic2Bench bench = new Vic2Bench();
            FillLatches(bench);
            int wrong = 0;
            for (int register = 0; register < 0x40; register++)
            {
                bench.Tick();
                byte looked = bench.Peek(register);
                wrong += bench.Peek(register) == looked ? 0 : 1;
                if (register == Vic2Bench.SpriteHitGraphics)
                {
                    Assert.That(looked, Is.EqualTo(3), "$D01F is still full after $D01E was read");
                }
                wrong += bench.Read(register) == looked ? 0 : 1;
            }
            bench.Tick();
            Assert.That(wrong, Is.Zero);
            Assert.That(bench.Read(Vic2Bench.SpriteHitSprite), Is.Zero);
            Assert.That(bench.Read(Vic2Bench.SpriteHitGraphics), Is.Zero);
        }

        /// <summary>
        /// The bit RES of $D016 does nothing on these chips ([B] 3.2, note on RES).
        /// </summary>
        [Test]
        public void ResetBit_DoesNothing()
        {
            Vic2Bench plain = new Vic2Bench();
            Vic2Bench withBit = new Vic2Bench();
            new Vic2Numbers(20).Fill(plain.Memory);
            new Vic2Numbers(20).Fill(withBit.Memory);
            plain.Write(Vic2Bench.ControlY, 0x1B);
            withBit.Write(Vic2Bench.ControlY, 0x1B);
            plain.Write(Vic2Bench.ControlX, 0x08);
            withBit.Write(Vic2Bench.ControlX, 0x28);
            Vic2Picture first = plain.Draw();
            Vic2Picture second = withBit.Draw();
            int wrong = 0;
            for (int line = plain.FirstPictureLine; line < plain.EndPictureLine; line++)
            {
                for (int x = first.Left; x < first.Right; x++)
                {
                    wrong += first.At(x, line) == second.At(x, line) ? 0 : 1;
                }
            }
            Assert.That(wrong, Is.Zero);
            Assert.That(withBit.BaOfLine(99), Is.EqualTo(plain.BaOfLine(99)));
        }

        /// <summary>
        /// The chip answers at the address given to it (constructor of the chip class).
        /// </summary>
        [Test]
        public void ChipAtAnotherAddress_AnswersThere()
        {
            MOS6569 chip = new MOS6569(0x4000, "second");
            chip.Reset();
            chip.Write(0x4020, 5);
            Assert.That(chip.Read(0x4020), Is.EqualTo(0xF5));
            Assert.That(chip.Read(0x4060), Is.EqualTo(0xF5));
        }
    }
}
