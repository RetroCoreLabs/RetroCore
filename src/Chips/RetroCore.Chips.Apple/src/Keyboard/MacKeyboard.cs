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
//   Inside Macintosh, Volume III, Chapter 9 — "The Keyboard"
//   Apple M0110 / M0110A keyboard service manual
//   Reference emulator model: the Apple M0110 keyboard device
//   http://www.meandmark.com/keycodes.html
//   https://gist.github.com/eegrok/949034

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
        /// Map a UI-neutral <see cref="HostKey"/> value to the corresponding
        /// Mac keyboard scancode. Ported from the legacy SDL→scancode table.
        /// </summary>
        /// <param name="key">Host key from the UI.</param>
        /// <returns>The Mac scancode, or <see cref="MacScanCode.None"/> for unmapped keys.</returns>
        private static MacScanCode MapHostKeyToScanCode(HostKey key)
        {
            switch (key)
            {
                case HostKey.A: return MacScanCode.A;
                case HostKey.B: return MacScanCode.B;
                case HostKey.C: return MacScanCode.C;
                case HostKey.D: return MacScanCode.D;
                case HostKey.E: return MacScanCode.E;
                case HostKey.F: return MacScanCode.F;
                case HostKey.G: return MacScanCode.G;
                case HostKey.H: return MacScanCode.H;
                case HostKey.I: return MacScanCode.I;
                case HostKey.J: return MacScanCode.J;
                case HostKey.K: return MacScanCode.K;
                case HostKey.L: return MacScanCode.L;
                case HostKey.M: return MacScanCode.M;
                case HostKey.N: return MacScanCode.N;
                case HostKey.O: return MacScanCode.O;
                case HostKey.P: return MacScanCode.P;
                case HostKey.Q: return MacScanCode.Q;
                case HostKey.R: return MacScanCode.R;
                case HostKey.S: return MacScanCode.S;
                case HostKey.T: return MacScanCode.T;
                case HostKey.U: return MacScanCode.U;
                case HostKey.V: return MacScanCode.V;
                case HostKey.W: return MacScanCode.W;
                case HostKey.X: return MacScanCode.X;
                case HostKey.Y: return MacScanCode.Y;
                case HostKey.Z: return MacScanCode.Z;

                case HostKey.D1: return MacScanCode.KEY_1;
                case HostKey.D2: return MacScanCode.KEY_2;
                case HostKey.D3: return MacScanCode.KEY_3;
                case HostKey.D4: return MacScanCode.KEY_4;
                case HostKey.D5: return MacScanCode.KEY_5;
                case HostKey.D6: return MacScanCode.KEY_6;
                case HostKey.D7: return MacScanCode.KEY_7;
                case HostKey.D8: return MacScanCode.KEY_8;
                case HostKey.D9: return MacScanCode.KEY_9;
                case HostKey.D0: return MacScanCode.KEY_0;

                case HostKey.Return: return MacScanCode.Return;
                case HostKey.Escape: return MacScanCode.Escape;
                case HostKey.Back: return MacScanCode.BackSpace;
                case HostKey.Tab: return MacScanCode.Tab;
                case HostKey.Space: return MacScanCode.Space;

                case HostKey.OemMinus: return MacScanCode.Minus;
                case HostKey.OemPlus: return MacScanCode.Equals;
                case HostKey.Oem4: return MacScanCode.LeftBracket;  // '['
                case HostKey.Oem6: return MacScanCode.RightBracket; // ']'
                case HostKey.Oem5: return MacScanCode.BackSlash;    // '\\'
                case HostKey.Oem1: return MacScanCode.SemiColon;    // ';'
                case HostKey.Oem7: return MacScanCode.Apostrophe;   // '\''
                case HostKey.Oem3: return MacScanCode.Grave;        // '`'
                case HostKey.OemComma: return MacScanCode.Comma;
                case HostKey.OemPeriod: return MacScanCode.Period;
                case HostKey.Oem2: return MacScanCode.Slash;        // '/'

                case HostKey.CapsLock: return MacScanCode.CapsLock;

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

                case HostKey.Pause: return MacScanCode.Pause;
                case HostKey.Insert: return MacScanCode.Help;
                case HostKey.Home: return MacScanCode.Home;
                case HostKey.PageUp: return MacScanCode.PageUp;
                case HostKey.Delete: return MacScanCode.ForwardDel;
                case HostKey.End: return MacScanCode.End;
                case HostKey.PageDown: return MacScanCode.PageDown;

                case HostKey.Right: return MacScanCode.Right;
                case HostKey.Left: return MacScanCode.Left;
                case HostKey.Down: return MacScanCode.Down;
                case HostKey.Up: return MacScanCode.Up;

                case HostKey.Divide: return MacScanCode.KP_Divide;
                case HostKey.Multiply: return MacScanCode.KP_Multiply;
                case HostKey.Subtract: return MacScanCode.KP_Minus;
                case HostKey.Add: return MacScanCode.KP_Plus;
                case HostKey.NumPadEnter: return MacScanCode.KP_Enter;

                case HostKey.NumPad1: return MacScanCode.KP_1;
                case HostKey.NumPad2: return MacScanCode.KP_2;
                case HostKey.NumPad3: return MacScanCode.KP_3;
                case HostKey.NumPad4: return MacScanCode.KP_4;
                case HostKey.NumPad5: return MacScanCode.KP_5;
                case HostKey.NumPad6: return MacScanCode.KP_6;
                case HostKey.NumPad7: return MacScanCode.KP_7;
                case HostKey.NumPad8: return MacScanCode.KP_8;
                case HostKey.NumPad9: return MacScanCode.KP_9;
                case HostKey.NumPad0: return MacScanCode.KP_0;
                case HostKey.Decimal: return MacScanCode.KP_Period;
                case HostKey.Separator: return MacScanCode.Comma;

                // Extended numeric keypad keys — ports the legacy SDL mappings for
                // KP_BACKSPACE, KP_EQUALS, KP_CLEAR, KP_A..KP_F that were dropped
                // during the first SDL→HostKey translation. These map to the same
                // Mac scancodes the legacy used.
                case HostKey.NumPadBackspace: return MacScanCode.BackSpace;
                case HostKey.NumPadEquals: return MacScanCode.Equals;
                case HostKey.NumPadClear: return MacScanCode.Clear;
                case HostKey.NumPadA: return MacScanCode.A;
                case HostKey.NumPadB: return MacScanCode.B;
                case HostKey.NumPadC: return MacScanCode.C;
                case HostKey.NumPadD: return MacScanCode.D;
                case HostKey.NumPadE: return MacScanCode.E;
                case HostKey.NumPadF: return MacScanCode.F;

                case HostKey.Apps: return MacScanCode.Command;
                case HostKey.LWin: return MacScanCode.Command;
                case HostKey.RWin: return MacScanCode.Command;

                case HostKey.Help: return MacScanCode.Help;

                case HostKey.LeftCtrl: return MacScanCode.Control;
                case HostKey.RightCtrl: return MacScanCode.Control;
                case HostKey.LeftShift: return MacScanCode.Shift;
                case HostKey.RightShift: return MacScanCode.Shift;
                case HostKey.LeftAlt: return MacScanCode.Option;
                case HostKey.RightAlt: return MacScanCode.Option;

                case HostKey.Clear: return MacScanCode.Clear;

                default:
                    return MacScanCode.None;
            }
        }

        #endregion Private methods

        #region Nested types

        /// <summary>
        /// Enum for Mac Keys Scancodes
        /// </summary>
        /// Reference:
        ///     http://www.meandmark.com/keycodes.html
        ///     https://gist.github.com/eegrok/949034
        internal enum MacScanCode : byte
        {
            A = 0x00,
            B = 0x0B,
            C = 0x08,
            D = 0x02,
            E = 0x0E,
            F = 0x03,
            G = 0x05,
            H = 0x04,
            I = 0x22,
            J = 0x26,
            K = 0x28,
            L = 0x25,
            M = 0x2E,
            N = 0x2D,
            O = 0x1F,
            P = 0x23,
            Q = 0x0C,
            R = 0x0F,
            S = 0x01,
            T = 0x11,
            U = 0x20,
            V = 0x09,
            W = 0x0D,
            X = 0x07,
            Y = 0x10,
            Z = 0x06,

            KEY_1 = 0x12,
            KEY_2 = 0x13,
            KEY_3 = 0x14,
            KEY_4 = 0x15,
            KEY_5 = 0x17,
            KEY_6 = 0x16,
            KEY_7 = 0x1A,
            KEY_8 = 0x1C,
            KEY_9 = 0x19,
            KEY_0 = 0x1D,


            Return = 0x24,

            Tab = 0x30,
            Space = 0x31,
            BackSpace = 0x33,

            Escape = 0x35,

            Control = 0x3B,

            RightCommand = 0x36,
            Command = 0x37, // Appple

            Shift = 0x38,
            CapsLock = 0x39,
            Option = 0x3A,

            Left = 0x7B,
            Right = 0x7C,
            Down = 0x7D,
            Up = 0x7E,

            Minus = 0x1B,
            Equals = 0x18,
            BackSlash = 0x2A,
            Comma = 0x2B,
            Period = 0x2F,
            Slash = 0x2C,
            SemiColon = 0x29,
            Apostrophe = 0x27,
            LeftBracket = 0x21,
            RightBracket = 0x1E,
            Grave = 0x32,
            Clear = 0x47,

            KP_Equal = 0x51,
            KP_Divide = 0x4B,
            KP_Multiply = 0x43,
            KP_Minus = 0x4E,
            KP_Plus = 0x45,
            KP_Enter = 0x4C,

            KP_1 = 0x53,
            KP_2 = 0x54,
            KP_3 = 0x55,
            KP_4 = 0x56,
            KP_5 = 0x57,
            KP_6 = 0x58,
            KP_7 = 0x59,
            KP_8 = 0x5B,
            KP_9 = 0x5C,
            KP_0 = 0x52,
            KP_Period = 0x41,

            F1 = 0x7a,
            F2 = 0x78,
            F3 = 0x63,
            F4 = 0x76,
            F5 = 0x60,
            F6 = 0x61,
            F7 = 0x62,
            F8 = 0x64,
            F9 = 0x65,
            F10 = 0x6d,
            F11 = 0x67,
            F12 = 0x6f,



            AngleBracket = 0x0A,
            CM = 0x80,
            End = 0x77,
            ForwardDel = 0x75,
            Help = 0x72,
            Home = 0x73,

            PageDown = 0x79,
            PageUp = 0x74,
            Pause = 0x71,
            Print = 0x69,
            real_CapsLock = 0x81,
            ScrollLock = 0x6B,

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
