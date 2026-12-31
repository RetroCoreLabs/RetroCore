//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NDInsight, SINTRAN/Devices/SCSI/nd-scsi-3201.md: ND-100 Side Register Map, RSTAU and WCONT bit tables; the register names and numbers are also in the SINTRAN driver source IP-P2-SCSI-DRIV
//   NCR 5385E SCSI Protocol Controller data sheet, May 1985: sec 4 to 4.9 (pages 9 to 18)
//   NCR 5385E/5386 SCSI Protocol Controller user's guide, May 1985: appendix A and B (register and command summary, page 33 for the bits of the 5386)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the SCSI controller.
    /// </summary>
    public enum NDBusScsiRegister
    {
        /// <summary>
        /// Read memory address bits 0 to 15.
        /// </summary>
        [Description("IOX base+0: RLMAR, read memory address bits 0 to 15; in test mode the read also counts the address up")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadMemoryAddressLow = 0x00,

        /// <summary>
        /// Write memory address bits 0 to 15.
        /// </summary>
        [Description("IOX base+1: WLMAR, write memory address bits 0 to 15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteMemoryAddressLow = 0x01,

        /// <summary>
        /// Read data register.
        /// </summary>
        [Description("IOX base+2: REDAT, read data register; used in IOX mode, not with DMA")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadData = 0x02,

        /// <summary>
        /// Write data register.
        /// </summary>
        [Description("IOX base+3: WRDAT, write data register; used in IOX mode, not with DMA")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteData = 0x03,

        /// <summary>
        /// Read status.
        /// </summary>
        [Description("IOX base+4: RSTAU, read status")]
        [ChipRegisterBits(typeof(NDBusScsiStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 0x04,

        /// <summary>
        /// Write control word.
        /// </summary>
        [Description("IOX base+5: WCONT, write control word")]
        [ChipRegisterBits(typeof(NDBusScsiControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 0x05,

        /// <summary>
        /// Read memory address bits 16 to 23.
        /// </summary>
        [Description("IOX base+6: RHMAR, read memory address bits 16 to 23")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadMemoryAddressHigh = 0x06,

        /// <summary>
        /// Write memory address bits 16 to 23.
        /// </summary>
        [Description("IOX base+7: WHMAR, write memory address bits 16 to 23")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteMemoryAddressHigh = 0x07,

        /// <summary>
        /// Read external word count bits 16 to 23.
        /// </summary>
        [Description("IOX base+10: read external word count bits 16 to 23; card 3204 only")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadExternalWordCountHigh = 0x08,

        /// <summary>
        /// Read external word count bits 0 to 15.
        /// </summary>
        [Description("IOX base+12: read external word count bits 0 to 15; card 3204 only")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadExternalWordCountLow = 0x0A,

        /// <summary>
        /// Read NCR data register.
        /// </summary>
        [Description("IOX base+40: RNDAT, read NCR data register; the read takes the byte and lets the transfer go on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadNcrData = 0x20,

        /// <summary>
        /// Write NCR data register.
        /// </summary>
        [Description("IOX base+41: WNDAT, write NCR data register")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteNcrData = 0x21,

        /// <summary>
        /// Read NCR command register.
        /// </summary>
        [Description("IOX base+42: RNCOM, read NCR command register")]
        [ChipRegisterBits(typeof(NDBusScsiNcrCommandBits), Access = RegisterAccess.ReadOnly)]
        ReadNcrCommand = 0x22,

        /// <summary>
        /// Write NCR command register.
        /// </summary>
        [Description("IOX base+43: WNCOM, write NCR command register; the chip carries the command out at once")]
        [ChipRegisterBits(typeof(NDBusScsiNcrCommandBits), Access = RegisterAccess.WriteOnly)]
        WriteNcrCommand = 0x23,

        /// <summary>
        /// Read NCR control register.
        /// </summary>
        [Description("IOX base+44: RNCNT, read NCR control register")]
        [ChipRegisterBits(typeof(NDBusScsiNcrControlBits), Access = RegisterAccess.ReadOnly)]
        ReadNcrControl = 0x24,

        /// <summary>
        /// Write NCR control register.
        /// </summary>
        [Description("IOX base+45: WNCNT, write NCR control register")]
        [ChipRegisterBits(typeof(NDBusScsiNcrControlBits), Access = RegisterAccess.WriteOnly)]
        WriteNcrControl = 0x25,

        /// <summary>
        /// Read destination ID.
        /// </summary>
        [Description("IOX base+46: RDESI, read destination ID")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadDestinationId = 0x26,

        /// <summary>
        /// Write destination ID.
        /// </summary>
        [Description("IOX base+47: WDESI, write destination ID; bits 0 to 2")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteDestinationId = 0x27,

        /// <summary>
        /// Read auxiliary status.
        /// </summary>
        [Description("IOX base+50: RAUXS, read auxiliary status")]
        [ChipRegisterBits(typeof(NDBusScsiNcrAuxiliaryStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadAuxiliaryStatus = 0x28,

        /// <summary>
        /// Write auxiliary status.
        /// </summary>
        [Description("IOX base+51: WAUXS, write auxiliary status; the chip's register can only be read")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteAuxiliaryStatus = 0x29,

        /// <summary>
        /// Read own ID number.
        /// </summary>
        [Description("IOX base+52: ROIDN, read own ID number")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadOwnId = 0x2A,

        /// <summary>
        /// Write own ID number.
        /// </summary>
        [Description("IOX base+53: WOIDN, write own ID number")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteOwnId = 0x2B,

        /// <summary>
        /// Read interrupt register.
        /// </summary>
        [Description("IOX base+54: RITRG, read interrupt register; the read clears it and takes the interrupt away")]
        [ChipRegisterBits(typeof(NDBusScsiNcrInterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        ReadInterruptRegister = 0x2C,

        /// <summary>
        /// Read source ID.
        /// </summary>
        [Description("IOX base+56: RSOUI, read source ID")]
        [ChipRegisterBits(typeof(NDBusScsiNcrSourceIdBits), Access = RegisterAccess.ReadOnly)]
        ReadSourceId = 0x2E,

        /// <summary>
        /// Read diagnostic status.
        /// </summary>
        [Description("IOX base+62: RDIST, read diagnostic status")]
        [ChipRegisterBits(typeof(NDBusScsiNcrDiagnosticBits), Access = RegisterAccess.ReadOnly)]
        ReadDiagnosticStatus = 0x32,

        /// <summary>
        /// Read transfer counter, most significant byte.
        /// </summary>
        [Description("IOX base+70: RTCM, read transfer counter, most significant byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadTransferCounterHigh = 0x38,

        /// <summary>
        /// Write transfer counter, most significant byte.
        /// </summary>
        [Description("IOX base+71: WTCM, write transfer counter, most significant byte")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteTransferCounterHigh = 0x39,

        /// <summary>
        /// Read transfer counter, middle byte.
        /// </summary>
        [Description("IOX base+72: RTC2, read transfer counter, middle byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadTransferCounterMiddle = 0x3A,

        /// <summary>
        /// Write transfer counter, middle byte.
        /// </summary>
        [Description("IOX base+73: WTC2, write transfer counter, middle byte")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteTransferCounterMiddle = 0x3B,

        /// <summary>
        /// Read transfer counter, least significant byte.
        /// </summary>
        [Description("IOX base+74: RTCL, read transfer counter, least significant byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadTransferCounterLow = 0x3C,

        /// <summary>
        /// Write transfer counter, least significant byte.
        /// </summary>
        [Description("IOX base+75: WTCL, write transfer counter, least significant byte")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteTransferCounterLow = 0x3D,
    }

    /// <summary>
    /// Status word RSTAU of the SCSI controller.
    /// </summary>
    [Flags]
    public enum NDBusScsiStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled, from bit 0 of the control word.
        /// </summary>
        [Description("Bit 0: interrupt enabled, from bit 0 of the control word")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// Busy, the controller is active.
        /// </summary>
        [Description("Bit 2: busy, the controller is active")]
        Busy = 1 << 2,

        /// <summary>
        /// Ready for transfer.
        /// </summary>
        [Description("Bit 3: ready for transfer")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// OR of the errors, only bit 11.
        /// </summary>
        [Description("Bit 4: OR of the errors, only bit 11")]
        ErrorSummary = 1 << 4,

        /// <summary>
        /// Reset on the SCSI bus.
        /// </summary>
        [Description("Bit 5: reset on the SCSI bus; gives interrupt when enabled")]
        ScsiBusReset = 1 << 5,

        /// <summary>
        /// NCR 5386 disabled.
        /// </summary>
        [Description("Bit 6: NCR 5386 disabled")]
        NcrDisabled = 1 << 6,

        /// <summary>
        /// Single ended SCSI driver selected.
        /// </summary>
        [Description("Bit 7: single ended SCSI driver selected")]
        SingleEndedDriver = 1 << 7,

        /// <summary>
        /// Data request from the NCR 5386.
        /// </summary>
        [Description("Bit 8: data request from the NCR 5386")]
        NcrDataRequest = 1 << 8,

        /// <summary>
        /// Interrupt from the NCR 5386.
        /// </summary>
        [Description("Bit 9: interrupt from the NCR 5386; gives interrupt when enabled")]
        NcrInterrupt = 1 << 9,

        /// <summary>
        /// Data acknowledge to the NCR 5386.
        /// </summary>
        [Description("Bit 10: data acknowledge to the NCR 5386")]
        NcrDataAcknowledge = 1 << 10,

        /// <summary>
        /// ND-100 bus DMA error.
        /// </summary>
        [Description("Bit 11: BERROR, ND-100 bus DMA error")]
        BusError = 1 << 11,

        /// <summary>
        /// BSY from the SCSI bus.
        /// </summary>
        [Description("Bit 12: BSY from the SCSI bus")]
        ScsiBusy = 1 << 12,

        /// <summary>
        /// REQ from the SCSI bus.
        /// </summary>
        [Description("Bit 13: REQ from the SCSI bus")]
        ScsiRequest = 1 << 13,

        /// <summary>
        /// ACK from the SCSI bus.
        /// </summary>
        [Description("Bit 14: ACK from the SCSI bus")]
        ScsiAcknowledge = 1 << 14,

        /// <summary>
        /// Differential SCSI receivers selected.
        /// </summary>
        [Description("Bit 15: differential SCSI receivers selected")]
        DifferentialReceivers = 1 << 15,
    }

    /// <summary>
    /// Control word WCONT of the SCSI controller.
    /// </summary>
    [Flags]
    public enum NDBusScsiControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt.
        /// </summary>
        [Description("Bit 0: enable interrupt")]
        EnableInterrupt = 1 << 0,

        /// <summary>
        /// Activate.
        /// </summary>
        [Description("Bit 2: activate")]
        Activate = 1 << 2,

        /// <summary>
        /// Test.
        /// </summary>
        [Description("Bit 3: test")]
        TestMode = 1 << 3,

        /// <summary>
        /// Clear device.
        /// </summary>
        [Description("Bit 4: clear device")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// ND-100 DMA enable.
        /// </summary>
        [Description("Bit 5: ND-100 DMA enable")]
        DmaEnable = 1 << 5,

        /// <summary>
        /// Write ND-100 memory.
        /// </summary>
        [Description("Bit 6: write ND-100 memory")]
        WriteNd100Memory = 1 << 6,

        /// <summary>
        /// Reset the SCSI bus.
        /// </summary>
        [Description("Bit 10: reset the SCSI bus")]
        ResetScsiBus = 1 << 10,
    }

    /// <summary>
    /// NCR 5386 command register.
    /// </summary>
    [Flags]
    public enum NDBusScsiNcrCommandBits : ushort
    {
        /// <summary>
        /// Command code.
        /// </summary>
        [Description("Bits 0 to 4: command code")]
        CommandCode = 31 << 0,

        /// <summary>
        /// Single byte transfer.
        /// </summary>
        [Description("Bit 6: single byte transfer")]
        SingleByteTransfer = 1 << 6,

        /// <summary>
        /// DMA mode.
        /// </summary>
        [Description("Bit 7: DMA mode")]
        DmaMode = 1 << 7,
    }

    /// <summary>
    /// NCR 5386 control register.
    /// </summary>
    [Flags]
    public enum NDBusScsiNcrControlBits : ushort
    {
        /// <summary>
        /// Select enable.
        /// </summary>
        [Description("Bit 0: select enable")]
        SelectEnable = 1 << 0,

        /// <summary>
        /// Reselect enable.
        /// </summary>
        [Description("Bit 1: reselect enable")]
        ReselectEnable = 1 << 1,

        /// <summary>
        /// Parity enable.
        /// </summary>
        [Description("Bit 2: parity enable")]
        ParityEnable = 1 << 2,

        /// <summary>
        /// Phase valid on REQ.
        /// </summary>
        [Description("Bit 3: phase valid on REQ; reserved on the 5385E")]
        PhaseValidOnRequest = 1 << 3,

        /// <summary>
        /// Reserved for synchronized operation.
        /// </summary>
        [Description("Bit 4: reserved for synchronized operation")]
        SynchronizedOperation = 1 << 4,
    }

    /// <summary>
    /// NCR 5386 auxiliary status register.
    /// </summary>
    [Flags]
    public enum NDBusScsiNcrAuxiliaryStatusBits : ushort
    {
        /// <summary>
        /// Data register II full.
        /// </summary>
        [Description("Bit 0: data register II full; not used on the 5385E")]
        DataRegister2Full = 1 << 0,

        /// <summary>
        /// Transfer counter zero.
        /// </summary>
        [Description("Bit 1: transfer counter zero")]
        TransferCounterZero = 1 << 1,

        /// <summary>
        /// Paused.
        /// </summary>
        [Description("Bit 2: paused")]
        Paused = 1 << 2,

        /// <summary>
        /// I/O line of the SCSI bus.
        /// </summary>
        [Description("Bit 3: I/O line of the SCSI bus; 1 is input")]
        InputOutput = 1 << 3,

        /// <summary>
        /// C/D line of the SCSI bus.
        /// </summary>
        [Description("Bit 4: C/D line of the SCSI bus; 1 is command")]
        CommandData = 1 << 4,

        /// <summary>
        /// MSG line of the SCSI bus.
        /// </summary>
        [Description("Bit 5: MSG line of the SCSI bus")]
        Message = 1 << 5,

        /// <summary>
        /// Parity error.
        /// </summary>
        [Description("Bit 6: parity error")]
        ParityError = 1 << 6,

        /// <summary>
        /// Data register full.
        /// </summary>
        [Description("Bit 7: data register full")]
        DataRegisterFull = 1 << 7,
    }

    /// <summary>
    /// NCR 5386 interrupt register.
    /// </summary>
    [Flags]
    public enum NDBusScsiNcrInterruptBits : ushort
    {
        /// <summary>
        /// Function complete.
        /// </summary>
        [Description("Bit 0: function complete")]
        FunctionComplete = 1 << 0,

        /// <summary>
        /// Bus service.
        /// </summary>
        [Description("Bit 1: bus service")]
        BusService = 1 << 1,

        /// <summary>
        /// Disconnected.
        /// </summary>
        [Description("Bit 2: disconnected")]
        Disconnected = 1 << 2,

        /// <summary>
        /// Selected.
        /// </summary>
        [Description("Bit 3: selected")]
        Selected = 1 << 3,

        /// <summary>
        /// Reselected.
        /// </summary>
        [Description("Bit 4: reselected")]
        Reselected = 1 << 4,

        /// <summary>
        /// Reserved for testability.
        /// </summary>
        [Description("Bit 5: reserved for testability")]
        Testability = 1 << 5,

        /// <summary>
        /// Invalid command.
        /// </summary>
        [Description("Bit 6: invalid command")]
        InvalidCommand = 1 << 6,
    }

    /// <summary>
    /// NCR 5386 source ID register.
    /// </summary>
    [Flags]
    public enum NDBusScsiNcrSourceIdBits : ushort
    {
        /// <summary>
        /// The ID of the last device that selected or reselected the chip.
        /// </summary>
        [Description("Bits 0 to 2: the ID of the last device that selected or reselected the chip")]
        SourceId = 7 << 0,

        /// <summary>
        /// ID valid.
        /// </summary>
        [Description("Bit 7: ID valid")]
        IdValid = 1 << 7,
    }

    /// <summary>
    /// NCR 5386 diagnostic status register.
    /// </summary>
    [Flags]
    public enum NDBusScsiNcrDiagnosticBits : ushort
    {
        /// <summary>
        /// Self-diagnostic status.
        /// </summary>
        [Description("Bits 0 to 2: self-diagnostic status; 0 is successful completion")]
        SelfDiagnosticStatus = 7 << 0,

        /// <summary>
        /// Status of the last diagnostic command.
        /// </summary>
        [Description("Bits 3 to 6: status of the last diagnostic command")]
        DiagnosticCommandStatus = 15 << 3,

        /// <summary>
        /// Self-diagnostic complete.
        /// </summary>
        [Description("Bit 7: self-diagnostic complete")]
        SelfDiagnosticComplete = 1 << 7,
    }
}
