//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// A device on an SBus card: it installs its own registers and chips in its slot, drives its
    /// interrupt level through the slot, and is scheduled at its own clock.
    /// </summary>
    /// <remarks>
    /// The same shape as a Dragon cartridge (<c>IExpansionCard</c>), with what an SBus slot gives a
    /// card instead of a 6809 cartridge port: a 256 MB window, the seven SBus levels and DVMA. An
    /// SBus card is fitted with the power off, so a card is plugged in before the machine's bus is
    /// built and stays for the machine's life.
    /// </remarks>
    public interface ISbusCard
    {
        /// <summary>
        /// The card's name, for logs and the chip list.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Installs the card's registers and memory in its slot's window.
        /// </summary>
        /// <param name="slot">
        /// The slot the card is plugged into.
        /// </param>
        /// <param name="space0">
        /// The CPU's view of physical space 0.
        /// </param>
        void Install(Sun4mSbusSlot slot, SpaceMemoryBuilder space0);

        /// <summary>
        /// Schedules the card's chips at their own clocks.
        /// </summary>
        /// <param name="machine">
        /// The machine whose device scheduler runs the card.
        /// </param>
        void Schedule(MachineBase machine);

        /// <summary>
        /// The SBus reset.
        /// </summary>
        void Reset();
    }

    /// <summary>
    /// One SBus slot: its window, the card plugged into it, and what the slot gives that card.
    /// </summary>
    public sealed class Sun4mSbusSlot
    {
        private readonly Sun4mSbus _sbus;
        private ISbusCard? _card;
        private bool _installed;

        internal Sun4mSbusSlot(Sun4mSbus sbus, int number, uint baseAddress)
        {
            _sbus = sbus;
            Number = number;
            Base = baseAddress;
        }

        /// <summary>
        /// The slot number (0 to 4 on a microSPARC board, 0 to 15 on an SS10 or SS20).
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// The first physical address of the slot's window.
        /// </summary>
        public uint Base { get; }

        /// <summary>
        /// The card in the slot, or null when the slot is empty.
        /// </summary>
        public ISbusCard? Card => _card;

        /// <summary>
        /// Plugs a card into the slot, before the machine's bus is built.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The slot holds a card already, is the board's own slot (slot 4 on a microSPARC board),
        /// or is installed already.
        /// </exception>
        public void Plug(ISbusCard card)
        {
            if (Number == _sbus.Layout.OnBoardSlot)
            {
                throw new InvalidOperationException("SBus slot 4 holds the board's own 89C100 and 89C105; a card goes in slots 0 to 3.");
            }
            if (_card != null)
            {
                throw new InvalidOperationException($"SBus slot {Number} holds {_card.Name} already.");
            }
            if (_installed)
            {
                throw new InvalidOperationException($"SBus slot {Number}: the bus is built; a card is fitted with the power off.");
            }
            _card = card;
        }

        /// <summary>
        /// Pulls or releases one of the SBus interrupt levels for the card in this slot.
        /// </summary>
        /// <param name="level">
        /// The SBus level, 1 to 7.
        /// </param>
        /// <param name="asserted">
        /// True while the card pulls the line.
        /// </param>
        public void SetLevel(int level, bool asserted) => _sbus.SetLevel(Number, level, asserted);

        /// <summary>
        /// A DVMA word read by the card, through the machine's IOMMU.
        /// </summary>
        /// <param name="dvma">
        /// The DVMA address.
        /// </param>
        /// <param name="value">
        /// The word read.
        /// </param>
        /// <returns>
        /// False when the IOMMU refused the access.
        /// </returns>
        public bool DvmaReadWord(uint dvma, out uint value) => _sbus.DvmaReadWord(this, dvma, out value);

        /// <summary>
        /// A DVMA word write by the card, through the machine's IOMMU.
        /// </summary>
        /// <param name="dvma">
        /// The DVMA address.
        /// </param>
        /// <param name="value">
        /// The word to write.
        /// </param>
        /// <returns>
        /// False when the IOMMU refused the access.
        /// </returns>
        public bool DvmaWriteWord(uint dvma, uint value) => _sbus.DvmaWriteWord(this, dvma, value);

        /// <summary>
        /// The machine's emulated time.
        /// </summary>
        /// <returns>
        /// Emulated nanoseconds since power-on.
        /// </returns>
        public long ReadEmulatedNanoseconds() => _sbus.ReadEmulatedNanoseconds(this);

        internal void Install(SpaceMemoryBuilder space0)
        {
            _installed = true;
            _card?.Install(this, space0);
        }

        // The card and slot, for an error message only (built on failure, not per access).
        internal string Describe() => _card != null ? $"{_card.Name} in slot {Number}" : $"slot {Number}";
    }
}
