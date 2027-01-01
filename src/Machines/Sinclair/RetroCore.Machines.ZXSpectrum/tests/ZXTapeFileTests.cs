//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using RetroCore.Machines.ZXSpectrum.Tape;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The tape files <c>.tap</c>, <c>.tzx</c>, <c>.pzx</c> and <c>.csw</c>: each reader against a small file made
    /// here byte by byte from the published layout, with the pulse lengths and levels that must come out.
    /// </summary>
    [TestFixture]
    public sealed class ZXTapeFileTests
    {
        private const bool Low = false;
        private const bool High = true;

        // ── .tap ────────────────────────────────────────────────────────────

        /// <summary>
        /// The checksum of a block is the XOR of flag and content; a block with a wrong last byte is told apart.
        /// </summary>
        [Test]
        public void Tap_Checksum_IsTheXorOfAllBytes()
        {
            byte[] block = TapFile.MakeBlock(0xFF, new byte[] { 0x01, 0x02, 0x04 });
            Assert.That(block, Is.EqualTo(new byte[] { 0xFF, 0x01, 0x02, 0x04, 0xF8 }));
            Assert.That(TapFile.HasGoodChecksum(block), Is.True);
            block[4] ^= 1;
            Assert.That(TapFile.HasGoodChecksum(block), Is.False);
        }

        /// <summary>
        /// A <c>.tap</c> is known by its lengths leading exactly to the end of the file.
        /// </summary>
        [Test]
        public void Tap_IsWholeTap_FollowsTheLengths()
        {
            byte[] file = TapFile.Write(new[] { TapFile.MakeBlock(0, new byte[17]), TapFile.MakeBlock(0xFF, new byte[5]) });
            Assert.That(TapFile.IsWholeTap(file), Is.True);
            Assert.That(TapFile.IsWholeTap(file.AsSpan(0, file.Length - 1)), Is.False);
            Assert.That(TapFile.IsWholeTap(new byte[] { 1 }), Is.False);
            Assert.Throws<ArgumentException>(() => TapFile.Read(new byte[] { 5, 0, 1 }), "no whole block");
        }

        // ── .tzx, block by block ────────────────────────────────────────────

        /// <summary>
        /// ID 10, standard speed data: 8063 pilot pulses of 2168 for a flag below 128 and 3223 for one from 128 on,
        /// sync pulses of 667 and 735, 855 for each half of a 0 and 1710 for each half of a 1, then the pause.
        /// </summary>
        [TestCase(0x00, 8063)]
        [TestCase(0x7F, 8063)]
        [TestCase(0x80, 3223)]
        [TestCase(0xFF, 3223)]
        public void Tzx10_StandardBlock_HasThePulsesOfTheRom(int flag, int pilotPulses)
        {
            byte[] data = { (byte)flag, 0xA5 };
            byte[] file = Tzx(Block(0x10, Word(1000), Word(data.Length), data));

            PulseList p = Pulses(TzxFile.Read(file));

            Assert.That(p.Count, Is.EqualTo(pilotPulses + 2 + 32 + 2), "pilot, two sync, 16 bits of two pulses, two parts of the pause");
            for (int i = 0; i < pilotPulses; i++)
            {
                if (p.Duration[i] != 2168) Assert.Fail("pilot pulse " + i + " is " + p.Duration[i]);
                if (p.Level[i] != ((i & 1) == 1)) Assert.Fail("pilot pulse " + i + " has the wrong level");
            }
            Assert.That(p.Level[0], Is.EqualTo(Low), "the tape starts low");
            int at = pilotPulses;
            Assert.That(p.Duration[at], Is.EqualTo(667));
            Assert.That(p.Level[at], Is.EqualTo(High), "the first sync pulse is high");
            Assert.That(p.Duration[at + 1], Is.EqualTo(735));
            Assert.That(p.Level[at + 1], Is.EqualTo(Low));
            at += 2;

            // The bits, highest first: the flag byte, then $A5 = 1010 0101.
            int[] bits = new int[16];
            for (int i = 0; i < 8; i++) bits[i] = (flag >> (7 - i)) & 1;
            for (int i = 0; i < 8; i++) bits[8 + i] = (0xA5 >> (7 - i)) & 1;
            for (int i = 0; i < 16; i++, at += 2)
            {
                int expected = bits[i] == 1 ? 1710 : 855;
                Assert.That(p.Duration[at], Is.EqualTo(expected), "bit " + i + ", first pulse");
                Assert.That(p.Duration[at + 1], Is.EqualTo(expected), "bit " + i + ", second pulse");
                Assert.That(p.Level[at], Is.EqualTo(High), "each bit starts high");
                Assert.That(p.Level[at + 1], Is.EqualTo(Low));
            }

            // The pause of 1000 ms: 1 ms at the opposite level of the last pulse, then low.
            Assert.That(p.Duration[at], Is.EqualTo(3500));
            Assert.That(p.Level[at], Is.EqualTo(High));
            Assert.That(p.Duration[at + 1], Is.EqualTo(3_496_500));
            Assert.That(p.Level[at + 1], Is.EqualTo(Low));
        }

        /// <summary>
        /// ID 11, turbo speed data: every length from the block, and only the used bits of the last byte.
        /// </summary>
        [Test]
        public void Tzx11_TurboBlock_UsesItsOwnLengths()
        {
            byte[] data = { 0xF0, 0xC0 };
            byte[] file = Tzx(Block(
                0x11, Word(1000), Word(300), Word(400), Word(500), Word(900), Word(5), new byte[] { 3 }, Word(0), Triple(data.Length), data));

            PulseList p = Pulses(TzxFile.Read(file));

            // 5 pilot, 2 sync, 8 + 3 bits. A pause of 0 gives no pulse at all.
            Assert.That(
                p.Duration,
                Is.EqualTo(new[]
                {
                    1000, 1000, 1000, 1000, 1000, 300, 400,
                    900, 900, 900, 900, 900, 900, 900, 900, 500, 500, 500, 500, 500, 500, 500, 500,
                    900, 900, 900, 900, 500, 500,
                }));
        }

        /// <summary>
        /// ID 12, pure tone, and ID 13, pulse sequence: the pulses follow each other without a gap and each one
        /// changes the level.
        /// </summary>
        [Test]
        public void Tzx12And13_ToneAndPulses_AlternateFromLow()
        {
            byte[] file = Tzx(
                Block(0x12, Word(1234), Word(3)),
                Block(0x13, new byte[] { 3 }, Word(100), Word(200), Word(300)));

            PulseList p = Pulses(TzxFile.Read(file));

            Assert.That(p.Duration, Is.EqualTo(new[] { 1234, 1234, 1234, 100, 200, 300 }));
            Assert.That(p.Level, Is.EqualTo(new[] { Low, High, Low, High, Low, High }));
        }

        /// <summary>
        /// ID 14, pure data: no pilot and no sync, the bit lengths of the block, the used bits of the last byte and
        /// the pause.
        /// </summary>
        [Test]
        public void Tzx14_PureData_IsBitsAndPauseOnly()
        {
            byte[] data = { 0xA0 };
            byte[] file = Tzx(Block(0x14, Word(500), Word(1000), new byte[] { 4 }, Word(2), Triple(1), data));

            PulseList p = Pulses(TzxFile.Read(file));

            // Four bits 1 0 1 0, then 2 ms of pause: the last pulse is high, so the tape stands low and stays low.
            Assert.That(p.Duration, Is.EqualTo(new[] { 1000, 1000, 500, 500, 1000, 1000, 500, 500, 7000 }));
            Assert.That(p.Level, Is.EqualTo(new[] { Low, High, Low, High, Low, High, Low, High, Low }));
        }

        /// <summary>
        /// ID 15, direct recording: each bit is the level for one sample, the highest bit first, and after the block
        /// the tape stands at the last level played.
        /// </summary>
        [Test]
        public void Tzx15_DirectRecording_PlaysTheBitsAsLevels()
        {
            byte[] samples = { 0b1100_1000 };
            byte[] file = Tzx(
                Block(0x15, Word(79), Word(0), new byte[] { 5 }, Triple(1), samples),
                Block(0x12, Word(1000), Word(1)));

            PulseList p = Pulses(TzxFile.Read(file));

            // Five samples 1 1 0 0 1, then a tone pulse that is played at the last level: high.
            Assert.That(p.Duration, Is.EqualTo(new[] { 158, 158, 79, 1000 }));
            Assert.That(p.Level, Is.EqualTo(new[] { High, Low, High, High }));
        }

        /// <summary>
        /// ID 18, CSW recording: pulse lengths in samples at a sample rate, plain (RLE) and packed with zlib (Z-RLE).
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        public void Tzx18_CswRecording_TurnsSamplesIntoTStates(int packing)
        {
            // Three pulses of 10, 20 and 300 samples; 300 does not fit a byte: 0 and four bytes.
            byte[] rle = { 10, 20, 0, 0x2C, 0x01, 0x00, 0x00 };
            byte[] stored = packing == 2 ? ZLib(rle) : rle;
            byte[] body = Join(Word(0), Triple(44100), new byte[] { (byte)packing }, DoubleWord(3), stored);
            byte[] file = Tzx(Block(0x18, DoubleWord(body.Length), body));

            PulseList p = Pulses(TzxFile.Read(file));

            // At 44100 Hz a sample is 79.365 T-states. Each pulse ends at the nearest T-state of its last sample,
            // counted from the start: 10 samples at 794, 30 at 2381, 330 at 26190.
            Assert.That(p.Duration, Is.EqualTo(new[] { 794, 2381 - 794, 26190 - 2381 }));
            Assert.That(p.Level, Is.EqualTo(new[] { Low, High, Low }));
        }

        /// <summary>
        /// ID 19, generalized data: the example of the description - the standard header of the Spectrum written
        /// with symbol tables - gives the very pulses of an ID 10 block with the same bytes.
        /// </summary>
        [Test]
        public void Tzx19_GeneralizedData_TheExampleEqualsAStandardBlock()
        {
            byte[] data = { 0x00, 0x03, 0xC5 };
            byte[] body = Join(
                Word(1000),                                          // pause
                DoubleWord(2), new byte[] { 2, 2 },                  // TOTP 2, NPP 2, ASP 2
                DoubleWord(data.Length * 8), new byte[] { 2, 2 },    // TOTD, NPD 2, ASD 2
                new byte[] { 0 }, Word(2168), Word(0),               // pilot symbol 0: one pulse of 2168
                new byte[] { 0 }, Word(667), Word(735),              // pilot symbol 1: the two sync pulses
                new byte[] { 0 }, Word(8063),                        // PRLE: symbol 0, 8063 times
                new byte[] { 1 }, Word(1),                           // PRLE: symbol 1, once
                new byte[] { 0 }, Word(855), Word(855),              // data symbol 0
                new byte[] { 0 }, Word(1710), Word(1710),            // data symbol 1
                data);
            byte[] general = Tzx(Block(0x19, DoubleWord(body.Length), body));
            byte[] standard = Tzx(Block(0x10, Word(1000), Word(data.Length), data));

            PulseList a = Pulses(TzxFile.Read(general));
            PulseList b = Pulses(TzxFile.Read(standard));

            Assert.That(a.Duration, Is.EqualTo(b.Duration));
            Assert.That(a.Level, Is.EqualTo(b.Level));
        }

        /// <summary>
        /// ID 19: the two low bits of a symbol's flag byte set how its first pulse starts - with an edge, without
        /// one, low or high - and a data alphabet of four symbols takes two bits for each symbol.
        /// </summary>
        [Test]
        public void Tzx19_GeneralizedData_SymbolPolarityAndTwoBitSymbols()
        {
            byte[] stream = { 0b00_01_10_11 };
            byte[] body = Join(
                Word(0),
                DoubleWord(0), new byte[] { 0, 0 },                  // no pilot part
                DoubleWord(4), new byte[] { 1, 4 },                  // four symbols, one pulse each, alphabet of four
                new byte[] { 0 }, Word(100),                         // 00: edge
                new byte[] { 1 }, Word(200),                         // 01: no edge
                new byte[] { 2 }, Word(300),                         // 10: low
                new byte[] { 3 }, Word(400),                         // 11: high
                stream);
            byte[] file = Tzx(Block(0x19, DoubleWord(body.Length), body));

            PulseList p = Pulses(TzxFile.Read(file));

            Assert.That(p.Duration, Is.EqualTo(new[] { 100, 200, 300, 400 }));
            // Low at the start; symbol 1 goes on at the level of the pulse before it; then forced low and high.
            Assert.That(p.Level, Is.EqualTo(new[] { Low, Low, Low, High }));
            Assert.That(TapeSymbolBlock.BitsPerSymbol(4), Is.EqualTo(2));
            Assert.That(TapeSymbolBlock.BitsPerSymbol(256), Is.EqualTo(8));
            Assert.That(TapeSymbolBlock.BitsPerSymbol(3), Is.EqualTo(2));
        }

        /// <summary>
        /// ID 20, pause: low for the whole time when the tape stands low, and a pause of 0 milliseconds is not a
        /// pause but "stop the tape".
        /// </summary>
        [Test]
        public void Tzx20_Pause_IsLow_AndZeroStopsTheTape()
        {
            byte[] file = Tzx(
                Block(0x20, Word(5)),
                Block(0x12, Word(100), Word(2)),
                Block(0x20, Word(0)),
                Block(0x12, Word(100), Word(2)));
            TapeBlock[] blocks = TzxFile.Read(file);
            Assert.That(blocks[2].Control, Is.EqualTo(TapeControl.Stop));

            TapeDeck deck = new TapeDeck(blocks);
            deck.Play();
            RunList first = Run(deck);

            Assert.That(first.Duration, Is.EqualTo(new[] { 17500 + 100, 100 }), "5 ms low, then the tone: low and high");
            Assert.That(deck.StopCause, Is.EqualTo(TapeStopCause.StopBlock));
            Assert.That(deck.Position, Is.EqualTo(3), "the deck stands at the block after the stop");

            deck.Play();
            RunList second = Run(deck);
            Assert.That(second.Duration.Count, Is.EqualTo(2), "the tone after the stop plays when the tape is started again");
            Assert.That(deck.StopCause, Is.EqualTo(TapeStopCause.EndOfTape));
        }

        /// <summary>
        /// ID 2A, stop the tape if in 48K mode: stops a 48K and plays on in a 128K.
        /// </summary>
        [TestCase(true, 2)]
        [TestCase(false, 4)]
        public void Tzx2A_StopIf48K_StopsOnlyThe48K(bool is48K, int pulsesPlayed)
        {
            byte[] file = Tzx(
                Block(0x12, Word(100), Word(2)),
                Block(0x2A, DoubleWord(0)),
                Block(0x12, Word(100), Word(2)));
            TapeDeck deck = new TapeDeck(TzxFile.Read(file));
            deck.Is48KModeAsked = () => is48K;
            deck.Play();

            RunList runs = Run(deck);

            Assert.That(runs.Duration.Count, Is.EqualTo(pulsesPlayed));
            Assert.That(deck.StopCause, Is.EqualTo(is48K ? TapeStopCause.StopBlock : TapeStopCause.EndOfTape));
        }

        /// <summary>
        /// ID 23, jump: the value is counted in blocks from the jump block, and every block counts.
        /// </summary>
        [Test]
        public void Tzx23_Jump_SkipsBlocks()
        {
            byte[] file = Tzx(
                Block(0x23, Word(3)),                    // to the third block from here
                Block(0x12, Word(111), Word(2)),         // skipped
                Block(0x30, new byte[] { 2 }, new byte[] { (byte)'h', (byte)'i' }),   // skipped, and it counts
                Block(0x12, Word(222), Word(2)));

            RunList runs = Run(Playing(TzxFile.Read(file)));

            Assert.That(runs.Duration, Is.EqualTo(new[] { 222, 222 }));
        }

        /// <summary>
        /// ID 24 and 25, loop: the blocks between them are played the number of times of the loop start.
        /// </summary>
        [Test]
        public void Tzx24And25_Loop_RepeatsTheBlocksBetween()
        {
            byte[] file = Tzx(
                Block(0x24, Word(3)),
                Block(0x13, new byte[] { 2 }, Word(100), Word(200)),
                Block(0x25),
                Block(0x12, Word(900), Word(1)));

            RunList runs = Run(Playing(TzxFile.Read(file)));

            Assert.That(runs.Duration, Is.EqualTo(new[] { 100, 200, 100, 200, 100, 200, 900 }));
        }

        /// <summary>
        /// ID 26 and 27, call and return: each call plays blocks somewhere else up to their return, and after the
        /// last one the tape goes on behind the call block.
        /// </summary>
        [Test]
        public void Tzx26And27_Call_PlaysSequencesAndComesBack()
        {
            byte[] file = Tzx(
                Block(0x26, Word(2), Word(3), Word(5)),      // call the blocks at +3 and at +5
                Block(0x12, Word(900), Word(1)),             // played last, after the calls
                Block(0x20, Word(0)),                        // stop: the sequences below are not run into
                Block(0x12, Word(100), Word(1)),             // first sequence
                Block(0x27),
                Block(0x12, Word(200), Word(1)),             // second sequence
                Block(0x27));

            RunList runs = Run(Playing(TzxFile.Read(file)));

            Assert.That(runs.Duration, Is.EqualTo(new[] { 100, 200, 900 }));
        }

        /// <summary>
        /// ID 2B, set signal level: the pulse after it is played at that level.
        /// </summary>
        [Test]
        public void Tzx2B_SetSignalLevel_SetsTheLevelOfTheNextPulse()
        {
            byte[] file = Tzx(
                Block(0x2B, DoubleWord(1), new byte[] { 1 }),
                Block(0x12, Word(100), Word(2)),
                Block(0x2B, DoubleWord(1), new byte[] { 1 }),
                Block(0x12, Word(300), Word(1)));

            PulseList p = Pulses(TzxFile.Read(file));

            Assert.That(p.Duration, Is.EqualTo(new[] { 100, 100, 300 }));
            Assert.That(p.Level, Is.EqualTo(new[] { High, Low, High }));
        }

        /// <summary>
        /// The blocks that hold no sound - group, texts, archive info, hardware type, custom info, select, glue, the
        /// old emulation info, snapshot and Commodore 64 blocks, and a kind not known - are passed over by their
        /// lengths, each stays one block of the tape, and the tone behind them is found.
        /// </summary>
        [Test]
        public void Tzx_BlocksWithoutSound_ArePassedOverByTheirLength()
        {
            byte[] file = Tzx(
                Block(0x21, new byte[] { 3 }, Ascii("grp")),
                Block(0x22),
                Block(0x30, new byte[] { 4 }, Ascii("text")),
                Block(0x31, new byte[] { 5, 3 }, Ascii("msg")),
                Block(0x32, Word(6), new byte[] { 1, 0, 3 }, Ascii("abc")),
                Block(0x33, new byte[] { 2 }, new byte[] { 0, 1, 0, 0, 3, 1 }),
                Block(0x35, Ascii("POKEs".PadRight(16)), DoubleWord(3), new byte[] { 9, 9, 9 }),
                Block(0x28, Word(7), new byte[] { 1 }, Word(2), new byte[] { 3 }, Ascii("one")),
                Block(0x5A, Ascii("XTape!"), new byte[] { 0x1A, 1, 20 }),
                Block(0x34, new byte[8]),
                Block(0x40, new byte[] { 1 }, Triple(2), new byte[] { 7, 7 }),
                Block(0x16, DoubleWord(6), new byte[] { 1, 2 }),       // the length counts its own four bytes
                Block(0x17, DoubleWord(4)),
                Block(0x4F, DoubleWord(3), new byte[] { 1, 2, 3 }),    // not known: four bytes of length after the ID
                Block(0x12, Word(555), Word(2)));

            TapeBlock[] blocks = TzxFile.Read(file);
            Assert.That(blocks.Length, Is.EqualTo(15), "every block of the file is one block of the tape");

            RunList runs = Run(Playing(blocks));
            Assert.That(runs.Duration, Is.EqualTo(new[] { 555, 555 }));
        }

        /// <summary>
        /// A file that is not a TZX, one of a later major version, and one whose last block runs past the end are
        /// refused.
        /// </summary>
        [Test]
        public void Tzx_BadFiles_AreRefused()
        {
            Assert.Throws<ArgumentException>(() => TzxFile.Read(new byte[20]));
            byte[] later = Tzx();
            later[8] = 2;
            Assert.Throws<NotSupportedException>(() => TzxFile.Read(later));
            byte[] cut = Tzx(Block(0x10, Word(1000), Word(50), new byte[10]));
            ArgumentException? ex = Assert.Throws<ArgumentException>(() => TzxFile.Read(cut));
            Assert.That(ex!.Message, Does.Contain("Block 1").And.Contain("$10"));
        }

        // ── .pzx ────────────────────────────────────────────────────────────

        /// <summary>
        /// PULS: a repeat count with bit 15 set, durations of 15 and of 31 bits, and the level low at the start of
        /// the block - the pilot of the description's example ends with a high and a low sync pulse.
        /// </summary>
        [Test]
        public void PzxPuls_CountsDurationsAndLevels()
        {
            byte[] file = Join(
                PzxBlock("PZXT", new byte[] { 1, 0 }),
                PzxBlock("PULS", Word(0x8000 + 5), Word(2168), Word(667), Word(735)),
                PzxBlock("PULS", Word(0x8001), Word(0x8001), Word(0x0002)),     // one pulse of 65538
                PzxBlock("PULS", Word(0), Word(500)));                          // a pulse of 0 first: starts high

            PulseList p = Pulses(PzxFile.Read(file));

            Assert.That(p.Duration, Is.EqualTo(new[] { 2168, 2168, 2168, 2168, 2168, 667, 735, 65538, 0, 500 }));
            Assert.That(p.Level, Is.EqualTo(new[] { Low, High, Low, High, Low, High, Low, Low, Low, High }));
        }

        /// <summary>
        /// DATA: the bit count with the level of the first pulse in bit 31, the tail pulse, and the pulse rows for a
        /// 0 and a 1.
        /// </summary>
        [Test]
        public void PzxData_PlaysBitsWithItsOwnPulseRows_AndTheTail()
        {
            byte[] file = Join(
                PzxBlock("PZXT", new byte[] { 1, 0 }),
                PzxBlock(
                    "DATA", DoubleWord(unchecked((int)0x80000003)), Word(945), new byte[] { 2, 2 }, Word(855), Word(855), Word(1710), Word(1710),
                    new byte[] { 0b1010_0000 }));

            PulseList p = Pulses(PzxFile.Read(file));

            Assert.That(p.Duration, Is.EqualTo(new[] { 1710, 1710, 855, 855, 1710, 1710, 945 }));
            Assert.That(p.Level, Is.EqualTo(new[] { High, Low, High, Low, High, Low, High }), "bit 31 set: the first pulse is high");
        }

        /// <summary>
        /// PAUS is one pulse of the given level; STOP stops the tape, always or only on a 48K; BRWS and a block with
        /// an unknown tag are passed over.
        /// </summary>
        [Test]
        public void Pzx_PauseStopAndUnknownBlocks()
        {
            byte[] file = Join(
                PzxBlock("PZXT", new byte[] { 1, 0 }, Ascii("Title")),
                PzxBlock("PAUS", DoubleWord(unchecked((int)0x80000000) + 7000)),
                PzxBlock("BRWS", Ascii("level 2")),
                PzxBlock("abcd", new byte[] { 1, 2, 3 }),
                PzxBlock("STOP", Word(1)),
                PzxBlock("PULS", Word(300)),
                PzxBlock("STOP", Word(0)),
                PzxBlock("PULS", Word(400)));
            TapeBlock[] blocks = PzxFile.Read(file);

            Assert.That(blocks.Length, Is.EqualTo(8));
            Assert.That(blocks[0].Description, Does.Contain("Title"));
            Assert.That(blocks[4].Control, Is.EqualTo(TapeControl.StopIf48K));
            Assert.That(blocks[6].Control, Is.EqualTo(TapeControl.Stop));

            TapeDeck deck = new TapeDeck(blocks);
            deck.Is48KModeAsked = () => false;
            deck.Play();
            RunList runs = Run(deck);
            Assert.That(runs.Duration, Is.EqualTo(new[] { 7000, 300 }), "the pause high, the pulse low; then the stop");
            Assert.That(runs.Level, Is.EqualTo(new[] { High, Low }));
            Assert.That(deck.StopCause, Is.EqualTo(TapeStopCause.StopBlock));
        }

        /// <summary>
        /// A PZX file of a later major version, one without its header block, and a block cut short are refused.
        /// </summary>
        [Test]
        public void Pzx_BadFiles_AreRefused()
        {
            Assert.Throws<NotSupportedException>(() => PzxFile.Read(PzxBlock("PZXT", new byte[] { 2, 0 })));
            Assert.Throws<ArgumentException>(() => PzxFile.Read(PzxBlock("PULS", Word(100))));
            byte[] cut = Join(PzxBlock("PZXT", new byte[] { 1, 0 }), Ascii("PULS"), DoubleWord(100), new byte[4]);
            Assert.Throws<ArgumentException>(() => PzxFile.Read(cut));
        }

        // ── .csw ────────────────────────────────────────────────────────────

        /// <summary>
        /// CSW version 2, RLE and Z-RLE: the sample rate in four bytes, the level of the first pulse from bit 0 of the
        /// flags, a header extension that is passed over, and the pulse lengths turned into T-states.
        /// </summary>
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(1, true)]
        public void Csw2_Read_GivesThePulses(int packing, bool startsHigh)
        {
            byte[] rle = { 35, 70, 0, 0x10, 0x27, 0x00, 0x00 };   // 35, 70 and 10000 samples
            byte[] file = Join(
                Ascii("Compressed Square Wave"), new byte[] { 0x1A, 2, 0 },
                DoubleWord(22050), DoubleWord(3), new byte[] { (byte)packing, (byte)(startsHigh ? 1 : 0), 2 },
                Ascii("test".PadRight(16)), new byte[] { 0xEE, 0xEE },     // the two bytes of header extension
                packing == 2 ? ZLib(rle) : rle);

            PulseList p = Pulses(CswFile.Read(file));

            // At 22050 Hz a sample is 158.73 T-states: 35 samples end at 5556, 105 at 16667, 10105 at 1603968.
            Assert.That(p.Duration, Is.EqualTo(new[] { 5556, 16667 - 5556, 1603968 - 16667 }));
            Assert.That(p.Level, Is.EqualTo(startsHigh ? new[] { High, Low, High } : new[] { Low, High, Low }));
        }

        /// <summary>
        /// CSW version 1: the sample rate in two bytes, the data from offset $20 to the end of the file.
        /// </summary>
        [Test]
        public void Csw1_Read_GivesThePulses()
        {
            byte[] file = Join(
                Ascii("Compressed Square Wave"), new byte[] { 0x1A, 1, 1 },
                Word(44100), new byte[] { 1, 0, 0, 0, 0 },
                new byte[] { 10, 20 });

            PulseList p = Pulses(CswFile.Read(file));

            Assert.That(p.Duration, Is.EqualTo(new[] { 794, 2381 - 794 }));
            Assert.That(p.Level, Is.EqualTo(new[] { Low, High }));
        }

        /// <summary>
        /// A CSW file with a packing kind that does not exist, a sample rate of 0, a later major version or data
        /// that zlib cannot unpack is refused.
        /// </summary>
        [Test]
        public void Csw_BadFiles_AreRefused()
        {
            byte[] head = Join(Ascii("Compressed Square Wave"), new byte[] { 0x1A, 2, 0 });
            byte[] rest = Join(new byte[] { 0, 0 }, Ascii("test".PadRight(16)), new byte[] { 10, 20 });

            Assert.Throws<ArgumentException>(() => CswFile.Read(Join(head, DoubleWord(44100), DoubleWord(2), new byte[] { 3 }, rest)), "packing 3");
            Assert.Throws<ArgumentException>(() => CswFile.Read(Join(head, DoubleWord(0), DoubleWord(2), new byte[] { 1 }, rest)), "rate 0");
            Assert.Throws<ArgumentException>(() => CswFile.Read(Join(head, DoubleWord(44100), DoubleWord(2), new byte[] { 2 }, rest)), "not zlib");
            byte[] later = Join(Ascii("Compressed Square Wave"), new byte[] { 0x1A, 3, 0 }, new byte[40]);
            Assert.Throws<NotSupportedException>(() => CswFile.Read(later));
            Assert.Throws<ArgumentException>(() => CswFile.Read(new byte[64]));
        }

        // ── Choosing the reader ─────────────────────────────────────────────

        /// <summary>
        /// With a name its ending picks the reader, in capitals or not; without one the content does, and bytes with
        /// no mark are read as a <c>.tap</c>.
        /// </summary>
        [Test]
        public void TapeFiles_PickTheReader()
        {
            byte[] tap = TapFile.Write(new[] { TapFile.MakeBlock(0xFF, new byte[4]) });
            byte[] tzx = Tzx(Block(0x12, Word(100), Word(2)));
            byte[] pzx = PzxBlock("PZXT", new byte[] { 1, 0 });

            Assert.That(TapeFiles.Read(null, tap).Length, Is.EqualTo(1));
            Assert.That(TapeFiles.Read(null, tzx)[0], Is.InstanceOf<TapePulseBlock>());
            Assert.That(TapeFiles.Read(null, pzx)[0], Is.InstanceOf<TapeMarkBlock>());
            Assert.That(TapeFiles.Read("GAME.TZX", tzx).Length, Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => TapeFiles.Read("game.tzx", tap), "a .tap under the name of a .tzx");
            Assert.That(TapeFiles.IsTapeContent(tzx), Is.True);
            Assert.That(TapeFiles.IsTapeContent(new byte[] { 9 }), Is.False);
            Assert.That(TapeFiles.HasTapeExtension("a.csw"), Is.True);
            Assert.That(TapeFiles.HasTapeExtension("a.z80"), Is.False);
        }

        // ── The recorder ────────────────────────────────────────────────────

        /// <summary>
        /// The recorder hears a block that is played as the ROM saves it and gives back its bytes; a tone that is
        /// no pilot gives nothing.
        /// </summary>
        [Test]
        public void Recorder_HearsARomBlock_AndGivesItsBytes()
        {
            byte[] sent = TapFile.MakeBlock(0xFF, new byte[] { 0x00, 0xFF, 0x5A, 0xA5, 0x81 });
            List<byte[]> heard = new List<byte[]>();
            TapeRecorder recorder = new TapeRecorder();
            recorder.OnBlockRecorded += block => heard.Add(block);

            long time = FeedRecorder(recorder, new TapeBlock[] { TapePulseBlock.Tone(1000, 5000, "a sound") }, 0);
            recorder.Poll(time + 100_000);
            Assert.That(heard.Count, Is.EqualTo(0), "a tone of another pitch is no pilot");

            time = FeedRecorder(recorder, new TapeBlock[] { TapeGroupBlock.RomBlock(sent, 1000) }, time + 200_000);
            recorder.Poll(time);

            Assert.That(heard.Count, Is.EqualTo(1));
            Assert.That(heard[0], Is.EqualTo(sent));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        // Every pulse the blocks give, in order, as a deck would ask for them, with no steering blocks followed.
        private static PulseList Pulses(TapeBlock[] blocks)
        {
            PulseList list = new PulseList();
            TapeSignal signal = default;
            for (int i = 0; i < blocks.Length; i++)
            {
                blocks[i].Restart();
                while (blocks[i].NextPulse(ref signal, out int duration))
                {
                    list.Duration.Add(duration);
                    list.Level.Add(signal.Level);
                }
            }
            return list;
        }

        private static TapeDeck Playing(TapeBlock[] blocks)
        {
            TapeDeck deck = new TapeDeck(blocks);
            deck.Play();
            return deck;
        }

        // Plays a deck T-state by T-state until it stops and gives the stretches of equal level: what the EAR input sees.
        private static RunList Run(TapeDeck deck)
        {
            RunList list = new RunList();
            deck.Advance(0);   // the deck takes its first pulse, so that its level is the one of the first T-state
            bool level = deck.Level;
            int length = 0;
            for (long t = 0; t < 50_000_000 && deck.IsPlaying; t++)
            {
                deck.Advance(1);
                length++;   // this T-state was spent at the level the deck had before the call
                if (!deck.IsPlaying) break;
                if (deck.Level != level)
                {
                    list.Duration.Add(length);
                    list.Level.Add(level);
                    level = deck.Level;
                    length = 0;
                }
            }
            if (length > 0)
            {
                list.Duration.Add(length);
                list.Level.Add(level);
            }
            return list;
        }

        // Plays blocks and tells the recorder each change of level. Gives the time after the last pulse.
        private static long FeedRecorder(TapeRecorder recorder, TapeBlock[] blocks, long start)
        {
            PulseList p = Pulses(blocks);
            long time = start;
            bool level = false;
            for (int i = 0; i < p.Count; i++)
            {
                if (p.Level[i] != level)
                {
                    recorder.Edge(time);
                    level = p.Level[i];
                }
                time += p.Duration[i];
            }
            return time;
        }

        private static byte[] Tzx(params byte[][] blocks)
        {
            byte[][] all = new byte[blocks.Length + 1][];
            all[0] = Join(Ascii("ZXTape!"), new byte[] { 0x1A, 1, 20 });
            blocks.CopyTo(all, 1);
            return Join(all);
        }

        // One TZX block: the ID byte and its fields.
        private static byte[] Block(int id, params byte[][] fields)
        {
            byte[][] all = new byte[fields.Length + 1][];
            all[0] = new[] { (byte)id };
            fields.CopyTo(all, 1);
            return Join(all);
        }

        // One PZX block: the tag, the length in four bytes, and its fields.
        private static byte[] PzxBlock(string tag, params byte[][] fields)
        {
            byte[] body = Join(fields);
            return Join(Ascii(tag), DoubleWord(body.Length), body);
        }

        private static byte[] Word(int value) => new[] { (byte)value, (byte)(value >> 8) };

        private static byte[] Triple(int value) => new[] { (byte)value, (byte)(value >> 8), (byte)(value >> 16) };

        private static byte[] DoubleWord(int value) => new[] { (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24) };

        private static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);

        private static byte[] Join(params byte[][] parts)
        {
            int length = 0;
            for (int i = 0; i < parts.Length; i++) length += parts[i].Length;
            byte[] all = new byte[length];
            int at = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i].CopyTo(all, at);
                at += parts[i].Length;
            }
            return all;
        }

        private static byte[] ZLib(byte[] plain)
        {
            using MemoryStream packed = new MemoryStream();
            using (ZLibStream pack = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            {
                pack.Write(plain, 0, plain.Length);
            }
            return packed.ToArray();
        }

        // Pulses as the blocks give them: one entry for each pulse.
        private sealed class PulseList
        {
            public readonly List<int> Duration = new List<int>();
            public readonly List<bool> Level = new List<bool>();

            public int Count => Duration.Count;
        }

        // Stretches of equal level as the EAR input sees them.
        private sealed class RunList
        {
            public readonly List<int> Duration = new List<int>();
            public readonly List<bool> Level = new List<bool>();
        }
    }
}
