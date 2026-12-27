//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Smc.COM.COM2601
{
    /// <summary>
    /// SMC COM2601 Universal Synchronous Receiver/Transmitter (USRT).
    /// </summary>
    /// <remarks>
    /// Source: Standard Microsystems COM2601 data sheet (catalogue pages 91-98): pin functions,
    /// receiver and transmitter flow charts, and the timing diagram notes. Every behaviour below
    /// cites the pin or note it comes from.
    ///
    /// The chip is modelled at the level of its pins: the card drives the strobes (CS, RSS, TSS,
    /// TDS, RDAR, RR) and the two serial clocks (TCP, RCP), and reads the flag outputs (TBMT, SCT,
    /// RDA, ROR, RPE, SCR) and the receiver data outputs RD1-RD8. Characters move through the
    /// shift registers one bit per clock, and the sync search compares the shift register with
    /// the receiver sync register after EVERY received bit, as the data sheet describes.
    ///
    /// What the data sheet does NOT say, and is therefore left to fail loudly or marked here:
    /// - The order bits leave and enter the shift registers is not stated. LSB first is used
    ///   (ASSUMPTION; see BUGS.md "COM2601 serial bit order"). A loop-back or a link between two
    ///   of these chips is unaffected; a link to real hardware depends on it.
    /// - Whether the parity bit takes part in the sync comparison is not stated in words; the
    ///   timing diagram and the "unused bus inputs" note give the data-bits-only rule used in
    ///   <see cref="ReceiveClock"/> (INFERRED, evidence there).
    /// - The power-on state of the transmitter is not stated. The transmitter data buffer starts
    ///   empty (TBMT high) because nothing has been strobed into it (ASSUMPTION, BUGS.md).
    /// - The one-bit delay between "character in the buffer" and RDA (timing note 3) is modelled;
    ///   the 1-2.5 microsecond propagation delays inside a bit time are not.
    /// </remarks>
    public sealed class COM2601
    {
        #region Fields

        // ---- control bits register (loaded by CS, pin 39) ----
        private int _dataBits = 8;
        private ControlBits _control;

        // ---- sync registers (RSS pin 21, TSS pin 18) ----
        private byte _receiverSync;
        private byte _transmitterSync;

        // ---- transmitter ----
        private byte _transmitterDataBuffer;
        private int _transmitterShift;
        private int _transmitterBitIndex;
        private int _transmitterCharacterLength;

        // ---- receiver ----
        private int _receiverShift;
        private int _receiverBitsShifted;
        private byte _receiverBuffer;

        // ---- flag outputs (TBMT, SCT, RDA, ROR, RPE, SCR), one bit per pin ----
        // Power-on: the transmitter data buffer is empty (TBMT high, see class remarks).
        private OutputPins _outputs = OutputPins.TransmitterBufferEmpty;

        // ---- receiver state that is not on a pin ----
        // Power-on: search mode; the data sheet asks for an RR pulse, which the card gives.
        private ReceiverStates _receiverState = ReceiverStates.SearchMode;

        #endregion Fields

        #region Delegates and events

        /// <summary>
        /// The transmitter has just loaded its shift register with the next character (timing
        /// note 1: at the start of the last bit of the character before it).
        /// </summary>
        /// <param name="character">
        /// The character, data bits only.
        /// </param>
        /// <param name="fromSyncRegister">
        /// True when it came from the transmitter sync register
        /// (SCT high), false when it came from the data buffer.
        /// </param>
        public delegate void TransmitterCharacterLoaded(byte character, bool fromSyncRegister);

        /// <summary>
        /// Raised each time the transmitter shift register is loaded.
        /// </summary>
        public event TransmitterCharacterLoaded? OnTransmitterCharacterLoaded;

        #endregion Delegates and events

        #region Constructors

        /// <summary>
        /// Create the chip. The shift registers are empty and the receiver is in search mode;
        /// the data sheet asks for an RR pulse after power-on, which the owning card gives.
        /// </summary>
        public COM2601()
        {
            _transmitterCharacterLength = CharacterLength;
            _transmitterBitIndex = _transmitterCharacterLength; // nothing loaded yet: the first clock loads
        }

        #endregion Constructors

        #region Properties

        /// <summary>
        /// TBMT (pin 2): high when the transmitter data buffer may be loaded.
        /// </summary>
        public bool TransmitterBufferEmpty => (_outputs & OutputPins.TransmitterBufferEmpty) != 0;

        /// <summary>
        /// SCT (pin 5): the character now in the transmitter shift register came from the
        /// transmitter sync register because TDS was not pulsed in time.
        /// </summary>
        public bool SyncCharacterTransmitted => (_outputs & OutputPins.SyncCharacterTransmitted) != 0;

        /// <summary>
        /// RDA (pin 26): a whole character is in the receiver buffer register.
        /// </summary>
        public bool ReceiverDataAvailable => (_outputs & OutputPins.ReceiverDataAvailable) != 0;

        /// <summary>
        /// ROR (pin 27): the previous character was not read before this one arrived.
        /// </summary>
        public bool ReceiverOverrun => (_outputs & OutputPins.ReceiverOverrun) != 0;

        /// <summary>
        /// RPE (pin 16): the received parity bit does not agree with the selected parity.
        /// </summary>
        public bool ReceiverParityError => (_outputs & OutputPins.ReceiverParityError) != 0;

        /// <summary>
        /// SCR (pin 17): the character in the receiver buffer equals the receiver sync register.
        /// </summary>
        public bool SyncCharacterReceived => (_outputs & OutputPins.SyncCharacterReceived) != 0;

        /// <summary>
        /// All six flag output pins as one value, one bit per pin.
        /// </summary>
        public OutputPins Outputs => _outputs;

        /// <summary>
        /// RD1-RD8 (pins 35-28) with RDE high: the receiver buffer register, right-justified,
        /// unused high bits low (pin description 28-35).
        /// </summary>
        public byte ReceivedData => _receiverBuffer;

        /// <summary>
        /// True while the receiver is still hunting for a sync character (bit phase).
        /// </summary>
        public bool ReceiverSearchMode => (_receiverState & ReceiverStates.SearchMode) != 0;

        /// <summary>
        /// Data bits per character selected by NDB1/NDB2 (5-8).
        /// </summary>
        public int DataBits => _dataBits;

        /// <summary>
        /// True when a parity bit is sent and expected (NPB low).
        /// </summary>
        public bool ParityEnabled => (_control & ControlBits.ParityEnabled) != 0;

        /// <summary>
        /// True for even parity, false for odd (POE), meaningful only with parity enabled.
        /// </summary>
        public bool EvenParity => (_control & ControlBits.EvenParity) != 0;

        /// <summary>
        /// Bits on the line per character: the data bits plus a parity bit when enabled.
        /// </summary>
        private int CharacterLength => _dataBits + (ParityEnabled ? 1 : 0);

        private int DataMask => (1 << _dataBits) - 1;

        #endregion Properties

        #region Public methods

        /// <summary>
        /// CS (pin 39) pulsed high: load the control bits register.
        /// </summary>
        /// <param name="ndb1">
        /// NDB1 (pin 38) level.
        /// </param>
        /// <param name="ndb2">
        /// NDB2 (pin 36) level.
        /// </param>
        /// <param name="npb">
        /// NPB (pin 37) level: high = no parity bit.
        /// </param>
        /// <param name="poe">
        /// POE (pin 40) level: high = even parity, low = odd.
        /// </param>
        public void ControlStrobe(bool ndb1, bool ndb2, bool npb, bool poe)
        {
            // Pins 36/38 truth table: NDB2 NDB1 = LL 5, LH 6, HL 7, HH 8 data bits.
            _dataBits = 5 + (ndb2 ? 2 : 0) + (ndb1 ? 1 : 0);
            // Pin 37 / pin 40 table: NPB high = no parity; else POE low = odd, high = even.
            _control = 0;
            if (!npb)
                _control |= ControlBits.ParityEnabled;
            if (poe)
                _control |= ControlBits.EvenParity;
            if (npb)
                _outputs &= ~OutputPins.ReceiverParityError; // pin 37: "the RPE output is forced to a low-level"
        }

        /// <summary>
        /// RSS (pin 21): load DB1-DB8 into the receiver sync register.
        /// </summary>
        /// <param name="data">
        /// DB1 (LSB) to DB8.
        /// </param>
        public void ReceiverSyncStrobe(byte data) => _receiverSync = data;

        /// <summary>
        /// TSS (pin 18): load DB1-DB8 into the transmitter sync register.
        /// </summary>
        /// <param name="data">
        /// DB1 (LSB) to DB8.
        /// </param>
        public void TransmitterSyncStrobe(byte data) => _transmitterSync = data;

        /// <summary>
        /// TDS (pin 20): load DB1-DB8 into the transmitter data buffer register; TBMT goes low.
        /// </summary>
        /// <param name="data">
        /// DB1 (LSB) to DB8.
        /// </param>
        public void TransmitterDataStrobe(byte data)
        {
            _transmitterDataBuffer = data;
            _outputs &= ~OutputPins.TransmitterBufferEmpty;
        }

        /// <summary>
        /// RDAR (pin 24) pulsed high: reset RDA.
        /// </summary>
        public void ReceiverDataAvailableReset() => _outputs &= ~OutputPins.ReceiverDataAvailable;

        /// <summary>
        /// RR (pin 15) pulsed high then low. High resets RDA, SCR, ROR and RPE; the high-to-low
        /// transition puts the receiver into search mode (bit phase).
        /// </summary>
        public void ReceiverReset()
        {
            _outputs &= ~(OutputPins.ReceiverDataAvailable | OutputPins.SyncCharacterReceived
                        | OutputPins.ReceiverOverrun | OutputPins.ReceiverParityError);
            _receiverState = ReceiverStates.SearchMode; // also drops an RDA still on its way (pending)
            _receiverShift = 0;
            _receiverBitsShifted = 0;
        }

        /// <summary>
        /// One positive-going edge of TCP (pin 19): shift the next bit out on TSO (pin 3).
        /// </summary>
        /// <returns>
        /// The TSO level for this bit time (0 or 1).
        /// </returns>
        public int TransmitClock()
        {
            if (_transmitterBitIndex >= _transmitterCharacterLength)
                LoadTransmitterShiftRegister(); // first clock after power-on

            int bit = (_transmitterShift >> _transmitterBitIndex) & 1;
            _transmitterBitIndex++;

            // Timing note 1: the shift register is loaded with the next character at the clock
            // transition that starts the LAST bit of the current character, and TBMT rises
            // then. So the choice between data buffer and sync register is made here, while the
            // last bit is still going out.
            if (_transmitterBitIndex == _transmitterCharacterLength)
                LoadTransmitterShiftRegister();

            return bit;
        }

        /// <summary>
        /// One negative-going edge of RCP (pin 23): shift the RSI level (pin 22) into the
        /// receiver shift register.
        /// </summary>
        /// <param name="bit">
        /// The RSI level (0 or 1).
        /// </param>
        public void ReceiveClock(int bit)
        {
            // Timing note 3: RDA rises at the negative clock edge AFTER the one that moved the
            // character into the buffer.
            if ((_receiverState & ReceiverStates.DataAvailablePending) != 0)
            {
                _outputs |= OutputPins.ReceiverDataAvailable;
                _receiverState &= ~ReceiverStates.DataAvailablePending;
            }

            int length = CharacterLength;
            // LSB first (see class remarks): each new bit enters at the top and shifts down, so
            // after "length" bits the first bit received is bit 0.
            _receiverShift = (_receiverShift >> 1) | ((bit & 1) << (length - 1));
            _receiverBitsShifted++;

            if ((_receiverState & ReceiverStates.SearchMode) != 0)
            {
                // Pin 15 / receiver flow chart: compare after every bit; a sync character is
                // found when the receiver sync register and shift register are identical.
                //
                // With a parity bit: the timing diagram (catalogue page 52) is drawn for "5 data
                // bits and a parity bit" and shows RR, a sync hunt, and SCR rising at the end of
                // the sync character's LAST bit, the parity bit. So the hunt runs with parity on
                // and the window is the whole character (data bits, then parity). Only the data
                // bits are compared: INFERRED from pins 7-14, "unused bus inputs may be in either
                // logic state" (the sync register holds data bits only), and confirmed by TPE
                // SYNC-MODEM-B00, which hunts for 017 with 7 data bits and odd parity while
                // writing bit 7 = 0 (the parity bit of 017 is 1): if the parity bit were compared,
                // that test could never find sync on any card.
                // The parity bit of the sync character is checked like any other (RPE).
                if (_receiverBitsShifted >= length && (_receiverShift & DataMask) == (_receiverSync & DataMask))
                {
                    _receiverState &= ~ReceiverStates.SearchMode;
                    int syncParityBit = ParityEnabled ? (_receiverShift >> _dataBits) & 1 : 0;
                    TransferToReceiverBuffer((byte)(_receiverShift & DataMask), syncParityBit);
                    _receiverBitsShifted = 0;
                }
                return;
            }

            if (_receiverBitsShifted < length)
                return;

            _receiverBitsShifted = 0;
            byte character = (byte)(_receiverShift & DataMask);
            int parityBit = ParityEnabled ? (_receiverShift >> _dataBits) & 1 : 0;
            TransferToReceiverBuffer(character, parityBit);
        }

        #endregion Public methods

        #region Private methods

        private void LoadTransmitterShiftRegister()
        {
            // A new control setting takes effect at the next character boundary.
            _transmitterCharacterLength = CharacterLength;

            byte character;
            if ((_outputs & OutputPins.TransmitterBufferEmpty) == 0)
            {
                // Pin 3: TDS was pulsed during the character just sent, so the next character is
                // taken from the data buffer. SCT goes low; the buffer is free again (TBMT high).
                character = _transmitterDataBuffer;
                _outputs |= OutputPins.TransmitterBufferEmpty;
                _outputs &= ~OutputPins.SyncCharacterTransmitted;
            }
            else
            {
                // Pins 3 and 5: no TDS, so the next character is the transmitter sync register
                // and SCT goes high.
                character = _transmitterSync;
                _outputs |= OutputPins.SyncCharacterTransmitted;
            }

            int data = character & DataMask;
            int shift = data;
            if (ParityEnabled)
                shift |= ParityBitFor(data) << _dataBits;

            _transmitterShift = shift;
            _transmitterBitIndex = 0;
            OnTransmitterCharacterLoaded?.Invoke((byte)data, SyncCharacterTransmitted);
        }

        private void TransferToReceiverBuffer(byte character, int parityBit)
        {
            // Pin 27: overrun if the previous character was not read (RDA still set, or about
            // to be set) when this one moves into the buffer.
            bool overrun = (_outputs & OutputPins.ReceiverDataAvailable) != 0
                        || (_receiverState & ReceiverStates.DataAvailablePending) != 0;
            _outputs &= ~(OutputPins.ReceiverOverrun | OutputPins.SyncCharacterReceived | OutputPins.ReceiverParityError);
            if (overrun)
                _outputs |= OutputPins.ReceiverOverrun;
            _receiverBuffer = character;
            // Pin 17: SCR is set each time the buffer gets a character equal to the receiver
            // sync register, and reset the next time it gets one that is not.
            if (character == (_receiverSync & DataMask))
                _outputs |= OutputPins.SyncCharacterReceived;
            // Pin 16 (pin 37: forced low with no parity).
            if (ParityEnabled && parityBit != ParityBitFor(character))
                _outputs |= OutputPins.ReceiverParityError;
            _receiverState |= ReceiverStates.DataAvailablePending;
        }

        /// <summary>
        /// The parity bit that makes the character odd or even as selected by POE.
        /// </summary>
        private int ParityBitFor(int data)
        {
            int ones = 0;
            for (int i = 0; i < _dataBits; i++)
                ones += (data >> i) & 1;
            int bitForEven = ones & 1;            // makes the total number of ones even
            return EvenParity ? bitForEven : bitForEven ^ 1;
        }

        #endregion Private methods

        #region Nested types

        /// <summary>
        /// The six flag output pins of the chip, one bit each.
        /// </summary>
        [Flags]
        public enum OutputPins : byte
        {
            /// <summary>
            /// TBMT (pin 2): the transmitter data buffer may be loaded.
            /// </summary>
            TransmitterBufferEmpty = 1 << 0,

            /// <summary>
            /// SCT (pin 5): the character in the transmitter shift register came from the sync register.
            /// </summary>
            SyncCharacterTransmitted = 1 << 1,

            /// <summary>
            /// RDA (pin 26): a whole character is in the receiver buffer register.
            /// </summary>
            ReceiverDataAvailable = 1 << 2,

            /// <summary>
            /// ROR (pin 27): the previous character was not read before this one arrived.
            /// </summary>
            ReceiverOverrun = 1 << 3,

            /// <summary>
            /// RPE (pin 16): the received parity bit is wrong.
            /// </summary>
            ReceiverParityError = 1 << 4,

            /// <summary>
            /// SCR (pin 17): the character in the receiver buffer equals the receiver sync register.
            /// </summary>
            SyncCharacterReceived = 1 << 5,
        }

        /// <summary>
        /// Control bits register (CS, pin 39): parity selection.
        /// </summary>
        [Flags]
        private enum ControlBits : byte
        {
            /// <summary>
            /// NPB (pin 37) low: a parity bit is sent and expected.
            /// </summary>
            ParityEnabled = 1 << 0,

            /// <summary>
            /// POE (pin 40) high: even parity; low: odd.
            /// </summary>
            EvenParity = 1 << 1,
        }

        /// <summary>
        /// Receiver state that is not on a pin.
        /// </summary>
        [Flags]
        private enum ReceiverStates : byte
        {
            /// <summary>
            /// Hunting for a sync character (bit phase); set by RR.
            /// </summary>
            SearchMode = 1 << 0,

            /// <summary>
            /// A character moved into the buffer; RDA rises at the next negative clock edge (timing note 3).
            /// </summary>
            DataAvailablePending = 1 << 1,
        }

        #endregion Nested types
    }
}
