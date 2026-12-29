//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// What Alice has that the first Agnus has not. Sources: AA chip set specification (FMODE and the wide
    /// fetches) and Amiga Hardware Reference Manual, appendix C (large blits, window, copper).
    /// </summary>
    [TestFixture]
    public class AliceTests
    {
        private const int DmaBitplanes = 0x8300;
        private const int DmaBlitter = 0x8240;
        private const int DmaCopper = 0x8280;
        private const int DmaSprites = 0x8220;

        private sealed class Rig
        {
            public readonly byte[] Ram = new byte[0x200000];
            public readonly Alice8374 Alice;
            public readonly List<(int Slot, int Offset, ulong Value)> Fetched = new();

            public Rig()
            {
                Alice8374? alice = null;
                Alice = alice = new Alice8374(Ram,
                    (offset, value) =>
                    {
                        if (IsData(offset)) Fetched.Add((alice!.Beam.Horizontal, offset, value));
                        alice!.WriteRegister(offset, value);
                    },
                    (offset, data) => Fetched.Add((alice!.Beam.Horizontal, offset, data)));
                // Every word holds its own number: byte address divided by two.
                for (int i = 0; i < Ram.Length; i += 2)
                {
                    Ram[i] = (byte)(i >> 9);
                    Ram[i + 1] = (byte)(i >> 1);
                }
            }

            private static bool IsData(int offset)
            {
                return (offset >= AmigaRegister.BPL1DAT && offset <= AmigaRegister.BPL8DAT) || (offset >= AmigaRegister.SPR0POS && offset <= AmigaRegister.SPR7DATB);
            }

            public void Set(int offset, int value) => Alice.WriteRegister(offset, (ushort)value);

            public void SetPointer(int offset, uint address)
            {
                Set(offset, (int)(address >> 16));
                Set(offset + 2, (int)(address & 0xFFFF));
            }

            public void Poke(uint address, params int[] words)
            {
                for (int i = 0; i < words.Length; i++)
                {
                    Ram[address + (i * 2)] = (byte)(words[i] >> 8);
                    Ram[address + (i * 2) + 1] = (byte)words[i];
                }
            }

            public void RunTo(int line, int horizontal)
            {
                do Alice.Tick(); while (Alice.Beam.Line != line || Alice.Beam.Horizontal != horizontal);
            }

            // One line of bitplane fetches, planes 1 to 8 at $1000, $2000 and so on.
            public void FetchLine(int control, int mode, int start, int stop)
            {
                Set(AmigaRegister.FMODE, mode);
                Set(AmigaRegister.BPLCON0, control);
                Set(AmigaRegister.DIWSTRT, 0x2C81);
                Set(AmigaRegister.DIWSTOP, 0x2CC1);
                Set(AmigaRegister.DDFSTRT, start);
                Set(AmigaRegister.DDFSTOP, stop);
                Set(AmigaRegister.DMACON, DmaBitplanes);
                RunTo(100, 2);
                for (int plane = 0; plane < 8; plane++) SetPointer(AmigaRegister.BPL1PTH + (plane * 4), (uint)(plane + 1) << 12);
                Fetched.Clear();
                RunTo(101, 2);
            }

            // The planes in the order of their slots, '-' for a free slot.
            public string Order(int clocks)
            {
                char[] order = new char[clocks];
                Array.Fill(order, '-');
                for (int i = 0; i < Fetched.Count; i++)
                {
                    int place = Fetched[i].Slot - Fetched[0].Slot;
                    if (place >= 0 && place < clocks) order[place] = (char)('1' + ((Fetched[i].Offset - AmigaRegister.BPL1DAT) / 2));
                }
                return new string(order);
            }

            public uint Pointer(int plane)
            {
                // The next word fetched tells where the pointer stands.
                Set(AmigaRegister.FMODE, 0);
                Fetched.Clear();
                RunTo(102, 2);
                int at = Fetched.FindIndex(f => f.Offset == AmigaRegister.BPL1DAT + (plane * 2));
                return (uint)Fetched[at].Value * 2;
            }
        }

        [Test]
        public void Identity_IsThatOfAlice()
        {
            Rig rig = new Rig();
            rig.RunTo(20, 0);
            Assert.That(rig.Alice.ReadRegister(AmigaRegister.VPOSR, false, out ushort value), Is.True);
            Assert.That(value & 0x7F00, Is.EqualTo(0x2300));
        }

        // The slots of eight, four and two planes. A unit is as long as one fetch lasts on the screen.
        [TestCase(0x0010, 0, "84627351" + "84627351")]
        [TestCase(0xC000, 0, "42314231" + "42314231")]
        [TestCase(0x2040, 0, "21212121" + "21212121")]
        [TestCase(0x0010, 1, "84627351--------" + "84627351--------")]
        [TestCase(0x8010, 1, "84627351" + "84627351")]
        [TestCase(0x4040, 1, "42314231" + "42314231")]
        [TestCase(0x0010, 3, "84627351------------------------" + "84627351")]
        [TestCase(0x8010, 3, "84627351--------" + "84627351--------")]
        [TestCase(0x0050, 3, "84627351" + "84627351")]
        public void Planes_HaveTheirSlots(int control, int mode, string expected)
        {
            Rig rig = new Rig();
            rig.FetchLine(control, mode, 0x38, 0xD0);
            Assert.That(rig.Order(expected.Length), Is.EqualTo(expected));
        }

        // Five high resolution planes do not fit with 16-bit fetches.
        [TestCase(0xD000, 0, 0)]
        [TestCase(0xD000, 1, 5)]
        [TestCase(0x3040, 0, 0)]
        [TestCase(0x7000, 0, 7)]
        public void MorePlanesThanSlots_FetchNothing(int control, int mode, int planes)
        {
            Rig rig = new Rig();
            rig.FetchLine(control, mode, 0x38, 0x38);
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < rig.Fetched.Count; i++) seen.Add(rig.Fetched[i].Offset);
            Assert.That(seen, Has.Count.EqualTo(planes));
        }

        // 40 bytes a line of low resolution, whatever the width of a fetch.
        [TestCase(0, 20)]
        [TestCase(1, 10)]
        [TestCase(3, 5)]
        public void WideFetches_NeedFewerSlots(int mode, int fetches)
        {
            Rig rig = new Rig();
            rig.FetchLine(0x1000, mode, 0x38, mode == 3 ? 0xB8 : mode == 1 ? 0xC8 : 0xD0);
            Assert.That(rig.Fetched, Has.Count.EqualTo(fetches));
            Assert.That(rig.Pointer(0), Is.EqualTo(0x1000 + 40));
        }

        [TestCase(1, 0x1000u, 0x0800_0801_0000_0000UL)]
        [TestCase(3, 0x1000u, 0x0800_0801_0802_0803UL)]
        // Off the 4 or 8 byte grid: parts of the long come twice.
        [TestCase(1, 0x1002u, 0x0801_0801_0000_0000UL)]
        [TestCase(2, 0x1000u, 0x0800_0800_0000_0000UL)]
        [TestCase(3, 0x1004u, 0x0802_0803_0802_0803UL)]
        [TestCase(3, 0x1002u, 0x0801_0801_0803_0803UL)]
        public void WideFetch_GivesTheWordsInOrder(int mode, uint address, ulong expected)
        {
            Rig rig = new Rig();
            rig.Set(AmigaRegister.FMODE, mode);
            rig.FetchLine(0x1000, mode, 0x38, 0x38);
            rig.Fetched.Clear();
            rig.SetPointer(AmigaRegister.BPL1PTH, address);
            rig.RunTo(102, 2);
            Assert.That(rig.Fetched[0].Value, Is.EqualTo(expected).Using<ulong>((a, b) => a.CompareTo(b)), $"{rig.Fetched[0].Value:X16}");
        }

        [Test]
        public void Modulo_IsAddedAfterTheLastWideFetch()
        {
            Rig rig = new Rig();
            rig.Set(AmigaRegister.BPL1MOD, 0x100);
            rig.FetchLine(0x1000, 3, 0x38, 0xB8);
            Assert.That(rig.Pointer(0), Is.EqualTo(0x1000 + 40 + 0x100));
        }

        [Test]
        public void Pointers_Reach2Megabytes()
        {
            Rig rig = new Rig();
            rig.FetchLine(0x1000, 0, 0x38, 0x38);
            rig.Poke(0x1FFFF0, 0x1234);
            rig.SetPointer(AmigaRegister.BPL1PTH, 0x1FFFF0);
            rig.Fetched.Clear();
            rig.RunTo(102, 2);
            Assert.That(rig.Fetched[0].Value, Is.EqualTo(0x1234UL));
        }

        [Test]
        public void WindowHigh_HoldsUntilAWindowRegisterIsWritten()
        {
            Rig rig = new Rig();
            rig.FetchLine(0x1000, 0, 0x38, 0x38);
            // First line $12C, last $136: both need bit 8, which DIWSTRT alone cannot give.
            rig.Set(AmigaRegister.DIWSTRT, 0x2C81);
            rig.Set(AmigaRegister.DIWSTOP, 0x36C1);
            rig.Set(AmigaRegister.DIWHIGH, 0x2101);
            Assert.That(LinesFetched(rig), Is.EqualTo((0x12C, 0x135)));
            rig.Set(AmigaRegister.DIWSTRT, 0x2C81);
            Assert.That(LinesFetched(rig), Is.EqualTo((0x2C, 0x135)));
            // A stop in line $36: DIWSTOP alone always means $136.
            rig.Set(AmigaRegister.DIWHIGH, 0x2000);
            Assert.That(LinesFetched(rig), Is.EqualTo((0x2C, 0x35)));
        }

        private static (int First, int Last) LinesFetched(Rig rig)
        {
            rig.RunTo(0, 0);
            int first = -1;
            int last = -1;
            for (int line = 1; line < 312; line++)
            {
                rig.Fetched.Clear();
                rig.RunTo(line, 226);
                if (rig.Fetched.Count == 0) continue;
                if (first < 0) first = line;
                last = line;
            }
            return (first, last);
        }

        [Test]
        public void LargeBlit_TakesItsSizeFromTwoRegisters()
        {
            Rig rig = new Rig();
            Blit(rig, 0x01FF);
            rig.Set(AmigaRegister.BLTSIZV, 1100);
            rig.Set(AmigaRegister.BLTSIZH, 100);
            FinishBlit(rig);
            Assert.That(Peek(rig, 0x20000 + (1100 * 200) - 2), Is.EqualTo(0xFFFF));
            Assert.That(Peek(rig, 0x20000 + (1100 * 200)), Is.EqualTo((0x20000 + (1100 * 200)) >> 1 & 0xFFFF));
        }

        [Test]
        public void LowHalfOfTheBlitterControl_ChangesOnlyTheLogicFunction()
        {
            Rig rig = new Rig();
            Blit(rig, 0x0100);
            rig.Set(AmigaRegister.BLTCON0L, 0xFF);
            rig.Set(AmigaRegister.BLTSIZE, 0x41);
            FinishBlit(rig);
            Assert.That(Peek(rig, 0x20000), Is.EqualTo(0xFFFF));
        }

        [Test]
        public void DestinationOff_WritesNothing()
        {
            Rig rig = new Rig();
            Blit(rig, 0x01FF);
            rig.Set(AmigaRegister.BLTCON1, 0x80);
            rig.Set(AmigaRegister.BLTSIZE, 0x42);
            FinishBlit(rig);
            Assert.That(Peek(rig, 0x20002), Is.EqualTo(0x0001));
        }

        [Test]
        public void Copper_ReachesAllRegistersWithTheDangerBit()
        {
            Assert.That(CopperPassesALowRegister(danger: true), Is.True);
            Assert.That(CopperPassesALowRegister(danger: false), Is.False);
        }

        // Register $020 is out of reach of the first copper, with the danger bit too. The list writes it and
        // then a plane word: a copper that may not write it stops there.
        private static bool CopperPassesALowRegister(bool danger)
        {
            Rig rig = new Rig();
            rig.Poke(0x1000, 0x0020, 0x0000, AmigaRegister.BPL1DAT + 2, 0x5555, 0xFFFF, 0xFFFE);
            rig.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            rig.Set(AmigaRegister.COPCON, danger ? 2 : 0);
            rig.Set(AmigaRegister.DMACON, DmaCopper);
            rig.RunTo(310, 0);
            rig.Fetched.Clear();
            rig.RunTo(5, 0);
            return rig.Fetched.Exists(f => f.Value == 0x5555);
        }

        // FMODE bits 3 and 2: control words take the first 16 bits of a fetch of 4 or 8 bytes, a line of the
        // sprite is one fetch for each data register.
        [TestCase(0, 2)]
        [TestCase(1, 4)]
        [TestCase(3, 8)]
        public void Sprite_IsFetchedInWidePieces(int mode, int bytes)
        {
            Rig rig = new Rig();
            rig.Set(AmigaRegister.FMODE, mode << 2);
            for (int sprite = 0; sprite < 8; sprite++) rig.SetPointer(AmigaRegister.SPR0PTH + (sprite * 4), 0x30000);
            rig.SetPointer(AmigaRegister.SPR0PTH, 0x10000);
            rig.Poke(0x30000, 0, 0, 0, 0, 0, 0, 0, 0);
            rig.Poke(0x10000, 0x3080);
            rig.Poke(0x10000 + (uint)bytes, 0x3100);
            rig.Set(AmigaRegister.DMACON, DmaSprites);
            rig.RunTo(0x30, 2);
            rig.Fetched.Clear();
            rig.RunTo(0x31, 2);
            Assert.That(rig.Fetched, Has.Count.EqualTo(2));
            Assert.That(rig.Fetched[0].Offset, Is.EqualTo(AmigaRegister.SPR0POS + 4));
            int shift = bytes == 2 ? 0 : 48;
            Assert.That((rig.Fetched[0].Value >> shift) & 0xFFFF, Is.EqualTo((ulong)(0x8000 + bytes)));
            Assert.That((rig.Fetched[1].Value >> shift) & 0xFFFF, Is.EqualTo((ulong)(0x8000 + bytes + (bytes / 2))));
        }

        // The first Agnus loses this slot; see AgnusSpriteFetchTests.EarlyBitplanes_TakeTheSlotsOfTheLastSprites.
        [Test]
        public void SpriteSlotJustBeforeTheFetch_IsNotLost()
        {
            Rig rig = new Rig();
            for (int sprite = 0; sprite < 8; sprite++) rig.SetPointer(AmigaRegister.SPR0PTH + (sprite * 4), 0x30000);
            rig.Poke(0x30000, 0x3080, 0xF000);
            rig.FetchLine(0x1000, 0, 0x30, 0xD0);
            rig.Set(AmigaRegister.DMACON, DmaSprites);
            for (int sprite = 0; sprite < 8; sprite++) rig.SetPointer(AmigaRegister.SPR0PTH + (sprite * 4), 0x30000);
            rig.RunTo(26, 0);
            rig.RunTo(0x40, 2);
            rig.Fetched.Clear();
            rig.RunTo(0x41, 2);
            Assert.That(rig.Fetched.FindAll(f => f.Offset >= AmigaRegister.SPR0POS), Has.Count.EqualTo(14));
        }

        private static int Peek(Rig rig, int address) => (rig.Ram[address] << 8) | rig.Ram[address + 1];

        // Only the destination, at $20000.
        private static void Blit(Rig rig, int control0)
        {
            rig.Set(AmigaRegister.DMACON, DmaBlitter);
            rig.Set(AmigaRegister.BLTCON0, control0);
            rig.Set(AmigaRegister.BLTCON1, 0);
            rig.Set(AmigaRegister.BLTAFWM, 0xFFFF);
            rig.Set(AmigaRegister.BLTALWM, 0xFFFF);
            rig.Set(AmigaRegister.BLTDMOD, 0);
            rig.SetPointer(AmigaRegister.BLTDPTH, 0x20000);
        }

        private static void FinishBlit(Rig rig)
        {
            for (int i = 0; i < 1000000; i++)
            {
                rig.Alice.Tick();
                rig.Alice.ReadRegister(AmigaRegister.DMACONR, false, out ushort value);
                if ((value & 0x4000) == 0) break;
            }
            for (int i = 0; i < 8; i++) rig.Alice.Tick();
        }
    }
}
