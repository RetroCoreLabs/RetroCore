//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// A screen card that goes in an SBus slot.
    /// </summary>
    public enum SunSbusScreenCard
    {
        /// <summary>
        /// The slot is empty.
        /// </summary>
        Empty,

        /// <summary>
        /// The cgthree, Sun 501-1415: 256 colours, no drawing hardware.
        /// </summary>
        CgThree,

        /// <summary>
        /// The TurboGX+, Sun 501-2253: a cgsix with 256 colours and drawing hardware.
        /// </summary>
        TurboGxPlus,

        /// <summary>
        /// The bwtwo, black and white. No ROM of the card is known, so it is no choice for the user.
        /// </summary>
        BwTwo,
    }

    /// <summary>
    /// An SBus slot that takes a screen card.
    /// </summary>
    /// <param name="Number">
    /// The slot's number, as the boot PROM counts.
    /// </param>
    /// <param name="Base">
    /// The first physical address of the slot.
    /// </param>
    /// <param name="Standard">
    /// The card a new machine has in it.
    /// </param>
    public readonly record struct SunSbusScreenSlot(int Number, uint Base, SunSbusScreenCard Standard);

    /// <summary>
    /// What the screen cards need of the board they sit in.
    /// </summary>
    public interface ISunSbusScreenBoard
    {
        /// <summary>
        /// Puts a part of a card on the bus.
        /// </summary>
        /// <param name="device">
        /// The part.
        /// </param>
        /// <param name="name">
        /// The name it is taken off by.
        /// </param>
        void Install(IMemoryDevice device, string name);

        /// <summary>
        /// Takes a part of a card off the bus. A name that is not there does nothing.
        /// </summary>
        /// <param name="name">
        /// The name it was put on with.
        /// </param>
        void Remove(string name);

        /// <summary>
        /// Shows or hides a card's chip in the machine's list of chips.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="name">
        /// The chip's name in the list.
        /// </param>
        /// <param name="fitted">
        /// True when the card goes in, false when it comes out.
        /// </param>
        void List(IChip chip, string name, bool fitted);

        /// <summary>
        /// The interrupt line of the card in a slot, SBus level 5.
        /// </summary>
        /// <param name="slot">
        /// The slot's number.
        /// </param>
        /// <param name="asserted">
        /// True while the card pulls the line.
        /// </param>
        void SetInterrupt(int slot, bool asserted);

        /// <summary>
        /// The machine's emulated time.
        /// </summary>
        /// <returns>
        /// Emulated nanoseconds since power-on.
        /// </returns>
        long ReadEmulatedNanoseconds();

        /// <summary>
        /// The machine's ROMs folder, or null while the machine has not been given it, so that nobody
        /// can say yet that a file is missing.
        /// </summary>
        string? RomsFolder { get; }

        /// <summary>
        /// Finds a card's FCode PROM in the machine's ROMs folder.
        /// </summary>
        /// <param name="fileName">
        /// The file to look for.
        /// </param>
        /// <param name="image">
        /// The contents; empty when it is not there.
        /// </param>
        /// <param name="path">
        /// The file found.
        /// </param>
        /// <returns>
        /// True when the file is there.
        /// </returns>
        bool TryFindProm(string fileName, out byte[] image, out string path);

        /// <summary>
        /// Says why this model cannot use a card, from what is known of the real machine.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        /// <returns>
        /// The reason, or null when the card works.
        /// </returns>
        string? RefusalOf(SunSbusScreenCard card);
    }

    /// <summary>
    /// The SBus slots of a machine that take screen cards, and the cards in them.
    /// </summary>
    /// <remarks>
    /// <para><b>The setting</b></para>
    /// Each slot is one machine option, <c>slot0</c> to <c>slot3</c>, with the card in it. The option
    /// texts are here, so that they are the same on every Sun.
    ///
    /// <para><b>Changing a card</b></para>
    /// A card is changed with the power off: the machine resets itself after <see cref="ApplyOptions"/>
    /// reports a change. The scheduler cannot drop a device, so it holds this object, which passes the
    /// vertical sync on to the cards that are in now.
    /// </remarks>
    public sealed class SunSbusScreenSlots : ISchedulableDevice
    {
        /// <summary>
        /// The options of the four slots.
        /// </summary>
        public const string Slot0 = "slot0";

        /// <inheritdoc cref="Slot0"/>
        public const string Slot1 = "slot1";

        /// <inheritdoc cref="Slot0"/>
        public const string Slot2 = "slot2";

        /// <inheritdoc cref="Slot0"/>
        public const string Slot3 = "slot3";

        /// <summary>
        /// The value for an empty slot.
        /// </summary>
        public const string EmptyValue = "empty";

        /// <summary>
        /// The value for the cgthree.
        /// </summary>
        public const string CgThreeValue = "cgthree";

        /// <summary>
        /// The value for the TurboGX+.
        /// </summary>
        public const string TurboGxPlusValue = "turbogx+";

        /// <summary>
        /// The choices of a slot.
        /// </summary>
        public const string Values = EmptyValue + "|" + CgThreeValue + "|" + TurboGxPlusValue;

        /// <summary>
        /// The names of the choices.
        /// </summary>
        public const string ValueLabels = EmptyValue + "=Empty|" + CgThreeValue + "=cgthree|" + TurboGxPlusValue + "=TurboGX+";

        /// <summary>
        /// What each choice is.
        /// </summary>
        public const string ValueDescriptions =
            EmptyValue + "=No card." +
            "|" + CgThreeValue + "=256 colours, 1152x900. Needs " + CgThreePromFile + " in the ROMs folder." +
            "|" + TurboGxPlusValue + "=256 colours, 1152x900, with drawing hardware. Needs " + TurboGxPlusPromFile + " in the ROMs folder.";

        /// <summary>
        /// What a slot is, when the machine has no screen on its board.
        /// </summary>
        public const string Description =
            "The screen card in this SBus slot. Each card is a screen of its own. The boot ROM writes on the card in the lowest slot. With every slot empty the text is on Terminal 1 (ttya).";

        /// <summary>
        /// What a slot is, on a machine with a screen on its board.
        /// </summary>
        public const string DescriptionBesideTheBoardsScreen =
            "The screen card in this SBus slot, beside the screen on the board. The boot ROM writes on the card in the lowest slot, and on the board's screen when all slots are empty.";

        /// <summary>
        /// The FCode PROM of the cgthree.
        /// </summary>
        public const string CgThreePromFile = "sunw,501-1415.bin";

        /// <summary>
        /// The FCode PROM of the TurboGX+.
        /// </summary>
        public const string TurboGxPlusPromFile = "sunw,501-2253.bin";

        /// <summary>
        /// The vertical sync rate of the cards, the 66 Hz they declare for 1152x900.
        /// </summary>
        public const double RefreshHz = 66.0;

        private const string OptionPrefix = "--slot";

        private readonly ISunSbusScreenBoard _board;
        private readonly SunSbusScreenSlot[] _slots;
        private readonly FittedCard?[] _cards;
        private readonly IDisplayChip? _boardScreen;
        private readonly string _boardScreenName;
        private readonly List<IDisplayChip> _screens = new List<IDisplayChip>();

        // A card that is in a slot. Its lines go through here, so a card taken out pulls nothing.
        private sealed class FittedCard
        {
            private readonly ISunSbusScreenBoard _board;
            private readonly int _slot;

            public FittedCard(ISunSbusScreenBoard board, SunSbusScreenSlot slot, SunSbusScreenCard kind, SunSbusFramebuffer card)
            {
                _board = board;
                _slot = slot.Number;
                Kind = kind;
                Card = card;
                IsIn = true;
                switch (card.Chip)
                {
                    case SunCgThree cgThree:
                        cgThree.OnIRQ += SetInterrupt;
                        break;
                    case SunBwTwo bwTwo:
                        bwTwo.OnIRQ += SetInterrupt;
                        break;
                    case SunCgSix cgSix:
                        cgSix.TimeSource = board.ReadEmulatedNanoseconds;
                        cgSix.OnIRQ += SetInterrupt;
                        break;
                }
            }

            public SunSbusScreenCard Kind { get; }

            public SunSbusFramebuffer Card { get; }

            public bool IsIn { get; private set; }

            // The names of the card's parts on the bus.
            public string Name => $"{NameOf(Kind)} (slot {_slot})";

            public string VideoMemoryName => Name + " video memory";

            public string PromName => Name + " FCode PROM";

            public void TakeOut()
            {
                IsIn = false;
                _board.SetInterrupt(_slot, false);
            }

            private void SetInterrupt(bool asserted)
            {
                if (IsIn) _board.SetInterrupt(_slot, asserted);
            }
        }

        /// <summary>
        /// Puts the standard cards in the slots.
        /// </summary>
        /// <param name="board">
        /// The board.
        /// </param>
        /// <param name="slots">
        /// The slots, in the order in which the boot PROM looks at them.
        /// </param>
        /// <param name="boardScreen">
        /// The screen on the board, which the boot PROM looks at after the slots, or null.
        /// </param>
        /// <param name="boardScreenName">
        /// The name of that screen for its tab.
        /// </param>
        public SunSbusScreenSlots(ISunSbusScreenBoard board, SunSbusScreenSlot[] slots, IDisplayChip? boardScreen = null, string boardScreenName = "")
        {
            _board = board;
            _boardScreen = boardScreen;
            _boardScreenName = boardScreenName;
            _slots = slots;
            _cards = new FittedCard?[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                Fit(i, slots[i].Standard);
            }
            ListScreens();
        }

        /// <summary>
        /// The number of slots.
        /// </summary>
        public int Count => _slots.Length;

        /// <summary>
        /// Every screen of the machine, the one with the boot PROM's text first.
        /// </summary>
        /// <remarks>
        /// The PROM takes the first screen it finds: the cards in the order of the slots, then the
        /// screen on the board. It passes over a card without its FCode PROM.
        /// </remarks>
        public IReadOnlyList<IDisplayChip> Screens => _screens;

        /// <summary>
        /// The screen with the boot PROM's text, or null when the machine has no screen.
        /// </summary>
        public IDisplayChip? First => _screens.Count == 0 ? null : _screens[0];

        /// <summary>
        /// The missing FCode PROM without which there is no picture at all, or null.
        /// </summary>
        public string? MissingProm
        {
            get
            {
                if (_boardScreen != null) return null;
                string? missing = null;
                for (int i = 0; i < _cards.Length; i++)
                {
                    FittedCard? card = _cards[i];
                    if (card == null) continue;
                    if (!card.Card.NeedsProm) return null;
                    missing ??= MissingPromText(card.Kind);
                }
                return missing;
            }
        }

        /// <summary>
        /// The card in a slot.
        /// </summary>
        /// <param name="slot">
        /// The slot's number.
        /// </param>
        /// <returns>
        /// The card, or null when the slot is empty or the machine has no such slot.
        /// </returns>
        public SunSbusFramebuffer? CardIn(int slot)
        {
            int index = IndexOf(slot);
            return index < 0 ? null : _cards[index]?.Card;
        }

        /// <summary>
        /// The name of a screen for its tab: "TurboGX+ (slot 1)".
        /// </summary>
        /// <param name="index">
        /// Its place in <see cref="Screens"/>.
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public string NameOfScreen(int index)
        {
            IDisplayChip screen = _screens[index];
            for (int i = 0; i < _cards.Length; i++)
            {
                if (_cards[i] != null && ReferenceEquals(_cards[i]!.Card.Chip, screen)) return _cards[i]!.Name;
            }
            return _boardScreenName;
        }

        /// <summary>
        /// Takes the <c>--slotN=</c> options out of a machine's arguments and changes the cards.
        /// </summary>
        /// <param name="args">
        /// The machine's arguments.
        /// </param>
        /// <param name="refused">
        /// Why a choice cannot work, or null. The slot keeps the card it had; the other slots are done.
        /// </param>
        /// <returns>
        /// True when a card was changed, so that the machine must be reset.
        /// </returns>
        public bool ApplyOptions(string[] args, out string? refused)
        {
            refused = null;
            bool changed = false;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == null || !arg.StartsWith(OptionPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                int equals = arg.IndexOf('=');
                if (equals < 0 || !int.TryParse(arg.AsSpan(OptionPrefix.Length, equals - OptionPrefix.Length), NumberStyles.None,
                        CultureInfo.InvariantCulture, out int slot))
                {
                    continue;
                }

                string value = arg.Substring(equals + 1).Trim();
                if (value.Length == 0) continue;
                string? problem = Change(slot, value, ref changed);
                if (problem != null) refused = refused == null ? problem : refused + " " + problem;
            }
            return changed;
        }

        /// <summary>
        /// Gives each card that has no FCode PROM the one from the ROMs folder, which a host can name
        /// after it has built the machine.
        /// </summary>
        public void FitProms()
        {
            for (int i = 0; i < _cards.Length; i++)
            {
                if (_cards[i] != null) FitProm(_cards[i]!);
            }
            ListScreens();
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            for (int i = 0; i < _cards.Length; i++)
            {
                _cards[i]?.Card.Clock(tick);
            }
        }

        /// <summary>
        /// Resets the cards.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _cards.Length; i++)
            {
                _cards[i]?.Card.Reset();
            }
        }

        private static string NameOf(SunSbusScreenCard card)
        {
            return card switch
            {
                SunSbusScreenCard.CgThree => "cgthree",
                SunSbusScreenCard.TurboGxPlus => "TurboGX+",
                SunSbusScreenCard.BwTwo => "bwtwo",
                _ => "Empty",
            };
        }

        private static string? PromFileOf(SunSbusScreenCard card)
        {
            return card switch
            {
                SunSbusScreenCard.CgThree => CgThreePromFile,
                SunSbusScreenCard.TurboGxPlus => TurboGxPlusPromFile,
                _ => null,
            };
        }

        private string MissingPromText(SunSbusScreenCard card)
        {
            return $"The {NameOf(card)} card needs its ROM: {PromFileOf(card)} is not in {_board.RomsFolder ?? "the ROMs folder"}.";
        }

        private static SunSbusFramebuffer Build(uint slotBase, SunSbusScreenCard card, string name)
        {
            return card switch
            {
                SunSbusScreenCard.CgThree => SunSbusFramebuffer.CreateCgThree(slotBase, name, SunSbusFramebuffer.CgThreePromSize),
                SunSbusScreenCard.TurboGxPlus => SunSbusFramebuffer.CreateCgSix(slotBase, name, SunSbusFramebuffer.TurboGxPlusPromSize),
                SunSbusScreenCard.BwTwo => SunSbusFramebuffer.CreateBwTwo(slotBase, name),
                _ => throw new ArgumentOutOfRangeException(nameof(card), card, "not a card"),
            };
        }

        // Done again when a card is changed or gets its FCode PROM: both can change the first screen.
        private void ListScreens()
        {
            _screens.Clear();
            int first = 0;
            bool found = false;
            for (int i = 0; i < _cards.Length; i++)
            {
                SunSbusFramebuffer? card = _cards[i]?.Card;
                if (card == null) continue;
                if (!found && !card.NeedsProm)
                {
                    found = true;
                    first = _screens.Count;
                }
                _screens.Add(card.Chip);
            }
            if (_boardScreen != null)
            {
                if (!found) first = _screens.Count;
                _screens.Add(_boardScreen);
            }
            if (first == 0) return;
            IDisplayChip console = _screens[first];
            _screens.RemoveAt(first);
            _screens.Insert(0, console);
        }

        private int IndexOf(int slot)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Number == slot) return i;
            }
            return -1;
        }

        // Puts the card a value names in a slot. Returns why that cannot be done, or null.
        private string? Change(int slot, string value, ref bool changed)
        {
            int index = IndexOf(slot);
            if (index < 0) return $"This machine has no SBus slot {slot} for a card.";

            SunSbusScreenCard wanted;
            switch (value.ToLowerInvariant())
            {
                case EmptyValue: wanted = SunSbusScreenCard.Empty; break;
                case CgThreeValue: wanted = SunSbusScreenCard.CgThree; break;
                case TurboGxPlusValue: wanted = SunSbusScreenCard.TurboGxPlus; break;
                default: return $"Slot {slot}: '{value}' is not one of {Values}.";
            }
            if (wanted == (_cards[index]?.Kind ?? SunSbusScreenCard.Empty)) return null;

            string? refusal = wanted == SunSbusScreenCard.Empty ? null : _board.RefusalOf(wanted);
            if (refusal != null) return $"Slot {slot}: {refusal}";
            string? promFile = PromFileOf(wanted);
            if (promFile != null && _board.RomsFolder != null && !_board.TryFindProm(promFile, out _, out _)) return $"Slot {slot}: {MissingPromText(wanted)}";

            Fit(index, wanted);
            ListScreens();
            changed = true;
            return null;
        }

        private void Fit(int index, SunSbusScreenCard kind)
        {
            FittedCard? old = _cards[index];
            if (old != null)
            {
                old.TakeOut();
                _board.Remove(old.Name);
                _board.Remove(old.VideoMemoryName);
                _board.Remove(old.PromName);
                _board.List(old.Card.Chip, old.Name, fitted: false);
                _cards[index] = null;
            }
            if (kind == SunSbusScreenCard.Empty) return;

            SunSbusScreenSlot slot = _slots[index];
            FittedCard card = new FittedCard(_board, slot, kind, Build(slot.Base, kind, NameOf(kind)));
            _board.Install(card.Card.Registers, card.Name);
            _board.Install(card.Card.VideoMemory, card.VideoMemoryName);
            _board.List(card.Card.Chip, card.Name, fitted: true);
            _cards[index] = card;
            FitProm(card);
        }

        // Without its FCode PROM nothing answers at the card's offset 0, and the boot PROM finds no
        // card there. An image of the wrong size is refused rather than padded.
        private void FitProm(FittedCard card)
        {
            string? file = PromFileOf(card.Kind);
            if (file == null || !card.Card.NeedsProm || !_board.TryFindProm(file, out byte[] image, out string path)) return;
            card.Card.FitProm(image, path);
            _board.Install(card.Card.Prom!, card.PromName);
        }
    }
}
