//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   National Semiconductor PC16550D UART with FIFOs, data sheet: the register summary (Table II).
//
// The register map the chip browser (chip.ports, chip.read, chip.dump) shows for an NS16550.
// Offsets 0 and 1 hold two registers each, chosen by LCR bit 7 (DLAB); the chip browser shows
// whichever the current LCR selects, as a read would.
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// NS16550 register offsets with registers one byte apart (register shift 0).
    /// </summary>
    public enum Ns16550Register
    {
        /// <summary>
        /// Receive buffer, transmit holding, or divisor latch low.
        /// </summary>
        [Description("RBR (read) / THR (write); DLL when LCR bit 7 is set. Reading RBR takes a byte from the FIFO")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>
        /// Interrupt enable, or divisor latch high.
        /// </summary>
        [Description("IER; DLM when LCR bit 7 is set")]
        [ChipRegisterBits(typeof(Ns16550IerBits), Access = RegisterAccess.ReadWrite)]
        InterruptEnable = 1,

        /// <summary>
        /// Interrupt identification (read) or FIFO control (write).
        /// </summary>
        [Description("IIR (read): the highest pending interrupt, bit 0 = none, bits 7:6 = FIFOs on; reading it clears a THR-empty interrupt. FCR (write)")]
        [ChipRegisterBits(typeof(Ns16550IirBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterruptId = 2,

        /// <summary>
        /// Line control.
        /// </summary>
        [Description("LCR: word length, stop bits, parity, break, DLAB")]
        [ChipRegisterBits(typeof(Ns16550LcrBits), Access = RegisterAccess.ReadWrite)]
        LineControl = 3,

        /// <summary>
        /// Modem control.
        /// </summary>
        [Description("MCR: DTR, RTS, OUT1, OUT2 (interrupt enable on PCs), loopback")]
        [ChipRegisterBits(typeof(Ns16550McrBits), Access = RegisterAccess.ReadWrite)]
        ModemControl = 4,

        /// <summary>
        /// Line status.
        /// </summary>
        [Description("LSR: data ready, errors, THR empty; reading it clears the error bits")]
        [ChipRegisterBits(typeof(Ns16550LsrBits), Access = RegisterAccess.ReadHasSideEffects)]
        LineStatus = 5,

        /// <summary>
        /// Modem status.
        /// </summary>
        [Description("MSR: CTS, DSR, RI, DCD and their change bits; reading it clears the change bits")]
        [ChipRegisterBits(typeof(Ns16550MsrBits), Access = RegisterAccess.ReadHasSideEffects)]
        ModemStatus = 6,

        /// <summary>
        /// Scratch.
        /// </summary>
        [Description("SCR: scratch byte, no effect on the chip")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Scratch = 7,
    }

    /// <summary>
    /// IER bits.
    /// </summary>
    [Flags]
    public enum Ns16550IerBits : byte
    {
        /// <summary>
        /// Received data available interrupt.
        /// </summary>
        [Description("Received data available (and character timeout) interrupt")]
        ReceiveData = 1 << 0,

        /// <summary>
        /// Transmit holding register empty interrupt.
        /// </summary>
        [Description("THR empty interrupt")]
        ThrEmpty = 1 << 1,

        /// <summary>
        /// Receiver line status interrupt.
        /// </summary>
        [Description("Receiver line status interrupt")]
        LineStatus = 1 << 2,

        /// <summary>
        /// Modem status interrupt.
        /// </summary>
        [Description("Modem status interrupt")]
        ModemStatus = 1 << 3,
    }

    /// <summary>
    /// LCR bits.
    /// </summary>
    [Flags]
    public enum Ns16550LcrBits : byte
    {
        /// <summary>
        /// Word length, low bit.
        /// </summary>
        [Description("Word length bit 0 (bits 1:0: 00 = 5 bits ... 11 = 8 bits)")]
        WordLength0 = 1 << 0,

        /// <summary>
        /// Word length, high bit.
        /// </summary>
        [Description("Word length bit 1")]
        WordLength1 = 1 << 1,

        /// <summary>
        /// Stop bits.
        /// </summary>
        [Description("Stop bits: 0 = 1, 1 = 2 (1.5 with 5-bit words)")]
        StopBits = 1 << 2,

        /// <summary>
        /// Parity enable.
        /// </summary>
        [Description("Parity enable")]
        ParityEnable = 1 << 3,

        /// <summary>
        /// Even parity.
        /// </summary>
        [Description("Even parity select")]
        EvenParity = 1 << 4,

        /// <summary>
        /// Stick parity.
        /// </summary>
        [Description("Stick parity")]
        StickParity = 1 << 5,

        /// <summary>
        /// Break.
        /// </summary>
        [Description("Set break")]
        Break = 1 << 6,

        /// <summary>
        /// Divisor latch access.
        /// </summary>
        [Description("DLAB: offsets 0 and 1 are the divisor latch")]
        Dlab = 1 << 7,
    }

    /// <summary>
    /// MCR bits.
    /// </summary>
    [Flags]
    public enum Ns16550McrBits : byte
    {
        /// <summary>
        /// Data terminal ready.
        /// </summary>
        [Description("Data terminal ready output (DTR)")]
        Dtr = 1 << 0,

        /// <summary>
        /// Request to send.
        /// </summary>
        [Description("Request to send output (RTS)")]
        Rts = 1 << 1,

        /// <summary>
        /// Output 1.
        /// </summary>
        [Description("Output 1 (OUT1)")]
        Out1 = 1 << 2,

        /// <summary>
        /// Output 2.
        /// </summary>
        [Description("OUT2 (gates the interrupt line on PC boards)")]
        Out2 = 1 << 3,

        /// <summary>
        /// Loopback.
        /// </summary>
        [Description("Loopback: transmit tied back to receive, modem lines to MCR")]
        Loop = 1 << 4,
    }

    /// <summary>
    /// LSR bits.
    /// </summary>
    [Flags]
    public enum Ns16550LsrBits : byte
    {
        /// <summary>
        /// Data ready.
        /// </summary>
        [Description("Data ready: a received byte waits")]
        DataReady = 1 << 0,

        /// <summary>
        /// Overrun error.
        /// </summary>
        [Description("Overrun error")]
        Overrun = 1 << 1,

        /// <summary>
        /// Parity error.
        /// </summary>
        [Description("Parity error")]
        Parity = 1 << 2,

        /// <summary>
        /// Framing error.
        /// </summary>
        [Description("Framing error")]
        Framing = 1 << 3,

        /// <summary>
        /// Break received.
        /// </summary>
        [Description("Break received")]
        Break = 1 << 4,

        /// <summary>
        /// Transmit holding register empty.
        /// </summary>
        [Description("Transmit holding register (THR) empty")]
        ThrEmpty = 1 << 5,

        /// <summary>
        /// Transmitter empty.
        /// </summary>
        [Description("Transmitter empty: THR and shift register both empty")]
        TransmitterEmpty = 1 << 6,

        /// <summary>
        /// Error in the receive FIFO.
        /// </summary>
        [Description("Error in receive FIFO")]
        FifoError = 1 << 7,
    }

    /// <summary>
    /// MSR bits.
    /// </summary>
    [Flags]
    public enum Ns16550MsrBits : byte
    {
        /// <summary>
        /// CTS changed.
        /// </summary>
        [Description("CTS changed since the last read of this register")]
        DeltaCts = 1 << 0,

        /// <summary>
        /// DSR changed.
        /// </summary>
        [Description("DSR changed since the last read of this register")]
        DeltaDsr = 1 << 1,

        /// <summary>
        /// RI went from on to off.
        /// </summary>
        [Description("RI went from on to off since the last read of this register")]
        TrailingRi = 1 << 2,

        /// <summary>
        /// DCD changed.
        /// </summary>
        [Description("DCD changed since the last read of this register")]
        DeltaDcd = 1 << 3,

        /// <summary>
        /// Clear to send.
        /// </summary>
        [Description("Clear to send input (CTS)")]
        Cts = 1 << 4,

        /// <summary>
        /// Data set ready.
        /// </summary>
        [Description("Data set ready input (DSR)")]
        Dsr = 1 << 5,

        /// <summary>
        /// Ring indicator.
        /// </summary>
        [Description("Ring indicator input (RI)")]
        Ri = 1 << 6,

        /// <summary>
        /// Data carrier detect.
        /// </summary>
        [Description("Data carrier detect input (DCD)")]
        Dcd = 1 << 7,
    }
}
