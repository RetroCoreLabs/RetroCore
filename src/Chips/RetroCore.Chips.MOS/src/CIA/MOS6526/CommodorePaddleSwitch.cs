//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Chips.MOS.Sound.SID;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The paddle (POT) lines of the two control ports of a Commodore 64 or 128 and the analog
    /// switch that connects one port's pair to the SID's POTX / POTY pins.
    /// </summary>
    /// <remarks>
    /// Each control port has two paddle lines, POT X and POT Y. The SID has only one pair of
    /// converters, so a 4066 analog switch (U28 on the C64 board) connects one port at a time,
    /// steered by two lines of CIA #1 port A:
    ///  - port A bit 6 = 1 connects CONTROL PORT 1 (POT AX / POT AY),
    ///  - port A bit 7 = 1 connects CONTROL PORT 2 (POT BX / POT BY).
    ///
    /// Sources:
    ///  - C64 schematic 251138, sheet 2: the two 4066 switches for POTAX/POTAY (connector CN9,
    ///    "CONTROL PORT 1") are enabled by keyboard column line COL6 = CIA #1 PA6, the two for
    ///    POTBX/POTBY (CN8, "CONTROL PORT 2") by COL7 = PA7.
    ///  - Commodore 64 Programmer's Reference Guide p.322, CIA #1 port A: "7-6 Read Paddles on
    ///    Port A / B (01 = Port A, 10 = Port B)".
    ///  - Commodore 128 Programmer's Reference Guide, CIA #1 table: "KEYBD O/P C6 / SELECT PORT #1
    ///    PADDLES" and "KEYBD O/P C7 / SELECT PORT #2 PADDLES".
    ///  - The GEOS 1351 mouse driver (GEOS source, <c>input/mse1351.s</c>) writes $FF to $DC02
    ///    and $40 to $DC00 (bit 6 only) before it reads the two SID registers.
    /// "Mapping the Commodore 64" gives the two bits the other way round in its entry for 56320
    /// and the same way as above in its entry for 54297; the schematic decides.
    ///
    /// The two select lines are the PINS of port A: a bit set as an input is pulled high, so
    /// after a reset (all inputs) both ports are connected. Feed
    /// <see cref="SetSelectLines"/> from the CIA's port A write event, which reports pin levels.
    ///
    /// CHOSEN, no source found: with BOTH ports connected the SID gets the lower of the two
    /// values. That is exact when one port is empty (an empty port is an open line and changes
    /// nothing). With a paddle in each port the real reading is that of the two resistors side by
    /// side, which is below both; the lower of the two is the nearest simple answer. With NEITHER
    /// port connected the pins are open and read <see cref="NotConnected"/>.
    ///
    /// One class for both machines: the C64 and the C128 build one each and call the same three
    /// methods.
    /// </remarks>
    public sealed class CommodorePaddleSwitch
    {
        // ── Fields ──

        private readonly MOS6581 _sid;

        // Index 0 = control port 1, index 1 = control port 2.
        private readonly byte[] _potX = { NotConnected, NotConnected };
        private readonly byte[] _potY = { NotConnected, NotConnected };

        // CIA #1 port A pin levels, bits 6 and 7 only. Both high after a reset (inputs, pulled up).
        private byte _selectLines = Port1SelectBit | Port2SelectBit;

        // ── Constants ──

        /// <summary>The value of a paddle line with nothing plugged in ($FF, see <see cref="MOS6581.PotNotConnected"/>).</summary>
        public const byte NotConnected = MOS6581.PotNotConnected;

        /// <summary>CIA #1 port A bit 6: high connects control port 1 to the SID.</summary>
        public const byte Port1SelectBit = 0x40;

        /// <summary>CIA #1 port A bit 7: high connects control port 2 to the SID.</summary>
        public const byte Port2SelectBit = 0x80;

        // ── Constructors ──

        /// <summary>Builds the switch in front of a SID; both ports start empty.</summary>
        /// <param name="sid">The SID whose POTX / POTY registers show the connected port.</param>
        public CommodorePaddleSwitch(MOS6581 sid)
        {
            _sid = sid ?? throw new ArgumentNullException(nameof(sid));
            Update();
        }

        // ── Public methods ──

        /// <summary>
        /// Sets the two paddle values of one control port: what the SID would read with only this
        /// port connected (0 = least resistance, 255 = most; a 1351 mouse puts its position
        /// counters here). <see cref="NotConnected"/> for a line with nothing on it.
        /// </summary>
        /// <param name="port">Control port number, 1 or 2.</param>
        /// <param name="potX">The POT X value of that port.</param>
        /// <param name="potY">The POT Y value of that port.</param>
        public void SetPort(int port, byte potX, byte potY)
        {
            int index = IndexOf(port);
            _potX[index] = potX;
            _potY[index] = potY;
            Update();
        }

        /// <summary>The POT X value last set for a control port.</summary>
        /// <param name="port">Control port number, 1 or 2.</param>
        /// <returns>The value, <see cref="NotConnected"/> when never set.</returns>
        public byte PotX(int port) => _potX[IndexOf(port)];

        /// <summary>The POT Y value last set for a control port.</summary>
        /// <param name="port">Control port number, 1 or 2.</param>
        /// <returns>The value, <see cref="NotConnected"/> when never set.</returns>
        public byte PotY(int port) => _potY[IndexOf(port)];

        /// <summary>
        /// Takes the pin levels of CIA #1 port A (only bits 6 and 7 are used) and connects the
        /// ports they select. Call it from the CIA's port A write event.
        /// </summary>
        /// <param name="cia1PortAPins">Port A pin levels: outputs as written, inputs high.</param>
        public void SetSelectLines(byte cia1PortAPins)
        {
            byte lines = (byte)(cia1PortAPins & (Port1SelectBit | Port2SelectBit));
            if (lines == _selectLines)
            {
                return;   // the keyboard scan rewrites port A all the time; only a change matters
            }
            _selectLines = lines;
            Update();
        }

        // ── Private methods ──

        private static int IndexOf(int port)
        {
            if (port != 1 && port != 2)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, "A Commodore 64 or 128 has control ports 1 and 2.");
            }
            return port - 1;
        }

        // Works out what is on the SID's two POT pins and hands it to the chip.
        private void Update()
        {
            byte x = NotConnected;
            byte y = NotConnected;
            if ((_selectLines & Port1SelectBit) != 0)
            {
                x = _potX[0];
                y = _potY[0];
            }
            if ((_selectLines & Port2SelectBit) != 0)
            {
                // Both connected: the lower value (see the class remarks, CHOSEN).
                if (_potX[1] < x) x = _potX[1];
                if (_potY[1] < y) y = _potY[1];
            }
            _sid.SetPotInputs(x, y);
        }
    }
}
