//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   801-3137-10 SPARCclassic Engine OEM Technical Manual, Part Three, NCR89C105 Chip Specification,
//   Figure 6-6 (page 6-35) and Figures 6-19 to 6-23 (pages 6-45 to 6-48)
//   950-1373-01 Sun-4M System Architecture, Rev 50, July 1991, section 5.4.1 (diagnostic LEDs)
//   No document found for the power-down register (APC)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// The system status and system control register.
    /// </summary>
    public enum SlavioSystemControlRegister
    {
        /// <summary>
        /// Software reset of the whole system, and what caused the last reset.
        /// </summary>
        [Description("Software reset of the whole system, and what caused the last reset")]
        [ChipRegisterBits(typeof(SlavioSystemControlBits), Access = RegisterAccess.ReadHasSideEffects)]
        SystemControl = 0x0,
    }

    /// <summary>
    /// Bits of the system status and system control register.
    /// </summary>
    [Flags]
    public enum SlavioSystemControlBits : uint
    {
        /// <summary>
        /// Write 1 to reset the system; always reads 0.
        /// </summary>
        [Description("Write 1 to reset the system; always reads 0")]
        SoftwareReset = 1u << 0,

        /// <summary>
        /// The last reset was a software reset.
        /// </summary>
        [Description("The last reset was a software reset")]
        ResetStatus = 1u << 1,

        /// <summary>
        /// The last reset came from a processor in error mode; not built, reads 0.
        /// </summary>
        [Description("The last reset came from a processor in error mode; not built, reads 0")]
        WatchdogReset = 1u << 2,
    }

    /// <summary>
    /// Region "Auxiliary 1".
    /// </summary>
    public enum SlavioAuxiliary1Register
    {
        /// <summary>
        /// System LED, floppy and Ethernet helper lines.
        /// </summary>
        [Description("System LED, floppy and Ethernet helper lines")]
        [ChipRegisterBits(typeof(SlavioAuxiliary1Bits), Access = RegisterAccess.ReadWrite)]
        Auxiliary1 = 0x0,
    }

    /// <summary>
    /// Bits of auxiliary register 1.
    /// </summary>
    [Flags]
    public enum SlavioAuxiliary1Bits : byte
    {
        /// <summary>
        /// System LED on.
        /// </summary>
        [Description("System LED on")]
        Led = 1 << 0,

        /// <summary>
        /// Write 1 to send a terminal count to the floppy controller; always reads 0.
        /// </summary>
        [Description("Write 1 to send a terminal count to the floppy controller; always reads 0")]
        FloppyTerminalCount = 1 << 1,

        /// <summary>
        /// Drives the monitor/mouse select pin.
        /// </summary>
        [Description("Drives the monitor/mouse select pin")]
        MonitorMouseSelect = 1 << 2,

        /// <summary>
        /// Drives the Ethernet link test pin.
        /// </summary>
        [Description("Drives the Ethernet link test pin")]
        LinkTestEnable = 1 << 3,

        /// <summary>
        /// The diskette in the drive is high density (read only).
        /// </summary>
        [Description("The diskette in the drive is high density (read only)")]
        FloppyHighDensity = 1 << 5,
    }

    /// <summary>
    /// Region "Auxiliary 2".
    /// </summary>
    public enum SlavioAuxiliary2Register
    {
        /// <summary>
        /// Power off and power failure.
        /// </summary>
        [Description("Power off and power failure")]
        [ChipRegisterBits(typeof(SlavioAuxiliary2Bits), Access = RegisterAccess.ReadWrite)]
        Auxiliary2 = 0x0,
    }

    /// <summary>
    /// Bits of auxiliary register 2.
    /// </summary>
    [Flags]
    public enum SlavioAuxiliary2Bits : byte
    {
        /// <summary>
        /// Write 1 to switch the power supply off.
        /// </summary>
        [Description("Write 1 to switch the power supply off")]
        PowerOff = 1 << 0,

        /// <summary>
        /// Write 1 to clear the power failure interrupt.
        /// </summary>
        [Description("Write 1 to clear the power failure interrupt")]
        ClearPowerFail = 1 << 1,

        /// <summary>
        /// The power supply reports a failure (read only).
        /// </summary>
        [Description("The power supply reports a failure (read only)")]
        PowerFail = 1 << 5,
    }

    /// <summary>
    /// Region "Configuration".
    /// </summary>
    public enum SlavioConfigurationRegister
    {
        /// <summary>
        /// Options of the chip itself.
        /// </summary>
        [Description("Options of the chip itself")]
        [ChipRegisterBits(typeof(SlavioConfigurationBits), Access = RegisterAccess.ReadWrite)]
        Configuration = 0x0,
    }

    /// <summary>
    /// Bits of the 89C105 configuration register.
    /// </summary>
    [Flags]
    public enum SlavioConfigurationBits : byte
    {
        /// <summary>
        /// 1 = pins and interrupts for a SuperSPARC, 0 = for a microSPARC.
        /// </summary>
        [Description("1 = pins and interrupts for a SuperSPARC, 0 = for a microSPARC")]
        SuperSparcMode = 1 << 0,

        /// <summary>
        /// Shared pin: 1 = interrupt from the bridge, 0 = modem ring.
        /// </summary>
        [Description("Shared pin: 1 = interrupt from the bridge, 0 = modem ring")]
        ModemRingSelect = 1 << 1,

        /// <summary>
        /// Floppy density pin: 1 = density from the controller, 0 = its second motor line.
        /// </summary>
        [Description("Floppy density pin: 1 = density from the controller, 0 = its second motor line")]
        DensitySelectSource = 1 << 2,

        /// <summary>
        /// A power failure gives an interrupt.
        /// </summary>
        [Description("A power failure gives an interrupt")]
        PowerFailEnable = 1 << 3,

        /// <summary>
        /// A modem ring gives an interrupt.
        /// </summary>
        [Description("A modem ring gives an interrupt")]
        ModemInterruptEnable = 1 << 4,
    }

    /// <summary>
    /// Region "Diagnostic message".
    /// </summary>
    public enum SlavioDiagnosticRegister
    {
        /// <summary>
        /// Free byte for test programs.
        /// </summary>
        [Description("Free byte for test programs")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DiagnosticMessage = 0x0,
    }

    /// <summary>
    /// Region "Modem".
    /// </summary>
    public enum SlavioModemRegister
    {
        /// <summary>
        /// Ring signal from a modem.
        /// </summary>
        [Description("Ring signal from a modem")]
        [ChipRegisterBits(typeof(SlavioModemBits), Access = RegisterAccess.ReadWrite)]
        Modem = 0x0,
    }

    /// <summary>
    /// Bits of the modem register.
    /// </summary>
    [Flags]
    public enum SlavioModemBits : byte
    {
        /// <summary>
        /// A ring interrupt is waiting; write 0 to clear it.
        /// </summary>
        [Description("A ring interrupt is waiting; write 0 to clear it")]
        RingInterrupt = 1 << 0,

        /// <summary>
        /// Edge that interrupts: 1 = rising, 0 = falling.
        /// </summary>
        [Description("Edge that interrupts: 1 = rising, 0 = falling")]
        RingEdge = 1 << 1,

        /// <summary>
        /// Present level of the ring pin (read only).
        /// </summary>
        [Description("Present level of the ring pin (read only)")]
        RingPin = 1 << 2,
    }

    /// <summary>
    /// Region "Power down (APC)".
    /// </summary>
    public enum SlavioPowerDownRegister
    {
        /// <summary>
        /// Value written by the operating system when it idles; it is only stored.
        /// </summary>
        [Description("Value written by the operating system when it idles; it is only stored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PowerDown = 0x0,
    }

    /// <summary>
    /// Region "Diagnostic LEDs"; this map is 2 bytes wide, big-endian.
    /// </summary>
    public enum SlavioLedRegister
    {
        /// <summary>
        /// Pattern on the diagnostic LEDs of the board; a 0 bit lights its LED.
        /// </summary>
        [Description("Pattern on the diagnostic LEDs of the board; a 0 bit lights its LED")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DiagnosticLeds = 0x0,
    }
}
