//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The interrupt part: seven flags, seven enables, and one output (registers 13 and 14).
    /// </summary>
    internal sealed class ViaInterrupts
    {
        private byte _flags;
        private byte _enables;

        /// <summary>
        /// The seven flags, bits 0-6.
        /// </summary>
        public byte Flags => _flags;

        /// <summary>
        /// The interrupt output: true, the line is pulled low, while any flag and its enable are both 1.
        /// </summary>
        public bool Active => (_flags & _enables) != 0;

        /// <summary>
        /// Register 13: the flags, and the output in bit 7.
        /// </summary>
        public byte FlagRegister => (byte)(_flags | (Active ? (byte)IrqFlags.IrqBit7 : 0));

        /// <summary>
        /// Register 14: the enables. Bit 7 always reads 1.
        /// </summary>
        public byte EnableRegister => (byte)(_enables | (byte)IrqFlags.IrqBit7);

        /// <summary>
        /// Clears all flags and enables.
        /// </summary>
        public void Reset()
        {
            _flags = 0;
            _enables = 0;
        }

        /// <summary>
        /// Tells whether any of some flags is set.
        /// </summary>
        /// <param name="flags">
        /// The flags to look at.
        /// </param>
        /// <returns>
        /// True when at least one is set.
        /// </returns>
        public bool IsSet(IrqFlags flags)
        {
            return (_flags & (byte)flags) != 0;
        }

        /// <summary>
        /// Sets flags. A flag is set also when its enable is 0.
        /// </summary>
        /// <param name="flags">
        /// The flags.
        /// </param>
        public void Set(IrqFlags flags)
        {
            _flags |= (byte)(flags & IrqFlags.AllSources);
        }

        /// <summary>
        /// Clears flags.
        /// </summary>
        /// <param name="flags">
        /// The flags. Bit 7 is no flag and is left out.
        /// </param>
        public void Clear(IrqFlags flags)
        {
            _flags &= (byte)~flags;
        }

        /// <summary>
        /// Writes register 14: with bit 7 = 1 every other 1 sets its enable, with bit 7 = 0 it clears it.
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WriteEnables(byte value)
        {
            byte named = (byte)(value & (byte)IrqFlags.AllSources);
            if ((value & (byte)IrqFlags.IrqBit7) != 0)
            {
                _enables |= named;
            }
            else
            {
                _enables &= (byte)~named;
            }
        }
    }
}
