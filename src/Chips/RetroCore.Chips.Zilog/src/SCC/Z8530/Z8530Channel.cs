//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog Z8030/Z8530 SCC Serial Communications Controller Technical Manual, 00-2057-03, September 1986
//   Zilog SCC User's Manual, 1992
//

using System;

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    /// <summary>
    /// One of the two serial channels of the SCC: its write registers, its status, the bytes received, the
    /// External/Status latches and the baud rate generator.
    /// </summary>
    /// <remarks>
    /// Page numbers are those of the Zilog SCC Technical Manual, September 1986.
    /// The channel never touches the /INT pin. It answers whether one of its three interrupt sources (receive,
    /// transmit, External/Status) has to be set pending, and <see cref="Z8530SCC"/> keeps the pending bits of RR3.
    /// </remarks>
    internal sealed class Z8530Channel
    {
        // What the program last wrote to WR0 to WR15 of this channel, by number. WR0 (commands), WR8 (the transmit
        // buffer) and the two registers the channels share, WR2 and WR9, are not kept here.
        private readonly byte[] _written = new byte[RegisterCount];

        // The bytes received and not yet read, as a ring.
        private readonly byte[] _received = new byte[ReceiveQueueLength];
        private int _receivedFirst;
        private int _receivedCount;

        // RR0 without bit 0, which is worked out from the ring.
        private Z8530StatusBits _status;

        // The levels on the CTS and DCD pins now. RR0 can show latched levels instead.
        private Z8530StatusBits _pins;

        // External/Status sources whose change closed the latches and has not been made an interrupt yet.
        private Z8530StatusBits _changed;
        private bool _latchesClosed;

        // True while the receive line is held in a break; whether the receiver saw that break begin; and how many
        // changes of it wait for the latches to open. A reset forgets the break: the rest of it is not seen.
        private bool _breakOnLine;
        private bool _breakSeen;
        private int _breakChangesWaiting;

        // "Enable Interrupt on Next Rx Character" was given and no character has come since.
        private bool _interruptOnNextCharacter;

        // Clocks left until the count of the baud rate generator is zero; 0 while it does not run.
        private int _clocksToZeroCount;

        /// <summary>
        /// Write registers of a channel, WR0 to WR15.
        /// </summary>
        internal const int RegisterCount = 16;

        /// <summary>
        /// Bytes a channel takes in before it refuses more.
        /// </summary>
        /// <remarks>
        /// The receiver of the chip holds three bytes behind its shift register (section 2.2.2). The line of a host
        /// has no speed, so a program there can hand over a burst at once; the longer queue keeps it.
        /// </remarks>
        private const int ReceiveQueueLength = 17;

        // The External/Status sources that are pins in this model. The SYNC pin is not driven.
        private const Z8530StatusBits PinSources = Z8530StatusBits.Cts | Z8530StatusBits.Dcd;

        // RR0 after a reset, without the two pins: "0 1 . . . 1 0 0" (Figure 3-8, page 3-9). Bit 4 shows the SYNC pin in
        // asynchronous mode (page 4-7); this model has no such pin and keeps the bit at 1.
        private const Z8530StatusBits StatusAfterReset =
            Z8530StatusBits.TxBufferEmpty | Z8530StatusBits.SyncHunt | Z8530StatusBits.TxUnderrunEom;

        // WR15 after a reset: every External/Status source on but the zero count (Figure 3-8, page 3-9).
        private const byte ExternalEnableAfterReset = 0xF8;

        /// <summary>
        /// Makes a channel that has the given bits in RR3.
        /// </summary>
        /// <param name="receivePending">
        /// The RR3 bit of the receive interrupt of this channel.
        /// </param>
        /// <param name="transmitPending">
        /// The RR3 bit of its transmit interrupt.
        /// </param>
        /// <param name="externalPending">
        /// The RR3 bit of its External/Status interrupt.
        /// </param>
        internal Z8530Channel(Z8530PendingBits receivePending, Z8530PendingBits transmitPending, Z8530PendingBits externalPending)
        {
            ReceivePending = receivePending;
            TransmitPending = transmitPending;
            ExternalPending = externalPending;
        }

        /// <summary>
        /// The RR3 bit of the receive interrupt of this channel.
        /// </summary>
        internal Z8530PendingBits ReceivePending { get; }

        /// <summary>
        /// The RR3 bit of the transmit interrupt of this channel.
        /// </summary>
        internal Z8530PendingBits TransmitPending { get; }

        /// <summary>
        /// The RR3 bit of the External/Status interrupt of this channel.
        /// </summary>
        internal Z8530PendingBits ExternalPending { get; }

        /// <summary>
        /// RR0: the state of the two buffers and of the External/Status sources.
        /// </summary>
        internal Z8530StatusBits Status => _receivedCount > 0 ? _status | Z8530StatusBits.RxCharacterAvailable : _status;

        /// <summary>
        /// RR1: the special receive conditions, and whether everything written has been sent.
        /// </summary>
        /// <remarks>
        /// A byte leaves the chip at the moment it is written, so All Sent is always 1.
        /// </remarks>
        internal Z8530SpecialReceiveBits SpecialReceive { get; private set; }

        /// <summary>
        /// WR1: which events interrupt.
        /// </summary>
        internal Z8530InterruptModeBits InterruptMode => (Z8530InterruptModeBits)_written[1];

        /// <summary>
        /// WR14: baud rate generator, loopback and echo.
        /// </summary>
        internal Z8530GeneratorBits Generator => (Z8530GeneratorBits)_written[14];

        /// <summary>
        /// WR15: which External/Status sources interrupt.
        /// </summary>
        internal Z8530ExternalEnableBits ExternalEnable => (Z8530ExternalEnableBits)_written[15];

        /// <summary>
        /// Bytes received and not yet read.
        /// </summary>
        internal int ReceivedCount => _receivedCount;

        /// <summary>
        /// The level on the CTS pin now.
        /// </summary>
        internal bool Cts => (_pins & Z8530StatusBits.Cts) != 0;

        /// <summary>
        /// The level on the DCD pin now.
        /// </summary>
        internal bool Dcd => (_pins & Z8530StatusBits.Dcd) != 0;

        /// <summary>
        /// Tells whether a character received makes an interrupt.
        /// </summary>
        /// <remarks>
        /// WR1 bits 4 and 3 choose the receive interrupt mode, 00 is off (page 7-4). The command "Enable Interrupt
        /// on Next Rx Character" makes one interrupt in every mode.
        /// </remarks>
        internal bool ReceiveInterruptWanted =>
            (InterruptMode & Z8530InterruptModeBits.RxInterruptMode) != 0 || _interruptOnNextCharacter;

        /// <summary>
        /// Clocks up to and including the next one on which the baud rate generator reaches zero, or
        /// <see cref="long.MaxValue"/> while it does not run.
        /// </summary>
        internal long ClocksToZeroCount => _clocksToZeroCount > 0 ? _clocksToZeroCount : long.MaxValue;

        // The External/Status sources that are enabled. Each has the same bit number in WR15 as in RR0.
        private Z8530StatusBits EnabledSources => (Z8530StatusBits)_written[15];

        /// <summary>
        /// Puts the channel in the state after a hardware or channel reset.
        /// </summary>
        /// <remarks>
        /// The levels on the CTS and DCD pins come from outside the chip. A reset does not change them, and RR0 shows
        /// them again right away. WR2 and WR9 belong to both channels and are not touched.
        /// </remarks>
        internal void Reset()
        {
            Array.Clear(_written);
            _written[15] = ExternalEnableAfterReset;
            _receivedFirst = 0;
            _receivedCount = 0;
            _status = StatusAfterReset | _pins;
            SpecialReceive = Z8530SpecialReceiveBits.AllSent;
            _changed = 0;
            _latchesClosed = false;
            _breakOnLine = false;
            _breakSeen = false;
            _breakChangesWaiting = 0;
            _interruptOnNextCharacter = false;
            _clocksToZeroCount = 0;
        }

        /// <summary>
        /// Gives what was last written to a write register.
        /// </summary>
        /// <param name="number">
        /// The number of the register, 0 to 15.
        /// </param>
        /// <returns>
        /// The byte written, 0 for a register the channel does not keep.
        /// </returns>
        internal byte Written(int number)
        {
            return _written[number];
        }

        /// <summary>
        /// Takes a byte written to a register of this channel.
        /// </summary>
        /// <param name="number">
        /// The number of the register: 1, 3 to 7, or 10 to 15.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        internal void Write(int number, byte value)
        {
            _written[number] = value;
            switch (number)
            {
                case 12:
                case 13:
                case 14:
                    UpdateGenerator();
                    break;

                case 15:
                    // Bit 0 is always 0 (page 7-18).
                    _written[15] = (byte)(value & ~1);
                    UpdateGenerator();

                    // A source that is switched off has no latch any more, and RR0 shows its level now.
                    ShowPins();
                    break;
            }
        }

        #region Commands of WR0

        /// <summary>
        /// Carries out "Send Abort": bit 6 of RR0, Tx Underrun/EOM, goes to 1 (page 7-3). The abort itself is a row of 1s on
        /// an SDLC line, which is not modelled.
        /// </summary>
        internal void SendAbort()
        {
            _status |= Z8530StatusBits.TxUnderrunEom;
        }

        /// <summary>
        /// Carries out "Enable Interrupt on Next Rx Character": the next character makes an interrupt, whatever WR1 says.
        /// </summary>
        internal void EnableInterruptOnNextCharacter()
        {
            _interruptOnNextCharacter = true;
        }

        /// <summary>
        /// Carries out "Error Reset": the error bits of RR1 go back to 0 (page 7-3).
        /// </summary>
        internal void ResetErrors()
        {
            SpecialReceive &= ~(Z8530SpecialReceiveBits.ParityError
                | Z8530SpecialReceiveBits.RxOverrunError
                | Z8530SpecialReceiveBits.CrcFramingError);
        }

        /// <summary>
        /// Carries out "Reset Tx Underrun/EOM Latch": bit 6 of RR0 goes to 0 (page 7-2).
        /// </summary>
        internal void ResetTransmitUnderrun()
        {
            _status &= ~Z8530StatusBits.TxUnderrunEom;
        }

        /// <summary>
        /// Carries out "Reset External/Status Interrupts": the latches open, and close again at once when an enabled
        /// source has changed since.
        /// </summary>
        /// <remarks>
        /// An input that changed an odd number of times while the latches were closed has another level than the one
        /// RR0 holds, and closes them again. After an even number it has the same level and they stay open (page 4-7).
        /// The zero count of the generator is shown until this command, and its next zero sets it again.
        /// </remarks>
        internal void ResetExternalStatus()
        {
            Z8530StatusBits moved = (_status ^ _pins) & PinSources & EnabledSources;
            _latchesClosed = false;
            ShowPins();
            if (_breakChangesWaiting > 0)
            {
                _breakChangesWaiting--;
                _status ^= Z8530StatusBits.BreakAbort;
                moved |= Z8530StatusBits.BreakAbort;
            }
            _changed = moved;
            _latchesClosed = moved != 0;
            _status &= ~Z8530StatusBits.ZeroCount;
        }

        #endregion Commands of WR0

        #region External/Status sources

        // Section 4.2.3, pages 4-6 and 4-7:
        //  - a source whose enable in WR15 is 1 has a latch between it and its bit in RR0. One whose enable is 0 has none,
        //    and RR0 shows its level now;
        //  - the latches work together: a change of one enabled source closes them all, and that closing is what makes the
        //    External/Status interrupt, when the master enable of these interrupts (WR1 bit 0) is on;
        //  - while they are closed RR0 holds the level every enabled source had at that moment;
        //  - the command Reset External/Status Interrupts opens them.
        // The sources here are the CTS and DCD pins, the break, and the zero count, which needs no latch. Both changes of a
        // break are "guaranteed to cause the latches to close, even if another External/Status interrupt is pending"
        // (page 4-6), so a change that comes while they are closed waits, and closes them after the next reset command.

        /// <summary>
        /// Sets the level of the CTS or the DCD pin.
        /// </summary>
        /// <param name="pin">
        /// The bit of the pin in RR0.
        /// </param>
        /// <param name="level">
        /// The level as RR0 shows it: <c>true</c> is 1.
        /// </param>
        internal void SetPin(Z8530StatusBits pin, bool level)
        {
            Z8530StatusBits levels = level ? _pins | pin : _pins & ~pin;
            if (levels == _pins)
            {
                return;
            }
            _pins = levels;
            ShowPins();
            if (!_latchesClosed && (EnabledSources & pin) != 0)
            {
                _latchesClosed = true;
                _changed |= pin;
            }
        }

        /// <summary>
        /// The receive line goes into a break (held at 0) or comes back to 1.
        /// </summary>
        /// <param name="active">
        /// <c>true</c> when the break begins.
        /// </param>
        /// <returns>
        /// <c>true</c> when the receiver saw the break: it was enabled and in asynchronous mode when the break began.
        /// </returns>
        /// <remarks>
        /// Pages 4-6, 5-1 and 7-18: RR0 bit 7 is set as long as 0s come in and reset when a 1 comes, which leaves one null
        /// character in the receive FIFO, without a framing error. In synchronous modes other than SDLC the bit is always
        /// 0; the SDLC abort is not modelled. The null character and framing error that start a break take one character
        /// time, which is not counted here.
        /// </remarks>
        internal bool SetBreak(bool active)
        {
            if (_breakOnLine == active)
            {
                return false;
            }
            _breakOnLine = active;

            bool receiving = ((Z8530ReceiveBits)_written[3] & Z8530ReceiveBits.RxEnable) != 0
                && ((Z8530ModeBits)_written[4] & Z8530ModeBits.StopBits) != 0;
            if (active)
            {
                _breakSeen = receiving;
            }
            if (!_breakSeen)
            {
                return false;
            }

            if ((EnabledSources & Z8530StatusBits.BreakAbort) == 0)
            {
                _status = active ? _status | Z8530StatusBits.BreakAbort : _status & ~Z8530StatusBits.BreakAbort;
            }
            else if (_latchesClosed)
            {
                _breakChangesWaiting++;
            }
            else
            {
                ShowPins();
                _status ^= Z8530StatusBits.BreakAbort;
                _latchesClosed = true;
                _changed |= Z8530StatusBits.BreakAbort;
            }
            if (!active && receiving)
            {
                Receive(0);
            }
            return true;
        }

        /// <summary>
        /// Answers whether a change of an External/Status source makes an interrupt now, and counts it as made.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the External/Status interrupt has to be set pending.
        /// </returns>
        /// <remarks>
        /// The master enable of these interrupts is WR1 bit 0 (page 7-5). A break needs no look at WR15: its enable was on
        /// when the change closed the latches.
        /// </remarks>
        internal bool TakeExternalChange()
        {
            if (_changed == 0 || (InterruptMode & Z8530InterruptModeBits.ExternalInterruptEnable) == 0)
            {
                return false;
            }
            Z8530StatusBits due = _changed & (EnabledSources | Z8530StatusBits.BreakAbort);
            _changed &= ~due;
            return due != 0;
        }

        /// <summary>
        /// Puts the levels of the pins in RR0, all but those the closed latches hold.
        /// </summary>
        private void ShowPins()
        {
            Z8530StatusBits free = _latchesClosed ? PinSources & ~EnabledSources : PinSources;
            _status = (_status & ~free) | (_pins & free);
        }

        #endregion External/Status sources

        #region Receiver

        /// <summary>
        /// Puts a received byte last in the queue.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// <c>false</c> when the queue is full and the byte is lost.
        /// </returns>
        internal bool Receive(byte value)
        {
            if (_receivedCount == ReceiveQueueLength)
            {
                return false;
            }
            _received[(_receivedFirst + _receivedCount) % ReceiveQueueLength] = value;
            _receivedCount++;
            return true;
        }

        /// <summary>
        /// Takes the first byte out of the queue, as a read of RR8 does.
        /// </summary>
        /// <returns>
        /// The byte, or 0 when there is none.
        /// </returns>
        internal byte TakeReceived()
        {
            byte value = PeekReceived();
            if (_receivedCount > 0)
            {
                _receivedFirst = (_receivedFirst + 1) % ReceiveQueueLength;
                _receivedCount--;
            }
            return value;
        }

        /// <summary>
        /// Gives the first byte of the queue and leaves it there.
        /// </summary>
        /// <returns>
        /// The byte, or 0 when there is none.
        /// </returns>
        internal byte PeekReceived()
        {
            return _receivedCount > 0 ? _received[_receivedFirst] : (byte)0;
        }

        /// <summary>
        /// Answers whether a received character makes an interrupt now. The one made by the command "Enable Interrupt on
        /// Next Rx Character" is used up by it.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the receive interrupt has to be set pending.
        /// </returns>
        internal bool TakeReceiveInterrupt()
        {
            bool wanted = ReceiveInterruptWanted;
            _interruptOnNextCharacter = false;
            return wanted;
        }

        /// <summary>
        /// The speed the receiver is set to.
        /// </summary>
        /// <param name="pclk">
        /// The clock on the PCLK pin, in Hz.
        /// </param>
        /// <returns>
        /// Bits per second, or 0 when it is not set up for asynchronous characters of eight bits without parity with
        /// its clock from the baud rate generator on PCLK.
        /// </returns>
        /// <remarks>
        /// WR3 bits 7-6 = 11 is eight bits; WR4 bit 0 is parity, bits 3-2 the stop bits (00 synchronous) and bits 7-6 the
        /// clock factor 1, 16, 32 or 64; WR11 bits 6-5 = 10 takes the receive clock from the generator. The generator
        /// gives PCLK / (2 * (time constant + 2)).
        /// </remarks>
        internal int ReceiverBitsPerSecond(int pclk)
        {
            const Z8530GeneratorBits OnPclk =
                Z8530GeneratorBits.BaudRateGeneratorEnable | Z8530GeneratorBits.BaudRateGeneratorSource;
            const byte ReceiveClockFromGenerator = 0x40;

            Z8530ModeBits modes = (Z8530ModeBits)_written[4];
            bool eightBits = ((Z8530ReceiveBits)_written[3] & Z8530ReceiveBits.RxBitsPerCharacter) == Z8530ReceiveBits.RxBitsPerCharacter;
            bool asynchronous = (modes & Z8530ModeBits.StopBits) != 0;
            bool parity = (modes & Z8530ModeBits.ParityEnable) != 0;
            bool clockFromGenerator = (_written[11] & (byte)Z8530ClockBits.ReceiveClock) == ReceiveClockFromGenerator;
            if (!eightBits || !asynchronous || parity || !clockFromGenerator || (Generator & OnPclk) != OnPclk)
            {
                return 0;
            }

            int clockMode = (byte)(modes & Z8530ModeBits.ClockMode) >> 6;
            int factor = clockMode == 0 ? 1 : 8 << clockMode;
            return pclk / (2 * ClocksPerZeroCount() * factor);
        }

        #endregion Receiver

        #region Baud rate generator

        // Section 6 (pages 6-2 and 6-3): a 16-bit down counter that is loaded with the time constant of WR13 and WR12. At zero
        // it is loaded again and the zero count goes to the External/Status section for one clock, where it "should be
        // latched". RR0 bit 1 is forced to 0 while the zero count enable in WR15 is off (page 4-7), so a generator without
        // that enable has nothing a program could see, and it is counted only with it.

        /// <summary>
        /// Counts clocks on which the generator does not reach zero.
        /// </summary>
        /// <param name="clocks">
        /// The clocks to count, fewer than <see cref="ClocksToZeroCount"/>.
        /// </param>
        internal void CountClocks(int clocks)
        {
            if (_clocksToZeroCount > 0)
            {
                _clocksToZeroCount -= clocks;
            }
        }

        /// <summary>
        /// Counts one clock.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the count is zero on this clock and the External/Status interrupt has to be set pending.
        /// </returns>
        internal bool CountOneClock()
        {
            if (_clocksToZeroCount == 0 || --_clocksToZeroCount > 0)
            {
                return false;
            }
            _clocksToZeroCount = ClocksPerZeroCount();
            _status |= Z8530StatusBits.ZeroCount;
            return (InterruptMode & Z8530InterruptModeBits.ExternalInterruptEnable) != 0;
        }

        /// <summary>
        /// Starts or stops the generator after a write to WR12, WR13, WR14 or WR15.
        /// </summary>
        /// <remarks>
        /// A new time constant is taken at the next zero, so a count that is under way goes on (page 6-3).
        /// </remarks>
        private void UpdateGenerator()
        {
            bool runs = (Generator & Z8530GeneratorBits.BaudRateGeneratorEnable) != 0
                && (ExternalEnable & Z8530ExternalEnableBits.ZeroCount) != 0;
            if (!runs)
            {
                _clocksToZeroCount = 0;
            }
            else if (_clocksToZeroCount == 0)
            {
                _clocksToZeroCount = ClocksPerZeroCount();
            }
        }

        /// <summary>
        /// Clocks from one zero count to the next: the time constant and the two clocks the loading takes.
        /// </summary>
        /// <returns>
        /// The number of clocks, 2 to 65537.
        /// </returns>
        private int ClocksPerZeroCount()
        {
            return ((_written[13] << 8) | _written[12]) + 2;
        }

        #endregion Baud rate generator
    }
}
