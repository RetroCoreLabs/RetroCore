//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Brooktree Bt457 RAMDAC: one colour channel of 8 bits, with 256 palette entries and 4 overlay
    /// entries. A 24-bit screen has three.
    /// </summary>
    /// <remarks>
    /// Source: Brooktree Product Databook 1989, pages 5-20 to 5-28. The ports are those of the Bt458
    /// (<see cref="SunBt458"/>): 0 address, 1 palette, 2 the control register the address names, 3 overlay
    /// palette. With none of the three channel bits of the test register set, each access to a palette is
    /// one entry (normal mode). With one set, an entry is three accesses, red, green and blue, and the chip
    /// takes only the one of its own channel (RGB mode).
    ///
    /// The control registers have no value at power-on by the data sheet; zero is chosen here. Blinking and
    /// the test register's look at the converter's input are not built.
    /// </remarks>
    internal sealed class SunBt457
    {
        private readonly byte[] _palette = new byte[256];
        private readonly byte[] _overlay = new byte[OverlayEntries];
        private readonly byte[] _control = new byte[TestRegister + 1];
        private byte _address;
        private int _cycle;

        private const int OverlayEntries = 4;
        private const int ReadMaskRegister = 4;
        private const int CommandRegister = 6;
        private const int TestRegister = 7;
        private const int AddressPort = 0;
        private const int PalettePort = 1;
        private const int ControlPort = 2;

        // Command register: CR6 shows the palette where both overlay inputs are 0, CR1 and CR0 let the
        // overlay inputs through.
        private const byte PaletteOn = 0x40;
        private const byte OverlayInputs = 0x03;

        private const byte ChannelBits = 0x07;

        /// <summary>
        /// The palette, for the screen.
        /// </summary>
        internal ReadOnlySpan<byte> Palette => _palette;

        /// <summary>
        /// The overlay palette, for the screen.
        /// </summary>
        internal ReadOnlySpan<byte> Overlay => _overlay;

        /// <summary>
        /// A control register, without going through the address register.
        /// </summary>
        /// <param name="index">
        /// Its number, 0 to 7.
        /// </param>
        /// <returns>
        /// The byte it holds.
        /// </returns>
        internal byte PeekControl(int index) => _control[index & TestRegister];

        internal byte ReadMask => _control[ReadMaskRegister];

        internal int OverlayMask => _control[CommandRegister] & OverlayInputs;

        internal bool IsPaletteOn => (_control[CommandRegister] & PaletteOn) != 0;

        /// <summary>
        /// Puts the address back. The chip has no reset input, so the rest stays.
        /// </summary>
        internal void ResetAddress()
        {
            _address = 0;
            _cycle = 0;
        }

        internal byte Read(int port, bool sideEffects)
        {
            switch (port)
            {
                case AddressPort:
                    if (sideEffects) _cycle = 0;
                    return _address;
                case ControlPort:
                    return _address >= ReadMaskRegister && _address <= TestRegister ? _control[_address] : (byte)0;
                default:
                    if (port != PalettePort && _address >= OverlayEntries) return 0;
                    // Outside its own cycle the chip does not drive the bus; nothing says what is read then.
                    byte value = !IsOwnCycle() ? (byte)0 : port == PalettePort ? _palette[_address] : _overlay[_address];
                    if (sideEffects) Step();
                    return value;
            }
        }

        internal void Write(int port, byte value)
        {
            switch (port)
            {
                case AddressPort:
                    _address = value;
                    _cycle = 0;
                    return;
                case ControlPort:
                    if (_address == TestRegister) value &= 0x0F;
                    if (_address >= ReadMaskRegister && _address <= TestRegister) _control[_address] = value;
                    return;
                default:
                    if (port != PalettePort && _address >= OverlayEntries) return;
                    if (IsOwnCycle())
                    {
                        if (port == PalettePort) _palette[_address] = value;
                        else _overlay[_address] = value;
                    }
                    Step();
                    return;
            }
        }

        // Test register D0, D1 and D2 are red, green and blue, in the order of the three cycles.
        private bool IsOwnCycle()
        {
            int channel = _control[TestRegister] & ChannelBits;
            return channel == 0 || (channel >> _cycle & 1) != 0;
        }

        private void Step()
        {
            if ((_control[TestRegister] & ChannelBits) != 0 && ++_cycle < 3) return;
            _cycle = 0;
            _address++;
        }
    }
}
