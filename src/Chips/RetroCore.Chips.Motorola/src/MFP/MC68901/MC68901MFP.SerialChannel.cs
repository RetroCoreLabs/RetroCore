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
    // THE TIME A CHARACTER TAKES. The transmitter has it when the board says which timer output is wired to the
    // transmitter clock pin TC (TransmitterClockSource). Each cycle of that output is one cycle of TC, and a
    // character stays in the shift register for the number of cycles its bits take (CharacterClockCycles). With
    // that come the underrun, the end of transmission after the character on its way, and the sync character as
    // fill. A board that names no clock gets a character out the moment it reaches the shift register, and never
    // an underrun.
    //
    // WHAT IS NOT MODELLED, because it needs the single bits on the line:
    //  - The pins SI, SO and RC, the sampling in the divide-by-16 mode (section 6.1, page 6-1), and a clock on TC
    //    that does not come from one of the chip's timers.
    //  - Parity and frame errors: a character handed over is taken as received without them, so PE and FE are
    //    never set; UCR keeps the bits as written, and the parity bit only counts in the time of a character.
    //  - A received break (the B flag of RSR) and the character in progress flag (CIP): both read as zero.
    //  - The time a received character takes: the board hands it over whole.
    //  - A break that the program sends (the B bit of TSR) holds characters back, but is not sent as break
    //    characters with an END interrupt "at every normal character boundary" (section 6.3, page 6-6).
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

        // The timer whose output is the transmitter clock, or NoTransmitClock.
        private int _transmitClockTimer = NoTransmitClock;

        // The transmit shift register: true while a character is on its way, the character, and the cycles of
        // the transmitter clock it still takes.
        private bool _shifting;
        private byte _shiftWord;
        private int _clockCyclesLeft;

        // The transmitter was disabled while a character was on its way: the end of transmission follows it.
        private bool _endsAfterCharacter;

        // The transmitter was enabled and has sent nothing since: the next character has one bit before it.
        private bool _oneBitFirst;

        private const int NoTransmitClock = -1;

        // Figure 6-2, page 6-3: the bits of UCR. Bit 0 is unused and reads as zero; ST1 and ST0 both zero is the
        // synchronous format; WL1 and WL0 give the word length.
        private const byte SerialControlBits = 0xFE;
        private const byte DivideBySixteen = 0x80;
        private const int WordLengthShift = 5;
        private const byte StartStopBits = 0x18;
        private const int StartStopShift = 3;
        private const byte ParityEnable = 0x04;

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
        /// Hands over each character the transmitter has sent: at the end of its time when the transmitter clock
        /// is known, else the moment it reaches the shift register.
        /// </summary>
        public event MfpSerialByteHandler? OnSerialByteTransmit;

        /// <summary>
        /// What the board has wired to the transmitter clock pin TC. Set once, when the board is built.
        /// </summary>
        /// <remarks>
        /// Section 2.1.7.4, page 2-5: the clock "may be supplied by the timer output lines". With a timer output
        /// named here a character takes its time on the line; see <see cref="MfpSerialClockSource"/>.
        /// </remarks>
        public MfpSerialClockSource TransmitterClockSource
        {
            get => (MfpSerialClockSource)(_transmitClockTimer + 1);
            set => _transmitClockTimer = (int)value - 1;
        }

        // The bits of a character that the word length keeps (Figure 6-2, page 6-3: 8, 7, 6 or 5 bits).
        private byte WordMask => (byte)(0xFF >> ((_serialControl >> WordLengthShift) & 3));

        private bool IsSynchronous => (_serialControl & StartStopBits) == 0;

        // Figure 6-4, page 6-7, H and L both set: "Loopback mode internally connects the transmitter output to the
        // receiver input and the transmitter clock to the receiver clock internally."
        private bool IsLoopback => (_transmitterStatus & HighAndLow) == HighAndLow;

        /// <summary>
        /// The board hands over one character that came in on the serial input (pin SI), whole and without error.
        /// </summary>
        /// <remarks>
        /// Section 6.2, page 6-2: the character "will then be transferred to the receive buffer, assuming that the
        /// last word in the receiver buffer has been read. This transfer produces a buffer full interrupt". A
        /// disabled receiver takes nothing (Figure 6-3, page 6-5, RE). In the loopback mode the character is not
        /// taken either: "The receiver clock (RC) and the serial input (SI) are not used" (Figure 6-4, page 6-7).
        /// </remarks>
        /// <param name="data">
        /// The character. Bits above the word length are dropped.
        /// </param>
        public void ReceiveSerialByte(byte data)
        {
            if (IsLoopback) return;
            TakeFromLine(data);
        }

        // A character has come to the end of the receiver's shift register, from pin SI or, in the loopback mode,
        // from the transmitter.
        private void TakeFromLine(byte data)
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

                // F/S IS NOT CLEARED BY A WORD THAT DOES NOT MATCH. The list under the bit (page 6-5) has
                // "CLEARED ... b) Incoming word does not match synchronous character", but the text of the bit
                // names only two ways to change it: software, and "automatically be set when a match is found".
                // Section 6.1.2, page 6-2, says "Once synchronization is established, incoming data is clocked
                // into the receiver". If the first data word put the receiver back into the search, no data word
                // could ever be received. So the list line is read as the state of the search itself: the bit
                // stays cleared while the incoming words do not match.

                // Figure 6-3, page 6-5, SS: "When this bit is a zero, data words that match the synchronous
                // character register will not be loaded into the receive buffer and no buffer full condition will
                // be produced. When this bit is a one, data words that match the synchronous character register
                // will be transferred to the receive buffer and a buffer full condition will be produced." The
                // name of the bit, synchronous strip enable, reads the other way round; the printed sentence is
                // followed (decision of Ronny).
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
        // channel along with interrupts produced by the buffer full condition." Kept as printed (decision of
        // Ronny); the tests ErrorChannelOff_Overrun_AsksOnBufferFullChannel and
        // ErrorChannelOff_SyncFound_AsksOnBufferFullChannel hold it.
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
            LoadShiftRegister();
        }

        // Moves the character in the transmit buffer to the shift register, when the transmitter may.
        //
        // Section 6.3, page 6-6: "The data word will be transferred to an internal 8-bit shift register when the
        // last word in the shift register has been transmitted. This will produce a buffer empty condition."
        // "The transmit buffer can be loaded prior to enabling the transmitter", and while the transmitter is
        // disabled "any word in the transmit buffer will not be transmitted and will remain in the buffer".
        //
        // Figure 6-4, page 6-7, B: a break is sent while the bit is set, and "when B is set, BE cannot be set"; the
        // bit "has no function in the synchronous character format".
        private void LoadShiftRegister()
        {
            int status = _transmitterStatus;
            if ((status & TransmitterEnable) == 0 || (status & TransmitBufferEmpty) != 0 || _shifting) return;
            if (!IsSynchronous && (status & SendBreak) != 0) return;

            _transmitterStatus = (byte)(status | TransmitBufferEmpty);
            byte word = (byte)(_transmitBuffer & WordMask);
            Receive(TransmitEmptyChannel);

            if (_transmitClockTimer == NoTransmitClock)
            {
                // No clock on TC that the chip knows of: the character is out at once, and the shift register is
                // free again before the program can be late with the next one.
                HandOver(word);
                return;
            }

            _shifting = true;
            _shiftWord = word;
            _clockCyclesLeft = CharacterClockCycles();
        }

        // The cycles of the transmitter clock one character takes.
        //
        // Figure 6-2, page 6-3. CLK: "When this bit is zero, data will be clocked into and out of the receiver and
        // transmitter at the frequency of their respective clocks. When this bit is a one, ... at one sixteenth the
        // frequency". WL1, WL0: the word is 8, 7, 6 or 5 bits "exclusive of start bits, stop bits, and parity".
        // ST1, ST0: no start and stop bit (synchronous), or one start bit with 1, 1 1/2 or 2 stop bits. PE: a
        // parity bit is "calculated and inserted during data transmission".
        //
        // 1 1/2 stop bits are "only used with divide-by-16 clock mode", where they are 24 cycles. What the chip
        // does with them in the divide-by-one mode is not said. Chosen: two whole cycles.
        //
        // Section 6.3, page 6-6: "a one bit will always be transmitted prior to the word in the transmit shift
        // register when the transmitter is first enabled", so the first character after the enabling takes one
        // bit more.
        private int CharacterClockCycles()
        {
            int perBit = (_serialControl & DivideBySixteen) != 0 ? 16 : 1;
            int bits = 8 - ((_serialControl >> WordLengthShift) & 3);
            if ((_serialControl & ParityEnable) != 0) bits++;

            int cycles = bits * perBit;
            switch ((_serialControl & StartStopBits) >> StartStopShift)
            {
                case 1: cycles += 2 * perBit; break;
                case 2: cycles += perBit + (perBit == 16 ? 24 : 2); break;
                case 3: cycles += 3 * perBit; break;
                default: break;
            }

            if (_oneBitFirst)
            {
                _oneBitFirst = false;
                cycles += perBit;
            }

            return cycles;
        }

        // One cycle of the transmitter clock: the timer output that the board wired to TC went high. Called from
        // the timer's time-out, so the character time runs on the same clock of the scheduler as the timers, and
        // a sleeping chip is awake for it: it never sleeps through a time-out.
        private void TransmitClockCycle()
        {
            if (!_shifting || --_clockCyclesLeft > 0) return;

            _shifting = false;
            HandOver(_shiftWord);

            if (_endsAfterCharacter)
            {
                // Section 6.3, page 6-6: "When the transmitter is disabled, any word currently being transmitted
                // will continue to completion", and "no underrun condition will be generated when the word in
                // transmission is completed".
                _endsAfterCharacter = false;
                EndTransmission();
                return;
            }

            int status = _transmitterStatus;
            bool sendsBreak = !IsSynchronous && (status & SendBreak) != 0;
            if ((status & TransmitBufferEmpty) == 0 && !sendsBreak)
            {
                LoadShiftRegister();
                return;
            }

            // Section 6.3, page 6-6: "If the buffer is still empty at the end of the break, an underrun condition
            // will exist" - at the end of the break, so not here.
            if (sendsBreak) return;

            // Figure 6-4, page 6-7, UE: "This bit is set when the word in the transmit shift register has been
            // transmitted before a new word is loaded into the transmit buffer." Section 6.3.1, page 6-6: the
            // transmit error channel "indicates an underrun or end condition".
            Underrun();

            // Section 6.3, page 6-6: "In the asynchronous character format, the transmitter will send a mark until
            // the transmit buffer is written. In the synchronous character format, the transmitter will
            // continuously send the synchronous character." Section 6.1.2, page 6-2: "The synchronous word will be
            // continuously transmitted during an underrun condition." Each of these fill characters is a word in
            // the shift register that ends with the buffer still empty, so by the sentence of UE above each one
            // sets the flag again; the data sheet does not say it of fill characters in so many words.
            if (IsSynchronous)
            {
                _shifting = true;
                _shiftWord = _syncCharacter;
                _clockCyclesLeft = CharacterClockCycles();
            }
        }

        private void Underrun()
        {
            _transmitterStatus |= UnderrunError;
            Receive(TransmitErrorChannel);
        }

        // A character has left the shift register: the board gets it, and in the loopback mode the receiver.
        private void HandOver(byte word)
        {
            OnSerialByteTransmit?.Invoke(word);
            if (IsLoopback) TakeFromLine(word);
        }

        // Figure 6-4, page 6-7, UE: "This bit is cleared by reading the TSR or by disabling the transmitter."
        private byte ReadTransmitterStatus(bool look)
        {
            byte value = _transmitterStatus;
            if (!look) _transmitterStatus = (byte)(value & ~UnderrunError);
            return value;
        }

        // A write to TSR (Figure 6-4, page 6-7). The program writes AT, B, H, L and TE; BE, UE and END are flags.
        //
        // TE from 0 to 1: "The END bit is cleared by reenabling the transmitter." A character that waits in the
        // transmit buffer is sent. If a character of before the disabling is still on its way, the data sheet
        // does not say what happens to its end of transmission. Chosen: none follows; the character ends as any
        // other.
        //
        // TE from 1 to 0: "When this bit is cleared, the transmitter is disabled. The UE bit will be cleared and the
        // END bit will be set." END: "When the transmitter is disabled while a character is being transmitted, the
        // END will be set after the character transmission is complete. If no word is being transmitted when the
        // transmitter is disabled, the END bit will be set immediately."
        //
        // B from 1 to 0 (asynchronous format): section 6.3, page 6-6: "Any character in the transmit buffer at the
        // start of a break will be transmitted when the break is terminated ... If the buffer is still empty at the
        // end of the break, an underrun condition will exist." The underrun needs the character time like any
        // other, so a board without a transmitter clock does not get it.
        private void WriteTransmitterStatus(byte value)
        {
            const int Written = AutoTurnaround | SendBreak | HighAndLow | TransmitterEnable;
            int before = _transmitterStatus;
            int status = (before & ~Written) | (value & Written);
            bool wasEnabled = (before & TransmitterEnable) != 0;
            bool isEnabled = (value & TransmitterEnable) != 0;

            if (!wasEnabled && isEnabled)
            {
                status &= ~EndOfTransmission;
                _endsAfterCharacter = false;
                _oneBitFirst = true;
            }

            if (wasEnabled && !isEnabled) status &= ~UnderrunError;
            _transmitterStatus = (byte)status;

            if (wasEnabled && !isEnabled)
            {
                if (_shifting) _endsAfterCharacter = true;
                else EndTransmission();
                return;
            }

            bool breakEnded = (before & SendBreak) != 0 && (value & SendBreak) == 0 && !IsSynchronous;
            bool bufferEmpty = (status & TransmitBufferEmpty) != 0;
            if (breakEnded && isEnabled && bufferEmpty && !_shifting && _transmitClockTimer != NoTransmitClock)
            {
                Underrun();
                return;
            }

            LoadShiftRegister();
        }

        // The end of a transmission: the transmitter is disabled and no character is on its way any more.
        //
        // Figure 6-4, page 6-7. END is set, and the end condition interrupts on the transmit error channel (section
        // 6.3.1, page 6-6). AT: "the receiver will be enabled automatically after the transmitter has been disabled
        // and the last character being transmitted is completed. This bit is cleared at the end of the
        // transmission."
        private void EndTransmission()
        {
            int status = _transmitterStatus | EndOfTransmission;
            if ((status & AutoTurnaround) != 0)
            {
                status &= ~AutoTurnaround;
                _receiverStatus |= ReceiverEnable;
            }

            _transmitterStatus = (byte)status;
            Receive(TransmitErrorChannel);
        }

        // Section 6.1.2, page 6-2: "unused bits in the synchronous character register are zeroed out", which is why
        // the register is "typically written after the data word length is selected". The word length of the moment
        // of the write is used; a later change of UCR does not touch the register.
        private void WriteSyncCharacter(byte value)
        {
            _syncCharacter = (byte)(value & WordMask);
        }

        // Figure 6-2, page 6-3: "Unused bit read as zero". A character on its way keeps the time it was given
        // when it reached the shift register; what a change of the format does to it is not said.
        private void WriteSerialControl(byte value)
        {
            _serialControl = (byte)(value & SerialControlBits);
        }

        // The serial channel's part of a reset (section 2.2.3, page 2-8): SCR, UCR and RSR are cleared, "the USART
        // receiver and transmitter are disabled", and UDR and TSR are among the registers that are not cleared.
        // Decision of Ronny, from Figure 6-4: TSR keeps its bits, but the disabling of a transmitter that was
        // enabled does to them what it always does (TE, UE and AT cleared, END set); a transmitter that was already
        // disabled keeps the whole register. Both halves of UDR stay. A character on its way is lost: the data
        // sheet does not say what becomes of it, and a reset that lets it run on would be no reset. No interrupt
        // is made, because the reset disables every channel.
        private void ResetSerialChannel()
        {
            _syncCharacter = 0;
            _serialControl = 0;
            _receiverStatus = 0;
            _overrunWaits = false;
            _shifting = false;
            _endsAfterCharacter = false;
            _oneBitFirst = false;

            if ((_transmitterStatus & TransmitterEnable) != 0)
            {
                int status = _transmitterStatus & ~(TransmitterEnable | UnderrunError | AutoTurnaround);
                _transmitterStatus = (byte)(status | EndOfTransmission);
            }
        }
    }
}
