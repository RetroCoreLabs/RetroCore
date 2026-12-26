//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// A Sun Type-4 keyboard on channel A of a Z8530: it answers the commands the machine sends
    /// it and sends the key codes of the keys pressed on the host.
    /// </summary>
    /// <remarks>
    /// <para><b>Commands (SPARC International Keyboard Specification 3.2.2)</b></para>
    /// What the keyboard does with each byte the machine sends it:
    ///  - 0x01 reset: the keyboard answers 0xFF, the Type-4 code 0x04, then IDLE 0x7F, and holds
    ///    no keys afterwards.
    ///  - 0x02 and 0x03 bell on and off, 0x0A and 0x0B click on and off: no answer. The speaker is
    ///    not modelled, so they change nothing a guest can read back.
    ///  - 0x0E LED: the next byte is the LED status (bit 0 Num Lock, 1 Compose, 2 Scroll Lock,
    ///    3 Caps Lock), kept in <see cref="Leds"/> and not taken as a command; no answer.
    ///  - 0x0F layout: the keyboard answers 0xFE, then the layout switch setting, 0x00 for
    ///    UNITED STATES.
    /// A byte the specification does not list throws: what the keyboard does with it is not
    /// known. The SS1+ PROM sends 0x01, 0x0B, 0x0F at "Reset/Initialize Keyboard"; with no answer
    /// to 0x0F it printed "Can't find keyboard table for keyboard type ff".
    /// <para><b>Wiring</b></para>
    /// Every Sun machine with this keyboard has it on channel A of the keyboard / mouse SCC; the
    /// mouse is on channel B (<see cref="SunSerialMouse"/>).
    /// </remarks>
    public sealed class SunType4Keyboard
    {
        private readonly Z8530SCC _scc;
        private readonly SunKeyboardKeys _keys;
        private bool _awaitingLedStatus;
        private byte _leds;

        /// <summary>
        /// Reset command.
        /// </summary>
        public const byte CommandReset = 0x01;

        /// <summary>
        /// Bell on command.
        /// </summary>
        public const byte CommandBellOn = 0x02;

        /// <summary>
        /// Bell off command.
        /// </summary>
        public const byte CommandBellOff = 0x03;

        /// <summary>
        /// Click on command.
        /// </summary>
        public const byte CommandClickOn = 0x0A;

        /// <summary>
        /// Click off command.
        /// </summary>
        public const byte CommandClickOff = 0x0B;

        /// <summary>
        /// LED command; the next byte is the LED status.
        /// </summary>
        public const byte CommandLed = 0x0E;

        /// <summary>
        /// Layout command.
        /// </summary>
        public const byte CommandLayout = 0x0F;

        /// <summary>
        /// First byte of the answer to a reset.
        /// </summary>
        public const byte ReplyResetAck = 0xFF;

        /// <summary>
        /// The keyboard type a reset reports: Type 4.
        /// </summary>
        public const byte ReplyType4 = 0x04;

        /// <summary>
        /// First byte of the answer to a layout command.
        /// </summary>
        public const byte ReplyLayout = 0xFE;

        /// <summary>
        /// The layout switch setting for UNITED STATES.
        /// </summary>
        public const byte LayoutUnitedStates = 0x00;

        /// <summary>
        /// Puts the keyboard on channel A of <paramref name="scc"/>.
        /// </summary>
        /// <param name="scc">
        /// The keyboard / mouse SCC.
        /// </param>
        public SunType4Keyboard(Z8530SCC scc)
        {
            _scc = scc;
            _keys = new SunKeyboardKeys(Send);
            _scc.OnChannelATransmit += OnCommand;
        }

        /// <summary>
        /// The key state, which sends the make and break codes.
        /// </summary>
        public SunKeyboardKeys Keys => _keys;

        /// <summary>
        /// The LED status from the last LED command: bit 0 Num Lock, 1 Compose, 2 Scroll Lock,
        /// 3 Caps Lock.
        /// </summary>
        public byte Leds => _leds;

        /// <summary>
        /// Power-on: no keys held, no LED command pending, the LEDs off.
        /// </summary>
        public void Reset()
        {
            _keys.Clear();
            _awaitingLedStatus = false;
            _leds = 0;
        }

        private void Send(byte value)
        {
            _scc.TryQueueReceiveData(channelA: true, data: value);
        }

        /// <summary>
        /// A byte the machine sends to the keyboard.
        /// </summary>
        /// <param name="command">
        /// The byte sent.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Thrown for a command the specification does not list.
        /// </exception>
        private void OnCommand(byte command)
        {
            if (_awaitingLedStatus)
            {
                _awaitingLedStatus = false;
                _leds = command;
                return;
            }

            switch (command)
            {
                case CommandReset:
                    // A reset keyboard holds no keys; it reports IDLE last.
                    _keys.Clear();
                    Send(ReplyResetAck);
                    Send(ReplyType4);
                    Send(SunKeyboardKeys.Idle);
                    return;

                case CommandBellOn:
                case CommandBellOff:
                case CommandClickOn:
                case CommandClickOff:
                    return;

                case CommandLed:
                    _awaitingLedStatus = true;
                    return;

                case CommandLayout:
                    Send(ReplyLayout);
                    Send(LayoutUnitedStates);
                    return;

                default:
                    throw new NotSupportedException(
                        $"Sun keyboard command 0x{command:X2} is not in the SPARC keyboard specification (3.2.2); what the keyboard does with it is not known.");
            }
        }
    }
}
