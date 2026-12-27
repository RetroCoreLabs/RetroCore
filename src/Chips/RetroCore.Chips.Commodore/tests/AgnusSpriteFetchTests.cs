//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Which sprite words Agnus fetches, on which line and in which slot. Amiga Hardware Reference
    /// Manual, chapter 4 and figure 6-9 (whose numbers are 4 lower than the beam count).
    /// </summary>
    [TestFixture]
    public class AgnusSpriteFetchTests
    {
        private const uint Lists = 0x10000;
        private const int Pos = AmigaRegister.SPR0POS;
        private const int Ctl = Pos + 2;
        private const int DatA = Pos + 4;
        private const int DatB = Pos + 6;

        private sealed class Recorder
        {
            public readonly byte[] Ram = new byte[0x80000];
            public readonly Agnus8371 Agnus;
            public readonly List<(int Line, int Slot, int Offset, int Value)> Words = new();

            public Recorder()
            {
                Agnus8371? agnus = null;
                Agnus = agnus = new Agnus8371(Ram, (offset, value) =>
                {
                    if (offset >= AmigaRegister.SPR0POS && offset <= AmigaRegister.SPR7DATB) Words.Add((agnus!.Beam.Line, agnus.Beam.Horizontal, offset, value));
                    agnus!.WriteRegister(offset, value);
                });
                for (int i = 0; i < 8; i++) Pointer(i, Lists + ((uint)i * 0x100));
            }

            public void Pointer(int sprite, uint address)
            {
                Agnus.WriteRegister(AmigaRegister.SPR0PTH + (sprite * 4), (ushort)(address >> 16));
                Agnus.WriteRegister(AmigaRegister.SPR0PTH + (sprite * 4) + 2, (ushort)address);
            }

            public void List(int sprite, params int[] words)
            {
                uint address = Lists + ((uint)sprite * 0x100);
                for (int i = 0; i < words.Length; i++)
                {
                    Ram[address + (i * 2)] = (byte)(words[i] >> 8);
                    Ram[address + (i * 2) + 1] = (byte)words[i];
                }
            }

            public void RunTo(int line, int horizontal)
            {
                do Agnus.Tick(); while (Agnus.Beam.Line != line || Agnus.Beam.Horizontal != horizontal);
            }
        }

        [Test]
        public void FirstControlWords_ComeOnTheLastLineOfTheBlank_InTheSixteenSlots()
        {
            Recorder set = new Recorder();
            for (int i = 0; i < 8; i++) set.List(i, 0xF000 + i, 0xF100);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8220);
            set.RunTo(200, 0);

            Assert.That(set.Words, Has.Count.EqualTo(16));
            Assert.Multiple(() =>
            {
                for (int i = 0; i < 8; i++)
                {
                    Assert.That(set.Words[i * 2], Is.EqualTo((25, 0x19 + (i * 4), Pos + (i * 8), 0xF000 + i)));
                    Assert.That(set.Words[(i * 2) + 1], Is.EqualTo((25, 0x1B + (i * 4), Ctl + (i * 8), 0xF100)));
                }
            });
        }

        [Test]
        public void OneSprite_IsUsedTwiceInAPicture()
        {
            Recorder set = new Recorder();
            // Lines 50 and 51, then line 53, then the end: line 0 has passed.
            set.List(0, 50 << 8, 52 << 8, 1, 2, 3, 4, 53 << 8, 54 << 8, 5, 6, 0, 0, 7, 8);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8220);
            set.RunTo(312, 0);

            List<(int, int, int, int)> found = new();
            for (int i = 0; i < set.Words.Count; i++)
            {
                if (set.Words[i].Offset < Pos + 8) found.Add(set.Words[i]);
            }
            Assert.That(found, Is.EqualTo(new List<(int, int, int, int)>
            {
                (25, 0x19, Pos, 50 << 8), (25, 0x1B, Ctl, 52 << 8),
                (50, 0x19, DatA, 1), (50, 0x1B, DatB, 2),
                (51, 0x19, DatA, 3), (51, 0x1B, DatB, 4),
                (52, 0x19, Pos, 53 << 8), (52, 0x1B, Ctl, 54 << 8),
                (53, 0x19, DatA, 5), (53, 0x1B, DatB, 6),
                (54, 0x19, Pos, 0), (54, 0x1B, Ctl, 0)
            }));
        }

        [Test]
        public void NinthBitsOfTheLines_AreInTheSecondControlWord()
        {
            Recorder set = new Recorder();
            // Start 260 (bit 2 of SPRxCTL), stop 261 (bit 1).
            set.List(0, (260 - 256) << 8, ((261 - 256) << 8) | 6, 1, 2);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8220);
            set.RunTo(312, 0);
            int first = set.Words.FindIndex(word => word.Offset == DatA);
            Assert.That(set.Words[first], Is.EqualTo((260, 0x19, DatA, 1)));
            Assert.That(set.Words.FindAll(word => word.Offset == DatA), Has.Count.EqualTo(1));
        }

        [Test]
        public void StartAndStopOnOneLine_ReadsControlWordsAgain()
        {
            Recorder set = new Recorder();
            set.List(0, 50 << 8, 50 << 8, 60 << 8, 61 << 8, 9, 10);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8220);
            set.RunTo(100, 0);
            List<(int Line, int Slot, int Offset, int Value)> found = set.Words.FindAll(word => word.Offset < Pos + 8);
            Assert.That(found[2], Is.EqualTo((50, 0x19, Pos, 60 << 8)));
            Assert.That(found[4], Is.EqualTo((60, 0x19, DatA, 9)));
        }

        [Test]
        public void LinesWrittenByHand_StartAndStopTheFetch()
        {
            Recorder set = new Recorder();
            set.List(0, 0, 0, 1, 2, 3, 4);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8220);
            // After the slots of line 70: the start line is this line, so the next line reads data.
            set.RunTo(70, 100);
            set.Words.Clear();
            set.Agnus.WriteRegister(Ctl, 72 << 8);
            set.Agnus.WriteRegister(Pos, 70 << 8);
            set.RunTo(80, 0);
            Assert.That(set.Words[0], Is.EqualTo((71, 0x19, DatA, 1)));
            Assert.That(set.Words[2], Is.EqualTo((72, 0x19, Pos, 3)));
        }

        [Test]
        public void WithSpriteDmaOff_NothingIsFetchedAndNoSlotIsLost()
        {
            Recorder set = new Recorder();
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8200);
            set.RunTo(25, 2);
            Assert.That(LostSlots(set), Is.EqualTo(4), "only refresh");
            Assert.That(set.Words, Is.Empty);
        }

        [Test]
        public void SpriteWords_CostTheProcessorTheirSlots()
        {
            Recorder set = new Recorder();
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8220);
            set.RunTo(25, 2);
            Assert.That(LostSlots(set), Is.EqualTo(4 + 16));
        }

        // A bitplane fetch that runs takes the slots of the last sprites; the manual names $30 (sprite 7).
        // The original Agnus also loses the slot just before the fetch, so the sprite before the first lost
        // one gets only its first word (not in the Commodore manuals).
        [TestCase(0x38, 16)]
        [TestCase(0x30, 13)]
        [TestCase(0x28, 9)]
        [TestCase(0x18, 1)]
        public void EarlyBitplanes_TakeTheSlotsOfTheLastSprites(int fetchStart, int words)
        {
            Assert.That(WordsOfOneLine(0x1200, fetchStart), Is.EqualTo(words));
        }

        // The fetch runs its slots also when BPLCON0 asks for no planes; it just reads nothing (not in the
        // Commodore manuals).
        [TestCase(0x30, 13)]
        [TestCase(0x18, 1)]
        public void FetchWithoutPlanes_TakesTheSlotsOfTheLastSpritesToo(int fetchStart, int words)
        {
            Assert.That(WordsOfOneLine(0x0200, fetchStart), Is.EqualTo(words));
        }

        [Test]
        public void SpriteThatGetsNoSlots_StillStopsOnItsLine()
        {
            Recorder set = new Recorder();
            set.List(7, 100 << 8, 110 << 8);
            set.Agnus.WriteRegister(AmigaRegister.BPLCON0, 0x4200);
            set.Agnus.WriteRegister(AmigaRegister.DIWSTRT, 0x6C81);
            set.Agnus.WriteRegister(AmigaRegister.DIWSTOP, 0x8CC1);
            set.Agnus.WriteRegister(AmigaRegister.DDFSTRT, 0x30);
            set.Agnus.WriteRegister(AmigaRegister.DDFSTOP, 0xD0);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8320);
            // The window opens on line 108 and closes on 140; the sprite's stop line 110 lies inside.
            set.RunTo(141, 2);
            set.Words.Clear();
            set.RunTo(200, 2);
            Assert.That(set.Words.FindAll(word => word.Offset >= Pos + 56), Is.Empty);
        }

        // How many words reach the eight sprites on line 105, in the middle of their picture.
        private static int WordsOfOneLine(int control, int fetchStart)
        {
            Recorder set = new Recorder();
            for (int i = 0; i < 8; i++) set.List(i, 100 << 8, 110 << 8);
            set.Agnus.WriteRegister(AmigaRegister.BPLCON0, (ushort)control);
            set.Agnus.WriteRegister(AmigaRegister.DIWSTRT, 0x2C81);
            set.Agnus.WriteRegister(AmigaRegister.DIWSTOP, 0x2CC1);
            set.Agnus.WriteRegister(AmigaRegister.DDFSTRT, (ushort)fetchStart);
            set.Agnus.WriteRegister(AmigaRegister.DDFSTOP, 0xD0);
            set.Agnus.WriteRegister(AmigaRegister.DMACON, 0x8320);
            set.RunTo(105, 2);
            set.Words.Clear();
            set.RunTo(106, 2);
            return set.Words.FindAll(word => word.Offset >= Pos).Count;
        }

        private static int LostSlots(Recorder set)
        {
            int lost = 0;
            for (int i = 0; i < 227; i++)
            {
                set.Agnus.Tick();
                if (!set.Agnus.TryTakeSlot()) lost++;
            }
            return lost;
        }
    }
}
