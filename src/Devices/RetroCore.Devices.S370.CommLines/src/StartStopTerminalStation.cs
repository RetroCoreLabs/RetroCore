//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// A start-stop terminal at the far end of a line, behind a full-duplex modem (a Western
    /// Electric 103A data set, GA27-2703-2 page 36): it frames its characters bit by bit, one start
    /// bit (space), the data bits, then its stop bits (mark), and takes the line's bits back into
    /// characters for its printer. What the characters mean is the terminal's
    /// (<see cref="IStartStopTerminal"/>); the person behind it is the host's
    /// (<see cref="ITerminalHost"/>).
    /// </summary>
    /// <remarks>
    /// <para>The call is up while the host is connected; then the far modem's carrier is on all the
    /// time (full duplex), so this end hears marks between characters and every bit of a character.</para>
    /// <para>The host is looked at every <see cref="PollNanoseconds"/> of machine time while
    /// connected and every <see cref="IdlePollNanoseconds"/> while not, never by a host thread: a
    /// slow host changes only when a key is seen, never the bit timing on the line.</para>
    /// </remarks>
    public sealed class StartStopTerminalStation : ILineStation, ILineHangUp
    {
        /// <summary>How often in machine time the host is looked at while connected (a chosen value: 10 ms is below one character at 600 bits a second).</summary>
        public const long PollNanoseconds = 10_000_000;

        /// <summary>How often in machine time the host is looked at while nobody is there (a chosen value).</summary>
        public const long IdlePollNanoseconds = 100_000_000;

        private readonly ITerminalHost _host;
        private readonly IStartStopTerminal _terminal;
        private LineWake? _wake;
        private long _nextPoll;

        // Sending: the frame of the character going out, low-order bit first, and bits left.
        private int _sendFrame;
        private int _sendBits;
        private int _spaceBits;

        // Receiving: 0 idle (waiting for a start bit), 1..DataBits data, DataBits+1 the stop bit.
        private int _receiveAt;
        private int _receiveCode;

        /// <summary>Make the station.</summary>
        /// <param name="terminal">The terminal.</param>
        /// <param name="host">The person behind it.</param>
        public StartStopTerminalStation(IStartStopTerminal terminal, ITerminalHost host)
        {
            ArgumentNullException.ThrowIfNull(terminal);
            ArgumentNullException.ThrowIfNull(host);
            _terminal = terminal;
            _host = host;
        }

        /// <inheritdoc/>
        public bool Connected { get; private set; }

        /// <inheritdoc/>
        public bool Carrier => Connected;

        /// <summary>Gets a value indicating whether a character or a held space is going out now.</summary>
        public bool Sending => _sendBits > 0 || _spaceBits > 0;

        /// <summary>Gets the terminal.</summary>
        public IStartStopTerminal Terminal => _terminal;

        /// <summary>Gets the host.</summary>
        public ITerminalHost Host => _host;

        /// <inheritdoc/>
        public long NextChange => Sending ? 0 : _nextPoll;

        /// <inheritdoc/>
        public void AttachWake(LineWake wake) => _wake = wake;

        /// <inheritdoc/>
        public void Advance(long time)
        {
            if (time < _nextPoll) return;
            bool was = Connected;
            Connected = _host.Connected;
            if (Connected && !was) _terminal.PowerOn();
            if (!Connected && was)
            {
                _sendBits = 0;
                _spaceBits = 0;
                _receiveAt = 0;
            }

            while (Connected && _host.TryTake(out int input)) _terminal.Input(input);
            if (Connected && !Sending) StartNext();
            _nextPoll = time + (Connected ? PollNanoseconds : IdlePollNanoseconds);
            if (Connected != was) _wake?.Invoke();
        }

        /// <inheritdoc/>
        public void LineCarrier(bool on, long time)
        {
            // A full-duplex terminal's receiver listens all the time; request to send at the other
            // end changes nothing here.
        }

        /// <inheritdoc/>
        public void ReceiveBit(bool mark)
        {
            if (!Connected) return;
            int dataBits = _terminal.DataBits;
            if (_receiveAt == 0)
            {
                // A space after marks is a start bit.
                if (mark) return;
                _receiveAt = 1;
                _receiveCode = 0;
                return;
            }

            if (_receiveAt <= dataBits)
            {
                if (mark) _receiveCode |= 1 << (_receiveAt - 1);
                _receiveAt++;
                return;
            }

            // The stop bit.
            _receiveAt = 0;
            _terminal.Received(_receiveCode, mark);

            // What the character made the terminal send (the 2741's EOA after EOT) goes out at once.
            if (!Sending) StartNext();
        }

        /// <inheritdoc/>
        public bool SendBit()
        {
            if (_spaceBits > 0)
            {
                if (--_spaceBits == 0) StartNext();
                return false;
            }

            if (_sendBits == 0) return true;
            bool bit = (_sendFrame & 1) != 0;
            _sendFrame >>= 1;
            if (--_sendBits == 0) StartNext();
            return bit;
        }

        /// <inheritdoc/>
        public void HangUp(long time)
        {
            _host.HangUp();
            Connected = false;
            _sendBits = 0;
            _spaceBits = 0;
            _receiveAt = 0;
        }

        /// <summary>Take the terminal's next character or held space, back to back with the last.</summary>
        private void StartNext()
        {
            if (!_terminal.TryNextSend(out int code, out int spaceBits)) return;
            if (code < 0)
            {
                _spaceBits = spaceBits;
                return;
            }

            int dataBits = _terminal.DataBits;

            // Start bit 0 (space), the data bits, then the stop bits as ones (mark).
            int stops = (1 << _terminal.StopBits) - 1;
            _sendFrame = ((code & ((1 << dataBits) - 1)) << 1) | (stops << (dataBits + 1));
            _sendBits = 1 + dataBits + _terminal.StopBits;
        }
    }
}
