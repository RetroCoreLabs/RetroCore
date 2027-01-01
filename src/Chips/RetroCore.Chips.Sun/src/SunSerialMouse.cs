//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Mouse Systems M2/M3 Mouse Technical Reference Manual, P/N 300771-001, 1985, pages 4 and 5: the five-byte block
//   SunOS 4.1 manual page ms(4M) and sundev/ms.c: the button byte, and the values a movement byte never has
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Sun optical mouse: a Mouse Systems mouse on a serial line of 1200 bits per second.
    /// </summary>
    /// <remarks>
    /// It sends a block of five bytes, and only when something changed:
    /// <list type="number">
    /// <item><description>1000 0LMR: the buttons, 0 for a pressed one.</description></item>
    /// <item><description>The movement to the right.</description></item>
    /// <item><description>The movement up.</description></item>
    /// <item><description>The movement to the right since byte 2 was made.</description></item>
    /// <item><description>The movement up since byte 3 was made.</description></item>
    /// </list>
    /// One <see cref="Tick"/> is the time of one block: fifty bits with start and stop bits, so 24 in a second.
    /// </remarks>
    [Chip(24, Description = "MouseSystems 5-byte serial mouse encoder feeding Z8530 SCC Channel B at 1200 baud",
        Manufacturer = "Sun Microsystems", Name = "SUNMOUSE", Year = 1984)]
    public sealed class SunSerialMouse : ChipBase
    {
        private const int BitsPerSecond = 1200;
        private const int BlockLength = 5;

        private const byte Sync = 0x80;
        private const byte LeftReleased = 0x04;
        private const byte MiddleReleased = 0x02;
        private const byte RightReleased = 0x01;
        private const byte AllReleased = Sync | LeftReleased | MiddleReleased | RightReleased;

        // A movement is a byte in two's complement, but never 80H to 87H: those are button bytes (ms(4M)).
        private const int MaxDelta = 127;
        private const int MinDelta = -120;

        private readonly Z8530SCC _scc;
        private byte _buttons;
        private bool _buttonsChanged;
        private int _right;
        private int _up;

        /// <summary>
        /// Connects a mouse to channel B of a serial chip.
        /// </summary>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        /// <param name="name">
        /// The name of this mouse.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="scc"/> is null.
        /// </exception>
        public SunSerialMouse(Z8530SCC scc, string name = "SUNMOUSE")
        {
            ArgumentNullException.ThrowIfNull(scc);
            _scc = scc;
            Name = name;
            Reset();
        }

        /// <summary>
        /// The button byte of the last block sent; 87H, no button pressed, before the first.
        /// </summary>
        public byte LastButtonByte { get; private set; }

        /// <summary>
        /// True when there is something to send.
        /// </summary>
        public bool HasPendingState => _buttonsChanged || _right != 0 || _up != 0;

        /// <summary>
        /// Sends a block when something changed.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled || !HasPendingState) return;
            Span<byte> block = stackalloc byte[BlockLength];
            block[0] = _buttons;
            // What does not fit in the two movements goes in the next block.
            for (int i = 1; i < BlockLength; i += 2)
            {
                block[i] = TakeDelta(ref _right);
                block[i + 1] = TakeDelta(ref _up);
            }

            _buttonsChanged = false;
            LastButtonByte = _buttons;
            for (int i = 0; i < BlockLength; i++)
            {
                _scc.ReceiveCharacter(channelA: false, block[i], BitsPerSecond);
            }
        }

        /// <summary>
        /// All buttons up and no movement.
        /// </summary>
        public override void Reset()
        {
            _buttons = AllReleased;
            LastButtonByte = AllReleased;
            _buttonsChanged = false;
            _right = 0;
            _up = 0;
        }

        /// <summary>
        /// Sets the buttons.
        /// </summary>
        /// <param name="left">
        /// True when the left button is pressed.
        /// </param>
        /// <param name="middle">
        /// True when the middle button is pressed.
        /// </param>
        /// <param name="right">
        /// True when the right button is pressed.
        /// </param>
        public void UpdateButtons(bool left, bool middle, bool right)
        {
            byte buttons = Sync;
            if (!left) buttons |= LeftReleased;
            if (!middle) buttons |= MiddleReleased;
            if (!right) buttons |= RightReleased;
            if (buttons == _buttons) return;
            _buttons = buttons;
            _buttonsChanged = true;
        }

        /// <summary>
        /// Moves the mouse.
        /// </summary>
        /// <param name="dx">
        /// The movement to the right.
        /// </param>
        /// <param name="dy">
        /// The movement down, as on a screen; the mouse itself counts up.
        /// </param>
        public void AccumulateDeltas(int dx, int dy)
        {
            _right += dx;
            _up -= dy;
        }

        /// <summary>
        /// Makes the byte for a movement.
        /// </summary>
        /// <param name="delta">
        /// The movement.
        /// </param>
        /// <returns>
        /// The movement in two's complement, limited to -120 to 127.
        /// </returns>
        internal static byte EncodeDelta(int delta) => (byte)Math.Clamp(delta, MinDelta, MaxDelta);

        private static byte TakeDelta(ref int movement)
        {
            byte encoded = EncodeDelta(movement);
            movement -= (sbyte)encoded;
            return encoded;
        }
    }
}
