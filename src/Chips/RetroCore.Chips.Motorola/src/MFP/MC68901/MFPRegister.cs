//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// The 24 registers of the MC68901, by the number on the register select lines RS5 to RS1.
    /// </summary>
    /// <remarks>
    /// Motorola, MC68901 data sheet, January 1984, Table 1-1, page 1-2. The names are the abbreviations of that
    /// table, but for the first: the table calls the data register of the port GPIP, which is also the name of the
    /// port as a whole, so it is GPDR here. On a 68000 the registers are two bytes apart (RS1 on A1), which the
    /// register map of <see cref="MC68901MFP"/> gives as its stride.
    /// </remarks>
    public enum MFPRegister
    {
        /// <summary>
        /// General purpose I/O data register.
        /// </summary>
        [Description("Port data: read gives the pins of input lines and the written bits of output lines")]
        [ChipRegisterBits(typeof(MfpPinBits), Access = RegisterAccess.ReadWrite)]
        GPDR = 0,

        /// <summary>
        /// Active edge register.
        /// </summary>
        [Description("Active edge of each port line: 1 rising, 0 falling")]
        [ChipRegisterBits(typeof(MfpPinBits), Access = RegisterAccess.ReadWrite)]
        AER = 1,

        /// <summary>
        /// Data direction register.
        /// </summary>
        [Description("Direction of each port line: 1 output, 0 input")]
        [ChipRegisterBits(typeof(MfpPinBits), Access = RegisterAccess.ReadWrite)]
        DDR = 2,

        /// <summary>
        /// Interrupt enable register A.
        /// </summary>
        [Description("Interrupt enable, channels 15 to 8")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        IERA = 3,

        /// <summary>
        /// Interrupt enable register B.
        /// </summary>
        [Description("Interrupt enable, channels 7 to 0")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        IERB = 4,

        /// <summary>
        /// Interrupt pending register A.
        /// </summary>
        [Description("Interrupt pending, channels 15 to 8; a written 0 clears, a written 1 changes nothing")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        IPRA = 5,

        /// <summary>
        /// Interrupt pending register B.
        /// </summary>
        [Description("Interrupt pending, channels 7 to 0; a written 0 clears, a written 1 changes nothing")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        IPRB = 6,

        /// <summary>
        /// Interrupt in-service register A.
        /// </summary>
        [Description("Interrupt in service, channels 15 to 8; a written 0 clears, a written 1 changes nothing")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        ISRA = 7,

        /// <summary>
        /// Interrupt in-service register B.
        /// </summary>
        [Description("Interrupt in service, channels 7 to 0; a written 0 clears, a written 1 changes nothing")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        ISRB = 8,

        /// <summary>
        /// Interrupt mask register A.
        /// </summary>
        [Description("Interrupt mask, channels 15 to 8: 1 lets the channel ask, 0 holds it back")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        IMRA = 9,

        /// <summary>
        /// Interrupt mask register B.
        /// </summary>
        [Description("Interrupt mask, channels 7 to 0: 1 lets the channel ask, 0 holds it back")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        IMRB = 10,

        /// <summary>
        /// Vector register.
        /// </summary>
        [Description("High four bits of the vector number, and the S bit; bits 2 to 0 read as zero")]
        [ChipRegisterBits(typeof(MfpVectorBits), Access = RegisterAccess.ReadWrite)]
        VR = 11,

        /// <summary>
        /// Timer A control register.
        /// </summary>
        [Description("Timer A mode; bit 4 written 1 forces the output TAO low and reads as zero")]
        [ChipRegisterBits(typeof(MfpTimerControlBits), Access = RegisterAccess.ReadWrite)]
        TACR = 12,

        /// <summary>
        /// Timer B control register.
        /// </summary>
        [Description("Timer B mode; bit 4 written 1 forces the output TBO low and reads as zero")]
        [ChipRegisterBits(typeof(MfpTimerControlBits), Access = RegisterAccess.ReadWrite)]
        TBCR = 13,

        /// <summary>
        /// Timers C and D control register.
        /// </summary>
        [Description("Timer C mode in bits 6 to 4, timer D mode in bits 2 to 0")]
        [ChipRegisterBits(typeof(MfpTimerCDControlBits), Access = RegisterAccess.ReadWrite)]
        TCDCR = 14,

        /// <summary>
        /// Timer A data register.
        /// </summary>
        [Description("Timer A: read gives the counter, write gives the value it is loaded with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TADR = 15,

        /// <summary>
        /// Timer B data register.
        /// </summary>
        [Description("Timer B: read gives the counter, write gives the value it is loaded with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBDR = 16,

        /// <summary>
        /// Timer C data register.
        /// </summary>
        [Description("Timer C: read gives the counter, write gives the value it is loaded with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TCDR = 17,

        /// <summary>
        /// Timer D data register.
        /// </summary>
        [Description("Timer D: read gives the counter, write gives the value it is loaded with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TDDR = 18,

        /// <summary>
        /// Synchronous character register.
        /// </summary>
        [Description("Sync character of the synchronous format")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SCR = 19,

        /// <summary>
        /// USART control register.
        /// </summary>
        [Description("Serial format: clock divider, word length, start and stop bits, parity")]
        [ChipRegisterBits(typeof(MfpSerialControlBits), Access = RegisterAccess.ReadWrite)]
        UCR = 20,

        /// <summary>
        /// Receiver status register.
        /// </summary>
        [Description("Receiver status; a read clears the overrun flag")]
        [ChipRegisterBits(typeof(MfpReceiverBits), Access = RegisterAccess.ReadHasSideEffects)]
        RSR = 21,

        /// <summary>
        /// Transmitter status register.
        /// </summary>
        [Description("Transmitter status and control; a read clears the underrun flag")]
        [ChipRegisterBits(typeof(MfpTransmitterBits), Access = RegisterAccess.ReadHasSideEffects)]
        TSR = 22,

        /// <summary>
        /// USART data register.
        /// </summary>
        [Description("Read: the received character, and the buffer is free again. Write: the character to send")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        UDR = 23,
    }
}
