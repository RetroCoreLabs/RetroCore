//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

// References:
//   Inside Macintosh, Volume I, page I-251 — key codes of the first keyboard and its keypad
//   Inside Macintosh, Volume III, pages III-29 to III-33 — "The Keyboard and Keypad"
//   Inside Macintosh, Volume V, pages V-191 and V-192 — key codes of the later keyboards
//   Guide to the Macintosh Family Hardware, 2nd edition, chapters 7 and 8

namespace RetroCore.Chips.Apple.Keyboard
{
    /// <summary>
    /// Delegate raised when the keyboard has a byte ready to deliver to the host
    /// (the Macintosh, via the VIA's serial keyboard data line).
    /// </summary>
    /// <param name="data">The byte the keyboard is sending to the host.</param>
    public delegate void MacKeyboardByteSent(byte data);

    /// <summary>
    /// Implementation of the Macintosh Keyboard (Apple M0110 / M0110A).
    /// </summary>
    /// <remarks>
    /// The original Macintosh keyboard speaks a simple bit-serial protocol over
    /// a 2-wire interface (data + clock), driven by the VIA on the host Mac.
    /// The class emulates the protocol at the byte level — it is not a model
    /// of the silicon inside the keyboard housing.
    ///
    /// The Mac polls the keyboard with one of four commands:
    /// <list type="table">
    ///   <listheader>
    ///     <term>Command</term>
    ///     <description>Behaviour</description>
    ///   </listheader>
    ///   <item><term>0x10 Inquiry</term>
    ///     <description>Wait up to ~0.25s for a key event, then send it; if
    ///     none arrives, send <c>NULL (0x7B)</c>.</description></item>
    ///   <item><term>0x14 Instant</term>
    ///     <description>Send the next key event immediately (no wait).</description></item>
    ///   <item><term>0x16 Model</term>
    ///     <description>Respond with the model byte
    ///     (<c>MODEL | ACK = 0x0B</c> for M0110).</description></item>
    ///   <item><term>0x36 Test</term>
    ///     <description>Self-test; respond with <c>ACK (0x01)</c>.</description></item>
    /// </list>
    ///
    /// Scancodes are 7-bit. The wire encoding multiplies the scancode by 2 and
    /// sets bit 0 (so the byte is (scancode left-shift 1) OR 1). Releases
    /// additionally set bit 7. The keyboard does not initiate transfers — it
    /// only responds to host polls.
    ///
    /// The keyboard does not respond to a received command byte immediately;
    /// the legacy waits <c>DELAY_TICKS_LIMIT</c> scheduler ticks before
    /// processing it, mimicking the real keyboard's response latency and
    /// avoiding overloading the Mac.
    /// </remarks>
    // Cli chip-browser decoration (retrocore-chip-cli-decoration skill): [Chip] identity only.
    // NO [ChipRegisterMap] — the pre-ADB Mac keyboard (M0110) talks to the host over a bit-serial
    // synchronous link via the VIA shift register, not memory-mapped registers, so there is no
    // register layout to decode. chip.ports correctly reports "no register map".
    [Chip(0,
        Name = "Apple Mac Keyboard",
        Description = "Macintosh keyboard protocol controller (M0110 / M0110A)",
        Manufacturer = "Apple",
        PartNumber = "M0110",
        Year = 1984)]
    public class MacKeyboard : ChipBase, IWakeableDevice
    {
        #region Fields

        readonly int DELAY_TICKS_LIMIT = 4000;

        int receivedData = -1;
        int delayTicks = 0;
        int pending_event = -1;

        // The scheduler's wake: a command byte from the Mac starts the delay count while the
        // keyboard sleeps with nothing to do.
        private DeviceWake? _wake;

        #endregion Fields

        #region Events

        /// <summary>
        /// Raised when the keyboard delivers a byte to the host (the Mac).
        /// Wire this to whatever device latches keyboard data on the host side
        /// (typically the VIA shift register).
        /// </summary>
        public event MacKeyboardByteSent? OnByteSent;

        #endregion Events

        #region Constructor

        /// <summary>
        /// Construct a Mac keyboard.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MacKeyboard(string name = "MacKeyboard")
        {
            Name = name;
        }

        #endregion Constructor

        #region Properties

        /// <summary>True when a host command is waiting to be processed.</summary>
        public bool HasPendingCommand => receivedData >= 0;

