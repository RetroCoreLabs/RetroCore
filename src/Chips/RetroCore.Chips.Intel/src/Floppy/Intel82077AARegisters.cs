//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 82077 data sheet 290166 (Microprocessor and Peripheral Handbook Vol. 2, 1989), section 2.1 (pages 7-36 to 7-40) and 5.2.7 CONFIGURE
//   Intel 82077SL data sheet 290410-001, May 1991, section 2.1 (reset values of each register)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.Floppy
{
    /// <summary>
    /// Port registers of the 82077AA, as offsets in its 8-byte window.
    /// </summary>
    public enum Intel82077AARegister
    {
        /// <summary>
        /// Digital output register.
        /// </summary>
        [Description("Digital output register: drive select, reset, DMA gate, motors")]
        [ChipRegisterBits(typeof(Intel82077AADigitalOutputBits), Access = RegisterAccess.ReadWrite)]
        DigitalOutput = 2,

        /// <summary>
        /// Main status register when read.
        /// </summary>
        [Description("Main status register when read; data rate select register when written")]
        [ChipRegisterBits(typeof(Intel82072MainStatusBits), Access = RegisterAccess.ReadWrite)]
        MainStatusDataRate = 4,

        /// <summary>
        /// Data FIFO.
        /// </summary>
        [Description("Data FIFO: command, data and result bytes; a read takes the byte out")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Fifo = 5,

        /// <summary>
        /// Configuration control register.
        /// </summary>
        [Description("Configuration control register: data rate in bits 1 and 0")]
        [ChipRegisterBits(typeof(Intel82077AAConfigurationControlBits), Access = RegisterAccess.WriteOnly)]
        ConfigurationControl = 7,
    }

    /// <summary>
    /// Bits of the digital output register.
    /// </summary>
    [Flags]
    public enum Intel82077AADigitalOutputBits : byte
    {
        /// <summary>
        /// Drive number selected.
        /// </summary>
        [Description("Drive number selected")]
        DriveSelect = 0x03,

        /// <summary>
        /// Run.
        /// </summary>
        [Description("Run (0 = the controller is held in reset)")]
        ResetOff = 1 << 2,

        /// <summary>
        /// DMA and interrupt outputs on, in PC AT mode.
        /// </summary>
        [Description("DMA and interrupt outputs on, in PC AT mode")]
        DmaGate = 1 << 3,

        /// <summary>
        /// Motor of drive 0 on.
        /// </summary>
        [Description("Motor of drive 0 on")]
        Motor0 = 1 << 4,

        /// <summary>
        /// Motor of drive 1 on.
        /// </summary>
        [Description("Motor of drive 1 on")]
        Motor1 = 1 << 5,

        /// <summary>
        /// Motor of drive 2 on.
        /// </summary>
        [Description("Motor of drive 2 on")]
        Motor2 = 1 << 6,

        /// <summary>
        /// Motor of drive 3 on.
        /// </summary>
        [Description("Motor of drive 3 on")]
        Motor3 = 1 << 7,
    }

    /// <summary>
    /// Bits of the configuration control register.
    /// </summary>
    [Flags]
    public enum Intel82077AAConfigurationControlBits : byte
    {
        /// <summary>
        /// Data rate.
        /// </summary>
        [Description("Data rate: 0 = 500, 1 = 300, 2 = 250 kbit/s, 3 = 1 Mbit/s")]
        DataRate = 0x03,
    }

    /// <summary>
    /// Bits of the data rate select register.
    /// </summary>
    [Flags]
    public enum Intel82077AADataRateSelectBits : byte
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
        /// Must be written as 0.
        /// </summary>
        [Description("Must be written as 0")]
        Reserved = 1 << 5,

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
    public enum Intel82077AAConfigureBits : byte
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

    /// <summary>
    /// State inside the 82077AA that has no port to read it, for the register list of the tools.
    /// </summary>
    public enum Intel82077AAInternalRegister
    {
        /// <summary>
        /// Data rate select register, last value written.
        /// </summary>
        [Description("Data rate select register, last value written")]
        [ChipRegisterBits(typeof(Intel82077AADataRateSelectBits))]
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
        [ChipRegisterBits(typeof(Intel82077AAConfigureBits))]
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
}
