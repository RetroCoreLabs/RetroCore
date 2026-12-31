//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.DUART.SCN2681
{
    /// <summary>
    /// What the SCN2681 holds but does not give back on a plain read.
    /// </summary>
    public enum SCN2681WrittenRegister
    {
        /// <summary>
        /// Channel A: mode register 1.
        /// </summary>
        [Description("Channel A: mode register 1")]
        [ChipRegisterBits(typeof(SCN2681Mode1Fields))]
        Mode1A = 0x00,

        /// <summary>
        /// Channel A: mode register 2.
        /// </summary>
        [Description("Channel A: mode register 2")]
        [ChipRegisterBits(typeof(SCN2681Mode2Fields))]
        Mode2A = 0x01,

        /// <summary>
        /// Channel A: speeds. Write only; shows the value last written.
        /// </summary>
        [Description("Channel A: speeds. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SCN2681ClockFields))]
        ClockSelectA = 0x02,

        /// <summary>
        /// Channel B: mode register 1.
        /// </summary>
        [Description("Channel B: mode register 1")]
        [ChipRegisterBits(typeof(SCN2681Mode1Fields))]
        Mode1B = 0x03,

        /// <summary>
        /// Channel B: mode register 2.
        /// </summary>
        [Description("Channel B: mode register 2")]
        [ChipRegisterBits(typeof(SCN2681Mode2Fields))]
        Mode2B = 0x04,

        /// <summary>
        /// Channel B: speeds. Write only; shows the value last written.
        /// </summary>
        [Description("Channel B: speeds. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SCN2681ClockFields))]
        ClockSelectB = 0x05,

        /// <summary>
        /// Speed table, counter mode, input pin interrupts. Write only; shows the value last written.
        /// </summary>
        [Description("Speed table, counter mode, input pin interrupts. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SCN2681AuxiliaryFields))]
        AuxiliaryControl = 0x06,

        /// <summary>
        /// Which sources may interrupt. Write only; shows the value last written.
        /// </summary>
        [Description("Which sources may interrupt. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SCN2681InterruptBits))]
        InterruptMask = 0x07,

        /// <summary>
        /// Start value of the counter, high byte. Write only; shows the value last written.
        /// </summary>
        [Description("Start value of the counter, high byte. Write only; shows the value last written")]
        CounterPreloadHigh = 0x08,

        /// <summary>
        /// Start value of the counter, low byte. Write only; shows the value last written.
        /// </summary>
        [Description("Start value of the counter, low byte. Write only; shows the value last written")]
        CounterPreloadLow = 0x09,

        /// <summary>
        /// What the output pins show. Write only; shows the value last written.
        /// </summary>
        [Description("What the output pins show. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SCN2681OutputFields))]
        OutputConfiguration = 0x0A,

        /// <summary>
        /// The output bits as set and cleared; a pin is the opposite of its bit.
        /// </summary>
        [Description("The output bits as set and cleared; a pin is the opposite of its bit")]
        OutputBits = 0x0B,
    }

    /// <summary>
    /// Mode register 1.
    /// </summary>
    [Flags]
    public enum SCN2681Mode1Fields : byte
    {
        /// <summary>
        /// Bits in a character: 0 = 5, 1 = 6, 2 = 7, 3 = 8.
        /// </summary>
        [Description("Bits in a character: 0 = 5, 1 = 6, 2 = 7, 3 = 8")]
        WordLength = 0x03,

        /// <summary>
        /// 1 = odd or high, 0 = even or low.
        /// </summary>
        [Description("1 = odd or high, 0 = even or low")]
        OddParity = 1 << 2,

        /// <summary>
        /// Parity: 0 used, 1 forced, 2 none, 3 multidrop.
        /// </summary>
        [Description("Parity: 0 used, 1 forced, 2 none, 3 multidrop")]
        ParityMode = 0x18,

        /// <summary>
        /// Errors are kept for the whole block (0 = for each character).
        /// </summary>
        [Description("Errors are kept for the whole block (0 = for each character)")]
        BlockErrors = 1 << 5,

        /// <summary>
        /// Interrupt when the buffer is full (0 = at each character).
        /// </summary>
        [Description("Interrupt when the buffer is full (0 = at each character)")]
        InterruptWhenFull = 1 << 6,

        /// <summary>
        /// The receiver controls the RTS pin.
        /// </summary>
        [Description("The receiver controls the RTS pin")]
        ReceiverRts = 1 << 7,
    }

    /// <summary>
    /// Mode register 2.
    /// </summary>
    [Flags]
    public enum SCN2681Mode2Fields : byte
    {
        /// <summary>
        /// Length of the stop bit; 7 = one, 15 = two.
        /// </summary>
        [Description("Length of the stop bit; 7 = one, 15 = two")]
        StopBits = 0x0F,

        /// <summary>
        /// Sends only while CTS is low.
        /// </summary>
        [Description("Sends only while CTS is low")]
        CtsEnable = 1 << 4,

        /// <summary>
        /// The sender lets RTS go when done.
        /// </summary>
        [Description("The sender lets RTS go when done")]
        TransmitterRts = 1 << 5,

        /// <summary>
        /// 0 normal, 1 echo, 2 local loop, 3 remote loop.
        /// </summary>
        [Description("0 normal, 1 echo, 2 local loop, 3 remote loop")]
        ChannelMode = 0xC0,
    }

    /// <summary>
    /// Clock select register.
    /// </summary>
    [Flags]
    public enum SCN2681ClockFields : byte
    {
        /// <summary>
        /// Speed code of the sender (see the speed table bit).
        /// </summary>
        [Description("Speed code of the sender (see the speed table bit)")]
        Transmitter = 0x0F,

        /// <summary>
        /// Speed code of the receiver.
        /// </summary>
        [Description("Speed code of the receiver")]
        Receiver = 0xF0,
    }

    /// <summary>
    /// Auxiliary control register.
    /// </summary>
    [Flags]
    public enum SCN2681AuxiliaryFields : byte
    {
        /// <summary>
        /// A change on input pin 0 interrupts.
        /// </summary>
        [Description("A change on input pin 0 interrupts")]
        Ip0Interrupts = 1 << 0,

        /// <summary>
        /// A change on input pin 1 interrupts.
        /// </summary>
        [Description("A change on input pin 1 interrupts")]
        Ip1Interrupts = 1 << 1,

        /// <summary>
        /// A change on input pin 2 interrupts.
        /// </summary>
        [Description("A change on input pin 2 interrupts")]
        Ip2Interrupts = 1 << 2,

        /// <summary>
        /// A change on input pin 3 interrupts.
        /// </summary>
        [Description("A change on input pin 3 interrupts")]
        Ip3Interrupts = 1 << 3,

        /// <summary>
        /// 0 to 3 = counter, 4 to 7 = timer, each with four clock sources.
        /// </summary>
        [Description("0 to 3 = counter, 4 to 7 = timer, each with four clock sources")]
        CounterMode = 0x70,

        /// <summary>
        /// Speed table 2 (0 = table 1).
        /// </summary>
        [Description("Speed table 2 (0 = table 1)")]
        SpeedTable2 = 1 << 7,
    }

    /// <summary>
    /// Output port configuration register.
    /// </summary>
    [Flags]
    public enum SCN2681OutputFields : byte
    {
        /// <summary>
        /// Pin OP2: 0 = its bit, 1 = send clock A x16, 2 = send clock A, 3 = receive clock A.
        /// </summary>
        [Description("Pin OP2: 0 = its bit, 1 = send clock A x16, 2 = send clock A, 3 = receive clock A")]
        Op2 = 0x03,

        /// <summary>
        /// Pin OP3: 0 = its bit, 1 = counter, 2 = send clock B, 3 = receive clock B.
        /// </summary>
        [Description("Pin OP3: 0 = its bit, 1 = counter, 2 = send clock B, 3 = receive clock B")]
        Op3 = 0x0C,

        /// <summary>
        /// Pin OP4: 1 = receiver A ready.
        /// </summary>
        [Description("Pin OP4: 1 = receiver A ready")]
        Op4 = 1 << 4,

        /// <summary>
        /// Pin OP5: 1 = receiver B ready.
        /// </summary>
        [Description("Pin OP5: 1 = receiver B ready")]
        Op5 = 1 << 5,

        /// <summary>
        /// Pin OP6: 1 = sender A ready.
        /// </summary>
        [Description("Pin OP6: 1 = sender A ready")]
        Op6 = 1 << 6,

        /// <summary>
        /// Pin OP7: 1 = sender B ready.
        /// </summary>
        [Description("Pin OP7: 1 = sender B ready")]
        Op7 = 1 << 7,
    }

    /// <summary>
    /// Input port change register.
    /// </summary>
    [Flags]
    public enum SCN2681InputChangeBits : byte
    {
        /// <summary>
        /// Level on input pin 0.
        /// </summary>
        [Description("Level on input pin 0")]
        Ip0 = 1 << 0,

        /// <summary>
        /// Level on input pin 1.
        /// </summary>
        [Description("Level on input pin 1")]
        Ip1 = 1 << 1,

        /// <summary>
        /// Level on input pin 2.
        /// </summary>
        [Description("Level on input pin 2")]
        Ip2 = 1 << 2,

        /// <summary>
        /// Level on input pin 3.
        /// </summary>
        [Description("Level on input pin 3")]
        Ip3 = 1 << 3,

        /// <summary>
        /// Input pin 0 has changed.
        /// </summary>
        [Description("Input pin 0 has changed")]
        Delta0 = 1 << 4,

        /// <summary>
        /// Input pin 1 has changed.
        /// </summary>
        [Description("Input pin 1 has changed")]
        Delta1 = 1 << 5,

        /// <summary>
        /// Input pin 2 has changed.
        /// </summary>
        [Description("Input pin 2 has changed")]
        Delta2 = 1 << 6,

        /// <summary>
        /// Input pin 3 has changed.
        /// </summary>
        [Description("Input pin 3 has changed")]
        Delta3 = 1 << 7,
    }

    /// <summary>
    /// Input port.
    /// </summary>
    [Flags]
    public enum SCN2681InputPortBits : byte
    {
        /// <summary>
        /// Level on input pin 0.
        /// </summary>
        [Description("Level on input pin 0")]
        Ip0 = 1 << 0,

        /// <summary>
        /// Level on input pin 1.
        /// </summary>
        [Description("Level on input pin 1")]
        Ip1 = 1 << 1,

        /// <summary>
        /// Level on input pin 2.
        /// </summary>
        [Description("Level on input pin 2")]
        Ip2 = 1 << 2,

        /// <summary>
        /// Level on input pin 3.
        /// </summary>
        [Description("Level on input pin 3")]
        Ip3 = 1 << 3,

        /// <summary>
        /// Level on input pin 4.
        /// </summary>
        [Description("Level on input pin 4")]
        Ip4 = 1 << 4,

        /// <summary>
        /// Level on input pin 5.
        /// </summary>
        [Description("Level on input pin 5")]
        Ip5 = 1 << 5,

        /// <summary>
        /// Level on input pin 6.
        /// </summary>
        [Description("Level on input pin 6")]
        Ip6 = 1 << 6,
    }
}
