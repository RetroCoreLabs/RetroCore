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
    /// What the machines and the front end rely on beside the behaviour of the chip: the signs for a new picture, its
    /// size, the text of the screen, one clock for one call. The contract is in the descriptions of the members.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2InterfaceTests
    {
        /// <summary>
        /// One new picture and one vertical sync in each frame ([B] 3.4, see <see cref="Vic2Bench"/>: 19656 clocks, or 17095);
        /// asking for the new picture clears the sign.
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void EachFrame_GivesOnePictureAndOneSync([Values] bool longLine)
        {
            const int Frames = 5;
            Vic2Bench bench = new Vic2Bench(longLine);
            int syncs = 0;
            int pictures = 0;
            bench.Chip.OnVsync += active => syncs += active ? 1 : 0;
            bench.Settle();
            _ = bench.Chip.HasNewFrame;
            syncs = 0;
            for (int i = 0; i < Frames * (longLine ? 17095 : 19656); i++)
            {
                bench.Tick();
                if (bench.Chip.HasNewFrame)
                {
                    pictures++;
                    Assert.That(bench.Chip.HasNewFrame, Is.False);
                }
            }
            Assert.That(syncs, Is.EqualTo(Frames));
            Assert.That(pictures, Is.EqualTo(Frames));
        }

        /// <summary>
        /// The picture has the size its timing names: 392 by 272, or 392 by 235.
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="width">
        /// Dots in a row.
        /// </param>
        /// <param name="height">
        /// Rows.
        /// </param>
        [TestCase(false, 392, 272)]
        [TestCase(true, 392, 235)]
        public void Picture_HasItsSize(bool longLine, int width, int height)
        {
            Vic2Timing timing = longLine ? Vic2Timing.Ntsc() : Vic2Timing.Pal();
            Assert.That(timing.VisibleWidth, Is.EqualTo(width));
            Assert.That(timing.VisibleHeight, Is.EqualTo(height));
            Vic2Bench bench = new Vic2Bench(longLine);
            bench.Settle();
            uint[]? dots = bench.Chip.GetDisplayBuffer();
            Assert.That(dots, Is.Not.Null);
            Assert.That(dots!.Length, Is.EqualTo(width * height));
        }

        /// <summary>
        /// The text of the screen: 25 lines of 40 characters from the video matrix, codes 1 to 26 as letters, 32 to 63 as the
        /// same signs as in ASCII; nothing in a bitmap mode. Reading it leaves registers and collisions alone.
        /// </summary>
        [Test]
        public void TextOfTheScreen_IsReadWithoutSideEffect()
        {
            Vic2Bench bench = new Vic2Bench();
            for (int i = 0; i < 1000; i++)
            {
                int code = i % 58;
                bench.Memory[0x400 + i] = (ushort)(code < 26 ? 1 + code : 32 + code - 26);
            }
            Array.Fill(bench.Memory, (ushort)0xFF, 0x800, 0x40);
            bench.Memory[0x7F8] = 0x20;
            bench.Memory[0x7F9] = 0x20;
            bench.PlaceSprite(0, 100, 100);
            bench.PlaceSprite(1, 100, 100);
            bench.Write(Vic2Bench.SpriteOn, 3);
            bench.Write(Vic2Bench.Pointers, 0x14);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Settle();
            string[] text = bench.Chip.ReadTextScreen();
            Assert.That(text.Length, Is.EqualTo(25));
            string wrong = string.Empty;
            for (int i = 0; i < 1000; i++)
            {
                int code = i % 58;
                char expected = (char)(code < 26 ? 'A' + code : ' ' + code - 26);
                Assert.That(text[i / 40].Length, Is.EqualTo(40));
                wrong += text[i / 40][i % 40] == expected ? string.Empty : "code " + bench.Memory[0x400 + i] + "; ";
            }
            Assert.That(wrong, Is.Empty);
            Assert.That(bench.Peek(Vic2Bench.SpriteHitSprite), Is.EqualTo(3));
            bench.Write(Vic2Bench.ControlY, 0x3B);
            bench.Settle();
            Assert.That(bench.Chip.ReadTextScreen(), Is.Empty);
        }

        /// <summary>
        /// A call of Clock is one clock of the chip, the same as a call of Tick.
        /// </summary>
        [Test]
        public void ClockAndTick_DoTheSame()
        {
            Vic2Bench bench = new Vic2Bench();
            int line = bench.RasterRead;
            for (int i = 0; i < 63 * 10; i++)
            {
                bench.Chip.Clock(default);
            }
            Assert.That(bench.RasterRead, Is.EqualTo(line + 10));
            for (int i = 0; i < 63 * 10; i++)
            {
                bench.Chip.Tick();
            }
            Assert.That(bench.RasterRead, Is.EqualTo(line + 20));
        }

        /// <summary>
        /// A chip that is reset in the middle of a frame is like a new one: the same registers and the same BA in every clock.
        /// </summary>
        [Test]
        public void Reset_MakesTheChipNew()
        {
            MOS6569 used = new MOS6569();
            MOS6569 fresh = new MOS6569();
            used.Reset();
            fresh.Reset();
            for (uint register = 0; register < 0x2F; register++)
            {
                used.Write(0xD000 + register, 0x5A);
            }
            for (int i = 0; i < 30000; i++)
            {
                used.Tick();
            }
            used.Reset();
            for (int i = 0; i < 1000; i++)
            {
                for (uint register = 0; register < 0x2F; register++)
                {
                    Assert.That(used.PeekByte(0xD000 + register), Is.EqualTo(fresh.PeekByte(0xD000 + register)), "register " + register);
                }
                Assert.That(used.BaActive, Is.EqualTo(fresh.BaActive));
                used.Tick();
                fresh.Tick();
            }
        }
    }
}
