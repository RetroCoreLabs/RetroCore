//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.005.01 NORD-10 - NORD-50 Communication System, sections 2.1.3, 2.1.4 and 2.2.1.2 (PDF pages 9-15) and appendix A (page 22)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Control and status registers of the NORD-50 interface, as word registers from the device number.
    /// </summary>
    public enum NDBusNord50Register
    {
        /// <summary>
        /// Read NORD-50 status register, IOX 30.
        /// </summary>
        [Description("Read NORD-50 status register, IOX 30 (RSTN50)")]
        [ChipRegisterBits(typeof(NDBusNord50StatusBits), Access = RegisterAccess.ReadOnly)]
        ReadNord50Status = 0,

        /// <summary>
        /// Load NORD-50 modus register, IOX 31.
        /// </summary>
        [Description("Load NORD-50 modus register, IOX 31 (MOD50): stop conditions and actions for the next start")]
        [ChipRegisterBits(typeof(NDBusNord50ModusBits), Access = RegisterAccess.WriteOnly)]
        WriteModus = 1,

        /// <summary>
        /// Read interface status, IOX 32.
        /// </summary>
        [Description("Read interface status, IOX 32 (RIS50)")]
        [ChipRegisterBits(typeof(NDBusNord50InterfaceStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadInterfaceStatus = 2,

        /// <summary>
        /// Write interface control, IOX 33.
        /// </summary>
        [Description("Write interface control, IOX 33 (WIC50)")]
        [ChipRegisterBits(typeof(NDBusNord50InterfaceControlBits), Access = RegisterAccess.WriteOnly)]
        WriteInterfaceControl = 3,
    }

    /// <summary>
    /// NORD-50 status register STN50 (IOX 30).
    /// </summary>
    [Flags]
    public enum NDBusNord50StatusBits : ushort
    {
        /// <summary>
        /// Program stop, bit 0.
        /// </summary>
        [Description("Program stop, bit 0")]
        ProgramStop = 1 << 0,

        /// <summary>
        /// Address violation, bit 1.
        /// </summary>
        [Description("Address violation, bit 1")]
        AddressViolation = 1 << 1,

        /// <summary>
        /// Instruction hang-up, bit 2.
        /// </summary>
        [Description("Instruction hang-up, bit 2: more than 15 levels of indirect addressing or an execute of an execute")]
        InstructionHangUp = 1 << 2,

        /// <summary>
        /// Overflow, bit 3.
        /// </summary>
        [Description("Overflow, bit 3")]
        Overflow = 1 << 3,

        /// <summary>
        /// Underflow, bit 4.
        /// </summary>
        [Description("Underflow, bit 4")]
        Underflow = 1 << 4,

        /// <summary>
        /// Memory request, bit 5.
        /// </summary>
        [Description("Memory request, bit 5")]
        MemoryRequest = 1 << 5,

        /// <summary>
        /// Memory write/read, bit 6.
        /// </summary>
        [Description("Memory write/read, bit 6")]
        MemoryWriteRead = 1 << 6,

        /// <summary>
        /// Parity error, bit 7.
        /// </summary>
        [Description("Parity error, bit 7")]
        ParityError = 1 << 7,

        /// <summary>
        /// Memory hang-up, bit 8.
        /// </summary>
        [Description("Memory hang-up, bit 8: no answer from memory; master clear is needed before the next start")]
        MemoryHangUp = 1 << 8,
    }

    /// <summary>
    /// NORD-50 modus register (IOX 31).
    /// </summary>
    [Flags]
    public enum NDBusNord50ModusBits : ushort
    {
        /// <summary>
        /// Stop on overflow, bit 0.
        /// </summary>
        [Description("Stop on overflow, bit 0")]
        StopOnOverflow = 1 << 0,

        /// <summary>
        /// Stop on underflow, bit 1.
        /// </summary>
        [Description("Stop on underflow, bit 1")]
        StopOnUnderflow = 1 << 1,

        /// <summary>
        /// Stop on parity error, bit 2.
        /// </summary>
        [Description("Stop on parity error, bit 2")]
        StopOnParityError = 1 << 2,

        /// <summary>
        /// Stop on any reference between the break points BP and BQ, bit 4.
        /// </summary>
        [Description("Stop on any reference between the break points BP and BQ, bit 4")]
        StopOnAnyReference = 1 << 4,

        /// <summary>
        /// Stop when the program counter is between BP and BQ, bit 5.
        /// </summary>
        [Description("Stop when the program counter is between BP and BQ, bit 5")]
        StopOnProgramCounter = 1 << 5,

        /// <summary>
        /// Stop on a data reference between BP and BQ, bit 6.
        /// </summary>
        [Description("Stop on a data reference between BP and BQ, bit 6")]
        StopOnDataReference = 1 << 6,

        /// <summary>
        /// Stop on a data store between BP and BQ, bit 7.
        /// </summary>
        [Description("Stop on a data store between BP and BQ, bit 7")]
        StopOnDataStore = 1 << 7,

        /// <summary>
        /// Invert the limits for bits 4-7, bit 8.
        /// </summary>
        [Description("Invert the limits for bits 4-7, bit 8: stop outside BP and BQ")]
        InvertLimits = 1 << 8,

        /// <summary>
        /// Master clear, bit 9.
        /// </summary>
        [Description("Master clear, bit 9")]
        MasterClear = 1 << 9,

        /// <summary>
        /// Read memory cell, bit 12.
        /// </summary>
        [Description("Read memory cell, bit 12 (EXAMINE)")]
        ReadMemoryCell = 1 << 12,

        /// <summary>
        /// Write memory cell, bit 13.
        /// </summary>
        [Description("Write memory cell, bit 13 (DEPOSIT)")]
        WriteMemoryCell = 1 << 13,

        /// <summary>
        /// Data to and from the NORD-10, bit 14.
        /// </summary>
        [Description("Data to and from the NORD-10, bit 14 (simulated memory)")]
        DataFromNord10 = 1 << 14,

        /// <summary>
        /// Instructions from the NORD-10, bit 15.
        /// </summary>
        [Description("Instructions from the NORD-10, bit 15 (simulated memory)")]
        InstructionsFromNord10 = 1 << 15,
    }

    /// <summary>
    /// Interface status word (IOX 32).
    /// </summary>
    [Flags]
    public enum NDBusNord50InterfaceStatusBits : ushort
    {
        /// <summary>
        /// Interrupt is enabled, bit 0.
        /// </summary>
        [Description("Interrupt is enabled, bit 0: level 12 when the NORD-50 stops; cleared by a serviced IDENT")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// NORD-50 is stopped, bit 3.
        /// </summary>
        [Description("NORD-50 is stopped, bit 3")]
        Stopped = 1 << 3,
    }

    /// <summary>
    /// Interface control word (IOX 33).
    /// </summary>
    [Flags]
    public enum NDBusNord50InterfaceControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt when the NORD-50 is stopped, bit 0.
        /// </summary>
        [Description("Enable interrupt when the NORD-50 is stopped, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Start NORD-50, bit 2.
        /// </summary>
        [Description("Start NORD-50, bit 2")]
        Start = 1 << 2,

        /// <summary>
        /// Stop NORD-50, bit 4.
        /// </summary>
        [Description("Stop NORD-50, bit 4")]
        Stop = 1 << 4,
    }
}
