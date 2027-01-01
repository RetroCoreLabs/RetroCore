//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.Keyboard
{
    /// <summary>
    /// The clock and data wires between a <see cref="MacKeyboard"/> and the VIA of a Macintosh 128K,
    /// 512K or Plus.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The keyboard always gives the clock. The Macintosh asks for it by pulling the data wire low; the
    /// keyboard then clocks a command out of it. The last bit of a command leaves the wire low. When the
    /// Macintosh lets it go high it is ready, and the keyboard clocks its answer in.
    /// </para>
    /// <para>
    /// Source: Inside Macintosh, Volume III, "The Keyboard and Keypad", pages III-29 to III-33, and Guide
    /// to the Macintosh Family Hardware, 2nd edition, chapter 7.
    /// </para>
    /// </remarks>
    public sealed class MacKeyboardCable
    {
        // To the Macintosh: 330 us a bit, 160 low and 170 high; the bit is there 40 us before the clock falls.
        private static readonly ShiftLineTimes ToMacintosh = new ShiftLineTimes(160.0, 170.0, 40.0, 0.0);

        // From the Macintosh: 400 us a bit, 180 low and 220 high. Inside Macintosh has the keyboard read the
        // bit 80 us after the clock rises. The ROM of the 128K and 512K does not wait that long: it lets the
        // wire go about 240 us after the last fall, so about 60 us after the last rise, and a command
        // would end in a wrong bit. The keyboard must be quicker; 20 us is a choice, not a documented time.
        private static readonly ShiftLineTimes FromMacintosh = new ShiftLineTimes(180.0, 220.0, 0.0, 20.0);

        // How soon the keyboard starts the clock after the wire has gone low is in no document. The time
        // must be long enough for the Macintosh to load its shift register; one high part is used.
        private const double BeforeFirstClock = 220.0;

        private readonly MacKeyboard _keyboard;
        private bool _hostData = true;
        private bool _wasHigh = true;       // the wire was high since the last command
        private int _answer = -1;           // a byte that waits until the Macintosh is ready

        /// <summary>
        /// Connects a keyboard.
        /// </summary>
        /// <param name="keyboard">
        /// The keyboard.
        /// </param>
        /// <param name="clockHz">
        /// The rate <see cref="Line"/> is registered with.
        /// </param>
        public MacKeyboardCable(MacKeyboard keyboard, double clockHz)
        {
            _keyboard = keyboard;
            Line = new ShiftLineBytes(clockHz, ToMacintosh, FromMacintosh);
            Line.OnWaited += StartCommand;
            Line.OnReceived += CommandIsHere;
            Line.OnSent += LookAtWire;
            keyboard.OnByteSent += Answer;
        }

        /// <summary>
        /// The wires. The machine connects them to CB1 and CB2 and gives them a clock.
        /// </summary>
        public ShiftLineBytes Line { get; }

        /// <summary>
        /// The level the Macintosh gives to the data wire.
        /// </summary>
        /// <param name="level">
        /// The level of CB2 as the VIA drives it, high when it lets go.
        /// </param>
        public void SetHostData(bool level)
        {
            Line.SetHostData(level);
            _hostData = level;
            _wasHigh |= level;
            LookAtWire();
        }

        /// <summary>
        /// Drops what is under way.
        /// </summary>
        public void Reset()
        {
            Line.Reset();
            _hostData = true;
            _wasHigh = true;
            _answer = -1;
        }

        private void LookAtWire()
        {
            if (!Line.IsAtRest)
            {
                return;
            }

            if (_hostData)
            {
                if (_answer >= 0)
                {
                    byte answer = (byte)_answer;
                    _answer = -1;
                    Line.Send(answer);
                }
            }
            else if (_wasHigh)
            {
                Line.Wait(BeforeFirstClock);
            }
        }

        private void StartCommand()
        {
            // The wire may have gone high again in the meantime: then nobody wants anything.
            if (!_hostData)
            {
                Line.Receive();
            }
            else
            {
                LookAtWire();
            }
        }

        private void CommandIsHere(byte command)
        {
            _wasHigh = _hostData;
            _answer = -1;
            _keyboard.ReceiveByte(command);
        }

        private void Answer(byte answer)
        {
            _answer = answer;
            LookAtWire();
        }
    }
}
