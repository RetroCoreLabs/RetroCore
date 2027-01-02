//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The expansion bus as the processor sees it: the first card that has no address yet answers in the
    // configuration area at $E80000, a placed card answers at its address. When a card is placed, or
    // told to shut up, the next one takes its turn (Hardware Reference Manual, appendix K, "The
    // Autoconfig Mechanism"). With no cards nothing answers here.
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // "an unconfigured Zorro PIC responds to the 64K address space starting at $00E80000 if its /CFGIN signal is asserted";
    // "When configured, or told to 'shut up', a PIC will assert its /CFGOUT": Amiga Hardware Reference Manual, third
    // edition, appendix K, page 395.
    [Chip(0,
        Name = "Expansion bus (Autoconfig)",
        Description = "The expansion cards as the processor sees them: the first card without an address answers in the configuration area at $E80000, a placed card at its own address.")]
    internal sealed class AutoconfigChain : IWordBusDevice, IMovableDevice
    {
        private const uint ConfigurationArea = 0xE80000;
        private const uint ConfigurationBytes = 0x10000;

        // Write registers, not inverted: the address in two parts, and "shut up".
        private const uint AddressHigh = 0x48;
        private const uint AddressLow = 0x4A;
        private const uint ShutUp = 0x4C;

        private IAutoconfigCard[] _cards = Array.Empty<IAutoconfigCard>();
        private uint[] _addresses = Array.Empty<uint>();
        private int _next;
        private int _addressLow;

        // The configuration area and the cards come and go: the bus must ask again.
        public event AddressesChangedHandler? AddressesChanged;

        public string Name => "Expansion bus";

        public string ChipType => nameof(AutoconfigChain);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => ConfigurationArea;

        public uint EndAddress => 0xEFFFFF;

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        // The cards in the order of the slots. The machine must be reset afterwards.
        public void SetCards(params IAutoconfigCard[] cards)
        {
            Reset();
            _cards = cards;
            _addresses = new uint[cards.Length];
            Reset();
        }

        // Where a card is, or 0.
        public uint AddressOf(int card) => _addresses[card];

        public void Reset()
        {
            for (int i = 0; i < _cards.Length; i++)
            {
                _addresses[i] = 0;
                _cards[i].Unplace();
            }
            _next = 0;
            _addressLow = 0;
            AddressesChanged?.Invoke();
        }

        public bool IsMappedAddress(uint address) => _cards.Length != 0 && (IsConfiguring(address) || Find(address, out _) != null);

        public ushort Read16(uint address, bool bigEndian)
        {
            if (IsConfiguring(address)) return (ushort)(Shown(address) << 8 | Shown(address + 1));
            IAutoconfigCard? card = Find(address, out uint offset);
            return card == null ? (ushort)0xFFFF : card.Read16(offset);
        }

        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (IsConfiguring(address)) Configure(address - ConfigurationArea, (byte)(value >> 8));
            else Find(address, out uint offset)?.Write16(offset, value);
        }

        public byte ReadByte(uint address)
        {
            if (IsConfiguring(address)) return Shown(address);
            IAutoconfigCard? card = Find(address, out uint offset);
            return card == null ? (byte)0xFF : card.ReadByte(offset);
        }

        public byte PeekByte(uint address)
        {
            if (IsConfiguring(address)) return Shown(address);
            IAutoconfigCard? card = Find(address, out uint offset);
            return card == null ? (byte)0xFF : card.PeekByte(offset);
        }

        public void WriteByte(uint address, byte value)
        {
            if (IsConfiguring(address)) Configure(address - ConfigurationArea, value);
            else Find(address, out uint offset)?.WriteByte(offset, value);
        }

        private bool IsConfiguring(uint address) => _next < _cards.Length && address - ConfigurationArea < ConfigurationBytes;

        private byte Shown(uint address)
        {
            uint offset = address - ConfigurationArea;
            // Register 40 is reserved and 0 on every card, and stored as it is.
            if (offset < AutoconfigIdentity.Bytes) return _cards[_next].Identity[offset];
            return offset < 0x44 ? (byte)0 : (byte)0xFF;
        }

        // The half-byte at 4A comes first and waits; the byte at 48 places the card.
        private void Configure(uint offset, byte value)
        {
            switch (offset)
            {
                case AddressLow:
                    _addressLow = value >> 4;
                    break;
                case AddressHigh:
                    _addresses[_next] = (uint)(value | _addressLow) << 16;
                    _cards[_next].Place(_addresses[_next]);
                    TakeNext();
                    break;
                case ShutUp:
                    TakeNext();
                    break;
            }
        }

        private void TakeNext()
        {
            _addressLow = 0;
            _next++;
            AddressesChanged?.Invoke();
        }

        private IAutoconfigCard? Find(uint address, out uint offset)
        {
            for (int i = 0; i < _next; i++)
            {
                IAutoconfigCard card = _cards[i];
                if (_addresses[i] == 0 || !card.HasRegisters) continue;
                offset = address - _addresses[i];
                if (offset < AutoconfigIdentity.WindowBytes(AutoconfigIdentity.TypeOf(card.Identity))) return card;
            }
            offset = 0;
            return null;
        }
    }
}
