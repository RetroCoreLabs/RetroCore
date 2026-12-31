//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 82077 data sheet 290166 (Microprocessor and Peripheral Handbook Vol. 2, 1989, pages 7-36 to 7-40): section 2.1.4 says the data rate select register is that of the 82072, less the bit that chooses the internal or external PLL; section 5.2.7 CONFIGURE
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.Floppy
{
    /// <summary>
    /// State inside the 82072 that has no port to read it, for the register list of the tools.
    /// </summary>
    public enum Intel82072InternalRegister
    {
        /// <summary>
        /// Data rate select register, last value written.
        /// </summary>
        [Description("Data rate select register, last value written")]
        [ChipRegisterBits(typeof(Intel82072DataRateSelectBits))]
        DataRateSelect = 0x00,

        /// <summary>
        /// SPECIFY byte 1.
        /// </summary>
        [Description("SPECIFY byte 1: step rate time in bits 7 to 4, head unload time in bits 3 to 0")]
        StepRateHeadUnload = 0x01,

        /// <summary>
        /// SPECIFY byte 2.
        /// </summary>
        [Description("SPECIFY byte 2: head load time in bits 7 to 1, bit 0 = no DMA")]
        HeadLoadNonDma = 0x02,

        /// <summary>
        /// CONFIGURE byte 1, as written.
        /// </summary>
        [Description("CONFIGURE byte 1, as written")]
        Configure1 = 0x03,

        /// <summary>
        /// CONFIGURE byte 2.
        /// </summary>
        [Description("CONFIGURE byte 2: implied seek, FIFO, polling, FIFO threshold")]
        [ChipRegisterBits(typeof(Intel82072ConfigureBits))]
        Configure2 = 0x04,

        /// <summary>
        /// CONFIGURE byte 3.
        /// </summary>
        [Description("CONFIGURE byte 3: first track with write precompensation")]
        Precompensation = 0x05,

        /// <summary>
        /// Present cylinder number of drive 0.
        /// </summary>
        [Description("Present cylinder number of drive 0")]
        PresentCylinder0 = 0x10,

        /// <summary>
        /// Present cylinder number of drive 1.
        /// </summary>
        [Description("Present cylinder number of drive 1")]
        PresentCylinder1 = 0x11,

        /// <summary>
        /// Present cylinder number of drive 2.
        /// </summary>
        [Description("Present cylinder number of drive 2")]
        PresentCylinder2 = 0x12,

        /// <summary>
        /// Present cylinder number of drive 3.
        /// </summary>
        [Description("Present cylinder number of drive 3")]
        PresentCylinder3 = 0x13,

        /// <summary>
        /// Interrupt output.
        /// </summary>
        [Description("Interrupt output: 1 = active")]
        InterruptLine = 0x18,

        /// <summary>
        /// Interrupts not yet fetched with SENSE INTERRUPT STATUS.
        /// </summary>
        [Description("Interrupts not yet fetched with SENSE INTERRUPT STATUS")]
        WaitingInterrupts = 0x19,
    }

    /// <summary>
    /// Bits of the data rate select register.
    /// </summary>
    [Flags]
    public enum Intel82072DataRateSelectBits : byte
    {
        /// <summary>
        /// Data rate.
        /// </summary>
        [Description("Data rate: 0 = 500, 1 = 300, 2 = 250 kbit/s, 3 = 1 Mbit/s")]
        DataRate = 0x03,

        /// <summary>
        /// Write precompensation.
        /// </summary>
        [Description("Write precompensation: 0 = the default for the data rate, 7 = none")]
        Precompensation = 7 << 2,

        /// <summary>
        /// PLL choice.
        /// </summary>
        [Description("PLL choice: external data separator in use; from the 82077 data sheet, which only says that the 82072 has this bit")]
        ExternalPll = 1 << 5,

        /// <summary>
        /// Power down.
        /// </summary>
        [Description("Power down")]
        PowerDown = 1 << 6,

        /// <summary>
        /// Software reset.
        /// </summary>
        [Description("Software reset; goes back to 0 by itself")]
        SoftwareReset = 1 << 7,
    }

    /// <summary>
    /// Bits of the second CONFIGURE parameter byte.
    /// </summary>
    [Flags]
    public enum Intel82072ConfigureBits : byte
    {
        /// <summary>
        /// FIFO threshold, less 1.
        /// </summary>
        [Description("FIFO threshold, less 1")]
        FifoThreshold = 0x0F,

        /// <summary>
        /// Drive polling off.
        /// </summary>
        [Description("Drive polling off")]
        PollingOff = 1 << 4,

        /// <summary>
        /// FIFO off.
        /// </summary>
        [Description("FIFO off")]
        FifoOff = 1 << 5,

        /// <summary>
        /// A read or write does its own seek first.
        /// </summary>
        [Description("A read or write does its own seek first")]
        ImpliedSeek = 1 << 6,
    }
}
