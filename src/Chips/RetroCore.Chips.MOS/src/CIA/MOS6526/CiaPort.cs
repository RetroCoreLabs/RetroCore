//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// One port: eight pins, each with an output latch and a direction bit.
    /// </summary>
    /// <remarks>
    /// MOS 6526 data sheet, section I/O ports. A pin that is an input is pulled up inside the chip.
    /// </remarks>
    internal sealed class CiaPort
    {
        private readonly byte _givesWay;

        /// <summary>
        /// Makes a port.
        /// </summary>
        /// <param name="givesWay">
        /// High outputs that a part outside can pull low (<see cref="CiaModel"/>).
        /// </param>
        public CiaPort(byte givesWay)
        {
            _givesWay = givesWay;
        }

        /// <summary>
        /// The output latch. It keeps all eight bits, those of input pins too.
        /// </summary>
        public byte Latch { get; set; }

        /// <summary>
        /// The direction of each pin: 1 = output.
        /// </summary>
        public byte Direction { get; set; }

        /// <summary>
        /// Pins that something outside connects to ground: 0 = low, whatever the chip does. A reset of the chip
        /// does not open a switch outside, so it keeps them.
        /// </summary>
        public byte OutsideMask { get; set; } = 0xFF;

        /// <summary>
        /// The pins as the chip alone drives them: outputs at the level of the latch, inputs pulled up.
        /// </summary>
        public byte Driven => (byte)(Latch | ~Direction);

        /// <summary>
        /// Clears the latch and makes all pins inputs.
        /// </summary>
        public void Reset()
        {
            Latch = 0;
            Direction = 0;
        }

        /// <summary>
        /// The level of the pins, chip and outside together. This is what a read of the port gives.
        /// </summary>
        /// <param name="driven">
        /// The pins as the chip drives them.
        /// </param>
        /// <param name="outputs">
        /// The pins the chip drives: 1 = output.
        /// </param>
        /// <param name="outside">
        /// The levels the machine puts on the pins.
        /// </param>
        /// <returns>
        /// The levels.
        /// </returns>
        public byte Pins(byte driven, byte outputs, byte outside)
        {
            int holds = outputs & ~_givesWay;
            return (byte)(driven & (outside | holds) & OutsideMask);
        }
    }
}