        /// <summary>True when a key event is queued for the next host poll.</summary>
        public bool HasPendingEvent => pending_event >= 0;

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Host (Mac via VIA) writes a command byte to the keyboard. The
        /// keyboard does not respond immediately — the response is delivered
        /// after <c>DELAY_TICKS_LIMIT</c> ticks via <see cref="Tick"/>.
        /// </summary>
        /// <param name="data">Command byte from the host.</param>
        public void ReceiveByte(byte data)
        {
            _wake?.Invoke();
            receivedData = data;
            delayTicks = 0;
        }

        /// <summary>
        /// Host UI signals a key press. Translates the host key to a Mac
        /// scancode and queues it for the next poll.
        /// </summary>
        /// <param name="key">Host key that was pressed.</param>
        public void SendKeyDown(HostKey key)
        {
            MacScanCode scanCode = MapHostKeyToScanCode(key);
            if (scanCode == MacScanCode.None) return;

            pending_event = ((byte)scanCode << 1) | 0x01;
        }

        /// <summary>
        /// Host UI signals a key release. Translates the host key to a Mac
        /// scancode and queues the release-event for the next poll
        /// (bit 7 set to indicate release).
        /// </summary>
        /// <param name="key">Host key that was released.</param>
        public void SendKeyUp(HostKey key)
        {
            MacScanCode scanCode = MapHostKeyToScanCode(key);
            if (scanCode == MacScanCode.None) return;

            pending_event = ((byte)scanCode << 1) | 0x01;
            pending_event |= 1 << 7;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            Clock();
        }

        /// <summary>
        /// Advances the keyboard by the scheduler tick's whole clock count.
        /// </summary>
        /// <remarks>
        /// Between a command byte and its answer every clock only counts toward the delay, so
        /// the count is moved on in one step and the answer goes out on the same clock as it
        /// would with single clocks. With no command waiting nothing happens at all.
        /// </remarks>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many keyboard clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (receivedData < 0) return;
            // The answer goes out on the clock that takes the count past the limit.
            long toAnswer = DELAY_TICKS_LIMIT + 1 - delayTicks;
            if (tick.Clocks >= toAnswer)
            {
                processReceivedData();
                delayTicks = 0;
            }
            else
            {
                delayTicks += (int)tick.Clocks;
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Answers how many clocks pass before one of them has work to do.
        /// </summary>
        /// <remarks>
        /// With no command waiting, none until a command byte arrives, which wakes the keyboard.
        /// With one waiting, the clocks still to count before the answer.
        /// </remarks>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (receivedData < 0) return IWakeableDevice.NoWorkUntilWoken;
            return DELAY_TICKS_LIMIT - delayTicks;
        }

