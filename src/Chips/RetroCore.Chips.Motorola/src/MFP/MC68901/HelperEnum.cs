//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc68901.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, AJR
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{

    // Delegates

    /// <summary>
    /// Change timer output pin state
    /// </summary>
    /// <param name="name"></param>
    /// <param name="state"></param>
    public delegate void TimerOutput(MfpTimerName name, bool state);

    /// <summary>
    /// Timer counted to zero
    /// </summary>
    /// <param name="name"></param>
    public delegate void TimerElapsed(MfpTimerName name);

    /// <summary>
    /// Trigger interrupt
    /// </summary>
    /// <param name="vector"></param>
    public delegate void TakeInterrupt(InterruptVectorNumber vector);

    /// <summary>Single-byte output (USART transmit, GPIO).</summary>
    /// <param name="data">Byte the chip wrote to the host.</param>
    public delegate void ByteOutput(byte data);

    /// <summary>Boolean line state change (SO pin, IRQ, IEO).</summary>
    /// <param name="state">New line state.</param>
    public delegate void BoolOutput(bool state);

    /// <summary>Raised when a guest write hits an MFP register so the host can audit / log register changes.</summary>
    /// <param name="register">Register that was written.</param>
    /// <param name="value">Value the guest wrote.</param>
    public delegate void RegisterWritten(MFPRegister register, byte value);

    /// <summary>Raised when one of the four timers signals an interrupt — used by hosts that need to react to specific timer interrupts (e.g., the SCIP channel triggering on Atari ST).</summary>
    /// <param name="name">Timer that raised the interrupt.</param>
    public delegate void TimerInterrupt(MfpTimerName name);

    /// <summary>
    /// MFP register indices (0..23). The MFP is wired on odd bus addresses, so
    /// the byte offset of register R is 2*R (the chip browser expresses this as
    /// Stride = 2). Hex addresses in the per-value notes assume RS1..RS5 connect
    /// to A1..A5 and /DS to /LDS on the MC68000 (or /DS on the MC68008).
    /// </summary>
    public enum MFPRegister
    {
        /// <summary>General Purpose I/O Data Register (HEX 0x01).</summary>
        [System.ComponentModel.Description("The eight pins of the port")]
        [ChipRegisterBits(typeof(MfpPinBits), Access = RegisterAccess.ReadWrite)]
        GPDR,

        /// <summary>Active Edge Register (HEX 0x03).</summary>
        [System.ComponentModel.Description("Which edge of each pin interrupts: 1 = rising")]
        [ChipRegisterBits(typeof(MfpPinBits), Access = RegisterAccess.ReadWrite)]
        AER,

        /// <summary>Data Direction Register (HEX 0x05).</summary>
        [System.ComponentModel.Description("Direction of each pin: 1 = output")]
        [ChipRegisterBits(typeof(MfpPinBits), Access = RegisterAccess.ReadWrite)]
        DDR,

        /// <summary>Interrupt Enable Register A.</summary>
        [System.ComponentModel.Description("Interrupts allowed, group A")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        IERA,

        /// <summary>Interrupt Enable Register B.</summary>
        [System.ComponentModel.Description("Interrupts allowed, group B")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        IERB,

        /// <summary>Interrupt Pending Register A.</summary>
        [System.ComponentModel.Description("Interrupts waiting; write 0 to a bit to clear it, group A")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        IPRA,

        /// <summary>Interrupt Pending Register B.</summary>
        [System.ComponentModel.Description("Interrupts waiting; write 0 to a bit to clear it, group B")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        IPRB,

        /// <summary>Interrupt In-service Register A.</summary>
        [System.ComponentModel.Description("Interrupts being served; write 0 to a bit to end it, group A")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        ISRA,

        /// <summary>Interrupt In-service Register B.</summary>
        [System.ComponentModel.Description("Interrupts being served; write 0 to a bit to end it, group B")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        ISRB,

        /// <summary>Interrupt Mask Register A.</summary>
        [System.ComponentModel.Description("Interrupts let through to the processor, group A")]
        [ChipRegisterBits(typeof(MfpInterruptABits), Access = RegisterAccess.ReadWrite)]
        IMRA,

        /// <summary>Interrupt Mask Register B.</summary>
        [System.ComponentModel.Description("Interrupts let through to the processor, group B")]
        [ChipRegisterBits(typeof(MfpInterruptBBits), Access = RegisterAccess.ReadWrite)]
        IMRB,

        /// <summary>Vector Register.</summary>
        [System.ComponentModel.Description("Interrupt vector")]
        [ChipRegisterBits(typeof(MfpVectorBits), Access = RegisterAccess.ReadWrite)]
        VR,

        /// <summary>Timer A Control Register.</summary>
        [System.ComponentModel.Description("Timer A: mode")]
        [ChipRegisterBits(typeof(MfpTimerControlBits), Access = RegisterAccess.ReadWrite)]
        TACR,

        /// <summary>Timer B Control Register.</summary>
        [System.ComponentModel.Description("Timer B: mode")]
        [ChipRegisterBits(typeof(MfpTimerControlBits), Access = RegisterAccess.ReadWrite)]
        TBCR,

        /// <summary>Timers C and D Control Register.</summary>
        [System.ComponentModel.Description("Timers C and D: mode")]
        [ChipRegisterBits(typeof(MfpTimerCDControlBits), Access = RegisterAccess.ReadWrite)]
        TCDCR,

        /// <summary>Timer A Data Register.</summary>
        [System.ComponentModel.Description("Timer A: read the count, write the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TADR,

        /// <summary>Timer B Data Register.</summary>
        [System.ComponentModel.Description("Timer B: read the count, write the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBDR,

        /// <summary>Timer C Data Register.</summary>
        [System.ComponentModel.Description("Timer C: read the count, write the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TCDR,

        /// <summary>Timer D Data Register.</summary>
        [System.ComponentModel.Description("Timer D: read the count, write the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TDDR,

        /// <summary>Synchronous Character Register.</summary>
        [System.ComponentModel.Description("Serial port: the sync character")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SCR,

        /// <summary>USART Control Register.</summary>
        [System.ComponentModel.Description("Serial port: format")]
        [ChipRegisterBits(typeof(MfpSerialControlBits), Access = RegisterAccess.ReadWrite)]
        UCR,

        /// <summary>Receiver Status Register.</summary>
        [System.ComponentModel.Description("Serial port: receiver state. Reading clears the overrun bit")]
        [ChipRegisterBits(typeof(MfpReceiverBits), Access = RegisterAccess.ReadHasSideEffects)]
        RSR,

        /// <summary>Transmitter Status Register.</summary>
        [System.ComponentModel.Description("Serial port: sender state. Reading clears the underrun bit")]
        [ChipRegisterBits(typeof(MfpTransmitterBits), Access = RegisterAccess.ReadHasSideEffects)]
        TSR,

        /// <summary>USART Data Register.</summary>
        [System.ComponentModel.Description("Serial port: read takes the byte received, write sends a byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        UDR
    }


    /// <summary>Names of the four MFP timer channels.</summary>
    public enum MfpTimerName
    {
        /// <summary>Timer A — supports delay, pulse-width, and event-count modes.</summary>
        A = 0,
        /// <summary>Timer B — supports delay, pulse-width, and event-count modes.</summary>
        B,
        /// <summary>Timer C — delay mode only (no event/pulse).</summary>
        C,
        /// <summary>Timer D — delay mode only (no event/pulse).</summary>
        D
    }

    /// <summary>
    /// Interrupt Vector Number
    ///
    /// During an interrupt acknowledge cycle, a unique 8-bit interrupt vector number,
    /// which corresponds to the specific interrupt source requesting service, is presented to the system.
    /// </summary>
    [Flags]
    public enum InterruptVectorNumber : ushort
    {
        /// <summary>General Purpose I/O Pin 0 interrupt</summary>
        IR_GPIP_0 = 1 << 0,
        /// <summary>General Purpose I/O Pin 1 interrupt</summary>
        IR_GPIP_1 = 1 << 1,
        /// <summary>General Purpose I/O Pin 2 interrupt</summary>
        IR_GPIP_2 = 1 << 2,
        /// <summary>General Purpose I/O Pin 3 interrupt</summary>
        IR_GPIP_3 = 1 << 3,
        /// <summary>Timer D interrupt</summary>
        IR_TIMER_D = 1 << 4,
        /// <summary>Timer C interrupt</summary>
        IR_TIMER_C = 1 << 5,
        /// <summary>General Purpose I/O Pin 4 interrupt</summary>
        IR_GPIP_4 = 1 << 6,
        /// <summary>General Purpose I/O Pin 5 interrupt</summary>
        IR_GPIP_5 = 1 << 7,
        /// <summary>Timer B interrupt</summary>
        IR_TIMER_B = 1 << 8,
        /// <summary>USART transmit error interrupt</summary>
        IR_XMIT_ERROR = 1 << 9,
        /// <summary>USART transmit buffer empty interrupt</summary>
        IR_XMIT_BUFFER_EMPTY = 1 << 10,
        /// <summary>USART receive error interrupt</summary>
        IR_RCV_ERROR = 1 << 11,
        /// <summary>USART receive buffer full interrupt</summary>
        IR_RCV_BUFFER_FULL = 1 << 12,
        /// <summary>Timer A interrupt</summary>
        IR_TIMER_A = 1 << 13,
        /// <summary>General Purpose I/O Pin 6 interrupt</summary>
        IR_GPIP_6 = 1 << 14,
        /// <summary>General Purpose I/O Pin 7 interrupt</summary>
        IR_GPIP_7 = 1 << 15
    };

    /// <summary>Named GPIO pin indices (GPIP0..GPIP7).</summary>
    public enum GPIP
    {
        /// <summary>GPIO pin 0.</summary>
        GPIP_0 = 0,
        /// <summary>GPIO pin 1.</summary>
        GPIP_1,
        /// <summary>GPIO pin 2.</summary>
        GPIP_2,
        /// <summary>GPIO pin 3.</summary>
        GPIP_3,
        /// <summary>GPIO pin 4.</summary>
        GPIP_4,
        /// <summary>GPIO pin 5.</summary>
        GPIP_5,
        /// <summary>GPIO pin 6.</summary>
        GPIP_6,
        /// <summary>GPIO pin 7.</summary>
        GPIP_7
    };


    /// <summary>Timer Control Register state — see MC68901 datasheet §6.</summary>
    public enum TCR_STATE : byte
    {
        /// <summary>Timer stopped — counter and prescaler frozen.</summary>
        TCR_TIMER_STOPPED = 0x00,
        /// <summary>Delay mode, prescaler /4.</summary>
        TCR_TIMER_DELAY_4 = 0x01,
        /// <summary>Delay mode, prescaler /10.</summary>
        TCR_TIMER_DELAY_10 = 0x02,
        /// <summary>Delay mode, prescaler /16.</summary>
        TCR_TIMER_DELAY_16 = 0x03,
        /// <summary>Delay mode, prescaler /50.</summary>
        TCR_TIMER_DELAY_50 = 0x04,
        /// <summary>Delay mode, prescaler /64.</summary>
        TCR_TIMER_DELAY_64 = 0x05,
        /// <summary>Delay mode, prescaler /100.</summary>
        TCR_TIMER_DELAY_100 = 0x06,
        /// <summary>Delay mode, prescaler /200.</summary>
        TCR_TIMER_DELAY_200 = 0x07,
        /// <summary>Event-count mode (Timer A and Timer B only) — counter decrements on each TAI/TBI active edge.</summary>
        TCR_TIMER_EVENT = 0x08,
        /// <summary>Pulse-width measurement, prescaler /4 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_4 = 0x09,
        /// <summary>Pulse-width measurement, prescaler /10 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_10 = 0x0a,
        /// <summary>Pulse-width measurement, prescaler /16 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_16 = 0x0b,
        /// <summary>Pulse-width measurement, prescaler /50 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_50 = 0x0c,
        /// <summary>Pulse-width measurement, prescaler /64 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_64 = 0x0d,
        /// <summary>Pulse-width measurement, prescaler /100 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_100 = 0x0e,
        /// <summary>Pulse-width measurement, prescaler /200 (Timer A/B only).</summary>
        TCR_TIMER_PULSE_200 = 0x0f,
        /// <summary>Write-only reset bit (Timer A/B only) — reload counter from data register and clear output.</summary>
        TCR_TIMER_RESET = 0x10
    };


    /// <summary>
    /// USART Control Register flags for MC68901 MFP.
    /// Controls parity, word length, start/stop bits, and clock division.
    /// </summary>
    [Flags]
    public enum UCR_FLAGS : byte
    {
        /// <summary>Parity enabled when set</summary>
        UCR_PARITY_ENABLED = 1 << 2,
        /// <summary>Even parity when set (with parity enabled)</summary>
        UCR_PARITY_EVEN = 1 << 1,
        /// <summary>Odd parity (default when parity bit clear)</summary>
        UCR_PARITY_ODD = 0,
        /// <summary>8-bit word length (default)</summary>
        UCR_WORD_LENGTH_8 = 0,
        /// <summary>7-bit word length</summary>
        UCR_WORD_LENGTH_7 = 1 << 5,
        /// <summary>6-bit word length</summary>
        UCR_WORD_LENGTH_6 = 1 << 6,
        /// <summary>5-bit word length</summary>
        UCR_WORD_LENGTH_5 = (1 << 6) | (1 << 5),
        /// <summary>Word length bit mask (bits 5-6)</summary>
        UCR_WORD_LENGTH_MASK = (1 << 6) | (1 << 5),
        /// <summary>Synchronous mode - no start/stop bits</summary>
        UCR_START_STOP_0_0 = 0,
        /// <summary>Asynchronous mode - 1 start bit, 1 stop bit</summary>
        UCR_START_STOP_1_1 = 1 << 3,
        /// <summary>Asynchronous mode - 1 start bit, 1.5 stop bits</summary>
        UCR_START_STOP_1_15 = 1 << 4,
        /// <summary>Asynchronous mode - 1 start bit, 2 stop bits</summary>
        UCR_START_STOP_1_2 = (1 << 4) | (1 << 3),
        /// <summary>Clock divide by 16 for baud rate generation</summary>
        UCR_CLOCK_DIVIDE_16 = 1 << 7,
        /// <summary>Clock divide by 1 (default)</summary>
        UCR_CLOCK_DIVIDE_1 = 0
    };

    /// <summary>
    /// Receiver Status Register flags for MC68901 MFP USART.
    /// Indicates receiver state, errors, and buffer status.
    /// </summary>
    [Flags]
    internal enum RSR_FLAGS : byte
    {
        /// <summary>Receiver enable - enables USART receiver</summary>
        RSR_RCV_ENABLE = 1 << 0,
        /// <summary>Sync strip enable - strips sync characters in synchronous mode</summary>
        RSR_SYNC_STRIP_ENABLE = 1 << 1,
        /// <summary>Character match detected (synchronous mode)</summary>
        RSR_MATCH = 1 << 2,
        /// <summary>Character reception in progress (asynchronous mode)</summary>
        RSR_CHAR_IN_PROGRESS = 1 << 2,
        /// <summary>Found/search complete (synchronous mode)</summary>
        RSR_FOUND_SEARCH = 1 << 3,
        /// <summary>Break detected (asynchronous mode)</summary>
        RSR_BREAK = 1 << 3,
        /// <summary>Frame error - invalid stop bit detected</summary>
        RSR_FRAME_ERROR = 1 << 4,
        /// <summary>Parity error - received parity mismatch</summary>
        RSR_PARITY_ERROR = 1 << 5,
        /// <summary>Overrun error - data lost due to buffer full</summary>
        RSR_OVERRUN_ERROR = 1 << 6,
        /// <summary>Receive buffer full - data available for reading</summary>
        RSR_BUFFER_FULL = 1 << 7
    };

    /// <summary>
    /// Transmitter Status Register flags for MC68901 MFP USART.
    /// Controls transmitter output and indicates transmit status.
    /// </summary>
    [Flags]
    internal enum TSR_FLAGS : byte
    {
        /// <summary>Transmitter output high impedance (default/disabled)</summary>
        TSR_OUTPUT_HI_Z = 0,
        /// <summary>Transmitter enable - enables USART transmitter</summary>
        TSR_XMIT_ENABLE = 1 << 0,
        /// <summary>Transmitter output forced low</summary>
        TSR_OUTPUT_LOW = 1 << 1,
        /// <summary>Transmitter output forced high</summary>
        TSR_OUTPUT_HIGH = 1 << 2,
        /// <summary>Loopback mode - TX connected to RX internally</summary>
        TSR_OUTPUT_LOOP = (1 << 2) | (1 << 1),
        /// <summary>Break transmission - sends continuous low</summary>
        TSR_BREAK = 1 << 3,
        /// <summary>End of transmission - all data sent and shift register empty</summary>
        TSR_END_OF_XMIT = 1 << 4,
        /// <summary>Auto turnaround - automatic half-duplex direction control</summary>
        TSR_AUTO_TURNAROUND = 1 << 5,
        /// <summary>Underrun error - shift register empty during transmission</summary>
        TSR_UNDERRUN_ERROR = 1 << 6,
        /// <summary>Transmit buffer empty - ready for next byte</summary>
        TSR_BUFFER_EMPTY = 1 << 7,
        /// <summary>Output control bit mask (bits 1-2)</summary>
        TSR_OUTPUT_MASK = TSR_OUTPUT_LOW | TSR_OUTPUT_HIGH
    };

    internal enum SERIAL_STATE
    {
        SERIAL_START = 0,
        SERIAL_DATA,
        SERIAL_PARITY,
        SERIAL_STOP
    };

    internal enum XMIT_STATE
    {
        XMIT_OFF = 0,
        XMIT_STARTING,
        XMIT_ON,
        XMIT_BREAK,
        XMIT_STOPPING
    };

    /// <summary>Mappers from internal channel indices to <see cref="InterruptVectorNumber"/> bits.</summary>
    public static class Mapper
    {
        #region Interrupt Mappers

        /// <summary>Maps GPIP pin index 0..7 to the matching <see cref="InterruptVectorNumber"/>.</summary>
        public static readonly InterruptVectorNumber[] INT_MASK_GPIO =
        {
            InterruptVectorNumber.IR_GPIP_0,
            InterruptVectorNumber.IR_GPIP_1,
            InterruptVectorNumber.IR_GPIP_2,
            InterruptVectorNumber.IR_GPIP_3,
            InterruptVectorNumber.IR_GPIP_4,
            InterruptVectorNumber.IR_GPIP_5,
            InterruptVectorNumber.IR_GPIP_6,
            InterruptVectorNumber.IR_GPIP_7
        };

        /// <summary>Maps timer channel index (A=0, B=1, C=2, D=3) to the matching <see cref="InterruptVectorNumber"/>.</summary>
        public static readonly InterruptVectorNumber[] INT_MASK_TIMER =
        {
            InterruptVectorNumber.IR_TIMER_A,
            InterruptVectorNumber.IR_TIMER_B,
            InterruptVectorNumber.IR_TIMER_C,
            InterruptVectorNumber.IR_TIMER_D
        };
        #endregion Interrupt Mappers

        #region GPIO Timer mapper
        /// <summary>Maps Timer A (index 0) and Timer B (index 1) event-mode input pin to the corresponding GPIP.</summary>
        public static readonly GPIP[] GPIO_TIMER =
        {
            GPIP.GPIP_4,
            GPIP.GPIP_3
        };
        #endregion GPIO Timer mapper
    }

}
