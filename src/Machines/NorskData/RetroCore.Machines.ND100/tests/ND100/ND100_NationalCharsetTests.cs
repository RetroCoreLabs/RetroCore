//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Locks in the ND-100 LOCAL-console national 7-bit ISO 646 charset mapping
    /// (NS 4551 Norwegian, SEN 850200 Swedish, DIN 66003 German). Mirrors the C
    /// nd100x charset.c tables. The regression this guards is the Norwegian table
    /// wrongly over-reaching into '@ ^ ` ~' (a Swedish pattern-copy bug).
    /// </summary>
    [TestFixture]
    internal class ND100_NationalCharsetTests
    {
        // ---- OUTPUT: 7-bit code -> Unicode letter -------------------------------

        [Test]
        public void Norwegian_Output_MapsOnlyTheSixBracketPositions()
        {
            var v = Nd100Charset.Norwegian;
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5B, v), Is.EqualTo('Æ'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5C, v), Is.EqualTo('Ø'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5D, v), Is.EqualTo('Å'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x7B, v), Is.EqualTo('æ'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x7C, v), Is.EqualTo('ø'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x7D, v), Is.EqualTo('å'));
        }

        [Test]
        public void Norwegian_Output_LeavesAtCaretGraveTildeAsPlainAscii()
        {
            // THE BUG: Norwegian NS 4551 must NOT remap '@ ^ ` ~'.
            var v = Nd100Charset.Norwegian;
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('@', v), Is.EqualTo('@'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('^', v), Is.EqualTo('^'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('`', v), Is.EqualTo('`'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('~', v), Is.EqualTo('~'));
        }

        [Test]
        public void Swedish_Output_RemapsCaretAndTildeToU()
        {
            var v = Nd100Charset.Swedish;
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5B, v), Is.EqualTo('Ä'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5C, v), Is.EqualTo('Ö'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5D, v), Is.EqualTo('Å'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5E, v), Is.EqualTo('Ü'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x7E, v), Is.EqualTo('ü'));
            // '@' and '`' stay ASCII in the basic Annex B set.
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('@', v), Is.EqualTo('@'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('`', v), Is.EqualTo('`'));
        }

        [Test]
        public void German_Output_MapsAtToSectionAndTildeToSharpS()
        {
            var v = Nd100Charset.German;
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('@', v), Is.EqualTo('§'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5B, v), Is.EqualTo('Ä'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5D, v), Is.EqualTo('Ü'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x7E, v), Is.EqualTo('ß'));
            // '^' and '`' stay ASCII.
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('^', v), Is.EqualTo('^'));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay('`', v), Is.EqualTo('`'));
        }

        [Test]
        public void Off_Output_PassesEverythingThrough()
        {
            var v = Nd100Charset.Off;
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x5B, v), Is.EqualTo((char)0x5B));
            Assert.That(Nd100NationalCharset.SevenBitToDisplay((char)0x7D, v), Is.EqualTo((char)0x7D));
        }

        // ---- INPUT: Unicode letter -> 7-bit code --------------------------------

        [Test]
        public void Norwegian_Input_MapsLettersBackToBracketPositions()
        {
            var v = Nd100Charset.Norwegian;
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('Æ', v), Is.EqualTo((char)0x5B));
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('ø', v), Is.EqualTo((char)0x7C));
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('å', v), Is.EqualTo((char)0x7D));
        }

        [Test]
        public void Input_AsciiAndControlPassThrough()
        {
            var v = Nd100Charset.Norwegian;
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('A', v), Is.EqualTo('A'));
            Assert.That(Nd100NationalCharset.DisplayToSevenBit((char)0x1B, v), Is.EqualTo((char)0x1B)); // ESC
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('{', v), Is.EqualTo('{'));               // stays literal
        }

        [Test]
        public void Input_IsHostKeyboardLayoutIndependent_ActiveVariantWins()
        {
            // A Norwegian physical keyboard's 'æ' still reaches a Swedish emulated
            // charset as position 0x7B (the key position is what matters). 'æ' is
            // not in the Swedish table, so the fallback resolves it.
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('æ', Nd100Charset.Swedish), Is.EqualTo((char)0x7B));

            // 'ü' exists in BOTH Swedish (0x7E) and German (0x7D). The ACTIVE
            // variant must win the conflict.
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('ü', Nd100Charset.Swedish), Is.EqualTo((char)0x7E));
            Assert.That(Nd100NationalCharset.DisplayToSevenBit('ü', Nd100Charset.German), Is.EqualTo((char)0x7D));
        }

        [Test]
        public void RoundTrip_OutputThenInput_IsIdentityForMappedPositions()
        {
            foreach (var v in new[] { Nd100Charset.Norwegian, Nd100Charset.Swedish, Nd100Charset.German })
            {
                for (int b = 0; b < 0x80; b++)
                {
                    char letter = Nd100NationalCharset.SevenBitToDisplay((char)b, v);
                    char back = Nd100NationalCharset.DisplayToSevenBit(letter, v);
                    Assert.That(back, Is.EqualTo((char)b),
                        $"Round-trip failed for variant {v}, byte 0x{b:X2}");
                }
            }
        }

        [Test]
        public void TryParse_AcceptsShortAndLongNames()
        {
            Assert.That(Nd100NationalCharset.TryParse("no", out var no), Is.True);
            Assert.That(no, Is.EqualTo(Nd100Charset.Norwegian));
            Assert.That(Nd100NationalCharset.TryParse("swedish", out var se), Is.True);
            Assert.That(se, Is.EqualTo(Nd100Charset.Swedish));
            Assert.That(Nd100NationalCharset.TryParse("off", out var off), Is.True);
            Assert.That(off, Is.EqualTo(Nd100Charset.Off));
            Assert.That(Nd100NationalCharset.TryParse("klingon", out _), Is.False);
        }
    }
}
