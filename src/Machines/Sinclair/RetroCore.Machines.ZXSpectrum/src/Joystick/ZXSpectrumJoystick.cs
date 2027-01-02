//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.Base;
using RetroCore.Machines.ZXSpectrum.Keyboard;

namespace RetroCore.Machines.ZXSpectrum.Joystick
{
    /// <summary>
    /// The joystick interface plugged into the ZX Spectrum: a Kempston interface (its own I/O
    /// port), a ZX Interface 2 (two sockets wired to the keyboard lines), or a cursor interface
    /// (one socket wired to the cursor keys).
    /// </summary>
    /// <remarks>
    /// <para><b>Kempston</b></para>
    /// Kempston Joystick Interface instructions: "the joystick is port mapped to address 31"; the
    /// value read is right 1, left 2, down 4, up 8, plus 16 for fire, and 0 at the centre (so
    /// active high, bits 5 to 7 low). Which address lines the interface decodes is not in the
    /// manual: Nuget/BUGS.md row "ZX Spectrum Kempston interface, which address lines it decodes".
    /// <para><b>ZX Interface 2</b></para>
    /// ZX Interface 2 manual: joystick 1 is read as the keys 6 (left), 7 (right), 8 (down), 9 (up)
    /// and 0 (fire), IN 61438 (half-row $EFFE, bits 0 fire, 1 up, 2 down, 3 right, 4 left);
    /// joystick 2 as the keys 1 (left), 2 (right), 3 (down), 4 (up) and 5 (fire), IN 63486 (half-row
    /// $F7FE, bits 0 left, 1 right, 2 down, 3 up, 4 fire). The +2/+2A/+3 sockets are the same
    /// circuit ("designed to work exactly like the Interface Two", +3 manual chapter 10).
    /// <para><b>Cursor</b></para>
    /// Protek Switchable Joystick Interface manual, cursor position: forward = 7, back = 6, left = 5,
    /// right = 8, fire = 0.
    /// <para><b>How the keyboard interfaces work</b></para>
    /// A switch closes a column line onto a half-row the same way a key does, so the switches are
    /// handed to the keyboard matrix as extra closed contacts
    /// (<see cref="ZXSpectrumKeyboard.SetJoystickLines"/>); a key held on the keyboard is not
    /// touched. Sticks are digital: only the four directions and fire button 1 are wired.
    /// </remarks>
    [Chip(0,
        Name = "Spectrum joystick interface",
        Description = "Joystick interface: Kempston with its own port, or one wired into the keyboard")]
    [ChipRegisterMap(typeof(KempstonRegister))]
    public sealed class ZXSpectrumJoystick : ChipBase, IIODevice, IRegisterRegionFilter
    {
        // Kempston bits (active high).
        private const byte KempstonRight = 1 << 0;
        private const byte KempstonLeft = 1 << 1;
        private const byte KempstonDown = 1 << 2;
        private const byte KempstonUp = 1 << 3;
        private const byte KempstonFire = 1 << 4;

        // The two half-rows the keyboard interfaces use (keyboard matrix row numbers).
        private const int RowKeys1To5 = 3;   // $F7FE: col0 = 1 .. col4 = 5
        private const int RowKeys6To0 = 4;   // $EFFE: col0 = 0, col1 = 9, col2 = 8, col3 = 7, col4 = 6

        private readonly ZXSpectrumKeyboard _keyboard;
        private readonly ControllerPortState[] _sticks = new ControllerPortState[2];
        private ZXSpectrumJoystickInterface _interface;
        private byte _kempstonState;

        /// <summary>
        /// Creates the interface.
        /// </summary>
        /// <param name="joystickInterface">
        /// Which interface is plugged in.
        /// </param>
        /// <param name="keyboard">
        /// The keyboard matrix the Interface 2 and cursor sockets are wired into.
        /// </param>
        public ZXSpectrumJoystick(ZXSpectrumJoystickInterface joystickInterface, ZXSpectrumKeyboard keyboard)
        {
            _keyboard = keyboard;
            _sticks[0] = ControllerPortState.Idle;
            _sticks[1] = ControllerPortState.Idle;
            _interface = joystickInterface;
            Name = NameOf(joystickInterface);
        }

