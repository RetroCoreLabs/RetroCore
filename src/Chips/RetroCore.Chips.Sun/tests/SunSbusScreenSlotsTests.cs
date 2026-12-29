//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SBus slots with screen cards: which cards are in, which screen is first, and what is refused.
    /// </summary>
    [TestFixture]
    public class SunSbusScreenSlotsTests
    {
        private const uint Base = 0x1000_0000;

        private Board _board = null!;
        private SunSbusScreenSlots _slots = null!;

        // A board with every card ROM, and a list of what is on its bus.
        private sealed class Board : ISunSbusScreenBoard
        {
            public readonly Dictionary<string, IMemoryDevice> Devices = new Dictionary<string, IMemoryDevice>();
            public readonly List<string> Chips = new List<string>();
            public readonly HashSet<string> MissingFiles = new HashSet<string>();
            public readonly bool[] Interrupts = new bool[4];
            public SunSbusScreenCard Refused = SunSbusScreenCard.Empty;

            public string? RomsFolder { get; set; } = "the/folder";

            public void Install(IMemoryDevice device, string name) => Devices.Add(name, device);

            public void Remove(string name) => Devices.Remove(name);

            public void List(IChip chip, string name, bool fitted)
            {
                if (fitted) Chips.Add(name); else Chips.Remove(name);
            }

            public void SetInterrupt(int slot, bool asserted) => Interrupts[slot] = asserted;

            public long ReadEmulatedNanoseconds() => 0;

            public bool TryFindProm(string fileName, out byte[] image, out string path)
            {
                path = fileName;
                bool there = RomsFolder != null && !MissingFiles.Contains(fileName);
                image = !there ? Array.Empty<byte>()
                    : new byte[fileName == SunSbusScreenSlots.CgThreePromFile ? SunSbusFramebuffer.CgThreePromSize : SunSbusFramebuffer.TurboGxPlusPromSize];
                return there;
            }

            public string? RefusalOf(SunSbusScreenCard card) => card == Refused ? "not on this model" : null;
        }

        [SetUp]
        public void SetUp()
        {
            _board = new Board();
            _slots = Build(null);
        }

        [Test]
        public void EveryCard_IsAScreenOfItsOwn_AtTheAddressesOfItsSlot()
        {
            Assert.That(Apply("--slot2=turbogx+", "--slot3=cgthree"), Is.Null);

            Assert.That(_slots.Screens, Has.Count.EqualTo(3));
            Assert.That(_slots.Screens, Is.Unique);
            Assert.That(((SunCgThree)_slots.CardIn(1)!.Chip).StartAddress, Is.EqualTo(Base + 0x40_0000u));
            Assert.That(((SunCgSix)_slots.CardIn(2)!.Chip).StartAddress, Is.EqualTo(Base + 0x1020_0000u));
            Assert.That(((SunCgThree)_slots.CardIn(3)!.Chip).StartAddress, Is.EqualTo(Base + 0x2040_0000u));
            Assert.That(_slots.NameOfScreen(0), Is.EqualTo("cgthree (slot 1)"));
            Assert.That(_slots.NameOfScreen(1), Is.EqualTo("TurboGX+ (slot 2)"));
            Assert.That(_board.Devices, Has.Count.EqualTo(9), "registers, video memory and PROM of each card");
            Assert.That(_board.Chips, Has.Count.EqualTo(3));
        }

        [Test]
        public void ACardTakenOut_LeavesNothingBehind()
        {
            SunCgThree cgThree = (SunCgThree)_slots.CardIn(1)!.Chip;
            Interrupt(cgThree);
            Assert.That(_board.Interrupts[1], Is.True);

            Assert.That(Apply("--slot1=empty"), Is.Null);
            Assert.That(_board.Interrupts[1], Is.False, "the line goes up with the card");
            Assert.That(_board.Devices, Is.Empty);
            Assert.That(_board.Chips, Is.Empty);
            Assert.That(_slots.Screens, Is.Empty);
            Assert.That(_slots.First, Is.Null);
            Assert.That(_slots.MissingProm, Is.Null, "no card, no missing ROM");

            cgThree.Reset();
            Interrupt(cgThree);
            Assert.That(_board.Interrupts[1], Is.False, "a card on the table pulls no line");
        }

        [Test]
        public void EachCard_HasTheInterruptLineOfItsSlot()
        {
            Apply("--slot2=cgthree");
            Interrupt((SunCgThree)_slots.CardIn(2)!.Chip);

            Assert.That(_board.Interrupts, Is.EqualTo(new[] { false, false, true, false }));
        }

        [Test]
        public void TheFirstScreen_IsTheFirstCardWithItsProm()
        {
            _board.MissingFiles.Add(SunSbusScreenSlots.CgThreePromFile);
            _slots = Build(null);
            Assert.That(_slots.MissingProm, Does.Contain(SunSbusScreenSlots.CgThreePromFile));

            Apply("--slot2=turbogx+");
            Assert.That(_slots.First, Is.SameAs(_slots.CardIn(2)!.Chip), "the boot PROM passes over the card without a PROM");
            Assert.That(_slots.Screens[1], Is.SameAs(_slots.CardIn(1)!.Chip));
            Assert.That(_slots.MissingProm, Is.Null, "there is a picture");

            _board.MissingFiles.Clear();
            _slots.FitProms();
            Assert.That(_slots.First, Is.SameAs(_slots.CardIn(1)!.Chip));
        }

        [Test]
        public void TheScreenOnTheBoard_ComesAfterTheCards()
        {
            SunBwTwo own = new SunBwTwo(SunBwTwo.BwTwoType.SBus, name: "own");
            _slots = Build(own);
            Assert.That(_slots.Screens, Is.EqualTo(new IDisplayChip[] { _slots.CardIn(1)!.Chip, own }));
            Assert.That(_slots.NameOfScreen(1), Is.EqualTo("own screen"));

            Apply("--slot1=empty");
            Assert.That(_slots.Screens, Is.EqualTo(new IDisplayChip[] { own }));

            _board.MissingFiles.Add(SunSbusScreenSlots.CgThreePromFile);
            _slots = Build(own);
            Assert.That(_slots.First, Is.SameAs(own), "the card has no PROM");
            Assert.That(_slots.MissingProm, Is.Null, "the board's screen has its driver in the boot PROM");
        }

        [Test]
        public void WhatCannotWork_IsRefusedWithTheReason_AndTheRestIsDone()
        {
            _board.MissingFiles.Add(SunSbusScreenSlots.TurboGxPlusPromFile);
            IDisplayChip before = _slots.CardIn(1)!.Chip;

            string? refused = Apply("--slot1=turbogx+", "--slot2=cgthree", "--slot3=cgnine", "--slot7=cgthree", "--net=none", "--slotted=x");

            Assert.That(refused, Does.Contain(SunSbusScreenSlots.TurboGxPlusPromFile + " is not in the/folder").And.Contain("cgnine").And.Contain("no SBus slot 7"));
            Assert.That(_slots.CardIn(1)!.Chip, Is.SameAs(before), "slot 1 keeps its card");
            Assert.That(_slots.CardIn(2), Is.Not.Null, "slot 2 is done");
            Assert.That(_slots.CardIn(3), Is.Null);

            _board.MissingFiles.Clear();
            _board.Refused = SunSbusScreenCard.TurboGxPlus;
            Assert.That(Apply("--slot3=turbogx+"), Does.Contain("not on this model"));
        }

        [Test]
        public void ChoosingWhatIsThere_ChangesNothing()
        {
            IDisplayChip before = _slots.CardIn(1)!.Chip;

            Assert.That(_slots.ApplyOptions(new[] { "--slot1=cgthree", "--slot2=empty", "--slot3=" }, out string? refused), Is.False);
            Assert.That(refused, Is.Null);
            Assert.That(_slots.CardIn(1)!.Chip, Is.SameAs(before));
        }

        // Until the host names the ROMs folder nobody can say that a ROM is missing.
        [Test]
        public void ACardChosenBeforeTheRomsFolderIsKnown_GetsItsPromLater()
        {
            _board.RomsFolder = null;
            Assert.That(Apply("--slot1=empty", "--slot2=turbogx+"), Is.Null);
            Assert.That(_slots.MissingProm, Does.Contain(SunSbusScreenSlots.TurboGxPlusPromFile));

            _board.RomsFolder = "the/folder";
            _slots.FitProms();
            Assert.That(_slots.MissingProm, Is.Null);
        }

        // Three slots of 256 MB, a cgthree in the first.
        private SunSbusScreenSlots Build(IDisplayChip? own)
        {
            _board.Devices.Clear();
            _board.Chips.Clear();
            return new SunSbusScreenSlots(_board, new[]
            {
                new SunSbusScreenSlot(1, Base, SunSbusScreenCard.CgThree),
                new SunSbusScreenSlot(2, Base + 0x1000_0000, SunSbusScreenCard.Empty),
                new SunSbusScreenSlot(3, Base + 0x2000_0000, SunSbusScreenCard.Empty),
            }, own, "own screen");
        }

        private string? Apply(params string[] args)
        {
            _slots.ApplyOptions(args, out string? refused);
            return refused;
        }

        // Interrupt, video and timing enable, then one vertical sync.
        private static void Interrupt(SunCgThree cgThree)
        {
            cgThree.WriteByte(cgThree.StartAddress + 0x10, 0xE0);
            cgThree.Tick();
        }
    }
}
