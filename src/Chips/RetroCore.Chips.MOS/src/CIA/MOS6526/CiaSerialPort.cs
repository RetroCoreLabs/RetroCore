//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The serial port: a shift register on the SP pin (data) and the CNT pin (one clock for each bit).
    /// </summary>
    /// <remarks>
    /// <para>
    /// MOS 6526 data sheet, section Serial port. The clocks: transistor-level study of the 8521R1 (6502.org forum,
    /// topic 7418), sections 5, 11 and 12, and the programs cia-sdr-init, cia-sdr-delay, cia-sdr-load and cia-sdr-icr
    /// of the C64 test programs, recorded on real machines.
    /// </para>
    /// Both directions put their bits into the same chain (<c>_chain</c>), which moves on by one stage in each clock:
    /// <code>
    ///   stage 0   output: an underflow of timer A that turns CNT over
    ///   stage 1   output: a fall of CNT that is here when the port becomes an input is still counted
    ///   stage 2   input:  a bit has been taken from SP
    ///   stage 3   output: the CNT pin changes; when it falls, SP shows the next bit
    ///   stage 4   the bit counter counts; the eighth bit ends the byte and gives the interrupt flag
    /// </code>
    /// The flag at stage 4 is measured on real machines for output. No measurement of the CNT pin (stage 3) or of the
    /// flag of a received byte is known; that CNT is low from stage 3 on fits what cia-sdr-icr reads after a byte is
    /// broken off by a change to input. The pins only pull low. Resistors on the board pull them up.
    /// </remarks>
    internal sealed class CiaSerialPort
    {
        private const int OutputStage = 1 << 0;
        private const int SecondStage = 1 << 1;
        private const int InputStage = 1 << 2;
        private const int PinStage = 1 << 3;
        private const int CountStage = 1 << 4;
        private const int ChainBits = 0x1F;

        // From these stages the next clock leads to the pin or to the bit counter.
        private const int BeforeAnEffect = (PinStage | CountStage) >> 1;

        private const int BitsInAByte = 8;

        private byte _data;                 // register C
        private byte _shift;
        private int _chain;
        private bool _onlyTheChainMoves;    // nothing else is on its way
        private int _bitCount;              // bits of the present byte that have gone through the chain
        private bool _flagNext;             // the change of direction has ended a byte before its time

        // Output.
        private bool _byteWaits;            // written and not yet in the shift register
        private bool _loadNext;
        private int _bitsToSend;            // bits for which CNT has still to fall
        private bool _clockIsHigh = true;   // CNT at the start of the chain
        private bool _pulseBefore;          // an underflow got through to the edge detector in the clock before
        private byte _sending;
        private byte _sent;

        // The pins: what this chip does and what comes from outside.
        private bool _cntReleased = true;
        private bool _spReleased = true;
        private bool _cntOutside = true;
        private bool _spOutside = true;

        // Input: the edge detector on the CNT pin.
        private bool _cntRose;
        private bool _takeBitNext;

        /// <summary>
        /// Level of the chip's own CNT output, on change.
        /// </summary>
        public event CiaLineOutput? OnCntOutput;

        /// <summary>
        /// Level of the chip's own SP output, on change.
        /// </summary>
        public event CiaLineOutput? OnSpOutput;

        /// <summary>
        /// The last bit of a byte is over.
        /// </summary>
        public event CiaSerialByteSent? OnByteSent;

        /// <summary>
        /// A byte has come in.
        /// </summary>
        public event CiaSerialByteReceived? OnByteReceived;

        /// <summary>
        /// A bit has come in.
        /// </summary>
        public event CiaLineOutput? OnBitReceived;

        /// <summary>
        /// Register C: the last byte written or received, never the shift register.
        /// </summary>
        public byte Data => _data;

        /// <summary>
        /// The port sends. False: it receives.
        /// </summary>
        public bool IsOutput { get; private set; }

        /// <summary>
        /// The level of the CNT pin. In output mode the chip sees its own signal there.
        /// </summary>
        public bool CntLevel => _cntReleased && _cntOutside;

        /// <summary>
        /// Something is on its way: the next clock is needed.
        /// </summary>
        public bool IsBusy { get; private set; }

        // No bit left to send, and none in the chain either.
        private bool IsShiftRegisterFree => _bitsToSend == 0 && _bitCount == 0;

        /// <summary>
        /// Clears the port and makes it an input. The levels from outside stay.
        /// </summary>
        public void Reset()
        {
            _data = 0;
            _shift = 0;
            IsOutput = false;
            ClearTransfer();
            _flagNext = false;
            _pulseBefore = false;
            ReleaseCnt();
            SetSp(true);
            _cntRose = false;
            _takeBitNext = false;
            IsBusy = false;
        }

        /// <summary>
        /// Tells whether CNT has risen since the last clock, and starts looking for the next edge.
        /// </summary>
        /// <returns>
        /// True when it has.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TakeCntEdge()
        {
            bool rose = _cntRose;
            _cntRose = false;
            return rose;
        }

        /// <summary>
        /// One clock.
        /// </summary>
        /// <param name="cntRose">
        /// CNT rose in the clock before.
        /// </param>
        /// <param name="underflow">
        /// Timer A has run out in this clock.
        /// </param>
        /// <returns>
        /// True when the interrupt flag comes.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Clock(bool cntRose, bool underflow)
        {
            // Nothing in the chain and nothing at its entrances: most clocks end here.
            if (!IsBusy && !underflow)
            {
                _pulseBefore = false;
                return false;
            }
            if (_onlyTheChainMoves && !underflow && (_chain & BeforeAnEffect) == 0)
            {
                _chain = (_chain << 1) & ChainBits;
                IsBusy = _chain != 0;
                _pulseBefore = false;
                return false;
            }
            return ClockChain(cntRose, underflow);
        }

        /// <summary>
        /// Lets clocks go by in which nothing happens here.
        /// </summary>
        public void Skip() => _pulseBefore = false;

        /// <summary>
        /// Writes register C. In output mode the byte is sent; while another is being sent it waits, and a further
        /// write replaces it. In input mode it is only stored.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(byte value)
        {
            _data = value;
            if (IsOutput)
            {
                _byteWaits = true;
                NeedClock();
            }
        }

        /// <summary>
        /// Sets the direction. A change clears the transfer; a byte that had begun gives its flag, because the flag
        /// comes when the bit counter becomes 0, for whatever reason (study, section 11b).
        /// </summary>
        /// <param name="output">
        /// True = output.
        /// </param>
        public void SetDirection(bool output)
        {
            if (output == IsOutput)
            {
                return;
            }

            // A fall of CNT whose underflow came in the clock before this write is not lost with the rest of the
            // transfer: it is counted on top of the bits of the byte that is broken off. CNT itself does not fall any
            // more. Measured by cia-sdr-icr: broken off at this clock in one of the bits 1 to 7, the next change of
            // direction gives a flag; in the eighth bit it gives none, the count being back at 0. Why the chip does
            // this is not known.
            bool fallIsCounted = IsOutput && (_chain & SecondStage) != 0 && !_clockIsHigh;
            int counted = _bitCount;

            IsOutput = output;
            NeedClock();

            // How soon the flag comes has not been measured on a chip: here in the next clock.
            _flagNext = counted != 0;
            ClearTransfer();
            if (fallIsCounted)
            {
                _bitCount = (counted + 1) % BitsInAByte;
            }

            // A rising edge of CNT that the edge detector passed on while the chip was still sending is not a bit for
            // the receiver. One that it passes on in the first clock as an input is: the table of cia-sdr-icr has the
            // flag after the next start up to four clocks after the underflow that made CNT rise, and not after five.
            _takeBitNext = false;

            // An output that has not sent anything yet holds SP low.
            SetSp(!output);

            // CNT goes back to high. If it was low, that is a rising edge like any other, and an input takes it for
            // the first bit of a byte (cia-sdr-icr-test2 on a real machine).
            ReleaseCnt();
        }

        /// <summary>
        /// Sets the level from outside on the SP pin. It is only looked at after a rising edge of CNT.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        public void SetSpInput(bool level) => _spOutside = level;

        /// <summary>
        /// Sets the level from outside on the CNT pin.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        public void SetCntInput(bool level)
        {
            if (level && !_cntOutside && _cntReleased)
            {
                _cntRose = true;
                NeedClock();
            }
            _cntOutside = level;
        }

        /// <summary>
        /// Puts a whole byte in, as if its bits had come one by one. This is not a way into the real chip: it is for
        /// machines that hand bytes over whole. The flag comes in the next clock.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void ReceiveByte(byte value)
        {
            _data = value;
            _flagNext = true;
            NeedClock();
            OnByteReceived?.Invoke(value);
        }

        // Something has come in from outside the chain.
        private void NeedClock()
        {
            IsBusy = true;
            _onlyTheChainMoves = false;
        }

        private bool ClockChain(bool cntRose, bool underflow)
        {
            bool flag = _flagNext;
            _flagNext = false;

            // Stages 4 and 3.
            _chain = (_chain << 1) & ChainBits;
            if ((_chain & CountStage) != 0)
            {
                flag |= CountBit();
            }
            if (IsOutput)
            {
                if ((_chain & PinStage) != 0)
                {
                    TurnCntOver();
                }
                ClockOutput(underflow);
            }
            else
            {
                _pulseBefore = false;
                if (_takeBitNext)
                {
                    TakeBit();
                }
            }

            // The edge detector. A second edge before the bit of the first one is taken is lost.
            _takeBitNext = cntRose && !_takeBitNext;
            _onlyTheChainMoves = !_cntRose && !_takeBitNext && !_loadNext && !(_byteWaits && IsShiftRegisterFree);
            IsBusy = _chain != 0 || !_onlyTheChainMoves;
            return flag;
        }

        // Stage 0. The first underflow makes CNT fall, the second makes it rise, and so on, two for each bit.
        private void ClockOutput(bool underflow)
        {
            // A byte written in one clock is in the shift register two clocks later.
            if (_loadNext)
            {
                LoadShiftRegister();
            }
            else
            {
                _loadNext = _byteWaits && IsShiftRegisterFree;
            }

            // The underflows only get through while there is something for them to do: a bit to send, or CNT to bring
            // back to high. Behind that is an edge detector: an underflow straight after another one is not seen
            // (study, section 11b). With 0 in the timer there is an underflow in every clock, and CNT then falls once,
            // when the byte has reached the shift register, and stays low (cia-sdr-icr with timer value 0: the byte
            // never ends, and the flag comes when the direction changes). Where the chip does this is not known.
            bool pulse = underflow && (!_clockIsHigh || _bitsToSend != 0);
            bool pulseBefore = _pulseBefore;
            _pulseBefore = pulse;
            if (!pulse || pulseBefore)
            {
                return;
            }
            if (!_clockIsHigh)
            {
                _clockIsHigh = true;
                _chain |= OutputStage;
            }
            else if (_bitsToSend != 0)
            {
                _clockIsHigh = false;
                _bitsToSend--;
                _chain |= OutputStage;
            }
        }

        // Stage 4. Returns true at the end of a byte. In output mode only the falling edges of CNT count, and a
        // waiting byte moves in at the eighth one, so that it follows without a gap.
        private bool CountBit()
        {
            if (IsOutput && _cntReleased)
            {
                return false;
            }
            _bitCount++;
            if (_bitCount < BitsInAByte)
            {
                return false;
            }

            _bitCount = 0;
            if (!IsOutput)
            {
                _data = _shift;
                OnByteReceived?.Invoke(_data);
                return true;
            }
            _sent = _sending;
            if (_byteWaits)
            {
                LoadShiftRegister();
            }
            return true;
        }

        private void LoadShiftRegister()
        {
            _shift = _data;
            _sending = _data;
            _bitsToSend = BitsInAByte;
            _byteWaits = false;
            _loadNext = false;
        }

        // Stage 3.
        private void TurnCntOver()
        {
            if (!_cntReleased)
            {
                ReleaseCnt();
                if (_bitCount == 0)
                {
                    OnByteSent?.Invoke(_sent);
                }
                return;
            }

            // Bit 7 goes first. SP changes together with the falling edge of CNT and holds until the next one.
            SetSp((_shift & 0x80) != 0);
            _shift <<= 1;
            _cntReleased = false;
            OnCntOutput?.Invoke(false);
        }

        // Stage 2, two clocks after the rising edge. The byte is shifted together with bit 7 first.
        private void TakeBit()
        {
            _shift = (byte)((_shift << 1) | (_spOutside ? 1 : 0));
            _chain |= InputStage;
            OnBitReceived?.Invoke(_spOutside);
        }

        private void ReleaseCnt()
        {
            if (!_cntReleased)
            {
                _cntReleased = true;
                _cntRose |= _cntOutside;
                OnCntOutput?.Invoke(true);
            }
        }

        private void SetSp(bool released)
        {
            if (released != _spReleased)
            {
                _spReleased = released;
                OnSpOutput?.Invoke(released);
            }
        }

        private void ClearTransfer()
        {
            _chain = 0;
            _bitCount = 0;
            _bitsToSend = 0;
            _byteWaits = false;
            _loadNext = false;
            _clockIsHigh = true;
        }
    }
}
