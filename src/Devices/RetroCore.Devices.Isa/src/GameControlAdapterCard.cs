//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Sources for this card: IBM Technical Reference Options and Adapters, Volume 2, April 1984,
// "Game Control Adapter" pages 1-7 (the same text as below), and IBM Personal Computer
// Technical Reference, 6025008, August 1981
// (bitsavers: pdf/ibm/pc/pc/6025008_PC_Technical_Reference_Aug81.pdf):
//  - p.2-117, "Game Control Adapter": up to four paddles or two joysticks, four switch inputs;
//    "On receipt of an output signal, four timing circuits are started. By determining the time
//    required for the circuit to time out (a function of the resistance), the paddle position
//    can be determined." Figure 20, the block diagram.
//  - p.2-118: the select is two 74LS138s, "AEN must be inactive while the address is 201";
//    "a write to fire the one-shots or a read to give the values of the trigger buttons and
//    one-shot outputs"; the 74LS244 drives the bus only for an IN from 201h; the buttons are read
//    on bits 7-4, open reads "1", pressed reads "0", "NOT debounced in hardware"; each
//    potentiometer is 0 to 100 K ohms; "All four one-shots are fired at once by an OUT to
//    address X'201'"; the outputs "go true after the fire pulse" and are read on bits 3-0.
//  - p.2-119: the I/O channel lines; IRQ, DRQ, DACK and RESET DRV are "Unused". The digital
//    inputs have a 1 K pull-up to +5 V. The resistive inputs give a pulse "according to the
//    following equation: Time = 24.2 usec + 0.011 (r) usec".
//  - p.2-120: "their digital pulse will all go high simultaneously and will reset
//    independently according to the input resistance value"; the bit table for two joysticks
//    (bit 7 B #2 button, 6 B #1, 5 A #2, 4 A #1, 3 B Y, 2 B X, 1 A Y, 0 A X) and for four paddles.
//  - p.2-121 and 2-122: the joystick schematic and the 15-pin connector.
//  - p.D-49, the logic: U2 74LS138 decodes A9 high, A8-A4 low; U1 74LS138 decodes A3-A1 low, A0
//    high and AEN low; FIRE is IOW with the select into the four TRIGGER inputs of a NE558 quad
//    timer (U4), whose RESET is tied to +5 V; each input runs from the connector through 2.2 K
//    (RP2) to the timer's TIMING pin with 0.01 uF (C11-C14) to ground; the timer outputs have
//    1 K pull-ups (RP1) and go through the 74LS244 (U5) to D3-D0; the buttons go through the
//    same 74LS244 to D7-D4.
//  - p.A-17, the BIOS listing lines 1188-1192: POST reads 201h WITHOUT firing the one-shots
//    first and sets the "game I/O attached" bit when bits 3-0 read 0. So the one-shots of a card
//    that was just switched on read 0.
//  - Philips NE558 Quad timer product specification, 31 August 1994: the trigger works "only on
//    the falling edge"; "Output independent of trigger conditions"; RESET above 2.4 V enables
//    the trigger.
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Base;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The IBM Game Control Adapter: an 8-bit card at port 201h that carries the PC game port
    /// (<see cref="PcGamePort"/>): four resistive inputs, each timed by one section of a NE558
    /// quad timer, and four button inputs. Two joysticks (or four paddles) plug into its 15-pin
    /// connector.
    /// </summary>
    /// <remarks>
    /// <para><b>The port</b> (p.2-118 to 2-120, logic p.D-49): only 201h, with A9-A0 all decoded.
    /// What a write and a read do, the time of a one-shot and which bit is which joystick line are
    /// the game port's (<see cref="PcGamePort"/>), shared with the Sound Blaster's joystick port.</para>
    /// <para><b>Power on.</b> The one-shots read 0 until the first write: IBM's own BIOS finds
    /// the card by reading 201h without firing and looking for 0 in bits 3-0 (p.A-17).</para>
    /// <para><b>No reset, no interrupt, no DMA</b> (p.2-119: RESET DRV, IRQ7-IRQ2 and DRQ3-DRQ1
    /// unused; the NE558's RESET pin is tied to +5 V, p.D-49).</para>
    /// <para><b>The host joysticks</b>: the machine lists joystick A and joystick B as controller
    /// ports (<see cref="PcGamePort.JoystickPortA"/>, <see cref="PcGamePort.JoystickPortB"/>)
    /// while a card with a game port is fitted; by default host pad 1 is joystick A and pad 2
    /// joystick B.</para>
    /// </remarks>
    [IsaCard(Id = CardId, Name = "IBM Game Control Adapter", Maker = "IBM",
        Model = "Personal Computer Game Control Adapter", Year = 1981, Width = IsaSlotWidth.Bits8,
        Description = "8-bit game port at 201h: two joysticks (four axes, four buttons) from the host's game controllers, no jumpers, no interrupt.")]
    public sealed class GameControlAdapterCard : IIsaCard
    {
        // ── Fields ──

        private readonly PcGamePort _gamePort;

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "gameport";

        /// <summary>
        /// The card's one port (p.2-118; all of A9-A0 decoded, logic p.D-49).
        /// </summary>
        public const uint Port = 0x201;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with both joysticks plugged in and centred, no button down, and the
        /// one-shots at rest.
        /// </summary>
        /// <param name="clock">
        /// The machine's time in nanoseconds, which the one-shots are measured on. It must never
        /// go backwards, also not across a machine reset (the card is not reset by the bus).
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="clock"/> is null.
        /// </exception>
        public GameControlAdapterCard(Ne558Clock clock)
        {
            _gamePort = new PcGamePort(clock);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the card's game port: the timers, the inputs and the buttons.
        /// </summary>
        public PcGamePort GamePort => _gamePort;

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        // ── Public methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// Port 201h only: the card has no jumper, no interrupt and no DMA (p.2-119).
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            return new IsaResources().AddPorts(Port, Port);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts port 201h on the bus. The card needs no clock of its own: a one-shot's end is
        /// a time on the machine's clock, which a read compares with.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            _slot = slot;
            slot.MapIo(new PcGamePortDevice(_gamePort, Port, Port, "Game Control Adapter in slot " + slot.Number));
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing: RESET DRV is not used by the card (p.2-119) and the timer's RESET pin is tied
        /// to +5 V (logic p.D-49).
        /// </remarks>
        public void Reset()
        {
        }
    }
}
