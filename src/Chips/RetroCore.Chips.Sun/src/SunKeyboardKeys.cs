//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The key codes a Sun keyboard sends down its serial line, built from host key presses and
    /// host text, the way the real keyboard would have sent them.
    /// </summary>
    /// <remarks>
    /// <para><b>What a Sun keyboard sends</b></para>
    /// One make code when a key goes down, the same code with bit 7 set when it comes up, and
    /// IDLE (<c>0x7F</c>) once the last held key is up. The keyboard never sends a second make
    /// code for a key that is already down: it has no auto-repeat (SunOS repeats in software).
    ///
    /// <para><b>Why that matters: Shift flips</b></para>
    /// The SunOS 4.1.3 keyboard driver changes the shift state with
    /// <c>k->k_shiftmask ^= shiftbit</c> (sys/sundev/kbd.c, kbdtranslate, the SHIFTKEYS case) on
    /// every press AND every release of a Shift key. A second press of a Shift that is already
    /// down therefore turns shift OFF. Two ways the host used to cause exactly that, both measured
    /// at the SunOS shell on 2026-10-28 (Shift held, then "W" typed, echoed "w"):
    ///  - the user holds Shift, and the text "W" arrives; wrapping it in another Left Shift press
    ///    sent the second press;
    ///  - Windows repeats key-down events for a held Shift, and each one went down the line.
    /// IDLE also matters to the driver: it keeps only the idle shifts
    /// (<c>k->k_shiftmask AND= k_idleshifts</c>, same file), so a keyboard that never sends it
    /// can leave a shift stuck.
    ///
    /// <para><b>Text</b></para>
    /// Host text arrives already resolved to a character (the host keyboard layout, Shift and
    /// AltGr applied). <see cref="Type"/> sends the Sun key for it with Shift held exactly when
    /// the Sun keyboard needs it: it presses Left Shift if no Shift is down, and lifts a held Shift
    /// for a character that is unshifted on the Sun. A Nordic Shift+0 gives "=", which is an
    /// unshifted key on a Sun keyboard.
    ///
    /// <para><b>Waiting for room</b></para>
    /// Every key is two or three bytes, and the serial chip's receive queue holds 17. A host can type
    /// faster than the machine reads, so a byte the chip has no room for waits here and is sent, in
    /// order, as the machine reads. Before, such bytes were lost: a missing break code left a key held
    /// down, and the next press of it did nothing.
    /// </remarks>
    public sealed class SunKeyboardKeys
    {
        /// <summary>
        /// Offers one byte to the keyboard line.
        /// </summary>
        /// <param name="value">
        /// The byte: a make code, a break code (make OR 0x80), or IDLE.
        /// </param>
        /// <returns>
        /// <c>false</c> when the line has no room; the byte is offered again later.
        /// </returns>
        public delegate bool TrySendByte(byte value);

        /// <summary>
        /// The IDLE code a Sun keyboard sends when no key is down.
        /// </summary>
        public const byte Idle = 0x7F;

        /// <summary>
        /// Where the bytes go.
        /// </summary>
        private readonly TrySendByte _trySend;

        /// <summary>
        /// The bytes the line had no room for, oldest first.
        /// </summary>
        private readonly Queue<byte> _waiting = new Queue<byte>();

        /// <summary>
        /// Which key codes are down now, indexed by make code.
        /// </summary>
        private readonly bool[] _down = new bool[128];

        /// <summary>
        /// How many entries of <see cref="_down"/> are set.
        /// </summary>
        private int _downCount;

        /// <summary>
        /// Initializes a new <see cref="SunKeyboardKeys"/>.
        /// </summary>
        /// <param name="trySend">
        /// Where each byte goes. Call <see cref="SendWaiting"/> when it has room again.
        /// </param>
        public SunKeyboardKeys(TrySendByte trySend)
        {
            _trySend = trySend;
        }

        /// <summary>
        /// Initializes a new <see cref="SunKeyboardKeys"/> on channel A of a Sun's keyboard serial chip.
        /// </summary>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        public SunKeyboardKeys(Z8530SCC scc)
        {
            _trySend = value => scc.TryQueueReceiveData(channelA: true, data: value);
            scc.OnChannelAReceiveRoom += SendWaiting;
        }

        /// <summary>
        /// Whether a key is down.
        /// </summary>
        /// <param name="code">
        /// The key's make code.
        /// </param>
        /// <returns>
        /// <c>true</c> while the key is held.
        /// </returns>
        public bool IsDown(byte code)
        {
            return code < _down.Length && _down[code];
        }

        /// <summary>
        /// A key goes down. Sends its make code, unless it is already down.
        /// </summary>
        /// <param name="code">
        /// The key's make code, 1 to 126; 0 is ignored.
        /// </param>
        public void Press(byte code)
        {
            if (code == 0 || code >= Idle || _down[code]) return;
            _down[code] = true;
            _downCount++;
            Send(code);
        }

        /// <summary>
        /// A key comes up. Sends its break code, and IDLE when it was the last key down. Nothing is
        /// sent for a key that is not down.
        /// </summary>
        /// <param name="code">
        /// The key's make code, 1 to 126; 0 is ignored.
        /// </param>
        public void Release(byte code)
        {
            if (code == 0 || code >= Idle || !_down[code]) return;
            _down[code] = false;
            _downCount--;
            Send((byte)(code | SunKeyboardMapper.KEY_UP_BIT));
            if (_downCount == 0)
            {
                Send(Idle);
            }
        }

        /// <summary>
        /// Types one key the way a person would, with Shift held only if the character needs it.
        /// </summary>
        /// <param name="code">
        /// The key's make code; 0 is ignored.
        /// </param>
        /// <param name="needsShift">
        /// Whether the Sun keyboard gives the wanted character with Shift held.
        /// </param>
        public void Type(byte code, bool needsShift)
        {
            if (code == 0) return;

            bool leftHeld = _down[SunKeyboardMapper.SUN_KEY_LEFT_SHIFT];
            bool rightHeld = _down[SunKeyboardMapper.SUN_KEY_RIGHT_SHIFT];
            bool shiftHeld = leftHeld || rightHeld;

            if (needsShift && !shiftHeld)
            {
                Press(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT);
                Press(code);
                Release(code);
                Release(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT);
                return;
            }

            if (!needsShift && shiftHeld)
            {
                // Lift the held Shift keys for this one key, then put them back down, so the
                // driver ends with the same shift state the user is holding.
                if (leftHeld) Release(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT);
                if (rightHeld) Release(SunKeyboardMapper.SUN_KEY_RIGHT_SHIFT);
                Press(code);
                Release(code);
                if (leftHeld) Press(SunKeyboardMapper.SUN_KEY_LEFT_SHIFT);
                if (rightHeld) Press(SunKeyboardMapper.SUN_KEY_RIGHT_SHIFT);
                return;
            }

            Press(code);
            Release(code);
        }

        /// <summary>
        /// Sends one byte of the keyboard, after those that still wait: a key code or an answer to a command.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Send(byte value)
        {
            _waiting.Enqueue(value);
            SendWaiting();
        }

        /// <summary>
        /// Sends the waiting bytes until the line has no more room.
        /// </summary>
        public void SendWaiting()
        {
            while (_waiting.Count != 0 && _trySend(_waiting.Peek()))
            {
                _waiting.Dequeue();
            }
        }

        /// <summary>
        /// Forgets every held key and every byte still waiting, as the keyboard does when it is reset.
        /// </summary>
        public void Clear()
        {
            _waiting.Clear();
            Array.Clear(_down, 0, _down.Length);
            _downCount = 0;
        }
    }
}