        /// <summary>
        /// Creates a Kempston or an Interface 2.
        /// </summary>
        /// <param name="useSinclair">
        /// True for a ZX Interface 2, false for a Kempston interface.
        /// </param>
        /// <param name="keyboard">
        /// The keyboard matrix the Interface 2 sockets are wired into.
        /// </param>
        public ZXSpectrumJoystick(bool useSinclair, ZXSpectrumKeyboard keyboard)
            : this(useSinclair ? ZXSpectrumJoystickInterface.Sinclair : ZXSpectrumJoystickInterface.Kempston, keyboard)
        {
        }

        /// <summary>
        /// Gets or sets which interface is plugged in. Changing it lets go of every switch the old
        /// one held (the Protek manual: "moving the switch whilst the program is running is
        /// perfectly safe").
        /// </summary>
        public ZXSpectrumJoystickInterface Interface
        {
            get => _interface;
            set
            {
                if (value == _interface) return;
                _interface = value;
                Name = NameOf(value);
                _sticks[0] = ControllerPortState.Idle;
                _sticks[1] = ControllerPortState.Idle;
                Apply();
            }
        }

        /// <summary>
        /// Gets a value indicating whether a ZX Interface 2 is plugged in.
        /// </summary>
        public bool IsSinclair => _interface == ZXSpectrumJoystickInterface.Sinclair;

        /// <summary>
        /// Gets the value the Kempston port reads now (active high).
        /// </summary>
        public byte KempstonState => _kempstonState;

        /// <summary>
        /// Gets the I/O port the Kempston interface answers.
        /// </summary>
        public uint StartPort => 0x1F;

        /// <summary>
        /// Gets the last I/O port the Kempston interface answers.
        /// </summary>
        public uint EndPort => 0x1F;

        /// <summary>
        /// Takes what the first joystick sees now.
        /// </summary>
        /// <param name="state">
        /// The port state.
        /// </param>
        public void Set(in ControllerPortState state)
        {
            Set(0, state);
        }

        /// <summary>
        /// Takes what one joystick sees now (from the shared controller code).
        /// </summary>
        /// <param name="stick">
        /// 0 for the Kempston or cursor socket and Interface 2 joystick 1 (keys 6-0); 1 for
        /// Interface 2 joystick 2 (keys 1-5).
        /// </param>
        /// <param name="state">
        /// The port state; only the four directions and fire button 1 are wired.
        /// </param>
        public void Set(int stick, in ControllerPortState state)
        {
            if (stick < 0 || stick > 1) throw new ArgumentOutOfRangeException(nameof(stick), stick, "the Spectrum interfaces have joystick 0 and 1 only");
            _sticks[stick] = state;
            Apply();
        }

        /// <summary>
        /// Resets the computer. The switches are mechanical, so a stick held across a reset stays
        /// held.
        /// </summary>
        public override void Reset()
        {
        }

        /// <summary>
        /// Gets a value indicating whether a read of <paramref name="port"/> reaches the Kempston
        /// interface: a Kempston is plugged in and the low address byte is 31.
        /// </summary>
        /// <param name="port">
        /// The 16-bit I/O address.
        /// </param>
        /// <returns>
        /// True when the Kempston interface answers.
        /// </returns>
        public bool IsMappedPort(uint port) => _interface == ZXSpectrumJoystickInterface.Kempston && (port & 0x00FF) == 0x1F;

        /// <summary>
        /// Reads the Kempston port.
        /// </summary>
        /// <param name="port">
        /// The 16-bit I/O address.
        /// </param>
        /// <returns>
        /// The joystick bits, active high.
        /// </returns>
        public byte ReadPort(uint port) => _kempstonState;

