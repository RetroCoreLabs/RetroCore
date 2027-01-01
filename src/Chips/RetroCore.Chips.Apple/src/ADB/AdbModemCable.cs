//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Tells whether the shift register of the VIA is set to send with the clock from CB1.
    /// </summary>
    /// <returns>
    /// True for mode 7.
    /// </returns>
    public delegate bool HostSendsQuery();

    /// <summary>
    /// The clock and data wires between the VIA and an <see cref="AppleADBModem"/> that works with whole
    /// bytes. A transceiver that runs its own program has the wires on its pins and does not need this.
    /// </summary>
    /// <remarks>
    /// The transceiver gives the clock. The Macintosh loads its shift register and then changes the two
    /// state lines, and that is the sign to clock a byte.
    /// </remarks>
    public sealed class AdbModemCable
    {
        // The program of the 342S0440-B makes a bit from 11 instructions of 1.085 us: 7 low and 4 high when
        // it sends, 4 low and 7 high when it receives.
        private static readonly ShiftLineTimes ToMacintosh = new ShiftLineTimes(7.6, 4.3, 1.0, 0.0);
        private static readonly ShiftLineTimes FromMacintosh = new ShiftLineTimes(4.3, 7.6, 0.0, 1.0);

        // Between the state lines and the first clock, and between two bytes.
        private const double Gap = 100.0;

        private const int QueueSize = 8;    // the longest answer on the bus

        private readonly HostSendsQuery _hostSends;
        private readonly byte[] _queue = new byte[QueueSize];
        private AppleADBModem? _modem;
        private int _first;
        private int _count;
        private byte _hostState;
        private bool _wantsByte;            // the state lines have changed with a byte in the VIA

        /// <summary>
        /// Makes the cable.
        /// </summary>
        /// <param name="hostSends">
        /// Asks the VIA for its direction.
        /// </param>
        /// <param name="clockHz">
        /// The rate <see cref="Line"/> is registered with.
        /// </param>
        public AdbModemCable(HostSendsQuery hostSends, double clockHz)
        {
            _hostSends = hostSends;
            Line = new ShiftLineBytes(clockHz, ToMacintosh, FromMacintosh);
            Line.OnWaited += AfterGap;
            Line.OnReceived += ByteIsHere;
            Line.OnSent += Next;
        }

        /// <summary>
        /// The wires. The machine connects them to CB1 and CB2 and gives them a clock.
        /// </summary>
        public ShiftLineBytes Line { get; }

        /// <summary>
        /// Connects a transceiver in place of the one before; none for null.
        /// </summary>
        /// <param name="modem">
        /// The transceiver.
        /// </param>
        public void Connect(AppleADBModem? modem)
        {
            Reset();
            if (_modem != null)
            {
                _modem.OnDataToHost -= Send;
            }

            _modem = modem;
            if (modem != null)
            {
                modem.OnDataToHost += Send;
            }
        }

        /// <summary>
        /// The Macintosh has written the state lines, PB4 and PB5.
        /// </summary>
        /// <param name="state">
        /// Their levels, 0 to 3.
        /// </param>
        public void SetHostState(byte state)
        {
            bool isNew = state != _hostState;
            _hostState = state;
            if (isNew && _modem != null && _hostSends())
            {
                _wantsByte = true;
                Next();
            }
        }

        /// <summary>
        /// Drops what is under way.
        /// </summary>
        public void Reset()
        {
            _first = 0;
            _count = 0;
            _wantsByte = false;
            _hostState = 0;
            if (_modem != null)
            {
                Line.Reset();
            }
        }

        private void Send(byte data)
        {
            if (_count < QueueSize)
            {
                _queue[(_first + _count) % QueueSize] = data;
                _count++;
                Next();
            }
        }

        private void Next()
        {
            if (Line.IsAtRest && (_wantsByte || _count != 0))
            {
                Line.Wait(Gap);
            }
        }

        private void AfterGap()
        {
            if (_wantsByte)
            {
                _wantsByte = false;
                Line.Receive();
            }
            else if (_count != 0 && !_hostSends())
            {
                byte data = _queue[_first];
                _first = (_first + 1) % QueueSize;
                _count--;
                Line.Send(data);
            }
            else
            {
                Next();
            }
        }

        private void ByteIsHere(byte data)
        {
            _modem?.OnByteFromHost(data);
            Next();
        }
    }
}
