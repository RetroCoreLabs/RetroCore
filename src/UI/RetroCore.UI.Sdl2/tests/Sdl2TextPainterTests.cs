//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

using NUnit.Framework;

namespace RetroCore.UI.Sdl2.Tests
{
    /// <summary>
    /// The letters of retrocore-cli's window come from inside the program, so no font file and no SDL2_ttf
    /// library is needed. No SDL is started here: the letters are looked at as dots.
    /// </summary>
    [TestFixture]
    public sealed class Sdl2TextPainterTests
    {
        /// <summary>
        /// An A looks like an A: the picture is the right way round and the right way up.
        /// </summary>
        [Test]
        public void TheLetterA_IsDrawnUpright()
        {
            string[] rows = Rows('A');
            int top = 0;
            while (rows[top].Trim('.').Length == 0) top++;
            Assert.That(rows[top].Trim('.').Length, Is.LessThan(5), "narrow at the top:\n" + string.Join("\n", rows));
            int bottom = rows.Length - 1;
            while (rows[bottom].Trim('.').Length == 0) bottom--;
            Assert.That(rows[bottom].Trim('.'), Does.Match("^#+\\.+#+$"), "two legs at the bottom:\n" + string.Join("\n", rows));
            string[] j = Rows('J');
            Assert.That(j[top].TrimEnd('.').Length, Is.GreaterThan(4), "the J hangs from its right side:\n" + string.Join("\n", j));
        }

        /// <summary>
        /// Every printable ASCII character has its own picture, and none of them is empty.
        /// </summary>
        [Test]
        public void EveryAsciiCharacter_HasItsOwnPicture()
        {
            Dictionary<string, char> seen = new Dictionary<string, char>();
            for (char c = '!'; c <= '~'; c++)
            {
                string picture = string.Join("\n", Rows(c));
                Assert.That(picture, Does.Contain("#"), "'" + c + "' is empty");
                Assert.That(seen.TryAdd(picture, c), Is.True, "'" + c + "' looks as another character:\n" + picture);
            }
        }

        /// <summary>
        /// Letters outside ASCII have a picture of their own, signs without one get a plain character, and
        /// a control code never shows the letter that sits at its place in the font.
        /// </summary>
        [Test]
        public void OtherCharacters_HaveAPictureOrAStandIn()
        {
            const string WithPicture = "ÆØÅæøåÄÖÜäöüß£§°±·─│┌┐└┘→←";
            int question = Sdl2TextPainter.GlyphFor('?');
            for (int i = 0; i < WithPicture.Length; i++)
            {
                Assert.That(Sdl2TextPainter.GlyphFor(WithPicture[i]), Is.Not.EqualTo(question), WithPicture[i].ToString());
                Assert.That(string.Join("", Rows(WithPicture[i])), Does.Contain("#"), WithPicture[i].ToString());
            }
            Assert.That(Sdl2TextPainter.GlyphFor('…'), Is.EqualTo(Sdl2TextPainter.GlyphFor('.')));
            Assert.That(Sdl2TextPainter.GlyphFor('—'), Is.EqualTo(Sdl2TextPainter.GlyphFor('-')));
            Assert.That(Sdl2TextPainter.GlyphFor('\u0005'), Is.EqualTo(question));
            Assert.That(Sdl2TextPainter.GlyphFor('漢'), Is.EqualTo(question));
            Assert.That(string.Join("", Rows(' ')), Does.Not.Contain("#"));
        }

        /// <summary>
        /// Every character is one cell wide, also one that is replaced, so the caret and a selection sit
        /// at the character they belong to.
        /// </summary>
        [Test]
        public void Measure_IsOneCellForEachCharacter()
        {
            Assert.That(Sdl2TextPainter.Measure("cli> a…b"), Is.EqualTo(8 * Sdl2TextPainter.CharWidth));
            Assert.That(Sdl2TextPainter.Measure(null), Is.EqualTo(0));
        }

        // The dots of one character, "#" for a set one.
        private static string[] Rows(char c)
        {
            uint[] pixels = Sdl2TextPainter.BuildSheet(out int width, out _);
            int across = width / Sdl2TextPainter.CharWidth;
            int glyph = Sdl2TextPainter.GlyphFor(c);
            int left = glyph % across * Sdl2TextPainter.CharWidth;
            int top = glyph / across * Sdl2TextPainter.CharHeight;
            string[] rows = new string[Sdl2TextPainter.CharHeight];
            for (int y = 0; y < rows.Length; y++)
            {
                StringBuilder row = new StringBuilder();
                for (int x = 0; x < Sdl2TextPainter.CharWidth; x++)
                {
                    row.Append(pixels[(top + y) * width + left + x] != 0 ? '#' : '.');
                }
                rows[y] = row.ToString();
            }
            return rows;
        }
    }
}
