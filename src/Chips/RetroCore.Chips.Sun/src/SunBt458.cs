//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Brooktree Bt458 RAMDAC as Sun's 8-bit frame buffers use it: 256 colours of 24 bits, the
    /// overlay colours and the control registers.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// Sun's "SPARCstation 1 S4 Chip Set" (960-1043-03, January 1990), Programmer's Model, page 19,
    /// and the self test of the TCX in the SPARCstation 4 PROM (ss4.bin, "test-bt458", 0x18876),
    /// which writes and reads back every register named here.
    /// <para><b>Ports</b></para>
    /// C1 and C0 pick the port: 0 address, 1 colour palette, 2 control register named by the
    /// address (4 read mask, 5 blink mask, 6 command, 7 test), 3 overlay palette. A colour is three
    /// accesses, red, green and blue; the third steps the address.
    /// <para><b>Assumptions</b></para>
    /// The overlay palette steps the same address and red-green-blue count as the colour palette.
    /// <para><b>Not acted on</b></para>
    /// Blinking, the command register's switches and the test register; no overlay plane is wired
    /// on these boards, so an overlay colour is never seen.
    /// </remarks>
    public sealed class SunBt458
    {
        private readonly byte[] _palette = new byte[Colours * 3];
        private readonly byte[] _overlay = new byte[OverlayColours * 3];
        private readonly byte[] _control = new byte[Colours];
        private readonly uint[] _argb = new uint[Colours];
        private readonly byte[] _held = new byte[2];
        private byte _address;
        // 0, 1, 2: the next palette access is red, green, blue.
        private int _component;

        private const int Colours = 256;
        private const int OverlayColours = 4;
        private const byte ReadMaskRegister = 4;
        private const uint Opaque = 0xFF00_0000u;

        /// <summary>
        /// Port 0: the address register.
        /// </summary>
        public const int AddressPort = 0;

        /// <summary>
        /// Port 1: the colour palette.
        /// </summary>
        public const int PalettePort = 1;

        /// <summary>
        /// Port 2: the control register the address names.
        /// </summary>
        public const int ControlPort = 2;

        /// <summary>
        /// Port 3: the overlay palette.
        /// </summary>
        public const int OverlayPort = 3;

        /// <summary>
        /// Builds a RAMDAC with a grey palette.
        /// </summary>
        public SunBt458() => Reset();

        /// <summary>
        /// The colour of each pixel value as 0xAARRGGBB, before the read mask.
        /// </summary>
        public ReadOnlySpan<uint> Argb => _argb;

        /// <summary>
        /// A control register, without going through the address register.
        /// </summary>
        /// <param name="index">
        /// Its number, 0 to 255.
        /// </param>
        /// <returns>
        /// The byte it holds.
        /// </returns>
        public byte PeekControl(int index) => _control[index & 0xFF];

        /// <summary>
        /// The read mask: which bits of a pixel reach the palette.
        /// </summary>
        public byte ReadMask => _control[ReadMaskRegister];

        /// <summary>
        /// Power-on. No reset value was found; a grey palette and an open read mask are chosen, so
        /// that every run is the same.
        /// </summary>
        public void Reset()
        {
            Array.Clear(_control);
            Array.Clear(_overlay);
            _control[ReadMaskRegister] = 0xFF;
            _address = 0;
            _component = 0;
            for (int i = 0; i < Colours; i++)
            {
                SetColour(i, (byte)i, (byte)i, (byte)i);
            }
        }

        /// <summary>
        /// Reads a port.
        /// </summary>
        /// <param name="port">
        /// 0 to 3.
        /// </param>
        /// <param name="peek">
        /// True for a debugger: the palette does not step.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte Read(int port, bool peek)
        {
            switch (port)
            {
                case AddressPort:
                    return _address;
                case ControlPort:
                    return _control[_address];
                default:
                    byte value = port == PalettePort
                        ? _palette[_address * 3 + _component]
                        : _overlay[_address % OverlayColours * 3 + _component];
                    if (!peek)
                    {
                        Step();
                    }
                    return value;
            }
        }

        /// <summary>
        /// Writes a port.
        /// </summary>
        /// <param name="port">
        /// 0 to 3.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(int port, byte value)
        {
            switch (port)
            {
                case AddressPort:
                    _address = value;
                    _component = 0;
                    return;
                case ControlPort:
                    _control[_address] = value;
                    return;
                default:
                    // A colour is stored only when its blue value is written (Programmer's Model, page 19).
                    if (_component < 2)
                    {
                        _held[_component] = value;
                    }
                    else if (port == PalettePort)
                    {
                        SetColour(_address, _held[0], _held[1], value);
                    }
                    else
                    {
                        int entry = _address % OverlayColours * 3;
                        _overlay[entry] = _held[0];
                        _overlay[entry + 1] = _held[1];
                        _overlay[entry + 2] = value;
                    }
                    Step();
                    return;
            }
        }

        private void SetColour(int index, byte red, byte green, byte blue)
        {
            _palette[index * 3] = red;
            _palette[index * 3 + 1] = green;
            _palette[index * 3 + 2] = blue;
            _argb[index] = Opaque | (uint)(red << 16) | (uint)(green << 8) | blue;
        }

        private void Step()
        {
            _component++;
            if (_component == 3)
            {
                _component = 0;
                _address++;
            }
        }
    }
}
