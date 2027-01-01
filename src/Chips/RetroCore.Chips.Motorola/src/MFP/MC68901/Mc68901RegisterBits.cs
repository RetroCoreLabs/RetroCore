//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// The eight pins of the port.
    /// </summary>
    [Flags]
    public enum MfpPinBits : byte
    {
        /// <summary>
        /// Pin 0.
        /// </summary>
        [Description("Pin 0")]
        I0 = 1 << 0,

        /// <summary>
        /// Pin 1.
        /// </summary>
        [Description("Pin 1")]
        I1 = 1 << 1,

        /// <summary>
        /// Pin 2.
        /// </summary>
        [Description("Pin 2")]
        I2 = 1 << 2,

        /// <summary>
        /// Pin 3.
        /// </summary>
        [Description("Pin 3")]
        I3 = 1 << 3,

        /// <summary>
        /// Pin 4.
        /// </summary>
        [Description("Pin 4")]
        I4 = 1 << 4,

        /// <summary>
        /// Pin 5.
        /// </summary>
        [Description("Pin 5")]
        I5 = 1 << 5,

        /// <summary>
        /// Pin 6.
        /// </summary>
        [Description("Pin 6")]
        I6 = 1 << 6,

        /// <summary>
        /// Pin 7.
        /// </summary>
        [Description("Pin 7")]
        I7 = 1 << 7,
    }

    /// <summary>
    /// Interrupt sources of group A.
    /// </summary>
    [Flags]
    public enum MfpInterruptABits : byte
    {
        /// <summary>
        /// Timer B.
        /// </summary>
        [Description("Timer B")]
        TimerB = 1 << 0,

        /// <summary>
        /// Serial port: error on sending.
        /// </summary>
        [Description("Serial port: error on sending")]
        TransmitError = 1 << 1,

        /// <summary>
        /// Serial port: ready for the next byte.
        /// </summary>
        [Description("Serial port: ready for the next byte")]
        TransmitEmpty = 1 << 2,

        /// <summary>
        /// Serial port: error on receiving.
        /// </summary>
        [Description("Serial port: error on receiving")]
        ReceiveError = 1 << 3,

        /// <summary>
        /// Serial port: a byte came in.
        /// </summary>
        [Description("Serial port: a byte came in")]
        ReceiveFull = 1 << 4,

        /// <summary>
        /// Timer A.
        /// </summary>
        [Description("Timer A")]
        TimerA = 1 << 5,

        /// <summary>
        /// Port pin 6.
        /// </summary>
        [Description("Port pin 6")]
        Pin6 = 1 << 6,

        /// <summary>
        /// Port pin 7.
        /// </summary>
        [Description("Port pin 7")]
        Pin7 = 1 << 7,
    }

    /// <summary>
    /// Interrupt sources of group B.
    /// </summary>
    [Flags]
    public enum MfpInterruptBBits : byte
    {
        /// <summary>
        /// Port pin 0.
        /// </summary>
        [Description("Port pin 0")]
        Pin0 = 1 << 0,

        /// <summary>
        /// Port pin 1.
        /// </summary>
        [Description("Port pin 1")]
        Pin1 = 1 << 1,

        /// <summary>
        /// Port pin 2.
        /// </summary>
        [Description("Port pin 2")]
        Pin2 = 1 << 2,

        /// <summary>
        /// Port pin 3.
        /// </summary>
        [Description("Port pin 3")]
        Pin3 = 1 << 3,

        /// <summary>
        /// Timer D.
        /// </summary>
        [Description("Timer D")]
        TimerD = 1 << 4,

        /// <summary>
        /// Timer C.
        /// </summary>
        [Description("Timer C")]
        TimerC = 1 << 5,

        /// <summary>
        /// Port pin 4.
        /// </summary>
        [Description("Port pin 4")]
        Pin4 = 1 << 6,

        /// <summary>
        /// Port pin 5.
        /// </summary>
        [Description("Port pin 5")]
        Pin5 = 1 << 7,
    }

    /// <summary>
    /// Vector register.
    /// </summary>
    [Flags]
    public enum MfpVectorBits : byte
    {
        /// <summary>
        /// The program ends each interrupt itself, through ISRA and ISRB.
        /// </summary>
        [Description("The program ends each interrupt itself, through ISRA and ISRB")]
        SoftwareEnd = 1 << 3,

        /// <summary>
        /// High four bits of the vector number.
        /// </summary>
        [Description("High four bits of the vector number")]
        Vector = 0xF0,
    }

    /// <summary>
    /// Control of timer A or B.
    /// </summary>
    [Flags]
    public enum MfpTimerControlBits : byte
    {
        /// <summary>
        /// 0 off, 1 to 7 = clock divided by 4, 10, 16, 50, 64, 100, 200, 8 counts pulses, 9 to 15 measures a pulse.
        /// </summary>
        [Description("0 off, 1 to 7 = clock divided by 4, 10, 16, 50, 64, 100, 200, 8 counts pulses, 9 to 15 measures a pulse")]
        Mode = 0x0F,

        /// <summary>
        /// Written 1: sets the output of the timer low.
        /// </summary>
        [Description("Written 1: sets the output of the timer low")]
        Reset = 1 << 4,
    }

    /// <summary>
    /// Control of timers C and D.
    /// </summary>
    [Flags]
    public enum MfpTimerCDControlBits : byte
    {
        /// <summary>
        /// Timer D: 0 off, 1 to 7 = clock divided by 4, 10, 16, 50, 64, 100, 200.
        /// </summary>
        [Description("Timer D: 0 off, 1 to 7 = clock divided by 4, 10, 16, 50, 64, 100, 200")]
        TimerD = 0x07,

        /// <summary>
        /// Timer C: 0 off, 1 to 7 = clock divided by 4, 10, 16, 50, 64, 100, 200.
        /// </summary>
        [Description("Timer C: 0 off, 1 to 7 = clock divided by 4, 10, 16, 50, 64, 100, 200")]
        TimerC = 0x70,
    }

    /// <summary>
    /// USART control register.
    /// </summary>
    [Flags]
    public enum MfpSerialControlBits : byte
    {
        /// <summary>
        /// Even parity (0 = odd).
        /// </summary>
        [Description("Even parity (0 = odd)")]
        EvenParity = 1 << 1,

        /// <summary>
        /// Parity is used.
        /// </summary>
        [Description("Parity is used")]
        ParityOn = 1 << 2,

        /// <summary>
        /// 0 synchronous, 1 one stop bit, 2 one and a half, 3 two.
        /// </summary>
        [Description("0 synchronous, 1 one stop bit, 2 one and a half, 3 two")]
        StartStop = 0x18,

        /// <summary>
        /// Bits in a character: 0 = 8, 1 = 7, 2 = 6, 3 = 5.
        /// </summary>
        [Description("Bits in a character: 0 = 8, 1 = 7, 2 = 6, 3 = 5")]
        WordLength = 0x60,

        /// <summary>
        /// Clock divided by 16.
        /// </summary>
        [Description("Clock divided by 16")]
        Divide16 = 1 << 7,
    }

    /// <summary>
    /// Receiver status register.
    /// </summary>
    [Flags]
    public enum MfpReceiverBits : byte
    {
        /// <summary>
        /// Receiver on.
        /// </summary>
        [Description("Receiver on")]
        Enable = 1 << 0,

        /// <summary>
        /// Words that match the sync character are loaded into the receive buffer; at 0 they are left out.
        /// </summary>
        /// <remarks>
        /// Motorola, MC68901 data sheet, January 1984, Figure 6-3, page 6-5: "When this bit is a zero, data words
        /// that match the synchronous character register will not be loaded into the receive buffer ... When this
        /// bit is a one, data words that match the synchronous character register will be transferred to the
        /// receive buffer". The data sheet's name for the bit, "synchronous strip enable", reads the other way
        /// round; the printed sentence is followed.
        /// </remarks>
        [Description("1: words that match the sync character are loaded into the receive buffer; 0: they are left out")]
        SyncStrip = 1 << 1,

        /// <summary>
        /// Synchronous: matches the sync character. Otherwise: a character is coming in.
        /// </summary>
        [Description("Synchronous: matches the sync character. Otherwise: a character is coming in")]
        Match = 1 << 2,

        /// <summary>
        /// Synchronous: sync found. Otherwise: a break.
        /// </summary>
        [Description("Synchronous: sync found. Otherwise: a break")]
        Break = 1 << 3,

        /// <summary>
        /// No stop bit.
        /// </summary>
        [Description("No stop bit")]
        FrameError = 1 << 4,

        /// <summary>
        /// Wrong parity.
        /// </summary>
        [Description("Wrong parity")]
        ParityError = 1 << 5,

        /// <summary>
        /// A byte was lost.
        /// </summary>
        [Description("A byte was lost")]
        Overrun = 1 << 6,

        /// <summary>
        /// A byte is ready.
        /// </summary>
        [Description("A byte is ready")]
        BufferFull = 1 << 7,
    }

    /// <summary>
    /// Transmitter status register.
    /// </summary>
    [Flags]
    public enum MfpTransmitterBits : byte
    {
        /// <summary>
        /// Sender on.
        /// </summary>
        [Description("Sender on")]
        Enable = 1 << 0,

        /// <summary>
        /// Pin when off: 0 not driven, 1 low, 2 high, 3 loops back to the receiver.
        /// </summary>
        [Description("Pin when off: 0 not driven, 1 low, 2 high, 3 loops back to the receiver")]
        IdleLevel = 0x06,

        /// <summary>
        /// Sends a break.
        /// </summary>
        [Description("Sends a break")]
        Break = 1 << 3,

        /// <summary>
        /// Everything has been sent after the sender was turned off.
        /// </summary>
        [Description("Everything has been sent after the sender was turned off")]
        End = 1 << 4,

        /// <summary>
        /// The receiver goes on when the sender is done.
        /// </summary>
        [Description("The receiver goes on when the sender is done")]
        AutoTurnaround = 1 << 5,

        /// <summary>
        /// There was nothing to send in time.
        /// </summary>
        [Description("There was nothing to send in time")]
        Underrun = 1 << 6,

        /// <summary>
        /// Ready for the next byte.
        /// </summary>
        [Description("Ready for the next byte")]
        BufferEmpty = 1 << 7,
    }
}
