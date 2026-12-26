//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// What the motherboard gives the ISA bus: its system bus, its interrupt controllers, its DMA
    /// controllers, its scheduler and its sound mixer. The machine implements it; the cards never
    /// see it, only their <see cref="IIsaSlot"/>.
    /// </summary>
    /// <remarks>
    /// The interrupt controllers, timer, DMA controllers, clock chip, keyboard controller and
    /// chipset stay on the motherboard (ISA design, section 2).
    /// </remarks>
    public interface IIsaBoard
    {
        /// <summary>
        /// Gets the machine's system bus, where the cards' chips go.
        /// </summary>
        ISystemBus Bus { get; }

        /// <summary>
        /// Puts a card's memory device where the board's memory cycles reach the ISA bus: on the
        /// system bus, or behind the board's chipset when its memory map belongs to one.
        /// </summary>
        /// <param name="device">
        /// The device.
        /// </param>
        void AttachMemory(IMemoryDevice device);

        /// <summary>
        /// Takes a card's memory device off again.
        /// </summary>
        /// <param name="device">
        /// The device given to <see cref="AttachMemory"/>.
        /// </param>
        void DetachMemory(IMemoryDevice device);

        /// <summary>
        /// Puts a card's option ROM on the memory side of the ISA bus, read-only.
        /// </summary>
        /// <param name="address">
        /// The ROM's first address.
        /// </param>
        /// <param name="image">
        /// The ROM's bytes.
        /// </param>
        /// <param name="name">
        /// The name the memory map shows for it.
        /// </param>
        void InstallOptionRom(uint address, byte[] image, string name);

        /// <summary>
        /// Takes a card's option ROM off again.
        /// </summary>
        /// <param name="address">
        /// The address given to <see cref="InstallOptionRom"/>.
        /// </param>
        void RemoveOptionRom(uint address);

        /// <summary>
        /// Drives one interrupt line of the slots, already combined over every card on it.
        /// </summary>
        /// <param name="line">
        /// The line, named by its pin on the slot. On an AT the 8-bit connector's IRQ 2 pin
        /// reaches the second interrupt controller's input 1, which software knows as IRQ 9.
        /// </param>
        /// <param name="level">
        /// True while any card drives the line.
        /// </param>
        void SetIrqLine(int line, bool level);

        /// <summary>
        /// Puts a device on one of the board's DMA channels.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="device">
        /// The device.
        /// </param>
        void AttachDma(int channel, IDmaPeripheral device);

        /// <summary>
        /// Takes the device off a DMA channel and drops its request.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        void DetachDma(int channel);

        /// <summary>
        /// Drives the DREQ line of a DMA channel.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="level">
        /// True while the device asks for a transfer.
        /// </param>
        void SetDmaRequest(int channel, bool level);

        /// <summary>
        /// Gives a device its clock in the machine's scheduler.
        /// </summary>
        /// <param name="device">
        /// The device.
        /// </param>
        /// <param name="hz">
        /// Its clock.
        /// </param>
        /// <param name="name">
        /// The name the scheduler shows.
        /// </param>
        void RegisterClock(ISchedulableDevice device, double hz, string name);

        /// <summary>
        /// Takes a device out of the machine's scheduler.
        /// </summary>
        /// <param name="device">
        /// The device.
        /// </param>
        void UnregisterClock(ISchedulableDevice device);

        /// <summary>
        /// Puts a sound chip in the machine's mixer.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        void AddSound(ISoundChip chip);

        /// <summary>
        /// Takes a sound chip out of the machine's mixer.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        void RemoveSound(ISoundChip chip);

        /// <summary>
        /// Gets the machine's time: emulated nanoseconds since the machine was switched on, never
        /// going backwards, also not across a machine reset.
        /// </summary>
        /// <returns>
        /// Nanoseconds of machine time.
        /// </returns>
        long Nanoseconds();
    }
}
