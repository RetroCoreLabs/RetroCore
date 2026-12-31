//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-05.020.01 ND-5000 Hardware Description: sec 5.2.1, registers in the octobus controller (page 107) and FIFO (page 108)
//   NDInsight, SINTRAN/Devices/Octobus/OCTOBUS-PROTOCOL-REFERENCE.md: sec 1 (register layout, 100400 to 100407 octal)
//   NDInsight, SINTRAN/ND5000/CARVE-ANSWER-OCTOBUS-STATION-NUMBER-2026-07-18.md: sec 3.3, the text with which the test program TPE OCTOBUS B00 prints each status bit
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the octobus interface card.
    /// </summary>
    public enum NDBusOctobusRegister
    {
        /// <summary>
        /// Read received data.
        /// </summary>
        [Description("IOX base+0: read received data; the read takes the word out of the 16 word receive FIFO")]
        [ChipRegisterBits(typeof(OctobusFrameBits), Access = RegisterAccess.ReadHasSideEffects)]
        InputReadData = 0,

        /// <summary>
        /// Write data of the input side.
        /// </summary>
        [Description("IOX base+1: write data of the input side; not described in any document found")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        InputWriteData = 1,

        /// <summary>
        /// Read receiver status.
        /// </summary>
        [Description("IOX base+2: read receiver status")]
        [ChipRegisterBits(typeof(NDBusOctobus.ReceiveStatusBits), Access = RegisterAccess.ReadOnly)]
        InputReadStatus = 2,

        /// <summary>
        /// Write receiver control word.
        /// </summary>
        [Description("IOX base+3: write receiver control word")]
        [ChipRegisterBits(typeof(OctobusReceiverControlBits), Access = RegisterAccess.WriteOnly)]
        InputWriteControl = 3,

        /// <summary>
        /// Read data of the output side.
        /// </summary>
        [Description("IOX base+4: read data of the output side; the last word sent")]
        [ChipRegisterBits(typeof(OctobusFrameBits), Access = RegisterAccess.ReadOnly)]
        OutputReadData = 4,

        /// <summary>
        /// Write transmitter data.
        /// </summary>
        [Description("IOX base+5: write transmitter data; the write sends the word")]
        [ChipRegisterBits(typeof(OctobusFrameBits), Access = RegisterAccess.WriteOnly)]
        OutputWriteData = 5,

        /// <summary>
        /// Read transmitter status.
        /// </summary>
        [Description("IOX base+6: read transmitter status")]
        [ChipRegisterBits(typeof(NDBusOctobus.TransmitStatusBits), Access = RegisterAccess.ReadOnly)]
        OutputReadStatus = 6,

        /// <summary>
        /// Write transmitter control word.
        /// </summary>
        [Description("IOX base+7: write transmitter control word")]
        [ChipRegisterBits(typeof(OctobusTransmitterControlBits), Access = RegisterAccess.WriteOnly)]
        OutputWriteControl = 7,
    }

    /// <summary>
    /// Receiver control word of the octobus interface.
    /// </summary>
    [Flags]
    public enum OctobusReceiverControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt.
        /// </summary>
        [Description("Bit 0: enable interrupt; from the test program and SINTRAN, not in the manual")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Test mode, as the manual gives it for the controller chip.
        /// </summary>
        [Description("Bit 3: test mode, as the manual gives it for the controller chip")]
        TestMode = 1 << 3,

        /// <summary>
        /// Clear the interface.
        /// </summary>
        [Description("Bit 4: clear the interface; SINTRAN writes 20 octal, the manual says not used in this word")]
        Clear = 1 << 4,

        /// <summary>
        /// Read all, as the manual gives it for the controller chip.
        /// </summary>
        [Description("Bit 5: read all, as the manual gives it for the controller chip")]
        ReadAll = 1 << 5,
    }

    /// <summary>
    /// Transmitter control word of the octobus interface.
    /// </summary>
    [Flags]
    public enum OctobusTransmitterControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt.
        /// </summary>
        [Description("Bit 0: enable interrupt; from the test program and SINTRAN, not in the manual")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Enable transmit.
        /// </summary>
        [Description("Bit 2: enable transmit; from SINTRAN, not in the manual")]
        TransmitEnable = 1 << 2,

        /// <summary>
        /// Clear and initialize the device.
        /// </summary>
        [Description("Bit 4: clear and initialize the device")]
        Clear = 1 << 4,

        /// <summary>
        /// Remove master, as the manual gives it for the controller chip.
        /// </summary>
        [Description("Bit 5: remove master, as the manual gives it for the controller chip")]
        RemoveMaster = 1 << 5,

        /// <summary>
        /// Clear the FIFO, as the manual gives it for the controller chip.
        /// </summary>
        [Description("Bit 6: clear the FIFO, as the manual gives it for the controller chip")]
        FifoClear = 1 << 6,

        /// <summary>
        /// Retry counter, as the manual gives it for the controller chip.
        /// </summary>
        [Description("Bits 9 to 15: retry counter, as the manual gives it for the controller chip")]
        RetryCounter = 127 << 9,
    }
}
