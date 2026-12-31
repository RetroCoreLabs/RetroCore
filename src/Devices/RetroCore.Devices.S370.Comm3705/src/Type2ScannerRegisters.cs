//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, 3704 and 3705 Communications Controllers Principles of Operation, GC30-3004-6, October 1979, appendix B: Type 2 Communication Scanner input p.B-6 and B-7, output p.B-8 to B-10; interface control word, chapter 7
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>
    /// The external registers of the type 2 scanner, by the number in the Input and Output instructions.
    /// </summary>
    public enum Type2ScannerRegister
    {
        /// <summary>
        /// X'40' ABAR.
        /// </summary>
        [Description("X'40' ABAR: the line the other registers work on; the read in level 2 frees the priority register")]
        [ChipRegisterBits(typeof(Type2InterfaceAddressBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterfaceAddress = 0x40,

        /// <summary>
        /// X'41'.
        /// </summary>
        [Description("X'41': address substitution")]
        [ChipRegisterBits(typeof(Type2SubstitutionBits), Access = RegisterAccess.WriteOnly)]
        SubstitutionControl = 0x41,

        /// <summary>
        /// X'42'.
        /// </summary>
        [Description("X'42': how many interfaces are scanned")]
        [ChipRegisterBits(typeof(Type2ScanLimitBits), Access = RegisterAccess.WriteOnly)]
        ScanLimit = 0x42,

        /// <summary>
        /// X'43'.
        /// </summary>
        [Description("X'43': check register (read, always 0 here) / Control (write)")]
        [ChipRegisterBits(typeof(Type2ScannerControlBits), Access = RegisterAccess.ReadWrite)]
        CheckOrControl = 0x43,

        /// <summary>
        /// X'44'.
        /// </summary>
        [Description("X'44': interface control word bits 0-15")]
        [ChipRegisterBits(typeof(Type2ControlWord0Bits), Access = RegisterAccess.ReadWrite)]
        ControlWord0 = 0x44,

        /// <summary>
        /// X'45'.
        /// </summary>
        [Description("X'45': interface control word bits 16-31")]
        [ChipRegisterBits(typeof(Type2ControlWord16Bits), Access = RegisterAccess.ReadWrite)]
        ControlWord16 = 0x45,

        /// <summary>
        /// X'46'.
        /// </summary>
        [Description("X'46': display register, the modem lines of the line that asked (read) / Serial data and NRZI (write)")]
        [ChipRegisterBits(typeof(Type2DisplayBits), Access = RegisterAccess.ReadWrite)]
        Display = 0x46,

        /// <summary>
        /// X'47'.
        /// </summary>
        [Description("X'47': interface control word bits 32-45")]
        [ChipRegisterBits(typeof(Type2ControlWord32Bits), Access = RegisterAccess.ReadWrite)]
        ControlWord32 = 0x47,
    }

    /// <summary>
    /// External register X'40'.
    /// </summary>
    [Flags]
    public enum Type2InterfaceAddressBits : ushort
    {
        /// <summary>
        /// The interface address.
        /// </summary>
        [Description("The interface address")]
        Address = 511 << 1,

        /// <summary>
        /// Always 1 when read.
        /// </summary>
        [Description("Always 1 when read")]
        AlwaysOne = 1 << 11,
    }

    /// <summary>
    /// External register X'41'.
    /// </summary>
    [Flags]
    public enum Type2SubstitutionBits : ushort
    {
        /// <summary>
        /// Substitution control bits.
        /// </summary>
        [Description("Substitution control bits")]
        Substitution = 15 << 2,
    }

    /// <summary>
    /// External register X'42'.
    /// </summary>
    [Flags]
    public enum Type2ScanLimitBits : ushort
    {
        /// <summary>
        /// Interfaces scanned.
        /// </summary>
        [Description("Interfaces scanned: 0 = 96, 1 = 8, 2 = 48, 3 = 16")]
        Limit = 3 << 0,
    }

    /// <summary>
    /// External register X'43' as written. As read these positions are check bits, and all are 0 here.
    /// </summary>
    [Flags]
    public enum Type2ScannerControlBits : ushort
    {
        /// <summary>
        /// The power-on reset latch, which holds the scanner in reset.
        /// </summary>
        [Description("The power-on reset latch, which holds the scanner in reset")]
        DisableInterrupts = 1 << 1,

        /// <summary>
        /// A level 1 request and all check latches, for diagnosis.
        /// </summary>
        [Description("A level 1 request and all check latches, for diagnosis")]
        DiagnosticLevel1 = 1 << 2,

        /// <summary>
        /// Line interface base 6 off.
        /// </summary>
        [Description("Line interface base 6 off")]
        DisableBase6 = 1 << 3,

        /// <summary>
        /// Line interface base 5 off.
        /// </summary>
        [Description("Line interface base 5 off")]
        DisableBase5 = 1 << 4,

        /// <summary>
        /// Line interface base 4 off.
        /// </summary>
        [Description("Line interface base 4 off")]
        DisableBase4 = 1 << 5,

        /// <summary>
        /// Line interface base 3 off.
        /// </summary>
        [Description("Line interface base 3 off")]
        DisableBase3 = 1 << 6,

        /// <summary>
        /// Line interface base 2 off.
        /// </summary>
        [Description("Line interface base 2 off")]
        DisableBase2 = 1 << 7,

        /// <summary>
        /// Line interface base 1 off.
        /// </summary>
        [Description("Line interface base 1 off")]
        DisableBase1 = 1 << 8,

        /// <summary>
        /// The display request bit of the selected line.
        /// </summary>
        [Description("The display request bit of the selected line")]
        DisplayRequest = 1 << 13,

        /// <summary>
        /// 1 = the other bits that are 1 are reset.
        /// </summary>
        [Description("1 = the other bits that are 1 are reset")]
        ResetFunction = 1 << 14,

        /// <summary>
        /// 1 = the other bits that are 1 are set.
        /// </summary>
        [Description("1 = the other bits that are 1 are set")]
        SetFunction = 1 << 15,
    }

    /// <summary>
    /// External register X'44'.
    /// </summary>
    [Flags]
    public enum Type2ControlWord0Bits : ushort
    {
        /// <summary>
        /// PDF.
        /// </summary>
        [Description("PDF: the character")]
        ParallelData = 255 << 0,

        /// <summary>
        /// SCF 7.
        /// </summary>
        [Description("SCF 7: pad flag, or zero insertion off for the next character")]
        PadFlag = 1 << 8,

        /// <summary>
        /// SCF 6.
        /// </summary>
        [Description("SCF 6: the program's own flag")]
        ProgramFlag = 1 << 9,

        /// <summary>
        /// SCF 5.
        /// </summary>
        [Description("SCF 5: SDLC flag seen, or zero insertion off for this character")]
        FlagDetected = 1 << 10,

        /// <summary>
        /// SCF 4.
        /// </summary>
        [Description("SCF 4: received line signal detector")]
        CarrierDetect = 1 << 11,

        /// <summary>
        /// SCF 3.
        /// </summary>
        [Description("SCF 3: modem check")]
        ModemCheck = 1 << 12,

        /// <summary>
        /// SCF 2.
        /// </summary>
        [Description("SCF 2: character overrun or underrun")]
        Overrun = 1 << 13,

        /// <summary>
        /// SCF 1.
        /// </summary>
        [Description("SCF 1: service request")]
        ServiceRequest = 1 << 14,

        /// <summary>
        /// SCF 0.
        /// </summary>
        [Description("SCF 0: stop bit check, receive break or SDLC abort")]
        Abort = 1 << 15,
    }

    /// <summary>
    /// External register X'45' as read. A write takes only the byte with LCD and PCF, from bits 7-4 and 3-0.
    /// </summary>
    [Flags]
    public enum Type2ControlWord16Bits : ushort
    {
        /// <summary>
        /// SDF 0-7.
        /// </summary>
        [Description("SDF 0-7: the character being sent or received")]
        SerialDataHigh = 255 << 0,

        /// <summary>
        /// PCF.
        /// </summary>
        [Description("PCF: the state of the line, 0 = no operation, 7 = receive, 9 = transmit data")]
        PrimaryControl = 15 << 8,

        /// <summary>
        /// LCD.
        /// </summary>
        [Description("LCD: the kind of line and character length")]
        LineControl = 15 << 12,
    }

    /// <summary>
    /// External register X'46' as read.
    /// </summary>
    [Flags]
    public enum Type2DisplayBits : ushort
    {
        /// <summary>
        /// The line asks for bit service.
        /// </summary>
        [Description("The line asks for bit service")]
        BitService = 1 << 9,

        /// <summary>
        /// The line is in diagnostic wrap.
        /// </summary>
        [Description("The line is in diagnostic wrap; never set here")]
        DiagnosticWrap = 1 << 10,

        /// <summary>
        /// The received bit, 1 = mark.
        /// </summary>
        [Description("The received bit, 1 = mark")]
        ReceivedBit = 1 << 11,

        /// <summary>
        /// Received line signal detector from the modem.
        /// </summary>
        [Description("Received line signal detector from the modem")]
        CarrierDetect = 1 << 12,

        /// <summary>
        /// Data set ready from the modem.
        /// </summary>
        [Description("Data set ready from the modem")]
        DataSetReady = 1 << 13,

        /// <summary>
        /// Ring indicator from the modem.
        /// </summary>
        [Description("Ring indicator from the modem")]
        RingIndicator = 1 << 14,

        /// <summary>
        /// Clear to send from the modem.
        /// </summary>
        [Description("Clear to send from the modem")]
        ClearToSend = 1 << 15,
    }

    /// <summary>
    /// External register X'47' as read. A write has the fields in other places.
    /// </summary>
    [Flags]
    public enum Type2ControlWord32Bits : ushort
    {
        /// <summary>
        /// NRZI coding.
        /// </summary>
        [Description("NRZI coding (SDLC)")]
        Nrzi = 1 << 3,

        /// <summary>
        /// Interrupt priority, 3 is the highest.
        /// </summary>
        [Description("Interrupt priority, 3 is the highest")]
        Priority = 3 << 4,

        /// <summary>
        /// A level 2 interrupt waits.
        /// </summary>
        [Description("A level 2 interrupt waits")]
        Level2Pending = 1 << 6,

        /// <summary>
        /// Reserved, kept as the program set them.
        /// </summary>
        [Description("Reserved, kept as the program set them")]
        Reserved = 3 << 7,

        /// <summary>
        /// The display request bit.
        /// </summary>
        [Description("The display request bit")]
        DisplayRequest = 1 << 9,

        /// <summary>
        /// The last line state.
        /// </summary>
        [Description("The last line state (SDLC)")]
        LastLineState = 1 << 10,

        /// <summary>
        /// Ones in a row.
        /// </summary>
        [Description("Ones in a row (SDLC)")]
        OnesCounter = 7 << 11,

        /// <summary>
        /// SDF 8 and 9.
        /// </summary>
        [Description("SDF 8 and 9")]
        SerialDataLow = 3 << 14,
    }
}
