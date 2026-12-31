//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Memory;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The Blizzard 1230 IV without its processor: what the program in its ROM looks for, done here step by step.
    /// </summary>
    [TestFixture]
    public class Blizzard1230CardTests
    {
        private const uint Middle = 0x48000000;
        private const uint Step = 0x40000;
        private const uint Pattern = 0x5AA5A55A;
        private const uint OtherPattern = 0xA55A5AA5;

        // The last long word that the driver writes to, and the one of the Kickstart ROM it must show at.
        private const uint LastOfCard = 0x4FFFFFFC;
        private const uint LastOfRom = 0xFFFFFC;

        [Test]
        public void Rom_HasTheStartProgramInItsEvenBytes_AndTheDriverInItsOddBytes()
        {
            AmigaBoard board = Board();
            Blizzard1230Card card = Fitted(board, 1);
            Assert.That(board.Bus.ReadMemory16(0xF00000), Is.EqualTo(0x1111), "the sign Kickstart looks for");
            Assert.That(card.Identity, Has.Length.EqualTo(AutoconfigIdentity.Bytes));
            Assert.That(card.Identity[0], Is.EqualTo(0xD0));
            Assert.That(card.ReadByte(0x80), Is.EqualTo(0x90));
            Assert.That(card.Read16(0x80), Is.EqualTo(0x9001));
            Assert.That(card.ReadByte(0x10000), Is.EqualTo(0xFF), "no SCSI kit");
        }

        // Half above the middle and half below: all of it, and no more.
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(64)]
        [TestCase(128)]
        public void Memory_MeasuredFromTheMiddleAsTheDriverDoes_HasTheSizeOfTheModule(int megabytes)
        {
            AmigaBoard board = Board();
            Fitted(board, megabytes);
            uint half = (uint)megabytes * 0x80000;
            Assert.That(Measure(board, Middle, 0x50000000), Is.EqualTo(half), "above the middle");
            Assert.That(Measure(board, Middle - 4, 0x40000000), Is.EqualTo(half), "below the middle");
        }

        [Test]
        public void KickstartInMemory_ShowsTheSameBlockAtBothPlaces_AndKeepsItOverAReset()
        {
            AmigaBoard board = Board();
            board.Rom[^1] = 0x77;
            Blizzard1230Card card = Fitted(board, 128);
            board.Bus.WriteMemory32(LastOfCard, Pattern);
            Assert.That(board.Bus.ReadMemory32(LastOfRom), Is.EqualTo(0x77), "the ROM, before");

            card.PutKickstartInMemory();
            Assert.That(board.Bus.ReadMemory32(LastOfRom), Is.EqualTo(Pattern));
            board.Bus.WriteMemory32(LastOfCard, OtherPattern);
            Assert.That(board.Bus.ReadMemory32(LastOfRom), Is.EqualTo(OtherPattern), "one block, not a copy");
            board.Bus.WriteMemory32(LastOfRom, 0);
            Assert.That(board.Bus.ReadMemory32(LastOfRom), Is.EqualTo(OtherPattern), "a program cannot write to Kickstart");

            card.Unplace();
            Assert.That(card.IsKickstartInMemory, Is.True);
            card.PowerOff();
            Assert.That(card.IsKickstartInMemory, Is.False);
            Assert.That(board.Bus.ReadMemory32(LastOfRom), Is.EqualTo(0x77), "the ROM again");
        }

        [Test]
        public void Memory_ShowsEachHalfAtASecondPlace()
        {
            AmigaBoard board = Board();
            Fitted(board, 2);
            board.Bus.WriteMemory32(Middle - 4, Pattern);
            board.Bus.WriteMemory32(Middle, OtherPattern);
            Assert.That(board.Bus.ReadMemory32(0x57FFFFFC), Is.EqualTo(Pattern));
            Assert.That(board.Bus.ReadMemory32(0x68000000), Is.EqualTo(OtherPattern));
        }

        [Test]
        public void TakenOut_LeavesTheBoardAsItWas()
        {
            AmigaBoard board = Board();
            board.Rom[^1] = 0x77;
            Blizzard1230Card card = Fitted(board, 4);
            card.PutKickstartInMemory();
            card.TakeOut();
            Assert.That(board.Bus.ReadMemory32(LastOfRom), Is.EqualTo(0x77));
            board.ChipRam[0x100] = 0x12;
            board.Bus.SetOverlayEnabled(AmigaBoard.RomOverlay, false);
            Assert.That(board.Bus.ReadMemory(Middle + 0x100), Is.EqualTo(0x12), "24 address lines: the top ones are not looked at");
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(256)]
        public void Module_OfASizeThatWasNotMade_IsRefused(int megabytes)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Fitted(Board(), megabytes));
        }

        [Test]
        public void Rom_OfAWrongSize_IsRefused()
        {
            AmigaBoard board = Board();
            Assert.Throws<ArgumentException>(() => new Blizzard1230Card(board.Bus, board.Rom, new byte[100], 1));
        }

        private static AmigaBoard Board()
        {
            AmigaBoard board = new AmigaBoard(AmigaModel.A1200);
            // The processor does this in a machine.
            board.Bus.SetEndian(Endian.BigEndian);
            return board;
        }

        private static Blizzard1230Card Fitted(AmigaBoard board, int megabytes)
        {
            // Two programs in one file, a byte of each in turn.
            byte[] rom = new byte[Blizzard1230Card.RomFileBytes];
            rom[0] = 0x11;
            rom[2] = 0x11;
            rom[1] = 0xD0;
            rom[5] = 0x20;
            rom[0x80 * 2 + 1] = 0x90;
            rom[0x81 * 2 + 1] = 0x01;
            Blizzard1230Card card = new Blizzard1230Card(board.Bus, board.Rom, rom, megabytes);
            card.Fit();
            return card;
        }

        // From one address towards another in steps of 256 KB, until a step has no memory or is the first step again.
        private static uint Measure(AmigaBoard board, uint first, uint limit)
        {
            uint size = 0;
            bool up = limit > first;
            for (uint at = first; up ? at < limit : at > limit; at = up ? at + Step : at - Step)
            {
                board.Bus.WriteMemory32(at, Pattern);
                if (board.Bus.ReadMemory32(at) != Pattern) break;
                if (size != 0)
                {
                    board.Bus.WriteMemory32(at, OtherPattern);
                    if (board.Bus.ReadMemory32(first) == OtherPattern) break;
                }
                size += Step;
            }
            return size;
        }
    }
}
