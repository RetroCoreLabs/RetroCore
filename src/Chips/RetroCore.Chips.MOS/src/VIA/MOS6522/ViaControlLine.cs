//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// One control line: CA1, CA2, CB1 or CB2. As an input it finds the active edge, as an output it
    /// gives the handshake, the pulse or a steady level.
    /// </summary>
    /// <remarks>
    /// The mode is the three bits register 12 has for CA2 and CB2:
    /// 0 falling edge, 1 falling edge "independent", 2 rising edge, 3 rising edge "independent",
    /// 4 handshake, 5 pulse, 6 low, 7 high. CA1 and CB1 only know 0 and 2.
    /// </remarks>
    internal sealed class ViaControlLine
    {
        private const int RisingEdge = 2;
        private const int Independent = 1;
        private const int FirstOutputMode = 4;
        private const int Handshake = 4;
        private const int Pulse = 5;
        private const int SteadyLow = 6;

        // A pulse is one clock wide.
        private const int PulseWidth = 1;

        private int _mode;
        private bool _outside = true;   // level given from outside; a line nobody drives is pulled up
        private bool _isConnected;      // something outside has given a level
        private bool _isLow;            // handshake or pulse in progress
        private int _pulseClocks;       // clocks the pulse still lasts, 0 = none
        private bool _shiftDrives;      // the shift register has the line
        private bool _shiftLevel;
        private bool _lastLevel = true; // level at the last look, to find edges

        /// <summary>
        /// The level on the pin, whoever drives it.
        /// </summary>
        public bool Level => ChipDrives ? Output : _outside;

        /// <summary>
        /// The level on the wire when the board pulls it too, also while the chip drives it: the low
        /// one wins, as on a port pin.
        /// </summary>
        /// <remarks>
        /// The shift register takes its bits from here. Modes 1-3 make CB2 the data input, but the chip
        /// goes on driving it when register 12 says so. No document says who wins then. The
        /// Commodore LCD reads its keyboard that way, with register 12 set to the pulse mode, so its
        /// keyboard must be able to pull the line low.
        /// </remarks>
        public bool WireLevel => Output && _outside;

        /// <summary>
        /// The level the chip gives. While the line is an input the chip lets go of it, and that is
        /// shown as high.
        /// </summary>
        public bool Output
        {
            get
            {
                if (_shiftDrives)
                {
                    return _shiftLevel;
                }

                return !_isLow && _mode != SteadyLow;
            }
        }

        /// <summary>
        /// True when an access to the port must leave the flag of this line alone ("independent"
        /// interrupt input).
        /// </summary>
        public bool KeepsFlag => _mode is Independent or (RisingEdge | Independent);

        /// <summary>
        /// True when an access to the port gives a pulse.
        /// </summary>
        public bool GivesPulse => _mode == Pulse;

        /// <summary>
        /// True while a pulse is on the line, so that the clocks matter.
        /// </summary>
        public bool IsPulsing => _pulseClocks != 0;

        private bool ChipDrives => _shiftDrives || _mode >= FirstOutputMode;

        /// <summary>
        /// Back to an input with the falling edge active. What the outside gives stays as it is.
        /// </summary>
        public void Reset()
        {
            _shiftDrives = false;
            SetMode(0);
        }

        /// <summary>
        /// Sets the mode from register 12.
        /// </summary>
        /// <remarks>
        /// The line itself makes no flag here, also when its level moves because the chip takes it
        /// or lets go of it. A new handshake or pulse mode starts with the line high. No document
        /// describes either.
        /// </remarks>
        /// <param name="mode">
        /// The three mode bits.
        /// </param>
        public void SetMode(int mode)
        {
            if (mode != _mode)
            {
                _mode = mode;
                _isLow = false;
                _pulseClocks = 0;
            }

            _lastLevel = Level;
        }

        /// <summary>
        /// The outside gives the line a level.
        /// </summary>
        /// <remarks>
        /// The very first level comes from connecting the line and is no edge.
        /// </remarks>
        /// <param name="level">
        /// The level.
        /// </param>
        /// <returns>
        /// True when this was the active edge of an input.
        /// </returns>
        public bool SetOutside(bool level)
        {
            _outside = level;
            if (!_isConnected)
            {
                _isConnected = true;
                _lastLevel = Level;
            }

            return FindEdge();
        }

        /// <summary>
        /// The shift register takes the line, or puts its next level on it.
        /// </summary>
        /// <param name="level">
        /// The level.
        /// </param>
        /// <returns>
        /// True when this was the active edge of a line that register 12 makes an input.
        /// </returns>
        public bool DriveByShift(bool level)
        {
            _shiftDrives = true;
            _shiftLevel = level;
            return FindEdge();
        }

        /// <summary>
        /// The shift register lets go of the line; register 12 has it again.
        /// </summary>
        public void ReleaseByShift()
        {
            _shiftDrives = false;
            _lastLevel = Level;
        }

        /// <summary>
        /// The processor has used the port: handshake and pulse go low.
        /// </summary>
        public void PortAccessed()
        {
            if (_mode == Handshake)
            {
                _isLow = true;
            }
            else if (_mode == Pulse)
            {
                _isLow = true;
                _pulseClocks = PulseWidth;
            }
        }

        /// <summary>
        /// The other control line of the port has had its active edge: the handshake is answered.
        /// </summary>
        public void Answered()
        {
            if (_mode == Handshake)
            {
                _isLow = false;
            }
        }

        /// <summary>
        /// One clock of a pulse.
        /// </summary>
        public void CountPulse()
        {
            if (_pulseClocks != 0 && --_pulseClocks == 0)
            {
                _isLow = false;
            }
        }

        // An active edge is a change to the active level on a line that register 12 makes an input.
        private bool FindEdge()
        {
            bool level = Level;
            if (level == _lastLevel)
            {
                return false;
            }

            _lastLevel = level;
            return _mode < FirstOutputMode && level == ((_mode & RisingEdge) != 0);
        }
    }
}