        /// <summary>
        /// Reads the Kempston port without side effects (there are none).
        /// </summary>
        /// <param name="port">
        /// The 16-bit I/O address.
        /// </param>
        /// <returns>
        /// The joystick bits, active high.
        /// </returns>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <summary>
        /// Takes a write to the Kempston port; the interface has nothing to write to.
        /// </summary>
        /// <param name="port">
        /// The 16-bit I/O address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WritePort(uint port, byte value)
        {
        }

        /// <summary>
        /// Only the Kempston interface has a register; the others press keys of the keyboard.
        /// </summary>
        /// <param name="regionName">
        /// The region name of the register map.
        /// </param>
        /// <returns>
        /// True when a Kempston interface is plugged in.
        /// </returns>
        public bool HasRegisterRegion(string? regionName) => _interface == ZXSpectrumJoystickInterface.Kempston;

        // The name shown for the chip.
        private static string NameOf(ZXSpectrumJoystickInterface joystickInterface)
        {
            switch (joystickInterface)
            {
                case ZXSpectrumJoystickInterface.Kempston: return "Kempston-Joystick";
                case ZXSpectrumJoystickInterface.Sinclair: return "Interface2-Joystick";
                case ZXSpectrumJoystickInterface.Cursor: return "Cursor-Joystick";
                default: throw new ArgumentOutOfRangeException(nameof(joystickInterface), joystickInterface, "unknown joystick interface");
            }
        }

        // Drives the Kempston value or the keyboard lines from the two sticks, for the interface
        // plugged in now. The interfaces not plugged in hold nothing.
        private void Apply()
        {
            byte kempston = 0;
            byte keys1To5 = 0;
            byte keys6To0 = 0;
            ControllerPortState first = _sticks[0];
            ControllerPortState second = _sticks[1];
            switch (_interface)
            {
                case ZXSpectrumJoystickInterface.Kempston:
                    kempston = first.ToSwitchBits(KempstonUp, KempstonDown, KempstonLeft, KempstonRight, KempstonFire);
                    break;

                case ZXSpectrumJoystickInterface.Sinclair:
                    // Joystick 1 on 6-0: 0 fire (col0), 9 up (col1), 8 down (col2), 7 right
                    // (col3), 6 left (col4).
                    keys6To0 = first.ToSwitchBits(0x02, 0x04, 0x10, 0x08, 0x01);
                    // Joystick 2 on 1-5: 1 left (col0), 2 right (col1), 3 down (col2), 4 up
                    // (col3), 5 fire (col4).
                    keys1To5 = second.ToSwitchBits(0x08, 0x04, 0x01, 0x02, 0x10);
                    break;

                case ZXSpectrumJoystickInterface.Cursor:
                    // 5 left (row 3 col4); 6 down (col4), 7 up (col3), 8 right (col2), 0 fire
                    // (col0) on row 4.
                    keys1To5 = first.ToSwitchBits(0, 0, 0x10, 0, 0);
                    keys6To0 = first.ToSwitchBits(0x08, 0x10, 0, 0x04, 0x01);
                    break;

                default:
                    throw new InvalidOperationException("unknown joystick interface " + _interface);
            }
            _kempstonState = kempston;
            _keyboard.SetJoystickLines(RowKeys1To5, keys1To5);
            _keyboard.SetJoystickLines(RowKeys6To0, keys6To0);
        }
    }

    /// <summary>
    /// The joystick interfaces a ZX Spectrum can have plugged in.
    /// </summary>
    public enum ZXSpectrumJoystickInterface
    {
        /// <summary>
        /// Kempston: one socket, read on I/O port 31.
        /// </summary>
        Kempston,

        /// <summary>
        /// ZX Interface 2 (and the +2/+3 sockets): two sockets read as the keys 6-0 and 1-5.
        /// </summary>
        Sinclair,

        /// <summary>
        /// Cursor interface: one socket read as the keys 5, 6, 7, 8 and 0.
        /// </summary>
        Cursor,
    }
}
