//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using RetroCore.Common;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    // The interrupt controller: 16 channels with a fixed order, each with an enable, a pending, an in-service and a
    // mask bit (MC68901 data sheet, Motorola, January 1984, section 3, pages 3-1 to 3-6).
    //
    // The four registers are kept as 16 bits each: bit n is channel n of Table 3-1 (page 3-1), so the A register
    // of a pair is the high byte and the B register the low byte (Figure 3-4, page 3-4), and the channel with the
    // highest number is the most urgent one.
    public partial class MC68901MFP
    {
        private int _enabled;
        private int _pending;
        private int _inService;
        private int _unmasked;

        // The vector register: V7-V4 and S. Bits 2 to 0 do not exist (Figure 3-2, page 3-2).
        private byte _vector;

        // What the IRQ output was last told to be.
        private bool _requestLine;

        // Table 3-1, page 3-1: the channel numbers.
        private const int TimerAChannel = 13;
        private const int ReceiveFullChannel = 12;
        private const int ReceiveErrorChannel = 11;
        private const int TransmitEmptyChannel = 10;
        private const int TransmitErrorChannel = 9;
        private const int TimerBChannel = 8;
        private const int TimerCChannel = 5;
        private const int TimerDChannel = 4;

        // Figure 3-2, page 3-2: the S bit, and the bits of the register that exist.
        private const byte SoftwareEndBit = 0x08;
        private const byte VectorRegisterBits = 0xF8;

        // The answer of an acknowledge cycle in which this chip passes no vector number.
        //
        // Section 2.2.2, page 2-8: a chip with nothing to pass "will not drive the data bus nor DTACK". The data
        // sheet gives no number for that. The boards here take the answer as a vector number, so one is needed:
        // 24 ($18), the number an MC68000 uses for an interrupt nobody gave a vector for (SpuriousInterrupt in
        // this repository's 68000 processor).
        private const byte NoVectorNumber = 0x18;

        // Table 3-1, page 3-1: the channel of each port line I0 to I7.
        private static ReadOnlySpan<byte> ChannelOfLine => new byte[] { 0, 1, 2, 3, 6, 7, 14, 15 };

        /// <summary>
        /// Tells each change of the interrupt request output (IRQ).
        /// </summary>
        public event MfpInterruptRequestHandler? OnIRQ;

        /// <summary>
        /// The level on the interrupt enable input (IEI): false is low, which lets the chip answer an acknowledge
        /// cycle.
        /// </summary>
        /// <remarks>
        /// Section 2.1.4.3, page 2-3: "an MFP with a pending interrupt is not allowed to pass a vector number to
        /// the processor until its IEI pin is asserted", and without a daisy chain the pin is tied low. So the
        /// value at the start is false.
        /// </remarks>
        public bool IEI { get; set; }

        /// <summary>
        /// The next device of the daisy chain, asked when this chip has no vector to pass.
        /// </summary>
        /// <remarks>
        /// Section 2.2.2, page 2-8: "If this device does not have a pending interrupt, IEO is asserted which allows
        /// the next lower priority device to respond to the interrupt acknowledge."
        /// </remarks>
        public MfpDaisyChainHandler? DaisyChainCallback { get; set; }

        /// <summary>
        /// The interrupt acknowledge cycle (IACK with DS, section 2.2.2, page 2-7).
        /// </summary>
        /// <remarks>
        /// The most urgent channel that asks passes its vector number: its pending bit is cleared, and with the S
        /// bit set its in-service bit is set (sections 3.4.2 and 3.4.3, page 3-6).
        /// </remarks>
        /// <returns>
        /// The vector number: the high four bits of the vector register and the channel number (Figure 3-1,
        /// page 3-2). The answer of the next device in the chain when this chip has none, or $18 when there is
        /// no such device or the IEI input is high.
        /// </returns>
        public byte HandleInterruptAcknowledge()
        {
            byte vector = Acknowledge();
            if (LogOn) Logger.Log($"MFP IACK: Vector 0x{vector:X2}", Logger.LogLevel.Device);
            return vector;
        }

        /// <summary>
        /// The same interrupt acknowledge cycle as <see cref="HandleInterruptAcknowledge"/>, under the name the
        /// ND Ethernet card uses.
        /// </summary>
        /// <returns>
        /// The vector number, as <see cref="HandleInterruptAcknowledge"/> gives it.
        /// </returns>
        public byte GetInterruptVector() => HandleInterruptAcknowledge();

        /// <summary>
        /// The vector number an acknowledge cycle would give now, without the cycle: nothing in the chip changes
        /// and the next device of the chain is not asked.
        /// </summary>
        /// <returns>
        /// The vector number of the most urgent channel that asks, or $18 when none does.
        /// </returns>
        public byte PeekInterruptVector()
        {
            int asking = IEI ? 0 : Asking();
            return asking == 0 ? NoVectorNumber : (byte)((_vector & 0xF0) | BitOperations.Log2((uint)asking));
        }

        /// <summary>
        /// The board makes an interrupt on the channel of a port line, whatever the line's level and edge bit.
        /// </summary>
        /// <remarks>
        /// A help for a board, not a pin of the chip: the normal way is a change of the line
        /// (<see cref="SetPortLineInput"/>). The channel takes it as any interrupt: only when it is enabled (section 3.3.1,
        /// page 3-3).
        /// </remarks>
        /// <param name="line">
        /// The port line, 0 to 7.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="line"/> is not 0 to 7.
        /// </exception>
        public void TriggerInterrupt(int line)
        {
            if ((uint)line > 7) throw new ArgumentOutOfRangeException(nameof(line));
            if (LogOn) Logger.Log($"MFP interrupt made by the board for line I{line}, channel {ChannelOfLine[line]}", Logger.LogLevel.Device);
            Receive(ChannelOfLine[line]);
        }

        /// <summary>
        /// The board makes an interrupt on the channel of timer C (channel 5), as a time-out of the timer would.
        /// </summary>
        public void TriggerTimerCInterrupt() => Receive(TimerCChannel);

        /// <summary>
        /// The board makes an interrupt on the receiver buffer full channel (channel 12).
        /// </summary>
        public void TriggerUSARTReceiveInterrupt() => Receive(ReceiveFullChannel);

        /// <summary>
        /// The board makes an interrupt on the receive error channel (channel 11). No flag of the receiver status
        /// register is set.
        /// </summary>
        public void TriggerUSARTReceiveError() => Receive(ReceiveErrorChannel);

        /// <summary>
        /// The board makes an interrupt on the transmit buffer empty channel (channel 10).
        /// </summary>
        public void TriggerUSARTTransmitInterrupt() => Receive(TransmitEmptyChannel);

        /// <summary>
        /// The board makes an interrupt on the transmit error channel (channel 9). No flag of the transmitter
        /// status register is set.
        /// </summary>
        public void TriggerUSARTTransmitError() => Receive(TransmitErrorChannel);

        /// <summary>
        /// The board sets a channel up and makes an interrupt on it in one step.
        /// </summary>
        /// <remarks>
        /// A help for a board, not a function of the chip. It does what a program does with four register writes
        /// and an interrupt on the channel: the high four bits of the vector register are set, the S bit is set
        /// (software end-of-interrupt mode, section 3.4.3, page 3-6), the channel is enabled and not masked, and
        /// its pending bit is set. <see cref="OnRegisterWrite"/> is not told, because the program wrote nothing.
        /// </remarks>
        /// <param name="channel">
        /// The channel, 0 to 15 (Table 3-1, page 3-1).
        /// </param>
        /// <param name="vectorBase">
        /// The value for the vector register; its high four bits are used.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="channel"/> is not 0 to 15.
        /// </exception>
        public void TriggerSoftwareInterrupt(int channel, byte vectorBase)
        {
            if ((uint)channel > 15) throw new ArgumentOutOfRangeException(nameof(channel));
            int bit = 1 << channel;
            _vector = (byte)((vectorBase & 0xF0) | SoftwareEndBit);
            _enabled |= bit;
            _unmasked |= bit;
            _pending |= bit;
            SettleRequest();
        }

        // An interrupt is received on a channel. Section 3.3.1, page 3-3: "a disabled channel is completely inactive;
        // interrupts received on the channel are ignored". Section 3.3.2, page 3-5: on an enabled channel the pending
        // bit is set.
        private void Receive(int channel)
        {
            int bit = 1 << channel;
            if ((_enabled & bit) == 0 || (_pending & bit) != 0) return;
            _pending |= bit;
            if (LogOn) Logger.Log($"MFP channel {channel} pending", Logger.LogLevel.Device);
            SettleRequest();
        }

        private bool IsEnabledChannel(int channel) => (_enabled & (1 << channel)) != 0;

        // The channels that ask for service now.
        //
        // Section 3.3.3, page 3-5: a pending channel asks only while its mask bit is set. Section 3.4.3, page 3-6:
        // "as long as the channel's in-service bit is set, no lower priority channel may request interrupt service
        // nor pass its vector", and the channel itself can become pending again but "no interrupt service request
        // is made until its in-service bit is cleared". So only channels above the highest in-service bit ask.
        // (Decision of Ronny: a request that comes while its in-service bit is set is passed on when the bit is
        // cleared; that follows from this, because every change settles the request line again.)
        private int Asking()
        {
            int asking = _pending & _unmasked;
            if (_inService != 0 && asking != 0)
            {
                int held = (2 << BitOperations.Log2((uint)_inService)) - 1;
                asking &= ~held;
            }

            return asking;
        }

        // Puts the IRQ output where the registers say, and tells a change. Section 2.1.4.1, page 2-3: clearing the
        // pending or the mask registers negates IRQ, and so does an acknowledge cycle "unless additional interrupts
        // are pending".
        private void SettleRequest()
        {
            bool asks = Asking() != 0;
            if (asks == _requestLine) return;
            _requestLine = asks;
            if (LogOn) Logger.Log(asks ? "MFP IRQ asserted" : "MFP IRQ negated", Logger.LogLevel.Device);
            OnIRQ?.Invoke(asks);
        }

        private byte Acknowledge()
        {
            // Section 2.1.4.2, page 2-3: the cycle begins only "if both IRQ and IEI are active". With IEI high a
            // device before this one in the chain answers; that device is not this chip's to ask.
            if (IEI) return NoVectorNumber;

            int asking = Asking();
            if (asking == 0) return DaisyChainCallback != null ? DaisyChainCallback() : NoVectorNumber;

            int channel = BitOperations.Log2((uint)asking);
            int bit = 1 << channel;
            _pending &= ~bit;
            if ((_vector & SoftwareEndBit) != 0) _inService |= bit;
            SettleRequest();
            return (byte)((_vector & 0xF0) | channel);
        }

        // Section 3.3.1, page 3-3: "Writing a zero to a bit of interrupt enable register A or B will cause the
        // corresponding bit of interrupt pending register A or B to be cleared", and the in-service bit stays.
        private void WriteEnable(int enabled)
        {
            _enabled = enabled;
            _pending &= enabled;
            SettleRequest();
        }

        // Section 3.3.2, page 3-5: a written zero clears the bit, "writing ones to IPRA and IPRB has no effect".
        private void ClearPending(int kept)
        {
            _pending &= kept;
            SettleRequest();
        }

        // Section 3.4.3, page 3-6: "bits in the in-service registers can only be cleared in software and not set".
        private void ClearInService(int kept)
        {
            _inService &= kept;
            SettleRequest();
        }

        private void WriteMask(int unmasked)
        {
            _unmasked = unmasked;
            SettleRequest();
        }

        // Figure 3-2, page 3-2. Bits 2 to 0: "Unused bits are read as zero" (decision of Ronny: they are not kept).
        // The S bit: "When the S bit is zero, the MFP is in the automatic end-of-interrupt mode and the in-service
        // register bits are forced low."
        //
        // Figure 3-4(c), page 3-4, says the opposite of the S bit (in-service set when "the S bit of the vector
        // register is a zero", cleared when it "is set"). Figure 3-2 and sections 3.4.1 to 3.4.3 (page 3-6) agree
        // with each other against it, so they are followed.
        private void WriteVector(byte value)
        {
            _vector = (byte)(value & VectorRegisterBits);
            if ((_vector & SoftwareEndBit) == 0)
            {
                _inService = 0;
                if (LogOn) Logger.Log("MFP VR: S=0, the in-service bits are held at zero", Logger.LogLevel.Device);
            }
            else if (LogOn)
            {
                Logger.Log("MFP VR: S=1, the in-service bits are in use", Logger.LogLevel.Device);
            }

            SettleRequest();
        }
    }
}
