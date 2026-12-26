//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// The slot a card is in: everything the card may do to the machine goes through it.
    /// </summary>
    /// <remarks>
    /// <para>There is no second port decoder: <see cref="MapIo"/> and <see cref="MapMemory"/> put
    /// the card's own chip devices straight on the machine's normal system bus, so the bus and the
    /// chip browser see them as any other chip.</para>
    /// <para>The slot holds the card to what <see cref="IIsaCard.GetResources"/> said for its
    /// jumpers: mapping a port, an address, an interrupt line or a DMA channel the card did not
    /// claim is a mistake in the card and throws.</para>
    /// <para>When the card comes out the slot takes off everything put on through it: the chips
    /// leave the bus, its interrupt lines drop, its DMA channels are freed, its clocks stop and its
    /// sound leaves the mixer.</para>
    /// </remarks>
    public interface IIsaSlot
    {
        /// <summary>
        /// Gets the slot's number on the board, from 1.
        /// </summary>
        int Number { get; }

        /// <summary>
        /// Gets the slot's width.
        /// </summary>
        IsaSlotWidth Width { get; }

        /// <summary>
        /// Puts one of the card's I/O devices on the machine's bus.
        /// </summary>
        /// <param name="device">
        /// The device; its ports must lie in a port run the card claimed, and its name must be
        /// unique on the bus.
        /// </param>
        void MapIo(IIODevice device);

        /// <summary>
        /// Puts one of the card's memory devices on the machine's bus.
        /// </summary>
        /// <param name="device">
        /// The device; its addresses must lie in a memory window or option ROM the card claimed,
        /// and its name must be unique on the bus.
        /// </param>
        void MapMemory(IMemoryDevice device);

        /// <summary>
        /// Puts the card's option ROM on the machine's memory bus, read-only, where the card's
        /// jumpers (or its fixed decode) place it. The system BIOS finds it by its own scan.
        /// </summary>
        /// <param name="address">
        /// The ROM's first address; the whole image must lie in an option ROM window the card
        /// claimed (<see cref="IsaResources.AddOptionRom"/>).
        /// </param>
        /// <param name="image">
        /// The ROM's bytes, not empty.
        /// </param>
        /// <param name="name">
        /// The name the memory map shows for it.
        /// </param>
        void MapOptionRom(uint address, byte[] image, string name);

        /// <summary>
        /// Drives one interrupt line from this card. The bus combines every card on a line: the
        /// line is active while any of them drives it.
        /// </summary>
        /// <param name="line">
        /// The line, named by its pin on the slot; it must be one the card claimed.
        /// </param>
        /// <param name="level">
        /// True while the card asks for the interrupt.
        /// </param>
        void SetIrq(int line, bool level);

        /// <summary>
        /// Puts the card's device on a DMA channel of the board.
        /// </summary>
        /// <param name="channel">
        /// The channel; it must be one the card claimed.
        /// </param>
        /// <param name="device">
        /// The device that gives or takes each byte and sees the end of the count.
        /// </param>
        void AttachDma(int channel, IDmaPeripheral device);

        /// <summary>
        /// Drives the DREQ line of a DMA channel from this card.
        /// </summary>
        /// <param name="channel">
        /// The channel; it must be one the card claimed.
        /// </param>
        /// <param name="level">
        /// True while the card asks for a transfer.
        /// </param>
        void SetDmaRequest(int channel, bool level);

        /// <summary>
        /// Gives one of the card's devices its clock, through the machine's scheduler.
        /// </summary>
        /// <param name="device">
        /// The device.
        /// </param>
        /// <param name="hz">
        /// The device's real clock, from the card's documents.
        /// </param>
        /// <param name="name">
        /// The name the scheduler shows for it.
        /// </param>
        void Clock(ISchedulableDevice device, double hz, string name);

        /// <summary>
        /// Puts one of the card's sound chips in the machine's mixer.
        /// </summary>
        /// <param name="chip">
        /// The sound chip.
        /// </param>
        void AddSound(ISoundChip chip);

        /// <summary>
        /// Gets the machine's time: emulated nanoseconds since the machine was switched on. It
        /// never goes backwards, also not across a machine reset, so a card can time something
        /// that a bus reset does not stop (the game port's one-shots).
        /// </summary>
        /// <returns>
        /// Nanoseconds of machine time.
        /// </returns>
        long Nanoseconds();
    }
}
