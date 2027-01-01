//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The table of the steps of a raster line (<see cref="Vic2Line"/>) against the rules of the documents named there.
    /// </summary>
    [TestFixture]
    public sealed class Vic2LineTests
    {
        private const int Sprites = 8;

        /// <summary>
        /// The table has one step for each clock, in their order.
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        [Test]
        public void Steps_AreNumberedFromOne([Values(63, 64, 65)] int clocks)
        {
            Vic2Line line = LineOf(clocks);
            Assert.That(line.Clocks, Is.EqualTo(clocks));
            for (int i = 0; i < clocks; i++)
            {
                Assert.That(line.Steps[i].Clock, Is.EqualTo(i + 1));
            }
        }

        /// <summary>
        /// Refresh in clocks 11 to 15, graphics in 16 to 55, character pointers in 15 to 54, and BA for them from 12 on, on all
        /// chips ([B] 3.6.3, 3.7.2, 3.13).
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        [Test]
        public void ReadsOfThePicture_StandAtTheirClocks([Values(63, 64, 65)] int clocks)
        {
            Vic2Line line = LineOf(clocks);
            for (int i = 0; i < clocks; i++)
            {
                Vic2Step step = line.Steps[i];
                int clock = step.Clock;
                Assert.That(step.First == Vic2FirstHalf.Refresh, Is.EqualTo(clock is >= 11 and <= 15), step.ToString());
                Assert.That(step.First == Vic2FirstHalf.Graphics, Is.EqualTo(clock is >= 16 and <= 55), step.ToString());
                Assert.That(step.Second == Vic2SecondHalf.CharacterPointer, Is.EqualTo(clock is >= 15 and <= 54), step.ToString());
                Assert.That(step.BaForBadLine, Is.EqualTo(clock is >= 12 and <= 54), step.ToString());
            }
        }

        /// <summary>
        /// Each sprite has two clocks in a row: pointer and byte 1, then byte 2 and byte 3. They begin at the clocks of the line
        /// diagrams ([B] 3.6.3). BA is low for it in these two and the three before.
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        /// <param name="first">
        /// The clock with the pointer of sprite 0.
        /// </param>
        [TestCase(63, 58)]
        [TestCase(64, 59)]
        [TestCase(65, 59)]
        public void Sprites_ReadInTwoClocks_WithBaLowThreeClocksBefore(int clocks, int first)
        {
            Vic2Line line = LineOf(clocks);
            for (int sprite = 0; sprite < Sprites; sprite++)
            {
                int pointer = (first - 1 + (2 * sprite)) % clocks;
                Vic2Step one = line.Steps[pointer];
                Vic2Step two = line.Steps[(pointer + 1) % clocks];
                Assert.That(one.First, Is.EqualTo(Vic2FirstHalf.SpritePointer));
                Assert.That(one.Second, Is.EqualTo(Vic2SecondHalf.SpriteByte1));
                Assert.That(two.First, Is.EqualTo(Vic2FirstHalf.SpriteByte2));
                Assert.That(two.Second, Is.EqualTo(Vic2SecondHalf.SpriteByte3));
                Assert.That(one.Sprite, Is.EqualTo(sprite));
                Assert.That(two.Sprite, Is.EqualTo(sprite));
                for (int i = 0; i < clocks; i++)
                {
                    int after = (i - pointer + clocks + 3) % clocks;
                    bool low = (line.Steps[i].BaForSprites & (1 << sprite)) != 0;
                    Assert.That(low, Is.EqualTo(after < 5), "sprite " + sprite + ", " + line.Steps[i]);
                }
            }
        }

        /// <summary>
        /// Each action stands at the clock the documents give, on the 6569 ([B] 3.7.2, 3.8.1, 3.9, 3.12).
        /// </summary>
        /// <param name="action">
        /// The action.
        /// </param>
        /// <param name="first">
        /// Its clock.
        /// </param>
        /// <param name="last">
        /// Its last clock, if it comes in two.
        /// </param>
        [TestCase(Vic2StepActions.NextLine, 1, 1)]
        [TestCase(Vic2StepActions.StartFrame, 2, 2)]
        [TestCase(Vic2StepActions.LoadVideoCounter, 14, 14)]
        [TestCase(Vic2StepActions.ExpansionWriteDisturbs, 15, 15)]
        [TestCase(Vic2StepActions.AdvanceSprites, 16, 16)]
        [TestCase(Vic2StepActions.LeftBorder40, 16, 16)]
        [TestCase(Vic2StepActions.LeftBorder38, 17, 17)]
        [TestCase(Vic2StepActions.CheckSpriteDma, 55, 56)]
        [TestCase(Vic2StepActions.RightBorder38, 55, 55)]
        [TestCase(Vic2StepActions.RightBorder40, 56, 56)]
        [TestCase(Vic2StepActions.TurnExpansion, 56, 56)]
        [TestCase(Vic2StepActions.EndTextLine, 58, 58)]
        [TestCase(Vic2StepActions.CheckSpriteDisplay, 58, 58)]
        public void Actions_StandAtTheirClocks(Vic2StepActions action, int first, int last)
        {
            for (int i = 0; i < Vic2Line.Clocks63.Clocks; i++)
            {
                Vic2Step step = Vic2Line.Clocks63.Steps[i];
                Assert.That((step.Actions & action) != 0, Is.EqualTo(step.Clock >= first && step.Clock <= last), step.ToString());
            }
        }

        /// <summary>
        /// The longer lines have every action too, and only the two sprite checks stand at another clock.
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        /// <param name="display">
        /// The clock of the check for the sprite display.
        /// </param>
        [TestCase(64, 58)]
        [TestCase(65, 59)]
        public void LongerLines_HaveTheSameActions(int clocks, int display)
        {
            const Vic2StepActions Moved = Vic2StepActions.CheckSpriteDma | Vic2StepActions.CheckSpriteDisplay;
            Vic2Line line = LineOf(clocks);
            for (int i = 0; i < clocks; i++)
            {
                Vic2Step step = line.Steps[i];
                Vic2StepActions expected = i < 63 ? Vic2Line.Clocks63.Steps[i].Actions & ~Moved : Vic2StepActions.None;
                expected |= step.Clock is 56 or 57 ? Vic2StepActions.CheckSpriteDma : Vic2StepActions.None;
                expected |= step.Clock == display ? Vic2StepActions.CheckSpriteDisplay : Vic2StepActions.None;
                Assert.That(step.Actions, Is.EqualTo(expected), step.ToString());
            }
        }

        /// <summary>
        /// X goes up by 4 in each half of a clock. On 63 clocks it leaves out the last 8 of its 512 values, on 65 clocks it
        /// stands still for 8 dots ([B] 3.6.3).
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        /// <param name="firstX">
        /// X at clock 1.
        /// </param>
        /// <param name="values">
        /// How many values X takes.
        /// </param>
        [TestCase(63, 0x194, 504)]
        [TestCase(64, 0x19C, 512)]
        [TestCase(65, 0x19C, 512)]
        public void X_CountsTheDots(int clocks, int firstX, int values)
        {
            Vic2Line line = LineOf(clocks);
            Assert.That(line.Steps[0].FirstX, Is.EqualTo(firstX));
            Assert.That(line.Steps[12].SecondX, Is.Zero);
            Assert.That(line.Steps[13].FirstX, Is.EqualTo(4));
            int found = 0;
            for (int x = 0; x < 512; x++)
            {
                found += line.PlaceOfX(x) != Vic2Line.NoPlace ? 1 : 0;
            }
            Assert.That(found, Is.EqualTo(values));
        }

        /// <summary>
        /// The cell of a clock begins eight times the clock less 14 dots from X 0, in the window on all chips.
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        [Test]
        public void PlaceOfX_InTheWindow_IsTheCellOfTheClock([Values(63, 64, 65)] int clocks)
        {
            for (int x = 0; x < 0x180; x++)
            {
                Assert.That(LineOf(clocks).PlaceOfX(x), Is.EqualTo((13 * 8) + x));
            }
        }

        /// <summary>
        /// X $1F8 to $1FF is not met on 63 clocks ([B] 3.8.1).
        /// </summary>
        [Test]
        public void PlaceOfX_NotOnTheLine_IsNoPlace()
        {
            Assert.That(Vic2Line.Clocks63.PlaceOfX(0x1F7), Is.EqualTo((13 * 8) - 1));
            for (int x = 0x1F8; x < 0x200; x++)
            {
                Assert.That(Vic2Line.Clocks63.PlaceOfX(x), Is.EqualTo(Vic2Line.NoPlace));
            }
        }

        /// <summary>
        /// Never more than three sprites and never a sprite with a bad line want the bus in one clock.
        /// </summary>
        /// <param name="clocks">
        /// Length of the line.
        /// </param>
        [Test]
        public void Bus_IsWantedByFew([Values(63, 64, 65)] int clocks)
        {
            Vic2Line line = LineOf(clocks);
            for (int i = 0; i < clocks; i++)
            {
                Vic2Step step = line.Steps[i];
                Assert.That(BitOperations.PopCount(step.BaForSprites), Is.LessThanOrEqualTo(3));
                Assert.That(step.BaForBadLine && step.BaForSprites != 0, Is.False);
            }
        }

        /// <summary>
        /// A step says in words what it is.
        /// </summary>
        [Test]
        public void ToString_NamesTheReadsAndActions()
        {
            Assert.That(Vic2Line.Clocks63.Steps[57].ToString(),
                Is.EqualTo("clock 58: SpritePointer / SpriteByte1, sprite 0; EndTextLine, CheckSpriteDisplay"));
        }

        private static Vic2Line LineOf(int clocks)
        {
            return clocks switch
            {
                63 => Vic2Line.Clocks63,
                64 => Vic2Line.Clocks64,
                _ => Vic2Line.Clocks65,
            };
        }
    }
}
