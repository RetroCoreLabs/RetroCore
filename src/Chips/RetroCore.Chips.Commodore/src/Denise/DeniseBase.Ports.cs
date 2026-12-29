//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Denise
{
    // The four counters of the two control ports. They always run; the two lowest bits of each are made
    // from the pins and the upper six count when those two pass from 3 to 0 or back. Source: Amiga
    // Hardware Reference Manual, chapter 8, figure 8-2, and appendix A, JOY0DAT and JOYTEST.
    public abstract partial class DeniseBase
    {
        // Up and down in bits 15-8, left and right in bits 7-0: as the registers show them.
        private readonly byte[] _verticalCount = new byte[2];
        private readonly byte[] _horizontalCount = new byte[2];

        /// <summary>
        /// Sets the levels of pins 1 to 4 of a control port.
        /// </summary>
        /// <param name="port">
        /// 0 for the port marked 1 (JOY0DAT), 1 for the port marked 2 (JOY1DAT).
        /// </param>
        /// <param name="pins">
        /// Pin 1 in bit 0 to pin 4 in bit 3; 1 is high. Pins 1 and 3 drive the vertical counter, pins 2
        /// and 4 the horizontal one.
        /// </param>
        public void SetPortPins(int port, int pins)
        {
            Count(ref _verticalCount[port], pins & 1, (pins >> 2) & 1);
            Count(ref _horizontalCount[port], (pins >> 1) & 1, (pins >> 3) & 1);
        }

        private static void Count(ref byte counter, int first, int second)
        {
            int low = ((second ^ 1) << 1) | (first ^ second);
            int before = counter & 3;
            int upper = counter & 0xFC;
            // A jump of two at once leaves the upper bits alone (not in the Commodore manuals).
            if (before == 3 && low == 0) upper += 4;
            else if (before == 0 && low == 3) upper -= 4;
            counter = (byte)(upper | low);
        }

        // Nothing: no source says that a reset clears the counters, and the pins stay as they are.
        private void ResetPorts()
        {
        }

        private void WritePortRegister(int offset, ushort value)
        {
            if (offset != AmigaRegister.JOYTEST) return;
            for (int port = 0; port < 2; port++)
            {
                _verticalCount[port] = (byte)(((value >> 8) & 0xFC) | (_verticalCount[port] & 3));
                _horizontalCount[port] = (byte)((value & 0xFC) | (_horizontalCount[port] & 3));
            }
        }

        private bool ReadPortRegister(int offset, out ushort value)
        {
            value = 0;
            if (offset != AmigaRegister.JOY0DAT && offset != AmigaRegister.JOY1DAT) return false;
            int port = offset == AmigaRegister.JOY0DAT ? 0 : 1;
            value = (ushort)((_verticalCount[port] << 8) | _horizontalCount[port]);
            return true;
        }
    }
}
