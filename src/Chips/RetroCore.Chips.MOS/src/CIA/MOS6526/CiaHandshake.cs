//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The PC pin: a low pulse of one clock after each read or write of port B.
    /// </summary>
    /// <remarks>
    /// MOS 6526 data sheet, section Handshaking; 8520 specification, section 1.5.2. The pulse comes from an edge
    /// detector (study of the 8521R1, 6502.org forum, topic 7418, section 5c). Accesses in two clocks in a row give one
    /// pulse of two clocks; of two accesses with one clock between them only the first gives a pulse.
    /// </remarks>
    internal sealed class CiaHandshake
    {
        private readonly int _pulseBit;     // the access that gives the pulse now
        private readonly int _blockBit;     // the one two clocks before it, which stops it
        private readonly int _allBits;

        private int _accesses;              // a bit for each clock, the last one in bit 0
        private bool _accessed;

        /// <summary>
        /// Makes the pin.
        /// </summary>
        /// <param name="clocksToPulse">
        /// Clocks from the access to the pulse.
        /// </param>
        public CiaHandshake(int clocksToPulse)
        {
            _pulseBit = 1 << (clocksToPulse - 1);
            _blockBit = _pulseBit << 2;
            _allBits = (_blockBit << 1) - 1;
        }

        /// <summary>
        /// Level of the pin, on change.
        /// </summary>
        public event CiaLineOutput? OnOutput;

        /// <summary>
        /// The level of the pin.
        /// </summary>
        public bool Level { get; private set; } = true;

        /// <summary>
        /// Something is on its way: the next clock is needed.
        /// </summary>
        public bool IsBusy { get; private set; }

        /// <summary>
        /// Port B is read or written in this clock.
        /// </summary>
        public void PortAccessed()
        {
            _accessed = true;
            IsBusy = true;
        }

        /// <summary>
        /// Lets the pin go high.
        /// </summary>
        public void Reset()
        {
            _accesses = 0;
            _accessed = false;
            IsBusy = false;
            SetLevel(true);
        }

        /// <summary>
        /// One clock. It may be left out while <see cref="IsBusy"/> is false.
        /// </summary>
        public void Clock()
        {
            _accesses = ((_accesses << 1) | (_accessed ? 1 : 0)) & _allBits;
            _accessed = false;
            IsBusy = _accesses != 0;
            SetLevel((_accesses & (_pulseBit | _blockBit)) != _pulseBit);
        }

        private void SetLevel(bool level)
        {
            if (level != Level)
            {
                Level = level;
                OnOutput?.Invoke(level);
            }
        }
    }
}
