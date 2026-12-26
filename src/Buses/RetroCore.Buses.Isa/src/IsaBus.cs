//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// The ISA slots of one machine: numbered slots of 8 or 16 bits, the card in each, and the
    /// interrupt lines the cards share.
    /// </summary>
    /// <remarks>
    /// <para>The bus belongs to the machine, which hands it its motherboard
    /// (<see cref="IIsaBoard"/>). A card goes in with <see cref="Insert"/> and comes out with
    /// <see cref="Remove"/>; a 16-bit card is refused in an 8-bit slot, and so is a card whose
    /// jumpers ask for a line its own connector does not carry.</para>
    /// <para>Two cards that claim the same thing are allowed in (decision D4 of the ISA design);
    /// <see cref="FindClashes"/> says which, in plain words.</para>
    /// <para>The lines each connector carries come from the ISA design's list of bus facts: the
    /// 8-bit connector IRQ 2 to 7 and DMA 1 to 3, the 16-bit connector also IRQ 10, 11, 12, 14, 15
    /// and DMA 0, 5, 6, 7. That list is still to be checked against the IBM PC AT Technical
    /// Reference, of which no copy was at hand when this was written.</para>
    /// </remarks>
    public sealed class IsaBus
    {
        // Interrupt lines on each connector, as a bit per line.
        private const int Irq8BitMask = (1 << 2) | (1 << 3) | (1 << 4) | (1 << 5) | (1 << 6) | (1 << 7);
        private const int Irq16BitMask = Irq8BitMask | (1 << 10) | (1 << 11) | (1 << 12) | (1 << 14) | (1 << 15);

        // DMA channels on each connector, as a bit per channel.
        private const int Dma8BitMask = (1 << 1) | (1 << 2) | (1 << 3);
        private const int Dma16BitMask = Dma8BitMask | (1 << 0) | (1 << 5) | (1 << 6) | (1 << 7);

        private readonly IIsaBoard _board;
        private readonly IsaSlotWidth[] _widths;
        private readonly Slot?[] _slots;
        private readonly IsaBusActivitySource _activity;

        /// <summary>
        /// Builds the slots of a board.
        /// </summary>
        /// <param name="board">
        /// The motherboard the slots are on.
        /// </param>
        /// <param name="slotWidths">
        /// The width of each slot, slot 1 first, as the board's manual gives them.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="board"/> or <paramref name="slotWidths"/> is null.
        /// </exception>
        public IsaBus(IIsaBoard board, IsaSlotWidth[] slotWidths)
        {
            _board = board ?? throw new ArgumentNullException(nameof(board));
            if (slotWidths == null) throw new ArgumentNullException(nameof(slotWidths));
            _widths = (IsaSlotWidth[])slotWidths.Clone();
            _slots = new Slot?[_widths.Length];
            _activity = new IsaBusActivitySource(this);
        }

        /// <summary>
        /// Gets the number of slots on the board.
        /// </summary>
        public int SlotCount => _widths.Length;

        /// <summary>
        /// Gets the bus's trace: what the cards do, recorded while it is switched on. The machine
        /// registers this one instance for the bus activity window, the CLI and the MCP, so all
        /// three share its switch and its filter.
        /// </summary>
        public IsaBusActivitySource Activity => _activity;

        /// <summary>
        /// Gets the motherboard the slots are on.
        /// </summary>
        internal IIsaBoard Board => _board;

        /// <summary>
        /// Gets the identity attribute of a card type.
        /// </summary>
        /// <param name="cardType">
        /// The card's class.
        /// </param>
        /// <returns>
        /// The attribute, or null when the class carries none.
        /// </returns>
        public static IsaCardAttribute? GetCardAttribute(Type cardType)
        {
            return (IsaCardAttribute?)Attribute.GetCustomAttribute(cardType, typeof(IsaCardAttribute), false);
        }

        /// <summary>
        /// Gets whether a connector of the given width carries an interrupt line.
        /// </summary>
        /// <param name="line">
        /// The line, named by its pin.
        /// </param>
        /// <param name="width">
        /// The connector.
        /// </param>
        /// <returns>
        /// True when it does.
        /// </returns>
        public static bool CarriesIrq(int line, IsaSlotWidth width)
        {
            int mask = width == IsaSlotWidth.Bits16 ? Irq16BitMask : Irq8BitMask;
            return line >= 0 && line < 16 && (mask & (1 << line)) != 0;
        }

        /// <summary>
        /// Gets whether a connector of the given width carries a DMA channel.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="width">
        /// The connector.
        /// </param>
        /// <returns>
        /// True when it does.
        /// </returns>
        public static bool CarriesDma(int channel, IsaSlotWidth width)
        {
            int mask = width == IsaSlotWidth.Bits16 ? Dma16BitMask : Dma8BitMask;
            return channel >= 0 && channel < 8 && (mask & (1 << channel)) != 0;
        }

        /// <summary>
        /// Gets the width of a slot.
        /// </summary>
        /// <param name="number">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// Its width.
        /// </returns>
        public IsaSlotWidth SlotWidth(int number) => _widths[Index(number)];

        /// <summary>
        /// Gets the card in a slot.
        /// </summary>
        /// <param name="number">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// The card, or null when the slot is empty.
        /// </returns>
        public IIsaCard? CardIn(int number) => _slots[Index(number)]?.Card;

        /// <summary>
        /// Gets the jumper settings of the card in a slot.
        /// </summary>
        /// <param name="number">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// A copy of the settings, or null when the slot is empty.
        /// </returns>
        public IsaJumperSettings? SettingsIn(int number) => _slots[Index(number)]?.Settings.Clone();

        /// <summary>
        /// Gets the slot a card is in.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        /// <returns>
        /// The slot's number, or 0 when the card is in no slot of this bus.
        /// </returns>
        public int SlotOf(IIsaCard card)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot? slot = _slots[i];
                if (slot != null && ReferenceEquals(slot.Card, card))
                {
                    return i + 1;
                }
            }
            return 0;
        }

        /// <summary>
        /// Finds an empty slot for a card of the given width: the first empty slot of exactly that
        /// width, else the first empty wider one, so an 8-bit card leaves the 16-bit slots free.
        /// </summary>
        /// <param name="cardWidth">
        /// The width the card needs.
        /// </param>
        /// <returns>
        /// The slot's number, or 0 when no empty slot fits.
        /// </returns>
        public int FindFreeSlot(IsaSlotWidth cardWidth)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] == null && _widths[i] == cardWidth)
                {
                    return i + 1;
                }
            }
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] == null && _widths[i] > cardWidth)
                {
                    return i + 1;
                }
            }
            return 0;
        }

        /// <summary>
        /// Puts a card in a slot and installs it.
        /// </summary>
        /// <param name="number">
        /// The slot's number, from 1.
        /// </param>
        /// <param name="card">
        /// The card; its class carries <see cref="IsaCardAttribute"/>.
        /// </param>
        /// <param name="settings">
        /// The card's jumper values; the bus keeps its own copy.
        /// </param>
        /// <param name="roms">
        /// The images found for the card's ROM slots.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="card"/>, <paramref name="settings"/> or
        /// <paramref name="roms"/> is null.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the board has no slot <paramref name="number"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the slot is taken, the card is already in a slot, the class carries no
        /// <see cref="IsaCardAttribute"/>, the settings belong to another card type, a 16-bit card
        /// meets an 8-bit slot, or the card's jumpers ask for an interrupt line or DMA channel its
        /// connector does not carry.
        /// </exception>
        public void Insert(int number, IIsaCard card, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (card == null) throw new ArgumentNullException(nameof(card));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (roms == null) throw new ArgumentNullException(nameof(roms));
            int index = Index(number);
            if (_slots[index] != null)
            {
                throw new InvalidOperationException("Slot " + number + " already holds " + _slots[index]!.CardName + ".");
            }
            if (SlotOf(card) != 0)
            {
                throw new InvalidOperationException("That card is already in slot " + SlotOf(card) + ".");
            }
            IsaCardAttribute? identity = GetCardAttribute(card.GetType());
            if (identity == null)
            {
                throw new InvalidOperationException(card.GetType().Name + " carries no [IsaCard] attribute, so it is not an ISA card.");
            }
            if (settings.CardType != card.GetType())
            {
                throw new InvalidOperationException("The jumper settings are for " + settings.CardType.Name + ", not " + card.GetType().Name + ".");
            }
            string cardName = identity.Name.Length > 0 ? identity.Name : card.GetType().Name;
            if (identity.Width == IsaSlotWidth.Bits16 && _widths[index] == IsaSlotWidth.Bits8)
            {
                throw new InvalidOperationException(
                    cardName + " is a 16-bit card and does not fit slot " + number + ", which is an 8-bit slot.");
            }

            IsaJumperSettings own = settings.Clone();
            IsaResources resources = card.GetResources(own);
            for (int i = 0; i < resources.Count; i++)
            {
                IsaResource r = resources[i];
                if (r.Kind == IsaResourceKind.Irq && !CarriesIrq((int)r.First, identity.Width))
                {
                    throw new InvalidOperationException(
                        cardName + " asks for IRQ " + r.First + ", which its " + (int)identity.Width + "-bit connector does not carry.");
                }
                if (r.Kind == IsaResourceKind.Dma && !CarriesDma((int)r.First, identity.Width))
                {
                    throw new InvalidOperationException(
                        cardName + " asks for DMA channel " + r.First + ", which its " + (int)identity.Width + "-bit connector does not carry.");
                }
            }

            Slot slot = new Slot(this, number, _widths[index], card, cardName, own, resources);
            _slots[index] = slot;
            try
            {
                card.Install(slot, own, roms);
            }
            catch
            {
                // A card that failed half way leaves nothing behind on the machine.
                slot.ReleaseAll();
                _slots[index] = null;
                throw;
            }
            _activity.CardsChanged(number, cardName);
        }

        /// <summary>
        /// Takes the card out of a slot: the card is told first, then everything it put on the
        /// machine through the slot is taken off.
        /// </summary>
        /// <param name="number">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// The card that was in the slot, or null when it was empty.
        /// </returns>
        public IIsaCard? Remove(int number)
        {
            int index = Index(number);
            Slot? slot = _slots[index];
            if (slot == null)
            {
                return null;
            }
            try
            {
                slot.Card.Uninstall();
            }
            finally
            {
                slot.ReleaseAll();
                _slots[index] = null;
                _activity.CardsChanged(number, null);
            }
            return slot.Card;
        }

        /// <summary>
        /// The bus RESET DRV line: every fitted card resets, in slot order.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i]?.Card.Reset();
            }
        }

        /// <summary>
        /// Gets every fitted card as the clash check sees it.
        /// </summary>
        /// <returns>
        /// One plan per fitted card, in slot order.
        /// </returns>
        public List<IsaCardPlan> GetPlans()
        {
            List<IsaCardPlan> plans = new List<IsaCardPlan>();
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot? slot = _slots[i];
                if (slot != null)
                {
                    plans.Add(new IsaCardPlan(i + 1, slot.CardName, slot.Resources));
                }
            }
            return plans;
        }

        /// <summary>
        /// Finds every clash between the fitted cards.
        /// </summary>
        /// <returns>
        /// The clashes in plain words; empty when there are none.
        /// </returns>
        public List<IsaClash> FindClashes() => IsaClash.Find(GetPlans());

        /// <summary>
        /// Gets every serial port of every fitted card, slot by slot: what a "Serial ports" list
        /// shows (decision D6 of the ISA design).
        /// </summary>
        /// <returns>
        /// One entry per port.
        /// </returns>
        public List<IsaSlotSerialPort> GetSerialPorts()
        {
            List<IsaSlotSerialPort> ports = new List<IsaSlotSerialPort>();
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot? slot = _slots[i];
                if (slot == null)
                {
                    continue;
                }
                IReadOnlyList<IsaSerialPort> found = slot.Card.GetSerialPorts(slot.Settings);
                for (int p = 0; p < found.Count; p++)
                {
                    ports.Add(new IsaSlotSerialPort(i + 1, slot.CardName, found[p]));
                }
            }
            return ports;
        }

        // Drives one interrupt line with the OR of every slot that drives it.
        private void DriveIrq(int line)
        {
            int bit = 1 << line;
            bool level = false;
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot? slot = _slots[i];
                if (slot != null && (slot.IrqMask & bit) != 0)
                {
                    level = true;
                    break;
                }
            }
            _board.SetIrqLine(line, level);
        }

        // True when another device of this name is already on the machine's bus (the same
        // device object under its own name does not count).
        private bool NameTaken(string name, object device)
        {
            IReadOnlyList<IIODevice> io = _board.Bus.GetIODevices();
            for (int i = 0; i < io.Count; i++)
            {
                if (string.Equals(io[i].Name, name, StringComparison.Ordinal) && !ReferenceEquals(io[i], device)) return true;
            }
            IReadOnlyList<IMemoryDevice> memory = _board.Bus.GetMemoryDevices();
            for (int i = 0; i < memory.Count; i++)
            {
                if (string.Equals(memory[i].Name, name, StringComparison.Ordinal) && !ReferenceEquals(memory[i], device)) return true;
            }
            return false;
        }

        // The array index of a slot number, or an exception naming the slots there are.
        private int Index(int number)
        {
            if (number < 1 || number > _widths.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(number), number, "The board has slots 1 to " + _widths.Length + ".");
            }
            return number - 1;
        }

        // One fitted slot: the card, its settings and resources, and everything put on the machine
        // through it, so all of it can be taken off again.
        private sealed class Slot : IIsaSlot
        {
            private readonly IsaBus _bus;
            private readonly List<string> _deviceNames = new List<string>();
            private readonly List<IMemoryDevice> _memoryDevices = new List<IMemoryDevice>();
            private readonly List<uint> _optionRoms = new List<uint>();
            private readonly List<int> _dmaChannels = new List<int>();
            private readonly List<ISchedulableDevice> _clocks = new List<ISchedulableDevice>();
            private readonly List<ISoundChip> _sounds = new List<ISoundChip>();

            public Slot(IsaBus bus, int number, IsaSlotWidth width, IIsaCard card, string cardName,
                        IsaJumperSettings settings, IsaResources resources)
            {
                _bus = bus;
                Number = number;
                Width = width;
                Card = card;
                CardName = cardName;
                Settings = settings;
                Resources = resources;
            }

            public int Number { get; }

            public IsaSlotWidth Width { get; }

            public IIsaCard Card { get; }

            public string CardName { get; }

            public IsaJumperSettings Settings { get; }

            public IsaResources Resources { get; }

            // The interrupt lines this card drives now, a bit per line.
            public int IrqMask { get; private set; }

            // The DMA channels this card asks a transfer on now, a bit per channel. Kept only so
            // the trace can tell a change from a repeat.
            public int DmaRequestMask { get; private set; }

            public void MapIo(IIODevice device)
            {
                if (device == null) throw new ArgumentNullException(nameof(device));
                if (!Resources.CoversPorts(device.StartPort, device.EndPort))
                {
                    throw new InvalidOperationException(
                        CardName + " maps ports " + device.StartPort.ToString("X") + "h-" + device.EndPort.ToString("X") +
                        "h, which it did not claim (it claims " + Resources.Describe() + ").");
                }
                CheckName(device.Name, device);
                _bus._board.Bus.AttachIODevice(device);
                _deviceNames.Add(device.Name);
            }

            public void MapMemory(IMemoryDevice device)
            {
                if (device == null) throw new ArgumentNullException(nameof(device));
                if (!Resources.CoversMemory(device.StartAddress, device.EndAddress))
                {
                    throw new InvalidOperationException(
                        CardName + " maps memory " + device.StartAddress.ToString("X5") + "h-" + device.EndAddress.ToString("X5") +
                        "h, which it did not claim (it claims " + Resources.Describe() + ").");
                }
                CheckName(device.Name, device);
                // The board decides where its memory cycles meet the ISA bus (on a chipset board
                // that is behind the chipset, not on the system bus).
                _bus._board.AttachMemory(device);
                _memoryDevices.Add(device);
            }

            public void MapOptionRom(uint address, byte[] image, string name)
            {
                if (image == null) throw new ArgumentNullException(nameof(image));
                if (image.Length == 0) throw new ArgumentException("An option ROM has at least one byte.", nameof(image));
                uint last = address + (uint)image.Length - 1;
                if (!Resources.CoversMemory(address, last))
                {
                    throw new InvalidOperationException(
                        CardName + " maps an option ROM at " + address.ToString("X5") + "h-" + last.ToString("X5") +
                        "h, which it did not claim (it claims " + Resources.Describe() + ").");
                }
                _bus._board.InstallOptionRom(address, image, name);
                _optionRoms.Add(address);
            }

            public void SetIrq(int line, bool level)
            {
                if (!Resources.HasIrq(line))
                {
                    throw new InvalidOperationException(CardName + " drives IRQ " + line + ", which it did not claim.");
                }
                int bit = 1 << line;
                int before = IrqMask;
                IrqMask = level ? IrqMask | bit : IrqMask & ~bit;
                // Traced only when this card's own level changed: a card that says the same
                // level again is not an event on the bus. One flag check while not tracing.
                if (_bus._activity.IsTracing && IrqMask != before)
                {
                    _bus._activity.RecordIrq(Number, line, level);
                }
                _bus.DriveIrq(line);
            }

            public void AttachDma(int channel, IDmaPeripheral device)
            {
                if (!Resources.HasDma(channel))
                {
                    throw new InvalidOperationException(CardName + " uses DMA channel " + channel + ", which it did not claim.");
                }
                _bus._board.AttachDma(channel, device);
                _dmaChannels.Add(channel);
            }

            public void SetDmaRequest(int channel, bool level)
            {
                if (!Resources.HasDma(channel))
                {
                    throw new InvalidOperationException(CardName + " requests DMA channel " + channel + ", which it did not claim.");
                }
                int bit = 1 << channel;
                int before = DmaRequestMask;
                DmaRequestMask = level ? DmaRequestMask | bit : DmaRequestMask & ~bit;
                // As for the interrupt lines: one flag check while not tracing, and only a change
                // is an event.
                if (_bus._activity.IsTracing && DmaRequestMask != before)
                {
                    _bus._activity.RecordDma(Number, channel, level);
                }
                _bus._board.SetDmaRequest(channel, level);
            }

            public void Clock(ISchedulableDevice device, double hz, string name)
            {
                _bus._board.RegisterClock(device, hz, name);
                _clocks.Add(device);
            }

            public long Nanoseconds() => _bus._board.Nanoseconds();

            public void AddSound(ISoundChip chip)
            {
                _bus._board.AddSound(chip);
                _sounds.Add(chip);
            }

            // Takes off everything put on the machine through this slot.
            public void ReleaseAll()
            {
                for (int i = 0; i < _deviceNames.Count; i++)
                {
                    _bus._board.Bus.DetachDevice(_deviceNames[i]);
                }
                _deviceNames.Clear();
                for (int i = 0; i < _memoryDevices.Count; i++)
                {
                    _bus._board.DetachMemory(_memoryDevices[i]);
                }
                _memoryDevices.Clear();
                for (int i = 0; i < _optionRoms.Count; i++)
                {
                    _bus._board.RemoveOptionRom(_optionRoms[i]);
                }
                _optionRoms.Clear();
                for (int line = 0; line < 16; line++)
                {
                    if ((IrqMask & (1 << line)) != 0)
                    {
                        IrqMask &= ~(1 << line);
                        // The card coming out lets go of the line: on the bus that is the line
                        // dropping, so the trace shows it.
                        if (_bus._activity.IsTracing)
                        {
                            _bus._activity.RecordIrq(Number, line, false);
                        }
                        _bus.DriveIrq(line);
                    }
                }
                for (int i = 0; i < _dmaChannels.Count; i++)
                {
                    _bus._board.DetachDma(_dmaChannels[i]);
                }
                _dmaChannels.Clear();
                for (int i = 0; i < _clocks.Count; i++)
                {
                    _bus._board.UnregisterClock(_clocks[i]);
                }
                _clocks.Clear();
                for (int i = 0; i < _sounds.Count; i++)
                {
                    _bus._board.RemoveSound(_sounds[i]);
                }
                _sounds.Clear();
            }

            // A device name must be unique on the machine's bus: the bus takes a device off again
            // by its name. One chip that is both an I/O device and a memory device (a video chip)
            // keeps its one name for both.
            private void CheckName(string name, object device)
            {
                if (_bus.NameTaken(name, device))
                {
                    throw new InvalidOperationException(
                        CardName + " in slot " + Number + " maps a device called '" + name + "', a name already on the bus.");
                }
            }
        }
    }
}
