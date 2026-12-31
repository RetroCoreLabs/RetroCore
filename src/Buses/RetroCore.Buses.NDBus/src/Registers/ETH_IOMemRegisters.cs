//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-12.055.1 Ethernet II Controller: sec 2.4.3, Table 1 (page 37) and the register descriptions (pages 37 to 40)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the Ethernet II card on the bus of its own 68000.
    /// </summary>
    public enum EthernetIICardRegister
    {
        /// <summary>
        /// Protection off.
        /// </summary>
        [Description("EF0010 PROFF: protection off; a 1 in bit 0 makes the card ignore the protect table")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ProtectionOff = 0x10,

        /// <summary>
        /// EPROMMODE, one bit in bit 0.
        /// </summary>
        [Description("EF0020 MODCR: EPROMMODE, one bit in bit 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EpromMode = 0x20,

        /// <summary>
        /// PARITYDIS, one bit in bit 0.
        /// </summary>
        [Description("EF0022 MODCR: PARITYDIS, one bit in bit 0; 1 disables the parity write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParityDisable = 0x22,

        /// <summary>
        /// BREAKMODE, one bit in bit 0.
        /// </summary>
        [Description("EF0024 MODCR: BREAKMODE, one bit in bit 0; tells a breakpoint from a parity error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BreakMode = 0x24,

        /// <summary>
        /// One bit in bit 0.
        /// </summary>
        [Description("EF0026 MODCR: SPARE, one bit in bit 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SpareMode = 0x26,

        /// <summary>
        /// State of the last memory error.
        /// </summary>
        [Description("EF0040 MERRSTAT: state of the last memory error")]
        [ChipRegisterBits(typeof(EthernetIIMemoryErrorBits), Access = RegisterAccess.ReadOnly)]
        MemoryErrorStatus = 0x40,

        /// <summary>
        /// Address bits 1 to 16 of the last memory error, in bits 0 to 15.
        /// </summary>
        [Description("EF0060 EAREN: address bits 1 to 16 of the last memory error, in bits 0 to 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ErrorAddress = 0x60,

        /// <summary>
        /// Status change in PIOC.
        /// </summary>
        [Description("EF0080 SCIP: status change in PIOC; a write gives the ND-100 an interrupt on level 12")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        StatusChange = 0x80,

        /// <summary>
        /// Transceiver 12 volt power switch.
        /// </summary>
        [Description("EF00A8 XCVPW: transceiver 12 volt power switch; a 1 in bit 0 is on")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        TransceiverPower = 0xA8,

        /// <summary>
        /// A write resets the LANCE.
        /// </summary>
        [Description("EF00B0 LANRESET: a write resets the LANCE")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LanceReset = 0xB0,

        /// <summary>
        /// Ethernet hardware status.
        /// </summary>
        [Description("EF00B8 ETHSTAT: Ethernet hardware status; the bits count when they are 0")]
        [ChipRegisterBits(typeof(EthHwStat), Access = RegisterAccess.ReadOnly)]
        HardwareStatus = 0xB8,
    }

    /// <summary>
    /// Memory error status MERRSTAT of the Ethernet II card.
    /// </summary>
    [Flags]
    public enum EthernetIIMemoryErrorBits : ushort
    {
        /// <summary>
        /// Parity bit read with the low byte.
        /// </summary>
        [Description("Bit 0: parity bit read with the low byte")]
        LowByteParityBit = 1 << 0,

        /// <summary>
        /// Parity bit read with the high byte.
        /// </summary>
        [Description("Bit 1: parity bit read with the high byte")]
        HighByteParityBit = 1 << 1,

        /// <summary>
        /// Parity error in the low byte.
        /// </summary>
        [Description("Bit 2: parity error in the low byte")]
        LowByteParityError = 1 << 2,

        /// <summary>
        /// Parity error in the high byte.
        /// </summary>
        [Description("Bit 3: parity error in the high byte")]
        HighByteParityError = 1 << 3,

        /// <summary>
        /// BGACK.
        /// </summary>
        [Description("Bit 6: BGACK; with bit 7 it tells who read, both 0 is the ND-100, only bit 7 the LANCE, both the 68000, only bit 6 nobody")]
        BusGrantAcknowledge = 1 << 6,

        /// <summary>
        /// NGACK.
        /// </summary>
        [Description("Bit 7: NGACK; see bit 6")]
        Nd100GrantAcknowledge = 1 << 7,

        /// <summary>
        /// Address bit 17.
        /// </summary>
        [Description("Bit 8: address bit 17")]
        AddressBit17 = 1 << 8,

        /// <summary>
        /// Address bit 18.
        /// </summary>
        [Description("Bit 9: address bit 18")]
        AddressBit18 = 1 << 9,

        /// <summary>
        /// Write to parity.
        /// </summary>
        [Description("Bit 10: write to parity; 0 is enabled, 1 is disabled")]
        WriteToParityDisabled = 1 << 10,
    }
}
