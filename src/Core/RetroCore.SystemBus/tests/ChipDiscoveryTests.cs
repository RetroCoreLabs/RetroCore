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
using RetroCore.SystemBus;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Which chips a bus hands to the chip tools: those attached to it, those on a board behind a device, and those only
    /// the machine's clock knows.
    /// </summary>
    [TestFixture]
    public sealed class ChipDiscoveryTests
    {
        private sealed class PlainChip : IChip
        {
            public string Name => "plain";
            public string ChipType => "plain";
            public bool IsEnabled { get; set; } = true;
            public void Reset() { }
        }

        private sealed class BoardChip : IChip, IChipHost
        {
            public readonly List<object> Chips = new List<object>();
            public string Name => "board";
            public string ChipType => "board";
            public bool IsEnabled { get; set; } = true;
            public void Reset() { }
            public IReadOnlyList<object> ChipsOnBoard => Chips;
        }

        private sealed class Stepper : IChipHost
        {
            public readonly List<object> Chips = new List<object>();
            public IReadOnlyList<object> ChipsOnBoard => Chips;
        }

        /// <summary>
        /// A chip on a card on a board is listed, and two boards that name each other are each listed once.
        /// </summary>
        [Test]
        public void ChipsBehindADevice_AreListedOnce()
        {
            SystemBus bus = new SystemBus();
            BoardChip board = new BoardChip();
            BoardChip card = new BoardChip();
            PlainChip chip = new PlainChip();
            board.Chips.Add(card);
            card.Chips.Add(chip);
            card.Chips.Add(board);
            bus.RegisterDevice(board);

            List<DiscoveredChip> found = ChipDiscovery.Collect(bus);

            Assert.That(found.Count, Is.EqualTo(3));
            Assert.That(found[0].Chip, Is.SameAs(board));
            Assert.That(found[1].Chip, Is.SameAs(card));
            Assert.That(found[2].Chip, Is.SameAs(chip));
        }

        /// <summary>
        /// Of what the clock steps, the chips are listed, a stepper that is no chip gives the chips it steps, and the rest is left out.
        /// </summary>
        [Test]
        public void ChipsOnlyTheClockKnows_AreListed()
        {
            SystemBus bus = new SystemBus();
            PlainChip clocked = new PlainChip();
            PlainChip stepped = new PlainChip();
            Stepper stepper = new Stepper();
            stepper.Chips.Add(stepped);
            object[] devices = new object[] { clocked, stepper, new object() };

            Assert.That(ChipDiscovery.Collect(bus).Count, Is.Zero);
            bus.ClockedDevices = () => devices;
            List<DiscoveredChip> found = ChipDiscovery.Collect(bus);

            Assert.That(found.Count, Is.EqualTo(2));
            Assert.That(found[0].Chip, Is.SameAs(clocked));
            Assert.That(found[1].Chip, Is.SameAs(stepped));
        }
    }
}