        /// <summary>
        /// Tick the Keyboard state.
        /// </summary>
        public void Clock()
        {
            // Check if Keyboard commands should be executed
            // (They are not responeded to immediately after received as that may make the Mac overloaded..)

            if (receivedData >= 0)
            {
                delayTicks++;
                if (delayTicks > DELAY_TICKS_LIMIT)
                {
                    processReceivedData();
                    delayTicks = 0;
                }
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            receivedData = -1;
            delayTicks = 0;
            pending_event = -1;
        }

        #endregion Public methods

        #region Private methods

        /// <summary>
        /// Send data from keyboard to the computer
        /// </summary>
        /// <param name="data"></param>
        private void SendData(byte data)
        {
            OnByteSent?.Invoke(data);
        }

        /// <summary>
        /// Process the received commands from the Mac.
        /// The Mac is polling the keyboard for information.
        ///
        /// Note: The keyboard does not send anything to the Mac on itself, it waits to be polled
        /// </summary>
        private void processReceivedData()
        {
            if (receivedData < 0) return;

            KeyboardCommand cmd = (KeyboardCommand)receivedData;

            KeyboardResponse response;

            switch (cmd)
            {
                case KeyboardCommand.INQUIRY:
                    if (pending_event < 0)
                    {
                        response = KeyboardResponse.NULL;
                        SendData((byte)response);
                    }
                    else
                    {
                        SendData((byte)pending_event);
                        pending_event = -1;
                    }

                    break;
                case KeyboardCommand.GET_MODEL:
                    response = KeyboardResponse.MODEL | KeyboardResponse.ACK;
                    SendData((byte)response);
                    break;
                default:
                    break;
            }

            receivedData = -1;
        }

        /// <summary>
        /// Public static accessor for the Mac scancode of <paramref name="key"/>.
        /// Used by the Mac IIci ADB wiring (which speaks the same Apple
        /// keyboard scancode set as the M0110 / M0110A) so the table is
        /// not duplicated. Returns <c>0xFF</c> (<see cref="MacScanCode.None"/>)
        /// for unmapped keys — callers should treat that as "drop".
        /// </summary>
        /// <param name="key">Host key from the UI.</param>
        /// <returns>The Mac / ADB keyboard scancode, low 7 bits; <c>0xFF</c> for unmapped.</returns>
        public static byte HostKeyToScanCode(HostKey key) => (byte)MapHostKeyToScanCode(key);

        /// <summary>
        /// Gives the key code of the Macintosh key that is in the place of a host key, or has its mark.
        /// The codes are those of the Macintosh II and Apple Extended keyboards.
        /// </summary>
        /// <param name="key">Host key from the UI.</param>
        /// <returns>The key code, or <see cref="MacScanCode.None"/> for a key a Macintosh does not have.</returns>
        private static MacScanCode MapHostKeyToScanCode(HostKey key)
        {
            switch (key)
            {
                // Function keys. Print Screen, Scroll Lock and Pause are F13 to F15 on a Macintosh (V-192).
                case HostKey.Escape: return MacScanCode.Esc;
                case HostKey.F1: return MacScanCode.F1;
                case HostKey.F2: return MacScanCode.F2;
                case HostKey.F3: return MacScanCode.F3;
                case HostKey.F4: return MacScanCode.F4;
                case HostKey.F5: return MacScanCode.F5;
                case HostKey.F6: return MacScanCode.F6;
                case HostKey.F7: return MacScanCode.F7;
                case HostKey.F8: return MacScanCode.F8;
                case HostKey.F9: return MacScanCode.F9;
                case HostKey.F10: return MacScanCode.F10;
                case HostKey.F11: return MacScanCode.F11;
                case HostKey.F12: return MacScanCode.F12;
                case HostKey.PrintScreen:
                case HostKey.F13: return MacScanCode.F13;
                case HostKey.Scroll:
                case HostKey.F14: return MacScanCode.F14;
                case HostKey.Pause:
                case HostKey.F15: return MacScanCode.F15;

                // Digit row.
                case HostKey.Oem3:
                case HostKey.NordicPipeSection: return MacScanCode.Grave;
                case HostKey.D1: return MacScanCode.Digit1;
                case HostKey.D2: return MacScanCode.Digit2;
                case HostKey.D3: return MacScanCode.Digit3;
                case HostKey.D4: return MacScanCode.Digit4;
                case HostKey.D5: return MacScanCode.Digit5;
                case HostKey.D6: return MacScanCode.Digit6;
                case HostKey.D7: return MacScanCode.Digit7;
                case HostKey.D8: return MacScanCode.Digit8;
                case HostKey.D9: return MacScanCode.Digit9;
                case HostKey.D0: return MacScanCode.Digit0;
                case HostKey.OemMinus: return MacScanCode.Minus;
                case HostKey.OemPlus: return MacScanCode.Equal;
                case HostKey.Back: return MacScanCode.Backspace;

                // Upper letter row. A Nordic key gives the key in the same place.
                case HostKey.Tab: return MacScanCode.Tab;
                case HostKey.Q: return MacScanCode.Q;
                case HostKey.W: return MacScanCode.W;
                case HostKey.E: return MacScanCode.E;
                case HostKey.R: return MacScanCode.R;
                case HostKey.T: return MacScanCode.T;
                case HostKey.Y: return MacScanCode.Y;
                case HostKey.U: return MacScanCode.U;
                case HostKey.I: return MacScanCode.I;
                case HostKey.O: return MacScanCode.O;
                case HostKey.P: return MacScanCode.P;
                case HostKey.Oem4:
                case HostKey.NordicAA: return MacScanCode.LeftBracket;
                case HostKey.Oem6:
                case HostKey.NordicDiaeresis: return MacScanCode.RightBracket;
                case HostKey.Oem5:
                case HostKey.NordicAposAsterisk: return MacScanCode.Backslash;

                // Middle letter row.
                case HostKey.CapsLock: return MacScanCode.CapsLock;
                case HostKey.A: return MacScanCode.A;
                case HostKey.S: return MacScanCode.S;
                case HostKey.D: return MacScanCode.D;
                case HostKey.F: return MacScanCode.F;
                case HostKey.G: return MacScanCode.G;
                case HostKey.H: return MacScanCode.H;
                case HostKey.J: return MacScanCode.J;
                case HostKey.K: return MacScanCode.K;
                case HostKey.L: return MacScanCode.L;
                case HostKey.Oem1:
                case HostKey.NordicAE: return MacScanCode.Semicolon;
                case HostKey.Oem7:
                case HostKey.NordicOE: return MacScanCode.Quote;
                case HostKey.Return: return MacScanCode.Return;

                // Lower letter row. The European Macintosh keyboard has \ on the key beside the left Shift (I-251).
                case HostKey.LeftShift:
                case HostKey.RightShift: return MacScanCode.Shift;
                case HostKey.Oem102:
                case HostKey.NordicLessGreater: return MacScanCode.Backslash;
                case HostKey.Z: return MacScanCode.Z;
                case HostKey.X: return MacScanCode.X;
                case HostKey.C: return MacScanCode.C;
                case HostKey.V: return MacScanCode.V;
                case HostKey.B: return MacScanCode.B;
                case HostKey.N: return MacScanCode.N;
                case HostKey.M: return MacScanCode.M;
                case HostKey.OemComma: return MacScanCode.Comma;
                case HostKey.OemPeriod: return MacScanCode.Period;
                case HostKey.Oem2: return MacScanCode.Slash;

                // Bottom row. The Windows key is where Command is; both sides give one code (V-192).
                case HostKey.LeftCtrl:
                case HostKey.RightCtrl: return MacScanCode.Control;
                case HostKey.LeftAlt:
                case HostKey.RightAlt: return MacScanCode.Option;
                case HostKey.LWin:
                case HostKey.RWin: return MacScanCode.Command;
                case HostKey.Space: return MacScanCode.Space;

                // Keys between the letters and the keypad.
                case HostKey.Help:
                case HostKey.Insert: return MacScanCode.Help;
                case HostKey.Home: return MacScanCode.Home;
                case HostKey.PageUp: return MacScanCode.PageUp;
                case HostKey.Delete: return MacScanCode.ForwardDelete;
                case HostKey.End: return MacScanCode.End;
                case HostKey.PageDown: return MacScanCode.PageDown;
                case HostKey.Left: return MacScanCode.LeftArrow;
                case HostKey.Right: return MacScanCode.RightArrow;
                case HostKey.Down: return MacScanCode.DownArrow;
                case HostKey.Up: return MacScanCode.UpArrow;

                // Keypad.
                case HostKey.NumLock:
                case HostKey.Clear:
                case HostKey.NumPadClear: return MacScanCode.KeypadClear;
                case HostKey.NumPadEquals: return MacScanCode.KeypadEqual;
                case HostKey.Divide: return MacScanCode.KeypadSlash;
                case HostKey.Multiply: return MacScanCode.KeypadAsterisk;
                case HostKey.Subtract: return MacScanCode.KeypadMinus;
                case HostKey.Add: return MacScanCode.KeypadPlus;
                case HostKey.NumPadEnter: return MacScanCode.KeypadEnter;
                case HostKey.Decimal: return MacScanCode.KeypadPeriod;
                case HostKey.NumPad7: return MacScanCode.Keypad7;
                case HostKey.NumPad8: return MacScanCode.Keypad8;
                case HostKey.NumPad9: return MacScanCode.Keypad9;
                case HostKey.NumPad4: return MacScanCode.Keypad4;
                case HostKey.NumPad5: return MacScanCode.Keypad5;
                case HostKey.NumPad6: return MacScanCode.Keypad6;
                case HostKey.NumPad1: return MacScanCode.Keypad1;
                case HostKey.NumPad2: return MacScanCode.Keypad2;
                case HostKey.NumPad3: return MacScanCode.Keypad3;
                case HostKey.NumPad0: return MacScanCode.Keypad0;

                default: return MacScanCode.None;
            }
        }

        #endregion Private methods

        #region Nested types

        /// <summary>
        /// The key codes of the Macintosh keyboards, named after the marks on the keys.
        /// </summary>
        /// <remarks>
        /// Sources: Inside Macintosh volume I, page I-251, figure 3 (the first keyboard and its keypad, codes in
        /// decimal); volume V, pages V-191 and V-192, figures 1 to 3 (Macintosh Plus, Macintosh II and Apple
        /// Extended keyboards); Guide to the Macintosh Family Hardware, second edition, figures 7-6 and 8-10. These are
        /// the codes a program sees. The keyboards send other ones for Control and the arrows (V-191, table).
        /// </remarks>
        internal enum MacScanCode : byte
        {
            // Function keys (V-192, figure 3).
            /// <summary>Esc.</summary>
            Esc = 0x35,
            /// <summary>F1.</summary>
            F1 = 0x7A,
            /// <summary>F2.</summary>
            F2 = 0x78,
            /// <summary>F3.</summary>
            F3 = 0x63,
            /// <summary>F4.</summary>
            F4 = 0x76,
            /// <summary>F5.</summary>
            F5 = 0x60,
            /// <summary>F6.</summary>
            F6 = 0x61,
            /// <summary>F7.</summary>
            F7 = 0x62,
            /// <summary>F8.</summary>
            F8 = 0x64,
            /// <summary>F9.</summary>
            F9 = 0x65,
            /// <summary>F10.</summary>
            F10 = 0x6D,
            /// <summary>F11.</summary>
            F11 = 0x67,
            /// <summary>F12.</summary>
            F12 = 0x6F,
            /// <summary>F13, also marked print screen.</summary>
            F13 = 0x69,
            /// <summary>F14, also marked scroll lock.</summary>
            F14 = 0x6B,
            /// <summary>F15, also marked pause.</summary>
            F15 = 0x71,
            /// <summary>The key with the triangle.</summary>
            Reset = 0x7F,

            // Digit row (I-251, figure 3).
            /// <summary>` and ~.</summary>
            Grave = 0x32,
            /// <summary>1.</summary>
            Digit1 = 0x12,
            /// <summary>2.</summary>
            Digit2 = 0x13,
            /// <summary>3.</summary>
            Digit3 = 0x14,
            /// <summary>4.</summary>
            Digit4 = 0x15,
            /// <summary>5.</summary>
            Digit5 = 0x17,
            /// <summary>6.</summary>
            Digit6 = 0x16,
            /// <summary>7.</summary>
            Digit7 = 0x1A,
            /// <summary>8.</summary>
            Digit8 = 0x1C,
            /// <summary>9.</summary>
            Digit9 = 0x19,
            /// <summary>0.</summary>
            Digit0 = 0x1D,
            /// <summary>- and _.</summary>
            Minus = 0x1B,
            /// <summary>= and +.</summary>
            Equal = 0x18,
            /// <summary>Backspace; Delete on the later keyboards.</summary>
            Backspace = 0x33,

            // Upper letter row (I-251).
            /// <summary>Tab.</summary>
            Tab = 0x30,
            /// <summary>Q.</summary>
            Q = 0x0C,
            /// <summary>W.</summary>
            W = 0x0D,
            /// <summary>E.</summary>
            E = 0x0E,
            /// <summary>R.</summary>
            R = 0x0F,
            /// <summary>T.</summary>
            T = 0x11,
            /// <summary>Y.</summary>
            Y = 0x10,
            /// <summary>U.</summary>
            U = 0x20,
            /// <summary>I.</summary>
            I = 0x22,
            /// <summary>O.</summary>
            O = 0x1F,
            /// <summary>P.</summary>
            P = 0x23,
            /// <summary>[ and {.</summary>
            LeftBracket = 0x21,
            /// <summary>] and }.</summary>
            RightBracket = 0x1E,
            /// <summary>\ and |; its place differs from keyboard to keyboard.</summary>
            Backslash = 0x2A,

            // Middle letter row (I-251).
            /// <summary>Caps Lock.</summary>
            CapsLock = 0x39,
            /// <summary>A.</summary>
            A = 0x00,
            /// <summary>S.</summary>
            S = 0x01,
            /// <summary>D.</summary>
            D = 0x02,
            /// <summary>F.</summary>
            F = 0x03,
            /// <summary>G.</summary>
            G = 0x05,
            /// <summary>H.</summary>
            H = 0x04,
            /// <summary>J.</summary>
            J = 0x26,
            /// <summary>K.</summary>
            K = 0x28,
            /// <summary>L.</summary>
            L = 0x25,
            /// <summary>; and :.</summary>
            Semicolon = 0x29,
            /// <summary>' and &quot;.</summary>
            Quote = 0x27,
            /// <summary>Return.</summary>
            Return = 0x24,

            // Lower letter row (I-251).
            /// <summary>Shift, left and right.</summary>
            Shift = 0x38,
            /// <summary>Z.</summary>
            Z = 0x06,
            /// <summary>X.</summary>
            X = 0x07,
            /// <summary>C.</summary>
            C = 0x08,
            /// <summary>V.</summary>
            V = 0x09,
            /// <summary>B.</summary>
            B = 0x0B,
            /// <summary>N.</summary>
            N = 0x2D,
            /// <summary>M.</summary>
            M = 0x2E,
            /// <summary>, and &lt;.</summary>
            Comma = 0x2B,
            /// <summary>. and &gt;.</summary>
            Period = 0x2F,
            /// <summary>/ and ?.</summary>
            Slash = 0x2C,

            // Bottom row (I-251; Control V-191).
            /// <summary>Control.</summary>
            Control = 0x3B,
            /// <summary>Option, left and right.</summary>
            Option = 0x3A,
            /// <summary>Command, left and right.</summary>
            Command = 0x37,
            /// <summary>The space bar.</summary>
            Space = 0x31,
            /// <summary>Enter to the right of the space bar, on the first keyboard only.</summary>
            EnterBySpace = 0x34,

            // Keys between the letters and the keypad (V-191 and V-192).
            /// <summary>help, also marked ins.</summary>
            Help = 0x72,
            /// <summary>home.</summary>
            Home = 0x73,
            /// <summary>pg up.</summary>
            PageUp = 0x74,
            /// <summary>del.</summary>
            ForwardDelete = 0x75,
            /// <summary>end.</summary>
            End = 0x77,
            /// <summary>pg dn.</summary>
            PageDown = 0x79,
            /// <summary>Left arrow.</summary>
            LeftArrow = 0x7B,
            /// <summary>Right arrow.</summary>
            RightArrow = 0x7C,
            /// <summary>Down arrow.</summary>
            DownArrow = 0x7D,
            /// <summary>Up arrow.</summary>
            UpArrow = 0x7E,

            // Keypad (V-191 and V-192).
            /// <summary>Clear, also marked Num Lock.</summary>
            KeypadClear = 0x47,
            /// <summary>=.</summary>
            KeypadEqual = 0x51,
            /// <summary>/.</summary>
            KeypadSlash = 0x4B,
            /// <summary>*.</summary>
            KeypadAsterisk = 0x43,
            /// <summary>7.</summary>
            Keypad7 = 0x59,
            /// <summary>8.</summary>
            Keypad8 = 0x5B,
            /// <summary>9.</summary>
            Keypad9 = 0x5C,
            /// <summary>-.</summary>
            KeypadMinus = 0x4E,
            /// <summary>4.</summary>
            Keypad4 = 0x56,
            /// <summary>5.</summary>
            Keypad5 = 0x57,
            /// <summary>6.</summary>
            Keypad6 = 0x58,
            /// <summary>+.</summary>
            KeypadPlus = 0x45,
            /// <summary>1.</summary>
            Keypad1 = 0x53,
            /// <summary>2.</summary>
            Keypad2 = 0x54,
            /// <summary>3.</summary>
            Keypad3 = 0x55,
            /// <summary>Enter.</summary>
            KeypadEnter = 0x4C,
            /// <summary>0.</summary>
            Keypad0 = 0x52,
            /// <summary>..</summary>
            KeypadPeriod = 0x41,

            // The same keys on the Macintosh Plus keyboard (V-191, figure 1): four arrows, and four keypad keys that share
            // their codes and come with Shift.
            /// <summary>Left arrow, and + on the keypad.</summary>
            PlusLeftArrow = 0x46,
            /// <summary>Right arrow, and * on the keypad.</summary>
            PlusRightArrow = 0x42,
            /// <summary>Down arrow, and = on the keypad.</summary>
            PlusDownArrow = 0x48,
            /// <summary>Up arrow, and / on the keypad.</summary>
            PlusUpArrow = 0x4D,

            /// <summary>No such key on a Macintosh keyboard. Not a code from the documents.</summary>
            None = 0xFF,
        }
        /// <summary>Commands the host (Mac) sends to the keyboard.</summary>
        internal enum KeyboardCommand : byte
        {
            /// <summary>Inquiry — wait up to ~0.25s for a key event, else return NULL.</summary>
            INQUIRY = 0x10,
            /// <summary>Instant — return next key event immediately (not implemented in legacy).</summary>
            INSTANT = 0x14,
            /// <summary>Model number request.</summary>
            GET_MODEL = 0x16,
            /// <summary>Self test (not implemented in legacy).</summary>
            TEST = 0x36,
        }

        /// <summary>Response byte values used by the keyboard.</summary>
        internal enum KeyboardResponse : byte
        {
            ACK = 0x01,
            MODEL = 0xA,
            NULL = 0x7B
        }

        #endregion Nested types
    }
}
