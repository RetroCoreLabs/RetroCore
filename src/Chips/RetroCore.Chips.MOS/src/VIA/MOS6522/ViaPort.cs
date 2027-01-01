//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// One port: output register, direction register, eight pins, the input latch, and the two
    /// control lines that go with it.
    /// </summary>
    internal sealed class ViaPort
    {
        private readonly bool _outputsReadPins;
        private byte _outside = 0xFF;   // pins nobody drives read high
        private bool _latchEnabled;
        private bool _isHeld;
        private byte _held;

        /// <summary>
        /// Makes a port.
        /// </summary>
        /// <param name="outputsReadPins">
        /// True for port A: a read gives the level on the pin, for outputs too. False for port B: for
        /// an output it gives the bit of the output register.
        /// </param>
        public ViaPort(bool outputsReadPins)
        {
            _outputsReadPins = outputsReadPins;
        }

        /// <summary>
        /// The output register.
        /// </summary>
        public byte Output { get; set; }

        /// <summary>
        /// The direction register: 1 = the chip drives the pin.
        /// </summary>
        public byte Direction { get; set; }

        /// <summary>
        /// CA1 or CB1.
        /// </summary>
        public ViaControlLine Line1 { get; } = new ViaControlLine();

        /// <summary>
        /// CA2 or CB2.
        /// </summary>
        public ViaControlLine Line2 { get; } = new ViaControlLine();

        /// <summary>
        /// The levels on the pins.
        /// </summary>
        /// <remarks>
        /// A pin of port A is high unless the chip or the board pulls it low; if they disagree the low
        /// one wins. A reader of port B never sees such a quarrel, so boards need not say what they do
        /// to a pin the chip drives, and only the level of the chip counts there.
        /// </remarks>
        public byte Pins => _outputsReadPins
            ? (byte)((Output | ~Direction) & _outside)
            : (byte)((Output & Direction) | (_outside & ~Direction));

        /// <summary>
        /// What a read of the port gives.
        /// </summary>
        /// <returns>
        /// The byte the processor reads.
        /// </returns>
        public byte Read()
        {
            if (!_isHeld)
            {
                return Pins;
            }

            return _outputsReadPins ? _held : (byte)((Output & Direction) | (_held & ~Direction));
        }

        /// <summary>
        /// The board gives the pins new levels.
        /// </summary>
        /// <param name="levels">
        /// 1 for every pin the board does not pull low.
        /// </param>
        public void SetOutside(byte levels)
        {
            _outside = levels;
        }

        /// <summary>
        /// Clears both registers and opens the latch. What the board gives stays as it is.
        /// </summary>
        public void Reset()
        {
            Output = 0;
            Direction = 0;
            _latchEnabled = false;
            _isHeld = false;
            Line1.Reset();
            Line2.Reset();
        }

        /// <summary>
        /// Sets the latch bit from register 11.
        /// </summary>
        /// <param name="isEnabled">
        /// The bit.
        /// </param>
        /// <param name="line1Flag">
        /// The flag of CA1 or CB1.
        /// </param>
        public void EnableLatch(bool isEnabled, bool line1Flag)
        {
            _latchEnabled = isEnabled;
            FollowFlag(line1Flag);
        }

        /// <summary>
        /// Opens or closes the latch. It is closed while its bit in register 11 and the flag of CA1
        /// or CB1 are both 1, and it takes the pins at the moment it closes.
        /// </summary>
        /// <param name="line1Flag">
        /// The flag.
        /// </param>
        public void FollowFlag(bool line1Flag)
        {
            bool isHeld = _latchEnabled && line1Flag;
            if (isHeld && !_isHeld)
            {
                _held = Pins;
            }

            _isHeld = isHeld;
        }
    }
}
