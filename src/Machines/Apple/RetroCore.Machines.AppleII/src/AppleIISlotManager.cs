//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Apple II peripheral-slot bus: holds the cards plugged into slots 1-7
    /// and decodes the three address windows on their behalf. The
    /// <see cref="AppleIISoftSwitches"/> routes device-I/O accesses
    /// (<c>$C090-$C0FF</c>) here, and the <see cref="AppleIIMemoryMap"/> routes
    /// the slot-ROM / expansion-ROM windows (<c>$C100-$CFFF</c>) here when the
    /// IIe <c>INTCXROM</c> switch is not forcing internal firmware.
    ///
    /// <para><b>Expansion-ROM arbitration</b>: the shared 2 KB window at
    /// <c>$C800-$CFFF</c> belongs to the card whose <c>$Cn00</c> page was last
    /// accessed, of those that have something there; a read of <c>$CFFF</c> releases it (so the next card can claim
    /// it). This mirrors the real <c>$CFFF</c> "expansion ROM disable" soft
    /// switch.</para>
    /// </summary>
    public sealed class AppleIISlotManager
    {
        // Slots 1..7 (index 0 unused — slot 0 was the language-card slot on the
        // ][ / ][+ and does not exist on the //e).
        private readonly IAppleIICard?[] _cards = new IAppleIICard?[8];

        // What each slot gives its card; null for slots without a machine around them.
        private readonly AppleIISlot[]? _lines;

        // Which slot currently owns the $C800-$CFFF expansion ROM window (0 = none).
        private int _expansionSlot;

        /// <summary>Makes the slots.</summary>
        /// <param name="lines">What each slot gives its card, slot 1 first; null for slots on their own.</param>
        public AppleIISlotManager(AppleIISlot[]? lines = null) => _lines = lines;

        /// <summary>
        /// Gives the chips on the cards, slot 1 first: the card itself when it has registers, and the chips it carries.
        /// </summary>
        /// <returns>
        /// The chips.
        /// </returns>
        public IReadOnlyList<object> ChipsOnCards()
        {
            List<object> chips = new List<object>();
            for (int slot = 1; slot <= 7; slot++)
            {
                IAppleIICard? card = _cards[slot];
                if (card is IChip) chips.Add(card);
                else if (card is IChipHost host) chips.AddRange(host.ChipsOnBoard);
            }
            return chips;
        }

        /// <summary>True when at least one slot has a card installed.</summary>
        public bool HasAnyCard
        {
            get
            {
                for (int s = 1; s <= 7; s++) if (_cards[s] != null) return true;
                return false;
            }
        }

        /// <summary>Install <paramref name="card"/> into <paramref name="slot"/> (1-7), replacing any card already there.</summary>
        /// <param name="slot">Slot number 1..7.</param>
        /// <param name="card">The card to install.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="slot"/> is outside 1..7.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="card"/> is null.</exception>
        public void Install(int slot, IAppleIICard card)
        {
            if (slot < 1 || slot > 7) throw new ArgumentOutOfRangeException(nameof(slot), slot, "Apple II slots are 1..7.");
            if (card == null) throw new ArgumentNullException(nameof(card));
            Remove(slot);
            _cards[slot] = card;
            if (_lines != null) card.PlugIn(_lines[slot - 1]);
        }

        /// <summary>Remove any card from <paramref name="slot"/>.</summary>
        /// <param name="slot">Slot number 1..7.</param>
        public void Remove(int slot)
        {
            CardInSlot(slot)?.PullOut();
            if (slot >= 1 && slot <= 7) _cards[slot] = null;
        }

        /// <summary>Return the card in <paramref name="slot"/>, or <c>null</c> when empty / out of range.</summary>
        /// <param name="slot">Slot number 1..7.</param>
        public IAppleIICard? CardInSlot(int slot) => (slot >= 1 && slot <= 7) ? _cards[slot] : null;

        /// <summary>The power is switched on.</summary>
        public void PowerOn()
        {
            for (int s = 1; s <= 7; s++) _cards[s]?.PowerOn();
        }

        /// <summary>Reset every installed card and release the expansion-ROM window.</summary>
        public void Reset()
        {
            _expansionSlot = 0;
            for (int s = 1; s <= 7; s++) _cards[s]?.Reset();
        }

        // ── Device I/O: $C090-$C0FF ($C080 + slot*16) ────────────────────────

        /// <summary>Read a slot device-I/O byte in <c>$C090-$C0FF</c>.</summary>
        /// <param name="address">Full bus address (low byte <c>$90-$FF</c>).</param>
        /// <param name="openBus">The byte that is read when no card answers.</param>
        /// <returns>The byte.</returns>
        public byte ReadDeviceIo(uint address, byte openBus)
        {
            int slot = (int)((address >> 4) & 0x0F) - 8;   // $9x→1 … $Fx→7
            IAppleIICard? card = CardInSlot(slot);
            return card != null ? card.ReadIo((byte)(address & 0x0F), openBus) : openBus;
        }

        /// <summary>
        /// Reads a slot device-I/O byte in $C090-$C0FF for a debugger.
        /// </summary>
        /// <param name="address">
        /// Full bus address (low byte $90-$FF).
        /// </param>
        /// <returns>
        /// The byte the card shows to a look, or 0 for an empty slot.
        /// </returns>
        public byte PeekDeviceIo(uint address)
        {
            IAppleIICard? card = CardInSlot((int)((address >> 4) & 0x0F) - 8);
            return card != null ? card.PeekIo((byte)(address & 0x0F)) : (byte)0;
        }

        /// <summary>Write a slot device-I/O byte in <c>$C090-$C0FF</c>.</summary>
        /// <param name="address">Full bus address (low byte <c>$90-$FF</c>).</param>
        /// <param name="value">Byte written by the CPU.</param>
        public void WriteDeviceIo(uint address, byte value)
        {
            int slot = (int)((address >> 4) & 0x0F) - 8;
            CardInSlot(slot)?.WriteIo((byte)(address & 0x0F), value);
        }

        // ── Slot ROM: $C100-$C7FF, and expansion ROM: $C800-$CFFF ─────────────

        /// <summary>
        /// Read the slot-ROM / expansion-ROM space (<c>$C100-$CFFF</c>). Accessing
        /// a card's <c>$Cn00</c> page selects that slot's expansion ROM; a read of
        /// <c>$CFFF</c> releases the expansion window.
        /// </summary>
        /// <param name="address">Full bus address in <c>$C100-$CFFF</c>.</param>
        /// <param name="openBus">The byte that is read when no card answers.</param>
        /// <returns>The byte.</returns>
        public byte ReadRom(uint address, byte openBus)
        {
            SelectExpansionRom(address);
            if (address >= 0xC800) return PeekRom(address, openBus);
            IAppleIICard? card = CardInSlot((int)(address >> 8) & 0x07);
            return card != null ? card.ReadSlotPage((byte)address, openBus) : openBus;
        }

        /// <summary>
        /// Writes to <c>$C100-$CFFF</c>. A ROM takes nothing; a card can have registers or RAM there.
        /// </summary>
        /// <param name="address">Full bus address in <c>$C100-$CFFF</c>.</param>
        /// <param name="value">The byte.</param>
        public void WriteRom(uint address, byte value)
        {
            SelectExpansionRom(address);
            if (address < 0xC800) CardInSlot((int)(address >> 8) & 0x07)?.WriteSlotPage((byte)address, value);
            else if (address != 0xCFFF) CardInSlot(_expansionSlot)?.WriteExpansion((int)(address - 0xC800), value);
        }

        // $CFFF releases the shared window; touching a card's own page claims it. The switch is on the card, so an empty
        // slot and a card that has nothing there change nothing: the SoftCard is switched while another card has the window.
        private void SelectExpansionRom(uint address)
        {
            if (address == 0xCFFF) ReleaseExpansionRom();
            else if (address < 0xC800)
            {
                int slot = (int)((address >> 8) & 0x07);
                if (CardInSlot(slot)?.HasExpansion == true) _expansionSlot = slot;
            }
        }

        /// <summary>
        /// Takes the expansion window at <c>$C800-$CFFF</c> away from the card that has it. Every card
        /// sees a reference to <c>$CFFF</c>, a write too, also while the //e shows its own ROM there.
        /// </summary>
        public void ReleaseExpansionRom() => _expansionSlot = 0;

        /// <summary>
        /// Reads the slot-ROM and expansion-ROM space ($C100-$CFFF) for a debugger: the expansion
        /// window stays with the card that has it.
        /// </summary>
        /// <param name="address">
        /// Full bus address in $C100-$CFFF.
        /// </param>
        /// <param name="openBus">
        /// The byte that is read when no card answers.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte PeekRom(uint address, byte openBus)
        {
            if (address == 0xCFFF) return openBus;
            if (address >= 0xC800)
            {
                IAppleIICard? exp = CardInSlot(_expansionSlot);
                return exp != null ? exp.ReadExpansion((int)(address - 0xC800), openBus) : openBus;
            }

            // Per-slot 256-byte ROM at $Cn00.
            int slot = (int)((address >> 8) & 0x07);   // $C1xx→1 … $C7xx→7
            IAppleIICard? card = CardInSlot(slot);
            return card != null ? card.PeekSlotPage((byte)address, openBus) : openBus;
        }
    }
}
