//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM Personal Computer AT Technical Reference 1502494, March 1984: Keyboard Controller, pages 1-37 to 1-44 (status register, input port, output port, test inputs, controller commands 20 and 60)
//   IBM Personal System/2 Hardware Interface Technical Reference, Common Interfaces: Keyboard/Auxiliary Device Controller, pages 6 to 11 (auxiliary device bits)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.Keyboard.I8042
{
    /// <summary>
    /// Registers inside the 8042 keyboard controller, for the register list of the tools.
    /// </summary>
    public enum I8042InternalRegister
    {
        /// <summary>
        /// Command byte.
        /// </summary>
        [Description("Command byte (commands 20 and 60): interrupts, keyboard on or off, translation")]
        [ChipRegisterBits(typeof(I8042CommandByte), Access = RegisterAccess.ReadWrite)]
        CommandByte = 0x00,

        /// <summary>
        /// Input port.
        /// </summary>
        [Description("Input port (command C0): board switches and the keyboard lock")]
        [ChipRegisterBits(typeof(I8042InputPortBits), Access = RegisterAccess.ReadOnly)]
        InputPort = 0x01,

        /// <summary>
        /// Output port.
        /// </summary>
        [Description("Output port (commands D0 and D1): processor reset, address line 20, interrupt line")]
        [ChipRegisterBits(typeof(I8042OutputPortBits), Access = RegisterAccess.ReadWrite)]
        OutputPort = 0x02,

        /// <summary>
        /// Test inputs.
        /// </summary>
        [Description("Test inputs (command E0): keyboard clock and data lines")]
        [ChipRegisterBits(typeof(I8042TestInputBits), Access = RegisterAccess.ReadOnly)]
        TestInputs = 0x03,

        /// <summary>
        /// Output buffer.
        /// </summary>
        [Description("Output buffer: the byte waiting at the data port, looked at without taking it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        OutputBuffer = 0x04,
    }

    /// <summary>
    /// Bits of the input port of the PC AT keyboard controller.
    /// </summary>
    [Flags]
    public enum I8042InputPortBits : byte
    {
        /// <summary>
        /// Not defined.
        /// </summary>
        [Description("Not defined")]
        Undefined = 0x0F,

        /// <summary>
        /// The second 256 KB of memory on the system board is on.
        /// </summary>
        [Description("The second 256 KB of memory on the system board is on")]
        SecondRamBank = 1 << 4,

        /// <summary>
        /// Manufacturing jumper not installed.
        /// </summary>
        [Description("Manufacturing jumper not installed (0 = installed)")]
        ManufacturingJumperOff = 1 << 5,

        /// <summary>
        /// The main display is monochrome.
        /// </summary>
        [Description("The main display is monochrome (0 = colour/graphics)")]
        MonochromeDisplay = 1 << 6,

        /// <summary>
        /// Keyboard lock is open.
        /// </summary>
        [Description("Keyboard lock is open (0 = locked)")]
        KeyboardNotInhibited = 1 << 7,
    }

    /// <summary>
    /// Bits of the output port of the keyboard controller.
    /// </summary>
    [Flags]
    public enum I8042OutputPortBits : byte
    {
        /// <summary>
        /// Processor runs.
        /// </summary>
        [Description("Processor runs (0 = held in reset)")]
        SystemResetOff = 1 << 0,

        /// <summary>
        /// Address line 20 is let through.
        /// </summary>
        [Description("Address line 20 is let through")]
        GateA20 = 1 << 1,

        /// <summary>
        /// Auxiliary device data line.
        /// </summary>
        [Description("Auxiliary device data line (PS/2; not defined on the PC AT)")]
        AuxDataOut = 1 << 2,

        /// <summary>
        /// Auxiliary device clock line.
        /// </summary>
        [Description("Auxiliary device clock line (PS/2; not defined on the PC AT)")]
        AuxClockOut = 1 << 3,

        /// <summary>
        /// Output buffer full.
        /// </summary>
        [Description("Output buffer full; drives interrupt 1")]
        OutputBufferFull = 1 << 4,

        /// <summary>
        /// Input buffer empty.
        /// </summary>
        [Description("Input buffer empty; drives interrupt 12 on the PS/2")]
        InputBufferEmpty = 1 << 5,

        /// <summary>
        /// Keyboard clock line.
        /// </summary>
        [Description("Keyboard clock line")]
        KeyboardClockOut = 1 << 6,

        /// <summary>
        /// Keyboard data line.
        /// </summary>
        [Description("Keyboard data line")]
        KeyboardDataOut = 1 << 7,
    }

    /// <summary>
    /// Bits of the answer to the read test inputs command.
    /// </summary>
    [Flags]
    public enum I8042TestInputBits : byte
    {
        /// <summary>
        /// T0: keyboard clock line.
        /// </summary>
        [Description("T0: keyboard clock line")]
        KeyboardClock = 1 << 0,

        /// <summary>
        /// T1: keyboard data line.
        /// </summary>
        [Description("T1: keyboard data line")]
        KeyboardData = 1 << 1,
    }
}
