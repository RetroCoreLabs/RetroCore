//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   src/docs/tdv2200-9s-hardware-facts.md, "Ports, READ (every IN/OUT in U61 + U53)" and the light pen notes
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// I/O ports of the graphics board's own processor.
    /// </summary>
    public enum Td720PortRegister
    {
        /// <summary>
        /// Control latch.
        /// </summary>
        [Description("Control latch (write only): picture bank, RAM page, light pen sequence")]
        [ChipRegisterBits(typeof(Td720LatchBits), Access = RegisterAccess.WriteOnly)]
        ControlLatch = 0x00,

        /// <summary>
        /// Status.
        /// </summary>
        [Description("Status: link to the main board and light pen inputs")]
        [ChipRegisterBits(typeof(Td720StatusBits), Access = RegisterAccess.ReadOnly)]
        Status = 0x20,

        /// <summary>
        /// Link data.
        /// </summary>
        [Description("Read: byte from the main board, the read empties the latch. Write: byte to the main board")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        LinkData = 0x40,

        /// <summary>
        /// Light pen position inside the character, read after display chip registers 16 and 17.
        /// </summary>
        [Description("Light pen position inside the character, read after display chip registers 16 and 17")]
        [ChipRegisterBits(typeof(Td720PenPositionBits), Access = RegisterAccess.ReadOnly)]
        PenPosition = 0x60,

        /// <summary>
        /// Written with 40h before each light pen reading.
        /// </summary>
        [Description("Written with 40h before each light pen reading")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        PenControl = 0xC0,

        /// <summary>
        /// Display chip.
        /// </summary>
        [Description("Display chip (6845): number of the register to use (write only)")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DisplayChipSelect = 0xE0,

        /// <summary>
        /// Display chip.
        /// </summary>
        [Description("Display chip (6845): the selected register. A read of register 16 or 17 clears the chip's light pen flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DisplayChipData = 0xE1,
    }

    /// <summary>
    /// The last values written to the write-only ports.
    /// </summary>
    public enum Td720LatchRegister
    {
        /// <summary>
        /// Last value written to the control latch.
        /// </summary>
        [Description("Last value written to the control latch (port 00)")]
        [ChipRegisterBits(typeof(Td720LatchBits), Access = RegisterAccess.ReadOnly)]
        ControlLatch = 0,

        /// <summary>
        /// Last value written to port C0.
        /// </summary>
        [Description("Last value written to port C0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        PenControl = 1,

        /// <summary>
        /// Display chip register number now selected.
        /// </summary>
        [Description("Display chip register number now selected (port E0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DisplayChipSelect = 2,
    }

    /// <summary>
    /// Control latch, I/O port 00.
    /// </summary>
    [Flags]
    public enum Td720LatchBits : byte
    {
        /// <summary>
        /// Picture memory bank 0 to 3 seen by the processor.
        /// </summary>
        [Description("Picture memory bank 0 to 3 seen by the processor")]
        PictureBank = 0x03,

        /// <summary>
        /// Number 0 to 2 set for character sets 7, 8 and 9.
        /// </summary>
        [Description("Number 0 to 2 set for character sets 7, 8 and 9")]
        RamPage = 0x18,

        /// <summary>
        /// Set by main board code 87h, cleared by 86h.
        /// </summary>
        [Description("Set by main board code 87h, cleared by 86h")]
        PictureSelect = 1 << 5,

        /// <summary>
        /// Pulsed by the firmware while the light pen switch is pressed.
        /// </summary>
        [Description("Pulsed by the firmware while the light pen switch is pressed")]
        PenSequence = 1 << 6,

        /// <summary>
        /// Set once at start-up.
        /// </summary>
        [Description("Set once at start-up")]
        StartUpDone = 1 << 7,
    }

    /// <summary>
    /// Status, I/O port 20.
    /// </summary>
    [Flags]
    public enum Td720StatusBits : byte
    {
        /// <summary>
        /// Light pen switch, 0 = pressed.
        /// </summary>
        [Description("Light pen switch, 0 = pressed")]
        PenSwitchN = 1 << 2,

        /// <summary>
        /// The display chip has a light pen address ready.
        /// </summary>
        [Description("The display chip has a light pen address ready")]
        PenAddressReady = 1 << 3,

        /// <summary>
        /// No light pen.
        /// </summary>
        [Description("No light pen: the firmware uses the cross-hair in its place")]
        NoPen = 1 << 4,

        /// <summary>
        /// The main board can take a byte.
        /// </summary>
        [Description("The main board can take a byte")]
        CanSend = 1 << 5,

        /// <summary>
        /// A byte from the main board is waiting.
        /// </summary>
        [Description("A byte from the main board is waiting")]
        ByteWaiting = 1 << 6,
    }

    /// <summary>
    /// Light pen position, I/O port 60, worked out from the firmware's arithmetic.
    /// </summary>
    [Flags]
    public enum Td720PenPositionBits : byte
    {
        /// <summary>
        /// Check bit, compared with bit 0 of the display chip's light pen address.
        /// </summary>
        [Description("Check bit, compared with bit 0 of the display chip's light pen address")]
        Check = 1 << 0,

        /// <summary>
        /// Position inside the character, looked up in the firmware table at 0DD3.
        /// </summary>
        [Description("Position inside the character, looked up in the firmware table at 0DD3")]
        CharacterPosition = 0x1E,

        /// <summary>
        /// Scan line inside the character row.
        /// </summary>
        [Description("Scan line inside the character row")]
        ScanLine = 0x60,

        /// <summary>
        /// Which side of a row boundary the pen is on.
        /// </summary>
        [Description("Which side of a row boundary the pen is on")]
        RowSide = 1 << 7,
    }
}
