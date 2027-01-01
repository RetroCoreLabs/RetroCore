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
    /// The BA output in every clock, against the diagrams of [B] 3.6.3 (see <see cref="Vic2Bench"/>).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2BusRequestTests
    {
        private const int BandLines = 24;

        /// <summary>
        /// BA is low for each of the 256 combinations of sprites from three clocks before the first byte to the
        /// last, and in clocks 12 to 54 of a bad line ([B] 2.4.3, 3.6.3).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="picture">
        /// With bad lines or without.
        /// </param>
        /// <param name="later">
        /// The later chip has the same BA.
        /// </param>
        [Test]
        public void EverySpriteCombination_HoldsBaAsInTheDiagram([Values] bool longLine, [Values] bool picture, [Values] bool later)
        {
            Vic2Bench bench = new Vic2Bench(longLine, later);
            Vic2Documented documented = new Vic2Documented(longLine) { Den = picture };
            bench.Write(Vic2Bench.ControlY, picture ? 0x1B : 0x0B);
            bench.Settle();
            string wrong = string.Empty;
            for (int mask = 0; mask < 256; mask++)
            {
                if (bench.Line > 245 - BandLines)
                {
                    bench.NextFrame();
                }
                if (bench.Line < 40)
                {
                    bench.RunTo(40, 10);
                }
                int top = bench.Line;
                documented.Sprites = mask;
                documented.SpriteTop = top;
                bench.Write(Vic2Bench.SpriteOn, mask);
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bench.Write((2 * sprite) + 1, top);
                }
                bench.RunTo(top + BandLines, 10);
                for (int line = top + 1; line < top + BandLines; line++)
                {
                    string expected = documented.BaOfLine(line);
                    string found = bench.BaOfLine(line);
                    if (found != expected && wrong.Length < 1000)
                    {
                        wrong += "sprites " + mask + " line " + line + "\n" + found + " found\n" + expected + " expected\n";
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Over a whole frame BA is low in the 25 bad lines of each YSCROLL and in no other clock; without DEN it is
        /// never low ([B] 3.5, 3.7.2 rule 3).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="picture">
        /// DEN.
        /// </param>
        [Test]
        public void WholeFrame_WithEveryScroll_HasBaLowInBadLinesOnly([Values] bool longLine, [Values] bool picture)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            Vic2Documented documented = new Vic2Documented(longLine) { Den = picture };
            string wrong = string.Empty;
            for (int scroll = 0; scroll < 8; scroll++)
            {
                documented.ScrollY = scroll;
                bench.Write(Vic2Bench.ControlY, (picture ? 0x18 : 0x08) | scroll);
                bench.Settle();
                bench.NextFrame();
                bench.RunTo(0, 11);
                int bad = 0;
                for (int line = 0; line < bench.Lines; line++)
                {
                    bad += documented.IsBad(line) ? 1 : 0;
                    wrong += bench.BaOfLine(line) == documented.BaOfLine(line) ? string.Empty : "YSCROLL " + scroll + " line " + line + "; ";
                }
                Assert.That(bad, Is.EqualTo(picture ? 25 : 0));
            }
            Assert.That(wrong, Is.Empty);
        }
    }
}
