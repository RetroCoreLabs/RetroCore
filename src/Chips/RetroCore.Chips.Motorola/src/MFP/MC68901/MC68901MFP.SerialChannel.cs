//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    // The serial channel (USART) of the MC68901 data sheet, Motorola, January 1984, section 6, pages 6-1 to 6-8.
    //
    // WHAT IS MODELLED. The channel works with whole characters. The board hands a received character over with
    // ReceiveSerialByte, and a character the program sends comes out through OnSerialByteTransmit. Modelled are the
    // five registers (SCR, UCR, RSR, TSR, UDR), the enable bits of the receiver and the transmitter, the two
    // buffers with their full and empty flags, the overrun of the receiver, the four interrupt channels, the
    // auto-turnaround, the loopback, the word length, and of the synchronous format the search for the sync
    // character, the match flag and the leaving out of sync characters.
    //
    // WHAT IS NOT MODELLED, because it needs the single bits on the line or the time they take:
    //  - The pins SI, SO, RC and TC, the divide-by-16 clock mode and its sampling (section 6.1, page 6-1).
    //  - Start and stop bits, and parity: a character handed over is taken as received without parity error and
    //    without frame error, so PE and FE are never set; UCR keeps the bits as written.
    //  - A received break (the B flag of RSR) and the character in progress flag (CIP): both read as zero.
    //  - The time a character takes on the line: a character leaves the moment it reaches the shift register.
    //    So the underrun of the transmitter is never seen (UE reads as zero; see Send), the synchronous format
    //    sends no sync characters to fill the line, and a break that the program sends (the B bit of TSR) only
    //    holds characters back and makes no END interrupts (section 6.3, page 6-6).
    //  - The DMA pins RR and TR (section 6.4, page 6-8).
    public partial class MC68901MFP
    {
        // SCR (Figure 6-1, page 6-2) and UCR (Figure 6-2, page 6-3).
        private byte _syncCharacter;
        private byte _serialControl;

        // RSR (Figure 6-3, page 6-4) and TSR (Figure 6-4, page 6-7), as a read gives them.
        private byte _receiverStatus;
        private byte _transmitterStatus;

        // The two halves of UDR: the receive buffer and the transmit buffer.
        private byte _receiveBuffer;
        private byte _transmitBuffer;

        // A character came while the receive buffer was full. The overrun flag follows when the buffer is read.
        private bool _overrunWaits;

        // Figure 6-2, page 6-3: bit 0 of UCR is unused and reads as zero; ST1 and ST0 both zero is the synchronous
        // format; WL1 and WL0 give the word length.
        private const byte SerialControlBits = 0xFE;
        private const byte StartStopBits = 0x18;
        private const int WordLengthShift = 5;

        // Figure 6-3, pages 6-4 and 6-5: the bits of RSR.
        private const byte ReceiveBufferFull = 0x80;
        private const byte OverrunError = 0x40;
        private const byte ParityError = 0x20;
        private const byte FrameError = 0x10;
        private const byte FoundOrBreak = 0x08;
        private const byte MatchOrInProgress = 0x04;
        private const byte SyncStripEnable = 0x02;
        private const byte ReceiverEnable = 0x01;

        // Figure 6-4, page 6-7: the bits of TSR.
        private const byte TransmitBufferEmpty = 0x80;
        private const byte UnderrunError = 0x40;
        private const byte AutoTurnaround = 0x20;
        private const byte EndOfTransmission = 0x10;
        private const byte SendBreak = 0x08;
        private const byte HighAndLow = 0x06;
        private const byte TransmitterEnable = 0x01;

        /// <summary>
        /// Hands over each character the transmitter sends.
        /// </summary>
        public event MfpSerialByteHandler? OnSerialByteTransmit;

        // The bits of a character that the word length keeps (Figure 6-2, page 6-3: 8, 7, 6 or 5 bits).
        private byte WordMask => (byte)(0xFF >> ((_serialControl >> WordLengthShift) & 3));

        private bool IsSynchronous => (_serialControl & StartStopBits) == 0;

        /// <summary>
        /// The board hands over one character that came in on the serial input, whole and without error.
        /// </summary>
        /// <remarks>
        /// Section 6.2, page 6-2: the character "will then be transferred to the receive buffer, assuming that the
        /// last word in the receiver buffer has been read. This transfer produces a buffer full interrupt". A
        /// disabled receiver takes nothing (Figure 6-3, page 6-5, RE).
        /// </remarks>
        /// <param name="data">
        /// The character. Bits above the word length are dropped.
        /// </param>
        public void ReceiveSerialByte(byte data)
        {
            if ((_receiverStatus & ReceiverEnable) == 0) return;

            // Figure 6-3, page 6-4, OE: "New data words will not be assembled until the RSR is read."
            if ((_receiverStatus & OverrunError) != 0) return;

            // Section 6.1.1, page 6-1: a shorter character has "zeros in the unused bit positions and a parity bit,
            // if parity is enabled". Where that parity bit stands is not said, and there is none here.
            byte word = (byte)(data & WordMask);
            bool matches = false;

            if (IsSynchronous)
            {
                matches = word == _syncCharacter;
                if ((_receiverStatus & FoundOrBreak) == 0)
                {
                    // Search mode (Figure 6-3, page 6-5, F/S): "The incoming data is compared to the synchronous
                    // character register (SCR) and the word length counter is disabled. The F/S bit will
                    // automatically be set when a match is found ... An interrupt will also be produced on the
                    // receive error channel." Whether the sync character that ends the search goes to the buffer
                    // is not said. Chosen: it does not; the words after it do.
                    if (!matches) return;
                    _receiverStatus |= FoundOrBreak;
                    ReceiverAsks(isError: true);
                    return;
                }

                // Figure 6-3, page 6-5, SS: "When this bit is a zero, data words that match the synchronous
                // character register will not be loaded into the receive buffer and no buffer full condition will
                // be produced." (The name of the bit, strip enable, reads the other way round; the text is
                // followed.)
                if (matches && (_receiverStatus & SyncStripEnable) == 0) return;
            }

            if ((_receiverStatus & ReceiveBufferFull) != 0)
            {
                // Figure 6-3, page 6-4, OE: "Neither the receive buffer nor the RSR is overwritten. The OE bit is
                // set after the receive buffer full condition is satisfied by reading the UDR."
                _overrunWaits = true;
                return;
            }

            // Section 6.2, page 6-2: "Each time a word is transferred to the receive buffer, its status information
            // is latched into the receiver status register". A character handed over whole has no parity and no
            // frame error; the M flag says whether it is the sync character (synchronous format only).
            _receiveBuffer = word;
            int status = _receiverStatus & ~(ParityError | FrameError | MatchOrInProgress);
            status |= ReceiveBufferFull;
            if (matches) status |= MatchOrInProgress;
            _receiverStatus = (byte)status;
            ReceiverAsks(isError: false);
        }

        // Section 6.2.1, page 6-4: "When a received word has an error associated with it and the error interrupt
        // channel is enabled, an interrupt will be generated on the error channel only. However, if the error
        // channel is disabled, an interrupt for an error condition will be generated on the buffer full interrupt
        // channel".
        private void ReceiverAsks(bool isError)
        {
            Receive(isError && IsEnabledChannel(ReceiveErrorChannel) ? ReceiveErrorChannel : ReceiveFullChannel);
        }

        // Figure 6-3, page 6-4, OE: "The OE bit is cleared by reading the RSR."
        private byte ReadReceiverStatus(bool look)
        {
            byte value = _receiverStatus;
            if (!look) _receiverStatus = (byte)(value & ~OverrunError);
            return value;
        }

        // A write to RSR. The program can write RE and SS, and in the synchronous format F/S ("In the synchronous
        // character format this bit can be set or cleared in software", Figure 6-3, page 6-5); the other bits are
        // flags of the receiver. RE at zero: "the receiver will be immediately disabled. All flags will be cleared."
        // The character in the receive buffer is not a flag and stays.
        private void WriteReceiverStatus(byte value)
        {
            int writable = ReceiverEnable | SyncStripEnable;
            if (IsSynchronous) writable |= FoundOrBreak;

            if ((value & ReceiverEnable) == 0)
            {
                _receiverStatus = (byte)(value & SyncStripEnable);
                _overrunWaits = false;
                return;
            }

            _receiverStatus = (byte)((_receiverStatus & ~writable) | (value & writable));
        }

        // A read of UDR gives the receive buffer. Figure 6-3, page 6-4, BF: "This bit is cleared when the receive
        // buffer is read by accessing the USART data register". An overrun that waited is shown now, and "this
        // error condition will generate an interrupt to the processor" (OE, same page).
        private byte ReadSerialData(bool look)
        {
            if (!look)
            {
                int status = _receiverStatus & ~ReceiveBufferFull;
                if (_overrunWaits) status |= OverrunError;
                _receiverStatus = (byte)status;
                if (_overrunWaits)
                {
                    _overrunWaits = false;
                    ReceiverAsks(isError: true);
                }
            }

            return _receiveBuffer;
        }

        // A write to UDR loads the transmit buffer. Figure 6-4, page 6-7, BE: "This bit is cleared when the transmit
        // buffer is reloaded by writing to the USART data register".
        private void WriteSerialData(byte value)
        {
            _transmitBuffer = value;
            _transmitterStatus = (byte)(_transmitterStatus & ~TransmitBufferEmpty);
            Send();
        }

        // Moves the character in the transmit buffer to the shift register and out, when the transmitter may.
        //
        // Section 6.3, page 6-6: "The data word will be transferred to an internal 8-bit shift register when the
        // last word in the shift register has been transmitted. This will produce a buffer empty condition." The
        // shift register is always free here, because a character leaves at once. "The transmit buffer can be
        // loaded prior to enabling the transmitter", and while the transmitter is disabled "any word in the
        // transmit buffer will not be transmitted and will remain in the buffer".
        //
        // Figure 6-4, page 6-7, B: a break is sent while the bit is set, and "when B is set, BE cannot be set"; the
        // bit "has no function in the synchronous character format".
        //
        // THE UNDERRUN. "If the transmitter completes the transmission of the word in the shift register before a
        // new word is written to the transmit buffer, an underrun error will occur." When that is depends on the
        // time the character takes, which only the transmitter clock on pin TC gives. No board here drives that
        // pin, so the chip cannot tell a program that was in time from one that was late. Chosen: UE is never set.
        private void Send()
        {
            int status = _transmitterStatus;
            if ((status & TransmitterEnable) == 0 || (status & TransmitBufferEmpty) != 0) return;
            if (!IsSynchronous && (status & SendBreak) != 0) return;

            _transmitterStatus = (byte)(status | TransmitBufferEmpty);
            byte word = (byte)(_transmitBuffer & WordMask);
            Receive(TransmitEmptyChannel);
            OnSerialByteTransmit?.Invoke(word);

            // Figure 6-4, page 6-7, H and L both set: "Loopback mode internally connects the transmitter output to
            // the receiver input".
            if ((_transmitterStatus & HighAndLow) == HighAndLow) ReceiveSerialByte(word);
        }

        // A write to TSR (Figure 6-4, page 6-7). The program writes AT, B, H, L and TE; BE, UE and END are flags.
        //
        // TE from 0 to 1: "The END bit is cleared by reenabling the transmitter." A character that waits in the
        // transmit buffer is sent.
        //
        // TE from 1 to 0: "When this bit is cleared, the transmitter is disabled. The UE bit will be cleared and the
        // END bit will be set." END is set at once, because no character is ever on its way here ("If no word is
        // being transmitted when the transmitter is disabled, the END bit will be set immediately"). The end
        // condition is one of the two that interrupt on the transmit error channel (section 6.3.1, page 6-6).
        // AT: "the receiver will be enabled automatically after the transmitter has been disabled ... This bit is
        // cleared at the end of the transmission."
        private void WriteTransmitterStatus(byte value)
        {
            const int Written = AutoTurnaround | SendBreak | HighAndLow | TransmitterEnable;
            int before = _transmitterStatus;
            int status = (before & ~Written) | (value & Written);

            if ((before & TransmitterEnable) == 0 && (value & TransmitterEnable) != 0)
            {
                status &= ~EndOfTransmission;
            }

            _transmitterStatus = (byte)status;

            if ((before & TransmitterEnable) != 0 && (value & TransmitterEnable) == 0)
            {
                bool turnsAround = (status & AutoTurnaround) != 0;
                DisableTransmitter();
                if (turnsAround) _receiverStatus |= ReceiverEnable;
                Receive(TransmitErrorChannel);
            }

            Send();
        }

        // What disabling does to TSR, by a write or by a reset (Figure 6-4, page 6-7): TE and UE cleared, END set,
        // AT cleared.
        private void DisableTransmitter()
        {
            int status = _transmitterStatus & ~(TransmitterEnable | UnderrunError | AutoTurnaround);
            _transmitterStatus = (byte)(status | EndOfTransmission);
        }

        // Section 6.1.2, page 6-2: "unused bits in the synchronous character register are zeroed out", which is why
        // the register is "typically written after the data word length is selected". The word length of the moment
        // of the write is used; a later change of UCR does not touch the register.
        private void WriteSyncCharacter(byte value)
        {
            _syncCharacter = (byte)(value & WordMask);
        }

        // Figure 6-2, page 6-3: "Unused bit read as zero".
        private void WriteSerialControl(byte value)
        {
            _serialControl = (byte)(value & SerialControlBits);
        }

        // The serial channel's part of a reset (section 2.2.3, page 2-8): SCR, UCR and RSR are cleared, "the USART
        // receiver and transmitter are disabled", and UDR and TSR are among the registers that are not cleared.
        // Decision of Ronny, from Figure 6-4: TSR keeps its bits, but the disabling of a transmitter that was
        // enabled does to them what it always does (TE, UE and AT cleared, END set); a transmitter that was already
        // disabled keeps the whole register. Both halves of UDR stay.
        private void ResetSerialChannel()
        {
            _syncCharacter = 0;
            _serialControl = 0;
            _receiverStatus = 0;
            _overrunWaits = false;
            if ((_transmitterStatus & TransmitterEnable) != 0) DisableTransmitter();
        }
    }
}
