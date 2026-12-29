//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Paula
{
    // The pot pins of the two control ports: the second and third buttons. Source: Amiga Hardware
    // Reference Manual, chapter 8, table 8-4. Not built: the counters that time a resistor on a pin.
    public sealed partial class Paula8364
    {
        // The pins a button holds at ground, in the places of POTGOR's data bits.
        private int _pinsAtGround;

        /// <summary>
        /// Tells which of the button pins of a control port a button joins to ground.
        /// </summary>
        /// <param name="port">
        /// 0 for the port marked 1, 1 for the port marked 2.
        /// </param>
        /// <param name="pin5Low">
        /// Pin 5, the middle button of a mouse and the third one of a joystick.
        /// </param>
        /// <param name="pin9Low">
        /// Pin 9, the right button of a mouse and the second one of a joystick.
        /// </param>
        public void SetButtonPins(int port, bool pin5Low, bool pin9Low)
        {
            int shift = port * 4;
            _pinsAtGround &= ~(0x0500 << shift);
            if (pin5Low) _pinsAtGround |= 0x0100 << shift;
            if (pin9Low) _pinsAtGround |= 0x0400 << shift;
        }

        // Bits 15-8 are four pairs, output enable and data. A pin that is not an output is pulled up,
        // so with nothing plugged in it reads 1. A button wins over the output.
        private ushort ReadPotPins()
        {
            int pins = 0;
            for (int data = 0x0100; data <= 0x4000; data <<= 2)
            {
                bool output = (_potControl & (data << 1)) != 0;
                if (!output || (_potControl & data) != 0) pins |= data;
            }
            return (ushort)(pins & ~_pinsAtGround);
        }
    }
}
