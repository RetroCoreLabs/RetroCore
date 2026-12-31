//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Rictor.Spi65
{
    /// <summary>
    /// The four registers of the 65SPI, as offsets from its base address.
    /// </summary>
    /// <remarks>
    /// 65SPI/B datasheet Rev 4/B 1.1 (A. Fachat, from D. Rictor's 65SPI), "Register Address Map".
    /// </remarks>
    public enum Spi65Register
    {
        /// <summary>
        /// SPI Data In (read) / SPI Data Out (write).
        /// </summary>
        [System.ComponentModel.Description("SPI data. Read: the last byte shifted in; clears TC; with FRX set it also starts the next shift. Write: starts a shift.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>
        /// SPI Status (read) / SPI Control (write).
        /// </summary>
        [System.ComponentModel.Description("SPI status (read) / control (write). TC and BSY are status only.")]
        [ChipRegisterBits(typeof(Spi65StatusBits), Access = RegisterAccess.ReadWrite)]
        StatusControl = 1,

        /// <summary>
        /// SCLK Divisor (write) / SCLK Divisor and Interrupt Status (read).
        /// </summary>
        [System.ComponentModel.Description("SCLK divisor (write). Read: INT3-INT0 inputs in bits 7-4, divisor in bits 3-0.")]
        [ChipRegisterBits(typeof(Spi65DivisorBits), Access = RegisterAccess.ReadWrite)]
        ClockDivisor = 2,

        /// <summary>
        /// Slave Select and Interrupt Enable (read and write).
        /// </summary>
        [System.ComponentModel.Description("Slave selects /SEL0-/SEL3 in bits 0-3 (active low), interrupt enables IEN0-IEN3 in bits 4-7")]
        [ChipRegisterBits(typeof(Spi65SelectBits), Access = RegisterAccess.ReadWrite)]
        SlaveSelect = 3,
    }

    /// <summary>
    /// Bits of the 65SPI status register; the control register uses the same positions for its writable bits.
    /// </summary>
    /// <remarks>
    /// 65SPI/B datasheet Rev 4/B 1.1, "SPI Status (read only)" and "SPI Control (write only)".
    /// </remarks>
    [Flags]
    public enum Spi65StatusBits : byte
    {
        /// <summary>
        /// CPHA: clock phase.
        /// </summary>
        [System.ComponentModel.Description("CPHA clock phase: 0 = leading edge, 1 = trailing edge")]
        Cpha = 1 << 0,

        /// <summary>
        /// CPOL: clock polarity.
        /// </summary>
        [System.ComponentModel.Description("CPOL clock polarity: 0 = rising edge, 1 = falling edge")]
        Cpol = 1 << 1,

        /// <summary>
        /// ECE: external clock enable.
        /// </summary>
        [System.ComponentModel.Description("ECE shift clock source: 0 = PHI2, 1 = external clock pin")]
        Ece = 1 << 2,

        /// <summary>
        /// TMO: tri-state MOSI.
        /// </summary>
        [System.ComponentModel.Description("TMO: 1 = MOSI pin tri-stated (three-wire use)")]
        Tmo = 1 << 3,

        /// <summary>
        /// FRX: fast receive mode.
        /// </summary>
        [System.ComponentModel.Description("FRX fast receive: 1 = reading the data register also starts a shift")]
        Frx = 1 << 4,

        /// <summary>
        /// BSY: shift in progress (status only).
        /// </summary>
        [System.ComponentModel.Description("BSY (read only): a byte is being shifted")]
        Bsy = 1 << 5,

        /// <summary>
        /// IER: interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("IER: 1 = TC drives the /IRQ output")]
        Ier = 1 << 6,

        /// <summary>
        /// TC: transmission complete (status only).
        /// </summary>
        [System.ComponentModel.Description("TC (read only): the last bit was shifted; cleared by reading or writing the data register")]
        Tc = 1 << 7,
    }

    /// <summary>
    /// Bits of the 65SPI slave select and interrupt enable register.
    /// </summary>
    /// <remarks>
    /// 65SPI/B datasheet Rev 4/B 1.1, "Slave Select / Interrupt Enable (read / write)".
    /// </remarks>
    [Flags]
    public enum Spi65SelectBits : byte
    {
        /// <summary>
        /// /SEL0 output level.
        /// </summary>
        [System.ComponentModel.Description("/SEL0 output level, 0 = device 0 selected")]
        Sel0 = 1 << 0,

        /// <summary>
        /// /SEL1 output level.
        /// </summary>
        [System.ComponentModel.Description("/SEL1 output level, 0 = device 1 selected")]
        Sel1 = 1 << 1,

        /// <summary>
        /// /SEL2 output level.
        /// </summary>
        [System.ComponentModel.Description("/SEL2 output level, 0 = device 2 selected")]
        Sel2 = 1 << 2,

        /// <summary>
        /// /SEL3 output level.
        /// </summary>
        [System.ComponentModel.Description("/SEL3 output level, 0 = device 3 selected")]
        Sel3 = 1 << 3,

        /// <summary>
        /// IEN0: INT0 input drives /IRQ.
        /// </summary>
        [System.ComponentModel.Description("IEN0: INT0 input drives /IRQ")]
        Ien0 = 1 << 4,

        /// <summary>
        /// IEN1: INT1 input drives /IRQ.
        /// </summary>
        [System.ComponentModel.Description("IEN1: INT1 input drives /IRQ")]
        Ien1 = 1 << 5,

        /// <summary>
        /// IEN2: INT2 input drives /IRQ.
        /// </summary>
        [System.ComponentModel.Description("IEN2: INT2 input drives /IRQ")]
        Ien2 = 1 << 6,

        /// <summary>
        /// IEN3: INT3 input drives /IRQ.
        /// </summary>
        [System.ComponentModel.Description("IEN3: INT3 input drives /IRQ")]
        Ien3 = 1 << 7,
    }
}
